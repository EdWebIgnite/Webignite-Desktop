using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Webignite.Tests;

/// <summary>
/// A small mail server on this PC for tests, laid out as xneelo's is: folders under "INBOX." with "." between levels.
/// It keeps each folder's mail as numbers and Message-IDs, and answers what Ignis asks when it moves mail and checks
/// a move: LIST, SELECT, UID SEARCH, UID MOVE (with the new numbers, as UIDPLUS servers give them) and CLOSE. Mail can
/// also be added to a folder (APPEND) and marked (UID STORE); the marks asked for are listed, and FETCH gives none. Mail
/// added with who wrote it to whom (<see cref="Write"/>) can be searched for by that, and FETCH gives its envelope.
/// Several connections are served at once, and with <see cref="Idles"/> one waiting on a folder (IDLE) is told of new mail.
/// </summary>
internal sealed partial class FakeImapServer : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly Task serving;
    private readonly Lock gate = new();
    private readonly Dictionary<string, List<(uint Uid, string MessageId)>> folders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, uint> next = new(StringComparer.Ordinal);

    /// <summary>A server that copies on MOVE and leaves the mail where it was, to show a move that didn't happen.</summary>
    public bool MoveLeavesMail { get; init; }

    /// <summary>A folder the server won't move mail out of, to show a move that stopped part way. None when null.</summary>
    public string? StuckFolder { get; set; }

    /// <summary>The number the server gives its folders' numbering (UIDVALIDITY): another one means they were numbered afresh.</summary>
    public uint Numbering { get; set; } = 1;

    /// <summary>Says no to every password.</summary>
    public bool RefusesPassword { get; set; }

    /// <summary>The numbers of mail not read yet, whatever the folder; marked read, a mail goes from here.</summary>
    public HashSet<uint> Unread { get; } = [];

    // Mail that was moved is as read as it was, under the number it has where it went: that number says nothing about
    // the mail of another folder, which Unread would.
    private readonly Dictionary<(string Folder, uint Uid), bool> movedUnread = [];

    private bool IsUnread(string folder, uint uid) => movedUnread.TryGetValue((folder, uid), out var unread) ? unread : Unread.Contains(uid);

    /// <summary>The server offers IDLE, as most do.</summary>
    public bool Idles { get; init; }

    /// <summary>The server is Google's: it says so (X-GM-EXT-1), as Gmail does.</summary>
    public bool IsGmail { get; init; }

    /// <summary>What the server says a folder is for, by its path, e.g. "\\All" for Gmail's All Mail.</summary>
    public Dictionary<string, string> Says { get; } = new(StringComparer.Ordinal);

    // Connections up to this one have gone quiet: they take what is asked and never answer, as one a network forgot.
    private int quietUpTo;
    private int connected;

    /// <summary>Every connection open now stops answering, without closing; ones made after this answer as usual.</summary>
    public void GoQuiet()
    {
        lock (gate)
            quietUpTo = connected;
    }

    /// <summary>What the server says it keeps on a mail, e.g. "\\Seen \\Deleted" for one without categories. Not said when null.</summary>
    public string? Keeps { get; init; }

    /// <summary>The marks asked for, as "INBOX 3 +FLAGS.SILENT (\Answered)".</summary>
    public IReadOnlyList<string> Marked
    {
        get
        {
            lock (gate)
                return [.. marked];
        }
    }

    /// <summary>The mail added, whole, with the folder it went to.</summary>
    public IReadOnlyList<(string Folder, string Mail)> Added
    {
        get
        {
            lock (gate)
                return [.. added];
        }
    }

    /// <summary>Whether a sign-in name is let in. Everyone is when null.</summary>
    public Func<string, bool>? LetsIn { get; init; }

    /// <summary>
    /// Set for a server that takes a token (XOAUTH2), as Microsoft's does: whether this token is let in. The tokens
    /// that came are in <see cref="Tokens"/>, and their names in <see cref="SignIns"/>.
    /// </summary>
    public Func<string, bool>? TakesToken { get; init; }

    public IReadOnlyList<string> Tokens
    {
        get
        {
            lock (gate)
                return [.. tokens];
        }
    }

    private readonly List<string> tokens = [];

    /// <summary>The names that tried to sign in, in order.</summary>
    public IReadOnlyList<string> SignIns
    {
        get
        {
            lock (gate)
                return [.. signIns];
        }
    }

    private readonly List<string> signIns = [];
    private readonly List<string> marked = [];
    private readonly List<(string Folder, string Mail)> added = [];

    public FakeImapServer(params string[] folderPaths)
    {
        foreach (var path in folderPaths)
            AddFolder(path);
        listener.Start();
        serving = Task.Run(ServeAsync);
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public void AddFolder(string path)
    {
        lock (gate)
        {
            folders.TryAdd(path, []);
            next.TryAdd(path, 1);
        }
    }

    public uint Add(string path, string messageId, uint? uid = null)
    {
        lock (gate)
        {
            var number = uid ?? next[path];
            folders[path].Add((number, messageId));
            next[path] = Math.Max(next[path], number + 1);
            return number;
        }
    }

    private sealed record Letter(string From, string To, string Subject, DateTimeOffset Date, string? InReplyTo);

    private readonly Dictionary<string, Letter> letters = new(StringComparer.Ordinal);

    /// <summary>The searches asked for, with the folder each was made in.</summary>
    public IReadOnlyList<string> Searched
    {
        get
        {
            lock (gate)
                return [.. searched];
        }
    }

    private readonly List<string> searched = [];

    public uint Write(string path, string messageId, string from, string to, string subject, DateTimeOffset date, string? inReplyTo = null)
    {
        lock (gate)
            letters[messageId] = new Letter(from, to, subject, date, inReplyTo);
        return Add(path, messageId);
    }

    // A mail goes with a search by people when it is from, to or copied to one of them, and not older than asked.
    private bool Fits(string messageId, string command)
    {
        if (!letters.TryGetValue(messageId, out var mail))
            return false;
        var since = Since().Match(command);
        if (since.Success && mail.Date.Date < DateTime.ParseExact(since.Groups[1].Value, "d-MMM-yyyy", System.Globalization.CultureInfo.InvariantCulture))
            return false;
        return People().Matches(command).Any(m => (string.Equals(m.Groups[1].Value, "FROM", StringComparison.OrdinalIgnoreCase) ? mail.From : mail.To).Contains(m.Groups[2].Value, StringComparison.OrdinalIgnoreCase));
    }

    private string Envelope(string messageId)
    {
        if (!letters.TryGetValue(messageId, out var mail))
            return "";
        static string Box(string address) => $"((NIL NIL \"{address.Split('@')[0]}\" \"{address.Split('@')[1]}\"))";
        var date = mail.Date.ToString("ddd, dd MMM yyyy HH:mm:ss +0000", System.Globalization.CultureInfo.InvariantCulture);
        return $" ENVELOPE (\"{date}\" \"{mail.Subject}\" {Box(mail.From)} NIL NIL {Box(mail.To)} NIL NIL {(mail.InReplyTo is { } to ? $"\"<{to}>\"" : "NIL")} \"<{messageId}>\")";
    }

    public IReadOnlyList<string> MessageIds(string path)
    {
        lock (gate)
            return [.. folders[path].Select(m => m.MessageId)];
    }

    private async Task ServeAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop.Token);
            }
            catch (Exception e) when (e is ObjectDisposedException or SocketException or OperationCanceledException)
            {
                return;
            }
            lock (gate)
                connections.Add(ServeAndCloseAsync(client));
        }
    }

    private readonly List<Task> connections = [];

    private async Task ServeAndCloseAsync(TcpClient client)
    {
        using (client)
            await ServeOneAsync(client, stop.Token);
    }

    // Tells a waiting connection how much mail the folder has, each time that changes, until the client says DONE.
    private async Task<int> IdleAsync(string folder, int told, StreamReader reader, StreamWriter writer, CancellationToken cancel)
    {
        int Count()
        {
            lock (gate)
                return folders[folder].Count;
        }
        await writer.WriteLineAsync("+ idling");
        var done = reader.ReadLineAsync(cancel).AsTask();
        while (await Task.WhenAny(done, Task.Delay(20, cancel)) != done)
        {
            if (Count() is var now && now != told)
                await writer.WriteLineAsync($"* {told = now} EXISTS");
        }
        await done;
        return told;
    }

    private async Task ServeOneAsync(TcpClient client, CancellationToken cancel)
    {
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        var capabilities = "IMAP4rev1 NAMESPACE UIDPLUS MOVE UNSELECT" + (Idles ? " IDLE" : "") + (IsGmail ? " X-GM-EXT-1" : "") + (TakesToken is null ? "" : " AUTH=XOAUTH2");
        string? selected = null;
        int number;
        lock (gate)
            number = ++connected;
        var said = 0;
        await writer.WriteLineAsync($"* OK [CAPABILITY {capabilities}] Ready");
        try
        {
            while (await reader.ReadLineAsync(cancel) is { } line)
            {
                var space = line.IndexOf(' ', StringComparison.Ordinal);
                if (space < 0)
                    continue;
                lock (gate)
                    if (number <= quietUpTo)
                        continue;
                var tag = line[..space];
                var command = line[(space + 1)..];
                var verb = command.Split(' ')[0].ToUpperInvariant();
                var uidVerb = verb == "UID" ? command.Split(' ')[1].ToUpperInvariant() : "";
                var reply = new List<string>();
                if (verb == "APPEND" && Literal().Match(command) is { Success: true } size)
                {
                    await writer.WriteLineAsync("+ go on");
                    var sent = new char[int.Parse(size.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)];
                    await reader.ReadBlockAsync(sent, cancel);
                    await reader.ReadLineAsync(cancel);
                    var (to, mail) = (Name(Words().Matches(command[7..])[0].Value), new string(sent));
                    AddFolder(to);
                    var uid = Add(to, MessageId().Match(mail).Groups[1].Value);
                    lock (gate)
                        added.Add((to, mail));
                    await writer.WriteLineAsync($"{tag} OK [APPENDUID 1 {uid}] done");
                    continue;
                }
                if (verb == "IDLE" && selected is not null)
                {
                    said = await IdleAsync(selected, said, reader, writer, cancel);
                    await writer.WriteLineAsync($"{tag} OK done");
                    continue;
                }
                if (verb == "AUTHENTICATE")
                {
                    // XOAUTH2: after the go-ahead comes base64 of "user=" name ^A "auth=Bearer " token ^A ^A.
                    await writer.WriteLineAsync("+ ");
                    var parts = Encoding.UTF8.GetString(Convert.FromBase64String(await reader.ReadLineAsync(cancel) ?? "")).Split('\u0001');
                    var token = parts.ElementAtOrDefault(1)?.Replace("auth=Bearer ", "", StringComparison.Ordinal) ?? "";
                    lock (gate)
                    {
                        signIns.Add(parts[0].Replace("user=", "", StringComparison.Ordinal));
                        tokens.Add(token);
                    }
                    await writer.WriteLineAsync(TakesToken?.Invoke(token) == true ? $"{tag} OK in" : $"{tag} NO [AUTHENTICATIONFAILED] not let in");
                    continue;
                }
                lock (gate)
                {
                    switch (verb)
                    {
                        case "CAPABILITY":
                            reply.Add($"* CAPABILITY {capabilities}");
                            break;
                        case "LOGIN":
                            var who = Name(Words().Matches(command[6..])[0].Value);
                            signIns.Add(who);
                            if (RefusesPassword || LetsIn?.Invoke(who) == false)
                                reply.Add($"{tag} NO [AUTHENTICATIONFAILED] not let in");
                            break;
                        case "NAMESPACE":
                            reply.Add("* NAMESPACE ((\"INBOX.\" \".\")) NIL NIL");
                            break;
                        case "LIST" or "LSUB":
                            reply.AddRange(List(verb, command));
                            break;
                        case "STATUS":
                            // STATUS <folder> (MESSAGES UNSEEN): how much mail a folder has, and how much is unread, without opening it.
                            var asked = Name(Words().Matches(command[7..])[0].Value);
                            if (folders.TryGetValue(asked, out var counted))
                                reply.Add($"* STATUS \"{asked}\" (MESSAGES {counted.Count} UNSEEN {counted.Count(m => IsUnread(asked, m.Uid))})");
                            else
                                reply.Add($"{tag} NO no such folder");
                            break;
                        case "EXAMINE" or "SELECT":
                            selected = Name(command[(verb.Length + 1)..]);
                            if (!folders.TryGetValue(selected, out var open))
                            {
                                reply.Add($"{tag} NO no such folder");
                                selected = null;
                                break;
                            }
                            reply.Add("* FLAGS (\\Seen \\Deleted)");
                            if (Keeps is not null)
                                reply.Add($"* OK [PERMANENTFLAGS ({Keeps})] kept");
                            said = open.Count;
                            reply.Add($"* {said} EXISTS");
                            reply.Add("* 0 RECENT");
                            reply.Add($"* OK [UIDVALIDITY {Numbering}] ok");
                            reply.Add($"* OK [UIDNEXT {next[selected]}] ok");
                            reply.Add($"{tag} OK [{(verb == "SELECT" ? "READ-WRITE" : "READ-ONLY")}] done");
                            break;
                        case "UID" when uidVerb == "SEARCH" && selected is not null:
                            searched.Add($"{selected}: {command}");
                            reply.Add("* SEARCH" + string.Concat(Search(selected, folders[selected], command).Select(u => $" {u}")));
                            break;
                        case "UID" when uidVerb == "MOVE" && selected is not null && selected == StuckFolder:
                            reply.Add($"{tag} NO that folder is locked");
                            break;
                        case "UID" when uidVerb == "MOVE" && selected is not null:
                            reply.AddRange(Move(selected, command));
                            break;
                        case "UID" when uidVerb == "STORE" && selected is not null:
                            marked.Add($"{selected} {command["UID STORE ".Length..]}");
                            if (command.Contains("+FLAGS", StringComparison.OrdinalIgnoreCase) && command.Contains("\\Seen", StringComparison.OrdinalIgnoreCase))
                            {
                                var read = Uids(command.Split(' ')[2], uint.MaxValue - 1);
                                foreach (var key in movedUnread.Keys.Where(k => k.Folder == selected && read.Contains(k.Uid)).ToList())
                                    movedUnread[key] = false;
                                Unread.ExceptWith(read);
                            }
                            break;
                        case "UID" when uidVerb == "EXPUNGE" && selected is not null:
                            var off = Uids(command.Split(' ')[2], uint.MaxValue);
                            for (var i = folders[selected].Count - 1; i >= 0; i--)
                                if (off.Contains(folders[selected][i].Uid))
                                {
                                    folders[selected].RemoveAt(i);
                                    reply.Add($"* {i + 1} EXPUNGE");
                                }
                            break;
                        case "UID" when uidVerb == "FETCH" && selected is not null:
                            reply.AddRange(command.Contains("ENVELOPE", StringComparison.OrdinalIgnoreCase)
                                ? folders[selected].Select((m, i) => (m, i)).Where(x => Uids(command.Split(' ')[2], uint.MaxValue).Contains(x.m.Uid))
                                    .Select(x => $"* {x.i + 1} FETCH (UID {x.m.Uid} FLAGS ({(IsUnread(selected, x.m.Uid) ? "" : "\\Seen")}){Envelope(x.m.MessageId)})")
                                : folders[selected].Select((m, i) => $"* {i + 1} FETCH (UID {m.Uid} FLAGS ({(IsUnread(selected, m.Uid) ? "" : "\\Seen")}))"));
                            break;
                        case "RENAME":
                            Rename(command);
                            break;
                        case "CREATE":
                            AddFolder(Name(command[7..]));
                            break;
                        case "DELETE":
                            var gone = Name(command[7..]);
                            if (folders.TryGetValue(gone, out var mail) && mail.Count > 0)
                            {
                                reply.Add($"{tag} NO folder not empty");
                                break;
                            }
                            folders.Remove(gone);
                            next.Remove(gone);
                            break;
                        case "CLOSE" or "UNSELECT":
                            selected = null;
                            break;
                    }
                }
                foreach (var answer in reply)
                    await writer.WriteLineAsync(answer);
                if (verb == "LOGOUT")
                {
                    await writer.WriteLineAsync("* BYE");
                    await writer.WriteLineAsync($"{tag} OK done");
                    return;
                }
                if (!reply.Any(r => r.StartsWith(tag + " ", StringComparison.Ordinal)))
                    await writer.WriteLineAsync($"{tag} OK done");
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The client hung up.
        }
    }

    private IEnumerable<string> List(string verb, string command)
    {
        var pattern = Name(Words().Matches(command)[^1].Value);
        if (pattern.Length == 0)
        {
            yield return $"* {verb} (\\Noselect) \".\" \"\"";
            yield break;
        }
        var match = new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("%", "[^.]*", StringComparison.Ordinal) + "$", RegexOptions.IgnoreCase);
        foreach (var name in folders.Keys.Prepend("INBOX").Distinct(StringComparer.Ordinal).Where(n => match.IsMatch(n)))
        {
            var children = folders.Keys.Any(f => f.StartsWith(name + ".", StringComparison.Ordinal)) ? "\\HasChildren" : "\\HasNoChildren";
            yield return $"* {verb} ({children}{(Says.TryGetValue(name, out var mark) ? " " + mark : "")}) \".\" \"{name}\"";
        }
    }

    private IEnumerable<uint> Search(string folder, List<(uint Uid, string MessageId)> mail, string command)
    {
        if (HeaderSearch().Match(command) is { Success: true } header)
            return mail.Where(m => m.MessageId == header.Groups[1].Value).Select(m => m.Uid);
        if (People().IsMatch(command))
            return mail.Where(m => Fits(m.MessageId, command)).Select(m => m.Uid);
        if (UidSearch().Match(command) is { Success: true } uids)
        {
            var wanted = Uids(uids.Groups[1].Value, mail.Count == 0 ? 0 : mail.Max(m => m.Uid));
            return mail.Where(m => wanted.Contains(m.Uid)).Select(m => m.Uid);
        }
        return command.Contains("UNSEEN", StringComparison.OrdinalIgnoreCase) || command.Contains("NOT SEEN", StringComparison.OrdinalIgnoreCase)
            ? mail.Select(m => m.Uid).Where(u => IsUnread(folder, u))
            : mail.Select(m => m.Uid);
    }

    private IEnumerable<string> Move(string from, string command)
    {
        // UID MOVE <set> <folder>
        var rest = command[(command.IndexOf("MOVE", StringComparison.OrdinalIgnoreCase) + 5)..];
        var set = rest[..rest.IndexOf(' ', StringComparison.Ordinal)];
        var to = Name(rest[(set.Length + 1)..]);
        var source = folders[from];
        var wanted = Uids(set, source.Count == 0 ? 0 : source.Max(m => m.Uid));
        var moving = source.Where(m => wanted.Contains(m.Uid)).ToList();
        var given = moving.Select(m =>
        {
            var uid = Add(to, m.MessageId);
            movedUnread[(to, uid)] = IsUnread(from, m.Uid);
            return uid;
        }).ToList();
        if (moving.Count > 0)
            yield return $"* OK [COPYUID 1 {string.Join(',', moving.Select(m => m.Uid))} {string.Join(',', given)}] moved";
        if (MoveLeavesMail)
            yield break;
        // Taken away from the end first, so each number said is still right when it is said.
        foreach (var index in moving.Select(m => source.IndexOf(m)).OrderByDescending(i => i))
        {
            source.RemoveAt(index);
            yield return $"* {index + 1} EXPUNGE";
        }
    }

    // RENAME <from> <to>: the folder and every folder inside it take the new name, mail and all.
    private void Rename(string command)
    {
        var names = Words().Matches(command[7..]).Select(m => Name(m.Value)).ToList();
        var (from, to) = (names[0], names[1]);
        foreach (var path in folders.Keys.Where(f => f == from || f.StartsWith(from + ".", StringComparison.Ordinal)).ToList())
        {
            var moved = to + path[from.Length..];
            folders[moved] = folders[path];
            next[moved] = next[path];
            folders.Remove(path);
            next.Remove(path);
        }
    }

    public IReadOnlyList<string> FolderPaths()
    {
        lock (gate)
            return [.. folders.Keys.Order(StringComparer.Ordinal)];
    }

    private static HashSet<uint> Uids(string set, uint highest)
    {
        var uids = new HashSet<uint>();
        foreach (var part in set.Split(','))
        {
            var ends = part.Split(':');
            uint Read(string s) => s == "*" ? highest : uint.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
            var (low, high) = (Read(ends[0]), Read(ends[^1]));
            for (var u = Math.Min(low, high); u <= Math.Max(low, high); u++)
                uids.Add(u);
        }
        return uids;
    }

    private static string Name(string said) => said.Trim().Trim('"').Replace("&-", "&", StringComparison.Ordinal);

    [GeneratedRegex(@"HEADER\s+""?Message-ID""?\s+""?<?([^""\s>]+)>?""?", RegexOptions.IgnoreCase)]
    private static partial Regex HeaderSearch();

    [GeneratedRegex(@"\b(FROM|TO|CC)\s+""?([^""\s()]+)""?", RegexOptions.IgnoreCase)]
    private static partial Regex People();

    [GeneratedRegex(@"\bSINCE\s+""?(\d+-\w+-\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex Since();

    [GeneratedRegex(@"\{(\d+)\+?\}$")]
    private static partial Regex Literal();

    [GeneratedRegex(@"^Message-Id:\s*<([^>]+)>", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex MessageId();

    [GeneratedRegex(@"""[^""]*""|\S+")]
    private static partial Regex Words();

    [GeneratedRegex(@"SEARCH\s+UID\s+([0-9:,*]+)", RegexOptions.IgnoreCase)]
    private static partial Regex UidSearch();

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        listener.Stop();
        await Task.WhenAny(Task.WhenAll([serving, .. connections]), Task.Delay(TimeSpan.FromSeconds(3)));
        stop.Dispose();
    }
}

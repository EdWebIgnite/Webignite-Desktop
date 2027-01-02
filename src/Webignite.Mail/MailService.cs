using System.Net.Sockets;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using MimeKit;
using Webignite.Core.Mail;
using MailFolder = Webignite.Core.Mail.MailFolder;
using Webignite.Data;

namespace Webignite.Mail;

/// <summary>The marks a message can carry on the server, apart from categories.</summary>
public enum MailMark
{
    Read,
    Important,
    Answered,
}

/// <summary>A mail problem worded for a person, e.g. a wrong password or no internet.</summary>
public class MailException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A mail that isn't written as mail should be (damaged, or cut short), so it can't be taken apart to show.</summary>
public sealed class MailUnreadableException(Exception? inner = null)
    : MailException("This mail can't be shown, as it is damaged or cut short. Open it in another mail program, or ask for it to be sent again.", inner);

/// <summary>Mail from several folders was being moved and the server stopped part way: what did move, so it can be told and undone.</summary>
public sealed class MailPartlyMovedException(string message, IReadOnlyList<MailSummary> gone, IReadOnlyList<MailMoved> moved, Exception? inner = null) : MailException(message, inner)
{
    /// <summary>The mail that moved, as it was before.</summary>
    public IReadOnlyList<MailSummary> Gone => gone;

    /// <summary>Where each of them went, for Undo; one the server gave no number for isn't here.</summary>
    public IReadOnlyList<MailMoved> Moved => moved;
}

/// <summary>The connection broke while the mail was being handed over: it may or may not have gone. Never sent again on its own.</summary>
public sealed class MailMayHaveGoneException(string message, Exception? inner = null) : MailException(message, inner);

/// <summary>
/// Talks to the mail servers and keeps the copy on this PC up to date. One connection per mailbox,
/// used one job at a time. Reading works from the copy, so mail opens without internet.
/// </summary>
public sealed class MailService(LocalStore store, ISecretStore secrets, MailTokens? tokens = null) : IAsyncDisposable
{
    // Its own, unless one is shared with it: then whoever shares it puts it away.
    private readonly MailTokens? ownTokens = tokens is null ? new MailTokens(secrets) : null;
    private MailTokens Tokens => tokens ?? ownTokens!;

    /// <summary>How many of the newest messages a folder fetches the first time. Older ones come with "Load older".</summary>
    public const int FirstSync = 300;

    /// <summary>How long, in thousandths of a second, the mail server gets to answer before a job gives up; the tests wait less.</summary>
    internal int AnswerWithin { get; init; } = 60_000;

    /// <summary>
    /// Moves the unread counts kept of a mailbox's folders along with what is marked and moved (the phone; the PC's list
    /// does so itself). Done while the mailbox's connection is still held: a check of the folder let in between has
    /// already kept the server's own count, and the same mail would be counted a second time on top of it.
    /// </summary>
    public bool CountsUnread { get; init; }

    private void Recount(MailAccount account, IEnumerable<(string Path, int Change)> changes)
    {
        if (CountsUnread && changes.ToList() is { Count: > 0 } list)
            store.ChangeMailFolders(account.Id, folders => MailFolders.Recounted(folders, list));
    }

    // Shared by every request: the connector serves two assistant requests at once, so a plain dictionary could
    // give one mailbox two connections or lose one.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Connection> connections = new();

    public static string SecretName(MailAccount account) => "Mail/" + account.Address;

    public bool HasPassword(MailAccount account) => !string.IsNullOrEmpty(secrets.Read(SecretName(account)));

    public void SavePassword(MailAccount account, string password)
    {
        secrets.Write(SecretName(account), password);
        refused.TryRemove(account.Id, out _);
    }

    // Mailboxes whose server said no to the password, so it isn't tried again at every check (RefusedSignIn).
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (MailAccount Account, string Password, int Times, DateTimeOffset Until)> refused = new();

    /// <summary>The time now, which tests move on.</summary>
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>What to say when this mailbox's password was refused and it isn't time to try it again; null when it can be tried.</summary>
    public string? WaitsForPassword(MailAccount account) => WaitsForPassword(account, secrets.Read(SecretName(account)) ?? "");

    private string? WaitsForPassword(MailAccount account, string password) =>
        refused.TryGetValue(account.Id, out var no) && no.Password == password && MailAccounts.SameSignIn(no.Account, account)
        && no.Account.SmtpHost == account.SmtpHost && Now() < no.Until ? RefusedSignIn.Message(no.Until) : null;

    private void PasswordRefused(MailAccount account, string password)
    {
        // A token turned down is not a wrong password: the next try gets a new one (Explain), so nothing waits.
        if (MailAccounts.UsesToken(account))
            return;
        var times = refused.TryGetValue(account.Id, out var before) && before.Password == password ? before.Times + 1 : 1;
        refused[account.Id] = (account, password, times, Now() + RefusedSignIn.WaitAfter(times));
    }

    /// <summary>What the mailbox signs in to its servers with: the saved password, or an access token got with it (<see cref="MailTokens"/>).</summary>
    public Task<string> ForSignInAsync(MailAccount account, string saved, CancellationToken cancel = default) => Tokens.ForSignInAsync(account, saved, cancel);

    public async Task RemoveAccountAsync(MailAccount account)
    {
        refused.TryRemove(account.Id, out _);
        if (connections.TryRemove(account.Id, out var connection))
            await connection.DisposeWhenFreeAsync();
        secrets.Delete(SecretName(account));
        store.DeleteMailAccount(account.Id);
    }

    /// <summary>
    /// Signs in to both servers with a password (or, for a mailbox that uses its service's own sign-in, the access token
    /// that gave) before it is saved, and gives the mailbox back as it worked: where the
    /// servers were only guessed from the address, or the service takes one of two sign-in names, the others are tried
    /// too (<see cref="MailSetupCheck"/>). <see cref="MailChecked.Problem"/> is null when all is well.
    /// </summary>
    public static Task<MailChecked> CheckAsync(MailAccount account, string password, CancellationToken cancel = default)
    {
        // With more than one server to try, one that doesn't answer isn't waited on for long.
        var timeout = MailSetupCheck.ImapServers(account).Count > 1 || MailSetupCheck.SmtpServers(account).Count > 1 ? 12_000 : 30_000;
        return MailSetupCheck.RunAsync(account,
            (server, name) => TryAsync(async () =>
            {
                using var imap = MailTls.Checked(new ImapClient { Timeout = timeout });
                await imap.ConnectAsync(server.Host, server.Port, MailTls.Security(server.Host, server.Port), cancel);
                await imap.SignInAsync(account, name, password, cancel);
                await imap.DisconnectAsync(true, cancel);
            }, cancel),
            (server, name) => TryAsync(async () =>
            {
                using var smtp = MailTls.Checked(new SmtpClient { Timeout = timeout });
                await smtp.ConnectAsync(server.Host, server.Port, MailTls.Security(server.Host, server.Port), cancel);
                await smtp.SignInAsync(account, name, password, cancel);
                await smtp.DisconnectAsync(true, cancel);
            }, cancel));
    }

    private static async Task<MailTry> TryAsync(Func<Task> signIn, CancellationToken cancel)
    {
        try
        {
            await signIn();
            return MailTry.Worked;
        }
        catch (AuthenticationException e)
        {
            return new MailTry(MailTryResult.Refused, Explain(e).Message);
        }
        // A server that takes too long ends as a cancel of the library's own; only the caller's cancel stops the check.
        catch (Exception e) when (e is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            return new MailTry(MailTryResult.Failed, Explain(e).Message);
        }
    }

    /// <summary>
    /// Fetches the folder list and refreshes the folders that matter most. Every folder on the server is listed, at
    /// every level and whether or not another program has it subscribed: a folder left out here is dropped from this
    /// PC with its mail, so it would look gone while still on the server.
    /// </summary>
    public async Task SyncAccountAsync(MailAccount account, CancellationToken cancel = default)
    {
        await SyncFoldersAsync(account, cancel: cancel);

        // Snoozed too, small as it is: mail another PC put there would otherwise not be seen here at all.
        foreach (var folder in store.ListMailFolders(account.Id).Where(f => f.Role is FolderRole.Inbox or FolderRole.Sent or FolderRole.Drafts || Snooze.IsSnoozeFolder(f)))
            await SyncFolderAsync(account, folder.Path, cancel: cancel);
    }

    /// <summary>
    /// Reads the folder list again, and nothing of the mail in the folders: folders made since show, ones that are gone
    /// go (with the mail kept of them), and each is known for what it is for (Sent, Drafts, Trash, Junk, Archive).
    /// </summary>
    /// <param name="counts">
    /// Also asks how much mail each folder has and how much of it is unread, without opening any, so a folder that is
    /// never opened here still says what is waiting in it.
    /// </param>
    public async Task SyncFoldersAsync(MailAccount account, bool counts = false, CancellationToken cancel = default)
    {
        var counted = new HashSet<string>(StringComparer.Ordinal);
        var (folders, gmail) = await WithImap(account, async imap =>
        {
            counted.Clear();
            var all = new List<IMailFolder> { imap.Inbox };
            all.AddRange((await imap.GetFoldersAsync(imap.PersonalNamespaces[0], subscribedOnly: false, cancel))
                .Where(f => !f.Attributes.HasFlag(FolderAttributes.NonExistent) && !f.Attributes.HasFlag(FolderAttributes.NoSelect)));
            var listed = all.DistinctBy(f => f.FullName).ToList();
            foreach (var folder in counts ? listed : [])
            {
                try
                {
                    await folder.StatusAsync(StatusItems.Count | StatusItems.Unread, cancel);
                    counted.Add(folder.FullName);
                }
                catch (ImapCommandException)
                {
                    // A folder the server won't count (one that only holds folders, on some): it keeps what was known.
                }
            }
            return (listed, imap.Capabilities.HasFlag(ImapCapabilities.GMailExt1));
        }, cancel);

        var known = store.ListMailFolders(account.Id).ToDictionary(f => f.Path);
        var allMail = gmail ? folders.FirstOrDefault(f => f.Attributes.HasFlag(FolderAttributes.All))?.FullName : null;
        var roles = MailFolders.Roles([.. folders.Select(f => (f.FullName, f.DirectorySeparator, SaidRole(f)))], allMail);
        foreach (var folder in folders)
        {
            var role = roles[folder.FullName];
            // All Mail keeps the name Google gives it, though it is where archived mail goes.
            var isAllMail = folder.FullName == allMail && role == FolderRole.Archive;
            var kept = known.GetValueOrDefault(folder.FullName) ?? new MailFolder { AccountId = account.Id, Path = folder.FullName, Name = "" };
            store.SaveMailFolder(kept with
            {
                Name = MailFolders.DisplayName(folder.FullName, folder.DirectorySeparator, isAllMail ? FolderRole.Other : role),
                Role = role,
                Separator = Separator(folder),
                ServerSays = SaidRole(folder) is not null || isAllMail,
                Total = counted.Contains(folder.FullName) ? folder.Count : kept.Total,
                Unread = counted.Contains(folder.FullName) ? folder.Unread : kept.Unread,
            });
        }
        store.KeepOnlyMailFolders(account.Id, folders.Select(f => f.FullName).ToList());
    }

    // What is fetched of a mail for the list.
    private const MessageSummaryItems SummaryItems = MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags
        | MessageSummaryItems.InternalDate | MessageSummaryItems.Size | MessageSummaryItems.BodyStructure | MessageSummaryItems.PreviewText;

    /// <summary>
    /// Brings one folder up to date: new mail is fetched, mail removed on the server is removed here,
    /// and read and flag marks are copied across.
    /// </summary>
    public async Task SyncFolderAsync(MailAccount account, string path, bool older = false, CancellationToken cancel = default)
    {
        var cached = store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == path)
            ?? new MailFolder { AccountId = account.Id, Path = path, Name = path };

        await WithImap(account, async imap =>
        {
            var folder = await imap.GetFolderAsync(path, cancel);
            await folder.OpenAsync(FolderAccess.ReadOnly, cancel);
            try
            {
                if (cached.UidValidity != 0 && cached.UidValidity != folder.UidValidity)
                    store.ClearMailFolder(account.Id, path);

                var onServer = await folder.SearchAsync(SearchQuery.All, cancel);
                var serverUids = onServer.Select(u => u.Id).ToHashSet();
                var known = store.KnownMailUids(account.Id, path);

                store.DeleteMailMessages(account.Id, path, known.Where(u => !serverUids.Contains(u)).ToList());

                var missing = onServer.Where(u => !known.Contains(u.Id)).OrderByDescending(u => u.Id).ToList();
                var oldestKnown = known.Count == 0 ? uint.MaxValue : known.Min();
                var toFetch = known.Count == 0
                    ? missing.Take(FirstSync).ToList()
                    : missing.Where(u => u.Id > oldestKnown).Concat(older ? missing.Where(u => u.Id < oldestKnown).Take(FirstSync) : []).ToList();

                foreach (var batch in toFetch.Chunk(100))
                {
                    var summaries = await folder.FetchAsync(batch, SummaryItems, cancel);
                    store.SaveMailSummaries(summaries.Select(s => ToSummary(account.Id, path, s)));
                }

                var unread = await folder.SearchAsync(SearchQuery.NotSeen, cancel);
                // Read and flag marks can change from your phone, so the newest ones are checked each time, and the older ones
                // when the server's lists of what is unread and flagged among them aren't what they were.
                var kept = store.KnownMailUids(account.Id, path).OrderByDescending(u => u).ToList();
                var olderMarks = kept.Count <= CheckedEachTime ? null
                    : OlderMarks(kept.Skip(CheckedEachTime), unread, await folder.SearchAsync(SearchQuery.Flagged, cancel));
                var toCheck = olderMarks == cached.OlderMarks ? kept.Take(CheckedEachTime) : kept;
                foreach (var recent in toCheck.Select(u => new UniqueId(u)).Chunk(CheckedEachTime))
                {
                    var flags = await folder.FetchAsync(recent, MessageSummaryItems.UniqueId | MessageSummaryItems.Flags, cancel);
                    var cachedNow = store.GetMailSummaries(account.Id, path, recent.Select(u => u.Id).ToHashSet());
                    var changed = new List<MailSummary>();
                    // A server that doesn't keep categories has none to give: the ones set here stay.
                    var keptHere = KeepsCategoriesHere(account);
                    foreach (var f in flags)
                    {
                        if (!cachedNow.TryGetValue(f.UniqueId.Id, out var summary) || f.Flags is not { } marks)
                            continue;
                        var keywords = f.Keywords?.ToList() ?? [];
                        var sameKeywords = keptHere || MailCategories.SameKeywords(summary.Keywords, keywords);
                        var updated = summary with
                        {
                            Seen = marks.HasFlag(MessageFlags.Seen),
                            Flagged = marks.HasFlag(MessageFlags.Flagged),
                            Answered = marks.HasFlag(MessageFlags.Answered),
                            Keywords = sameKeywords ? summary.Keywords : keywords,
                        };
                        if (updated != summary)
                            changed.Add(updated);
                    }
                    store.SaveMailSummaries(changed);
                }

                store.SaveMailFolder(cached with
                {
                    UidValidity = folder.UidValidity,
                    OlderMarks = olderMarks,
                    Total = folder.Count,
                    Unread = unread.Count,
                    Synced = DateTimeOffset.UtcNow,
                });
            }
            finally
            {
                await folder.CloseAsync(false, cancel);
            }
            return true;
        }, cancel);
    }

    // How many of a folder's newest have their marks compared at every check.
    private const int CheckedEachTime = 500;

    private static string OlderMarks(IEnumerable<uint> older, IEnumerable<UniqueId> unread, IEnumerable<UniqueId> flagged)
    {
        var those = older.ToHashSet();
        string Of(IEnumerable<UniqueId> marked) => string.Join(',', marked.Select(u => u.Id).Where(those.Contains).Order());
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(Of(unread) + "|" + Of(flagged))));
    }

    /// <summary>
    /// Marks everything in a folder read, on the server, also the mail that isn't kept on this PC. Returns the mail kept
    /// here that changed, as it is now.
    /// </summary>
    public async Task<IReadOnlyList<MailSummary>> MarkAllReadAsync(MailAccount account, string path, CancellationToken cancel = default)
    {
        var unread = await WithImap(account, async imap =>
        {
            var folder = await imap.GetFolderAsync(path, cancel);
            await folder.OpenAsync(FolderAccess.ReadWrite, cancel);
            try
            {
                CheckNumbers(account, path, folder);
                var there = await folder.SearchAsync(SearchQuery.NotSeen, cancel);
                foreach (var some in there.Chunk(1000))
                    await folder.StoreAsync(some, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Seen) { Silent = true }, cancel);
                return there.Select(u => u.Id).ToHashSet();
            }
            finally
            {
                await folder.CloseAsync(false, cancel);
            }
        }, cancel);
        // Also what this PC still has as unread, though the server doesn't.
        var updated = await Task.Run(() => store.ListMailSummaries(account.Id, path, int.MaxValue).Where(m => !m.Seen || unread.Contains(m.Uid)).Select(m => m with { Seen = true }).ToList(), cancel);
        store.SaveMailSummaries(updated);
        if (store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == path) is { } kept)
            store.SaveMailFolder(kept with { Unread = 0 });
        return updated;
    }

    /// <summary>
    /// A server that numbers a folder's mail afresh says so with a new number for the folder itself. The numbers kept here
    /// then stand for other mail, so nothing is read, marked, moved or deleted by them until the folder is read again.
    /// </summary>
    private void CheckNumbers(MailAccount account, string path, IMailFolder folder)
    {
        if (store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == path) is { UidValidity: not 0 } kept && folder.UidValidity != 0 && folder.UidValidity != kept.UidValidity)
            throw new MailException($"The mail server has numbered the mail in {kept.Name} afresh, so nothing was changed. Check for mail, then try again.");
    }

    /// <summary>The whole message, from this PC if it was opened before, otherwise from the server.</summary>
    public async Task<byte[]> GetMessageAsync(MailAccount account, string path, uint uid, CancellationToken cancel = default)
    {
        if (store.GetMailBody(account.Id, path, uid) is { } cached)
            return cached;
        var mime = await WithImap(account, async imap =>
        {
            var folder = await imap.GetFolderAsync(path, cancel);
            await folder.OpenAsync(FolderAccess.ReadOnly, cancel);
            try
            {
                CheckNumbers(account, path, folder);
                var message = await folder.GetMessageAsync(new UniqueId(uid), cancel);
                using var buffer = new MemoryStream();
                await message.WriteToAsync(buffer, cancel);
                return buffer.ToArray();
            }
            finally
            {
                await folder.CloseAsync(false, cancel);
            }
        }, cancel);
        store.SaveMailBody(account.Id, path, uid, mime);
        return mime;
    }

    /// <summary>How many of the newest finds in each folder a search of the server brings back.</summary>
    private const int FoundPerFolder = 50;

    /// <summary>
    /// Asks the mail server for mail with every one of these words in it (who it is from or to, the subject or the text),
    /// in every folder but Trash and Junk, and returns what isn't kept on this PC. It isn't kept now either: the next
    /// check would take an old mail for the oldest one here and fetch everything since. One folder at a time, so opening
    /// a mail doesn't wait for the whole search.
    /// </summary>
    public async Task<IReadOnlyList<MailSummary>> SearchServerAsync(MailAccount account, string text, CancellationToken cancel = default)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return [];
        var query = words.Select(w => (SearchQuery)SearchQuery.FromContains(w).Or(SearchQuery.ToContains(w)).Or(SearchQuery.CcContains(w))
            .Or(SearchQuery.SubjectContains(w)).Or(SearchQuery.BodyContains(w))).Aggregate((a, b) => a.And(b));
        var found = new List<MailSummary>();
        foreach (var kept in store.ListMailFolders(account.Id).Where(f => f.Role is not (FolderRole.Trash or FolderRole.Junk)))
        {
            var known = store.KnownMailUids(account.Id, kept.Path);
            found.AddRange(await WithImap(account, async imap =>
            {
                IMailFolder folder;
                try
                {
                    folder = await imap.GetFolderAsync(kept.Path, cancel);
                    await folder.OpenAsync(FolderAccess.ReadOnly, cancel);
                }
                catch (Exception e) when (e is FolderNotFoundException or ImapCommandException)
                {
                    return []; // taken away since the last check, or a folder that holds only folders
                }
                try
                {
                    var uids = (await folder.SearchAsync(query, cancel)).Where(u => !known.Contains(u.Id)).OrderByDescending(u => u.Id).Take(FoundPerFolder).ToList();
                    if (uids.Count == 0)
                        return [];
                    var summaries = await folder.FetchAsync(uids, SummaryItems, cancel);
                    return summaries.Select(s => ToSummary(account.Id, kept.Path, s)).ToList();
                }
                finally
                {
                    await folder.CloseAsync(false, cancel);
                }
            }, cancel));
        }
        return MailSearch.Newest(found);
    }

    // Enough of a mail to know who wrote it when, in which conversation.
    private const MessageSummaryItems WhoAndWhen = MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.InternalDate;

    /// <summary>
    /// Asks the mail server who wrote and was written to (<see cref="MailAsk"/>), every question in one pass over the
    /// folders, and gives the newest mail found for each. Nothing found is kept on this PC, as in
    /// <see cref="SearchServerAsync"/>.
    /// </summary>
    /// <param name="toShow">For a list on a page: whole rows, only of mail that isn't kept here, and none from Trash. Otherwise who and when, wherever it is.</param>
    /// <param name="cancel">Looked at between folders, so stopping never breaks the connection others are using.</param>
    public async Task<IReadOnlyList<IReadOnlyList<MailSummary>>> AskAsync(MailAccount account, IReadOnlyList<MailAsk> asks, bool toShow, CancellationToken cancel = default)
    {
        var queries = asks.Select(Query).ToList();
        var found = asks.Select(_ => new List<MailSummary>()).ToList();
        foreach (var kept in store.ListMailFolders(account.Id).Where(f => f.Role is not (FolderRole.Drafts or FolderRole.Junk) && !(toShow && f.Role == FolderRole.Trash)))
        {
            cancel.ThrowIfCancellationRequested();
            var known = toShow ? store.KnownMailUids(account.Id, kept.Path) : null;
            await WithImap(account, async imap =>
            {
                // Tried again after a dropped connection: what this folder gave the first time isn't counted twice.
                foreach (var list in found)
                    list.RemoveAll(m => m.Folder == kept.Path);
                IMailFolder folder;
                try
                {
                    folder = await imap.GetFolderAsync(kept.Path, CancellationToken.None);
                    await folder.OpenAsync(FolderAccess.ReadOnly, CancellationToken.None);
                }
                catch (Exception e) when (e is FolderNotFoundException or ImapCommandException)
                {
                    return false; // taken away since the last check, or a folder that holds only folders
                }
                try
                {
                    for (var i = 0; i < queries.Count && folder.Count > 0; i++)
                    {
                        if (queries[i] is not { } query)
                            continue;
                        var uids = (await folder.SearchAsync(query, CancellationToken.None)).OrderByDescending(u => u.Id).Take(asks[i].Most).Where(u => known?.Contains(u.Id) != true).ToList();
                        if (uids.Count > 0)
                            found[i].AddRange((await folder.FetchAsync(uids, toShow ? SummaryItems : WhoAndWhen, CancellationToken.None)).Select(s => ToSummary(account.Id, kept.Path, s)));
                    }
                    return true;
                }
                finally
                {
                    await folder.CloseAsync(false, CancellationToken.None);
                }
            }, cancel);
        }
        return [.. found.Select(MailSearch.Newest)];
    }

    // The question as the server is asked it; null when it names nobody.
    private static SearchQuery? Query(MailAsk ask)
    {
        if (ask.Keyword is { Length: > 0 } keyword)
            return SearchQuery.HasKeyword(keyword);
        var who = ask.Who.Where(w => w.Trim().Length > 0)
            .Select(w => ask.FromOnly ? (SearchQuery)SearchQuery.FromContains(w) : SearchQuery.FromContains(w).Or(SearchQuery.ToContains(w)).Or(SearchQuery.CcContains(w)))
            .Aggregate((SearchQuery?)null, (all, one) => all is null ? one : all.Or(one));
        // The server goes by its own day, so a day earlier is asked for.
        return who is null || ask.Since is not { } since ? who : SearchQuery.DeliveredAfter(since.AddDays(-1).ToDateTime(TimeOnly.MinValue)).And(who);
    }

    // Marks go on the copy kept here only when there is one. Mail found on the server by a search isn't kept (SearchServerAsync).
    private void SaveKept(string accountId, IEnumerable<MailSummary> updated) =>
        store.SaveMailSummaries(updated.GroupBy(s => s.Folder).SelectMany(g =>
        {
            var known = store.KnownMailUids(accountId, g.Key).ToHashSet();
            return g.Where(s => known.Contains(s.Uid));
        }).ToList());

    /// <summary>Marks mail from one mailbox read or unread, important or not, all in one go. Returns the mail as it is now.</summary>
    public async Task<IReadOnlyList<MailSummary>> MarkAsync(MailAccount account, IReadOnlyList<MailSummary> mail, MailMark mark, bool on,
        CancellationToken cancel = default)
    {
        var flag = mark switch
        {
            MailMark.Read => MessageFlags.Seen,
            MailMark.Important => MessageFlags.Flagged,
            _ => MessageFlags.Answered,
        };
        await StoreAsync(account, mail, new StoreFlagsRequest(on ? StoreAction.Add : StoreAction.Remove, flag) { Silent = true }, cancel,
            () => Recount(account, mark == MailMark.Read ? MailFolders.ReadChange(mail, on) : []));
        var updated = mail.Select(s => mark switch
        {
            MailMark.Read => s with { Seen = on },
            MailMark.Important => s with { Flagged = on },
            _ => s with { Answered = on },
        }).ToList();
        SaveKept(account.Id, updated);
        return updated;
    }

    /// <summary>Puts mail from one mailbox in a category, or takes it out, by adding or removing the keyword on the server.</summary>
    public async Task<IReadOnlyList<MailSummary>> SetCategoryAsync(MailAccount account, IReadOnlyList<MailSummary> mail, string keyword, bool on,
        CancellationToken cancel = default)
    {
        await StoreAsync(account, mail, new StoreFlagsRequest(on ? StoreAction.Add : StoreAction.Remove, [keyword]) { Silent = true }, cancel);
        var updated = mail.Select(s => MailCategories.With(s, keyword, on)).ToList();
        SaveKept(account.Id, updated);
        return updated;
    }

    /// <summary>The setting with the ids of the mailboxes whose server doesn't keep categories.</summary>
    private const string CategoriesHereSetting = "mail-categories-here";

    private bool KeepsCategoriesHere(MailAccount account) => store.GetSetting<List<string>>(CategoriesHereSetting)?.Contains(account.Id) == true;

    private void KeepCategoriesHere(MailAccount account, bool here)
    {
        var ids = store.GetSetting<List<string>>(CategoriesHereSetting) ?? [];
        if (ids.Contains(account.Id) == here)
            return;
        store.SetSetting(CategoriesHereSetting, here ? [.. ids, account.Id] : ids.Where(i => i != account.Id).ToList());
    }

    // What the server says of a folder opened for writing: that new keywords may be added, or that it knows these. One
    // that says nothing about it keeps them all.
    internal static bool KeepsKeywords(IMailFolder folder, IEnumerable<string> keywords) =>
        folder.PermanentFlags == MessageFlags.None || folder.PermanentFlags.HasFlag(MessageFlags.UserDefined) || keywords.All(folder.PermanentKeywords.Contains);

    // done: what follows once the server has it, before anything else gets the mailbox's connection.
    private Task StoreAsync(MailAccount account, IReadOnlyList<MailSummary> mail, StoreFlagsRequest request, CancellationToken cancel, Action? done = null) =>
        mail.Count == 0 ? Task.CompletedTask : WithImap(account, async imap =>
        {
            foreach (var group in mail.GroupBy(m => m.Folder))
            {
                var folder = await imap.GetFolderAsync(group.Key, cancel);
                await folder.OpenAsync(FolderAccess.ReadWrite, cancel);
                try
                {
                    CheckNumbers(account, group.Key, folder);
                    // Without a place for categories on the server, they are kept with the copy on this PC only.
                    if (request.Keywords.Count > 0)
                    {
                        var kept = KeepsKeywords(folder, request.Keywords);
                        KeepCategoriesHere(account, !kept);
                        if (!kept)
                            continue;
                    }
                    await folder.StoreAsync(Uids(group), request, cancel);
                }
                finally
                {
                    await folder.CloseAsync(false, cancel);
                }
            }
            done?.Invoke();
            return true;
        }, cancel);

    /// <summary>
    /// Moves mail from one mailbox to another of its folders. Returns where each went, with the number the server
    /// gave it there, so Undo can put it back; mail the server didn't say is left out.
    /// </summary>
    public async Task<IReadOnlyList<MailMoved>> MoveAsync(MailAccount account, IReadOnlyList<MailSummary> mail, string target, CancellationToken cancel = default)
    {
        var moving = mail.Where(m => m.Folder != target).ToList();
        if (moving.Count == 0)
            return [];
        var newUids = new Dictionary<(string Folder, uint Uid), uint>();
        var emptied = new HashSet<string>(StringComparer.Ordinal); // the folders whose mail has moved
        MailException? stopped = null;
        try
        {
            await MoveOnServer();
        }
        catch (MailException e) when (emptied.Count > 0)
        {
            stopped = e; // some of it has moved: that is kept and told, whatever came after
        }
        var gone = moving.Where(m => emptied.Contains(m.Folder)).ToList();
        foreach (var group in gone.GroupBy(m => m.Folder))
            store.DeleteMailMessages(account.Id, group.Key, group.Select(m => m.Uid).ToList());
        var moved = MailMoves.Moved(gone, target, newUids);
        // Shown in the folder it went to straight away, when that folder is already kept on this PC. One never read yet
        // is left to its first sync, which would otherwise take these for all it has and fetch nothing older.
        if (store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == target) is { Synced: not null, UidValidity: not 0 })
            store.SaveMailSummaries(moved.Select(m => m.Now));
        return stopped is not null && gone.Count < moving.Count
            ? throw new MailPartlyMovedException(MailMoves.Partly(gone.Count, moving.Count, stopped.Message), gone, moved, stopped)
            : moved;

        Task<bool> MoveOnServer() => WithImap(account, async imap =>
        {
            var destination = await imap.GetFolderAsync(target, cancel);
            foreach (var group in moving.Where(m => !emptied.Contains(m.Folder)).GroupBy(m => m.Folder).ToList())
            {
                var folder = await imap.GetFolderAsync(group.Key, cancel);
                await folder.OpenAsync(FolderAccess.ReadWrite, cancel);
                try
                {
                    CheckNumbers(account, group.Key, folder);
                    var map = await folder.MoveToAsync(Uids(group), destination, cancel);
                    for (var i = 0; i < Math.Min(map.Source.Count, map.Destination.Count); i++)
                        newUids[(group.Key, map.Source[i].Id)] = map.Destination[i].Id;
                    emptied.Add(group.Key);
                }
                finally
                {
                    // A server with MOVE or UIDPLUS has taken away just the mail moved. Only an old one without either
                    // leaves it marked deleted, and closing with expunge is then the only way to take it away, though it
                    // also takes mail another program marked deleted there.
                    await folder.CloseAsync(!imap.Capabilities.HasFlag(ImapCapabilities.Move) && !imap.Capabilities.HasFlag(ImapCapabilities.UidPlus), cancel);
                }
            }
            // A server that doesn't say the new numbers: the mail is found in the folder by its Message-ID.
            var unknown = moving.Where(m => !newUids.ContainsKey((m.Folder, m.Uid)) && !string.IsNullOrEmpty(m.MessageId)).ToList();
            if (unknown.Count > 0)
            {
                await destination.OpenAsync(FolderAccess.ReadOnly, cancel);
                try
                {
                    foreach (var m in unknown)
                        if (await destination.SearchAsync(SearchQuery.HeaderContains("Message-ID", m.MessageId!), cancel) is { Count: > 0 } found)
                            newUids[(m.Folder, m.Uid)] = found.Max(u => u.Id);
                }
                finally
                {
                    await destination.CloseAsync(false, cancel);
                }
            }
            var left = moving.Where(m => emptied.Contains(m.Folder)).ToList();
            Recount(account, MailFolders.MoveChange(left, MailMoves.Moved(left, target, newUids)));
            return true;
        }, cancel);
    }

    /// <summary>
    /// Asks the mail server, after a move, where the mail is: how many are in the folder they went to (by the new
    /// number the server gave, or by Message-ID) and how many are still in the folder they came from. Nothing is changed.
    /// </summary>
    public async Task<MoveCheck> CheckMovedAsync(MailAccount account, IReadOnlyList<MailSummary> asked, IReadOnlyList<MailMoved> moved, string target, CancellationToken cancel = default)
    {
        var moving = asked.Where(m => m.Folder != target).ToList();
        if (moving.Count == 0)
            return new MoveCheck(0, 0, 0);
        return await WithImap(account, async imap =>
        {
            var landed = 0;
            var destination = await imap.GetFolderAsync(target, cancel);
            await destination.OpenAsync(FolderAccess.ReadOnly, cancel);
            try
            {
                var numbered = moved.Select(m => new UniqueId(m.Now.Uid)).Distinct().ToList();
                if (numbered.Count > 0)
                    landed += (await destination.SearchAsync(SearchQuery.Uids(numbered), cancel)).Count;
                var withNumber = moved.Select(m => (m.Was.Folder, m.Was.Uid)).ToHashSet();
                foreach (var m in moving.Where(m => !withNumber.Contains((m.Folder, m.Uid)) && !string.IsNullOrEmpty(m.MessageId)))
                    if ((await destination.SearchAsync(SearchQuery.HeaderContains("Message-ID", m.MessageId!), cancel)).Count > 0)
                        landed++;
            }
            finally
            {
                await destination.CloseAsync(false, cancel);
            }
            var stillThere = 0;
            foreach (var group in moving.GroupBy(m => m.Folder))
            {
                var source = await imap.GetFolderAsync(group.Key, cancel);
                await source.OpenAsync(FolderAccess.ReadOnly, cancel);
                try
                {
                    stillThere += (await source.SearchAsync(SearchQuery.Uids([.. group.Select(m => new UniqueId(m.Uid))]).And(SearchQuery.NotDeleted), cancel)).Count;
                }
                finally
                {
                    await source.CloseAsync(false, cancel);
                }
            }
            return new MoveCheck(moving.Count, Math.Min(landed, moving.Count), stillThere);
        }, cancel);
    }

    /// <summary>
    /// Files mail in the mailbox's Archive folder, making one under Inbox if the mailbox has none yet.
    /// Returns where each went, for Undo.
    /// </summary>
    public async Task<IReadOnlyList<MailMoved>> ArchiveAsync(MailAccount account, IReadOnlyList<MailSummary> mail, CancellationToken cancel = default)
    {
        var archive = FolderNames.Archive(store.ListMailFolders(account.Id)) ?? await CreateFolderAsync(account, null, "Archive", cancel);
        return await MoveAsync(account, mail.Where(m => m.Folder != archive.Path).ToList(), archive.Path, cancel);
    }

    /// <summary>
    /// Mail from one mailbox goes to its Trash, making a Trash folder first if the mailbox has none Webignite
    /// knows of. Only mail already in Trash is removed for good, so nothing outside Trash is ever expunged.
    /// Returns where the mail sent to Trash went, for Undo.
    /// </summary>
    public async Task<IReadOnlyList<MailMoved>> DeleteAsync(MailAccount account, IReadOnlyList<MailSummary> mail, CancellationToken cancel = default)
    {
        var trash = store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Trash)
            ?? await CreateFolderAsync(account, null, "Trash", cancel);
        if (trash.Role != FolderRole.Trash)
            throw new MailException("This mailbox has no Trash folder Ignis can use, so nothing was deleted.");
        var toTrash = mail.Where(m => m.Folder != trash.Path).ToList();
        IReadOnlyList<MailMoved> trashed = toTrash.Count > 0 ? await MoveAsync(account, toTrash, trash.Path, cancel) : [];
        var forGood = mail.Except(toTrash).ToList();
        if (forGood.Count == 0)
            return trashed;
        await WithImap(account, async imap =>
        {
            foreach (var group in forGood.GroupBy(m => m.Folder))
            {
                var folder = await imap.GetFolderAsync(group.Key, cancel);
                await folder.OpenAsync(FolderAccess.ReadWrite, cancel);
                try
                {
                    CheckNumbers(account, group.Key, folder);
                    await Expunge(imap, folder, Uids(group), cancel);
                }
                finally
                {
                    await folder.CloseAsync(false, cancel);
                }
            }
            Recount(account, MailFolders.MoveChange(forGood, []));
            return true;
        }, cancel);
        foreach (var group in forGood.GroupBy(m => m.Folder))
            store.DeleteMailMessages(account.Id, group.Key, group.Select(m => m.Uid).ToList());
        return trashed;
    }

    /// <summary>
    /// Makes a folder of your own, inside another folder or, when none is given, inside Inbox ("" is the top, next to
    /// Inbox). It is subscribed so it shows in Thunderbird and on your phone too.
    /// </summary>
    public async Task<MailFolder> CreateFolderAsync(MailAccount account, string? parentPath, string name, CancellationToken cancel = default)
    {
        var made = await WithImap(account, async imap =>
        {
            var parent = parentPath is null ? imap.Inbox : parentPath.Length == 0 ? imap.GetFolder(imap.PersonalNamespaces[0]) : await imap.GetFolderAsync(parentPath, cancel);
            var folder = await parent.CreateAsync(name.Trim(), true, cancel)
                ?? throw new MailException("The mail server didn't make the folder.");
            await Subscribe(folder, cancel);
            var role = MailFolders.Guess(folder.FullName, folder.DirectorySeparator);
            return new MailFolder
            {
                AccountId = account.Id,
                Path = folder.FullName,
                Name = MailFolders.DisplayName(folder.FullName, folder.DirectorySeparator, role),
                Role = role,
                Separator = Separator(folder),
            };
        }, cancel, repeatable: false);
        store.SaveMailFolder(made);
        return made;
    }

    /// <summary>Renames one of your own folders on the server, then reads the folder list again.</summary>
    public async Task RenameFolderAsync(MailAccount account, string path, string name, CancellationToken cancel = default)
    {
        await WithImap(account, async imap =>
        {
            var folder = await imap.GetFolderAsync(path, cancel);
            var parent = folder.ParentFolder ?? throw new MailException("This folder can't be renamed.");
            await folder.RenameAsync(parent, name.Trim(), cancel);
            await Subscribe(folder, cancel);
            return true;
        }, cancel);
        await SyncAccountAsync(account, cancel);
    }

    /// <summary>
    /// Moves one of your own folders, with the folders and mail inside it, into another folder (Inbox when
    /// <paramref name="into"/> is null, the top when it is ""), then reads the folder list again. Returns its path now.
    /// </summary>
    public async Task<string> MoveFolderAsync(MailAccount account, string path, string? into, CancellationToken cancel = default)
    {
        var now = await WithImap(account, async imap =>
        {
            var folder = await imap.GetFolderAsync(path, cancel);
            var parent = into is null || into.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ? imap.Inbox
                : into.Length == 0 ? imap.GetFolder(imap.PersonalNamespaces[0]) : await imap.GetFolderAsync(into, cancel);
            await folder.RenameAsync(parent, folder.Name, cancel);
            await Subscribe(folder, cancel);
            return folder.FullName;
        }, cancel, repeatable: false);
        await SyncAccountAsync(account, cancel);
        return now;
    }

    /// <summary>Removes one of your own folders from the server. Only an empty folder with nothing inside it can go.</summary>
    public async Task DeleteFolderAsync(MailAccount account, string path, CancellationToken cancel = default)
    {
        await WithImap(account, async imap =>
        {
            var folder = await imap.GetFolderAsync(path, cancel);
            if ((await folder.GetSubfoldersAsync(false, cancel)).Count > 0)
                throw new MailException("This folder has folders inside it. Remove those first.");
            await folder.OpenAsync(FolderAccess.ReadOnly, cancel);
            var count = folder.Count;
            await folder.CloseAsync(false, cancel);
            if (count > 0)
                throw new MailException("There's still mail in this folder. Move or delete it first.");
            try
            {
                await folder.UnsubscribeAsync(cancel);
            }
            catch (ImapCommandException)
            {
                // Not every server keeps subscriptions; the folder can still go.
            }
            await folder.DeleteAsync(cancel);
            return true;
        }, cancel);
        store.KeepOnlyMailFolders(account.Id, store.ListMailFolders(account.Id).Where(f => f.Path != path).Select(f => f.Path).ToList());
    }

    private static async Task Subscribe(IMailFolder folder, CancellationToken cancel)
    {
        try
        {
            await folder.SubscribeAsync(cancel);
        }
        catch (ImapCommandException)
        {
            // Servers that don't keep subscriptions show every folder anyway.
        }
    }

    private static List<UniqueId> Uids(IEnumerable<MailSummary> mail) => mail.Select(m => new UniqueId(m.Uid)).ToList();

    /// <summary>
    /// Sends a finished mail, then files a copy in Sent, marks the original as answered and removes the
    /// draft. Sending is never retried: if the connection drops part way, the mail may already have gone.
    /// Returns a note when the mail went but the tidying up afterwards didn't.
    /// </summary>
    public async Task<string?> SendAsync(MailAccount account, MimeMessage message, MailSummary? answering = null, uint? draftUid = null,
        CancellationToken cancel = default)
    {
        var password = secrets.Read(SecretName(account))
            ?? throw new MailException($"The password for {account.Address} isn't saved yet. Type it in the mailbox's settings in Mail.");
        var handedOver = false;
        try
        {
            using var smtp = MailTls.Checked(new SmtpClient { Timeout = 120_000 });
            await smtp.ConnectAsync(account.SmtpHost, account.SmtpPort, MailTls.Security(account.SmtpHost, account.SmtpPort), cancel);
            // With a name of its own for sending, a no here says nothing about the password for incoming mail.
            var sameName = account.SmtpSignInName == account.SignInName;
            try
            {
                await smtp.SignInAsync(account, account.SmtpSignInName, await Tokens.ForSignInAsync(account, password, cancel), cancel);
            }
            catch (AuthenticationException) when (sameName)
            {
                PasswordRefused(account, password);
                throw;
            }
            if (sameName)
                refused.TryRemove(account.Id, out _);
            // Marks for this app alone, on a draft Claude or ChatGPT saved: not for whoever gets the mail.
            message.Headers.Remove(MailComposer.DraftedByHeader);
            message.Headers.Remove(MailComposer.EditedHeader);
            message.Headers.Remove(MailComposer.QuoteHeader);
            message.Headers.Remove(MailComposer.DocumentHeader);
            handedOver = true;
            await smtp.SendAsync(message, cancel);
            try
            {
                await smtp.DisconnectAsync(true, CancellationToken.None);
            }
            catch (Exception e)
            {
                // The server has the mail; saying goodbye is only manners, and a slow goodbye doesn't unsend it.
                AppLog.Write("Closing the connection after sending", e);
            }
        }
        catch (SmtpCommandException e) when (e.ErrorCode is SmtpErrorCode.RecipientNotAccepted)
        {
            throw new MailException($"The mail server refused {e.Mailbox?.Address ?? "one of the addresses"}. Nothing was sent.", e);
        }
        // Stopped or dropped once the mail was being handed over: it may have gone either way, a cancel included.
        catch (Exception e) when (handedOver && e is not SmtpCommandException)
        {
            throw new MailMayHaveGoneException("The connection dropped while sending, so it may or may not have gone. Check with the person or look in Sent before sending again.", e);
        }
        catch (Exception e) when (e is not OperationCanceledException and not MailException)
        {
            throw Explain(e, account);
        }
        return await FileSentAsync(account, message, answering, draftUid, cancel);
    }

    /// <summary>
    /// What follows a mail that has gone: a copy in Sent, the mail it answers marked answered (found by its Message-ID
    /// when it isn't given, as for a reply finished from Drafts), and its draft removed. Returns a note about anything
    /// that didn't work; the mail has gone all the same.
    /// </summary>
    public async Task<string?> FileSentAsync(MailAccount account, MimeMessage message, MailSummary? answering = null, uint? draftUid = null, CancellationToken cancel = default)
    {
        var notes = new List<string>();
        try
        {
            if (!(MailAccounts.KeepsSentItself(account) && await InSentAsync(account, message.MessageId, cancel)))
                await AppendAsync(account, FolderRole.Sent, message, MessageFlags.Seen, cancel);
        }
        catch (MailException e)
        {
            notes.Add("Sent, but a copy couldn't be saved in Sent: " + e.Message);
        }
        // The mail has gone: nothing after this may say otherwise, or the person would send it again. A problem on
        // this PC's copy (not only the server's) is a note, not a failure.
        if (answering is not null || message.InReplyTo is { Length: > 0 })
        {
            try
            {
                if ((answering ?? await Task.Run(() => Received(account, message.InReplyTo!), cancel)) is { } answered)
                    await MarkAsync(account, [answered], MailMark.Answered, true, cancel);
            }
            catch (Exception e) when (e is not OperationCanceledException) { AppLog.Write("Marking a mail answered after sending", e); }
        }
        if (draftUid is { } uid)
        {
            try { await DeleteDraftAsync(account, uid, cancel); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                AppLog.Write("Deleting the draft after sending", e);
                notes.Add("Sent, but the draft is still in Drafts.");
            }
        }
        return notes.Count == 0 ? null : string.Join(" ", notes);
    }

    // The server's own copy of a mail just sent. It can take a moment to be there.
    private async Task<bool> InSentAsync(MailAccount account, string? messageId, CancellationToken cancel)
    {
        if (string.IsNullOrEmpty(messageId) || Folder(account, FolderRole.Sent) is not { } sent)
            return false;
        for (var look = 0; look < 4; look++)
        {
            if (look > 0)
                await Task.Delay(TimeSpan.FromSeconds(1), cancel);
            if (await WithImap(account, async imap =>
            {
                var folder = await imap.GetFolderAsync(sent.Path, cancel);
                await folder.OpenAsync(FolderAccess.ReadOnly, cancel);
                try
                {
                    return (await folder.SearchAsync(SearchQuery.HeaderContains("Message-ID", messageId), cancel)).Count > 0;
                }
                finally
                {
                    await folder.CloseAsync(false, cancel);
                }
            }, cancel))
                return true;
        }
        return false;
    }

    // The mail with this Message-ID that came in, from the copy on this PC: the inbox first, never one of the person's own.
    private MailSummary? Received(MailAccount account, string messageId)
    {
        static string Bare(string? id) => id?.Trim().Trim('<', '>') ?? "";
        return store.ListMailFolders(account.Id).Where(f => f.Role is not (FolderRole.Sent or FolderRole.Drafts)).OrderBy(f => f.Role == FolderRole.Inbox ? 0 : 1)
            .SelectMany(f => store.ListMailSummaries(account.Id, f.Path, 2000)).FirstOrDefault(m => Bare(m.MessageId) == Bare(messageId));
    }

    /// <summary>Saves a draft in the mailbox's Drafts folder on the server, replacing the earlier copy.</summary>
    public async Task<uint?> SaveDraftAsync(MailAccount account, MimeMessage message, uint? replacing = null, CancellationToken cancel = default)
    {
        var uid = await AppendAsync(account, FolderRole.Drafts, message, MessageFlags.Seen | MessageFlags.Draft, cancel);
        // The new copy is safe now: if the old one can't be removed it stays behind as a spare, rather than the new
        // uid being lost and the next save adding yet another copy.
        if (replacing is { } old && old != uid)
        {
            try { await DeleteDraftAsync(account, old, cancel); }
            catch (Exception e) when (e is not OperationCanceledException) { AppLog.Write("Removing the earlier copy of a draft", e); }
        }
        if (Folder(account, FolderRole.Drafts) is { } drafts)
        {
            if (uid is { } saved)
                store.SaveMailBody(account.Id, drafts.Path, saved, MailComposer.ToBytes(message));
            await SyncFolderAsync(account, drafts.Path, cancel: cancel);
        }
        return uid;
    }

    public async Task DeleteDraftAsync(MailAccount account, uint uid, CancellationToken cancel = default)
    {
        if (Folder(account, FolderRole.Drafts) is not { } drafts)
            return;
        await WithImap(account, async imap =>
        {
            var folder = await imap.GetFolderAsync(drafts.Path, cancel);
            await folder.OpenAsync(FolderAccess.ReadWrite, cancel);
            try
            {
                CheckNumbers(account, drafts.Path, folder);
                await Expunge(imap, folder, [new UniqueId(uid)], cancel);
            }
            finally
            {
                await folder.CloseAsync(false, cancel);
            }
            return true;
        }, cancel);
        store.DeleteMailMessages(account.Id, drafts.Path, [uid]);
    }

    private MailFolder? Folder(MailAccount account, FolderRole role) =>
        store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == role);

    private async Task<uint?> AppendAsync(MailAccount account, FolderRole role, MimeMessage message, MessageFlags flags, CancellationToken cancel)
    {
        var known = Folder(account, role);
        return await WithImap(account, async imap =>
        {
            IMailFolder? folder = known is not null ? await imap.GetFolderAsync(known.Path, cancel)
                : imap.Capabilities.HasFlag(ImapCapabilities.SpecialUse) ? imap.GetFolder(role == FolderRole.Sent ? SpecialFolder.Sent : SpecialFolder.Drafts)
                : null;
            if (folder is null)
                throw new MailException($"This mailbox has no {(role == FolderRole.Sent ? "Sent" : "Drafts")} folder yet. Press Check for mail, then try again.");
            var uid = await folder.AppendAsync(new AppendRequest(message, flags), cancel);
            return uid?.Id;
        }, cancel, repeatable: false);
    }

    private static async Task Expunge(ImapClient imap, IMailFolder folder, IList<UniqueId> uids, CancellationToken cancel)
    {
        await folder.StoreAsync(uids, new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, cancel);
        if (imap.Capabilities.HasFlag(ImapCapabilities.UidPlus))
            await folder.ExpungeAsync(uids, cancel);
        else
            await folder.ExpungeAsync(cancel);
    }

    internal static MailSummary ToSummary(string accountId, string folder, IMessageSummary s)
    {
        var envelope = s.Envelope;
        var flags = s.Flags ?? MessageFlags.None;
        return new MailSummary
        {
            AccountId = accountId,
            Folder = folder,
            Uid = s.UniqueId.Id,
            MessageId = envelope?.MessageId,
            InReplyTo = envelope?.InReplyTo,
            Date = envelope?.Date ?? s.InternalDate ?? DateTimeOffset.MinValue,
            From = People(envelope?.From) is [var first, ..] ? first : null,
            To = People(envelope?.To),
            Cc = People(envelope?.Cc),
            Subject = envelope?.Subject ?? "",
            Preview = MailText.Preview(s.PreviewText ?? ""),
            Seen = flags.HasFlag(MessageFlags.Seen),
            Flagged = flags.HasFlag(MessageFlags.Flagged),
            Keywords = s.Keywords?.ToList() ?? [],
            Answered = flags.HasFlag(MessageFlags.Answered),
            HasAttachments = s.Attachments?.Any() == true || s.BodyParts?.Any(p => p.ContentId is null && !string.IsNullOrWhiteSpace(p.FileName)) == true,
            Size = s.Size ?? 0,
        };
    }

    public static IReadOnlyList<MailPerson> People(InternetAddressList? list) =>
        list?.Mailboxes.Select(m => new MailPerson(string.IsNullOrWhiteSpace(m.Name) ? null : m.Name, m.Address)).ToList() ?? [];

    private static string? Separator(IMailFolder folder) => folder.DirectorySeparator == '\0' ? null : folder.DirectorySeparator.ToString();

    // What the server itself says a folder is for; null when it says nothing.
    private static FolderRole? SaidRole(IMailFolder folder) =>
        folder.Attributes.HasFlag(FolderAttributes.Inbox) || folder.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ? FolderRole.Inbox
        : folder.Attributes.HasFlag(FolderAttributes.Drafts) ? FolderRole.Drafts
        : folder.Attributes.HasFlag(FolderAttributes.Sent) ? FolderRole.Sent
        : folder.Attributes.HasFlag(FolderAttributes.Archive) ? FolderRole.Archive
        : folder.Attributes.HasFlag(FolderAttributes.Junk) ? FolderRole.Junk
        : folder.Attributes.HasFlag(FolderAttributes.Trash) ? FolderRole.Trash
        : null;

    /// <summary>
    /// Runs one job on the mailbox's connection, connecting or reconnecting first if needed. A connection that
    /// drops is tried once more, but a job that adds something to the server (<paramref name="repeatable"/> false,
    /// such as saving a copy to Sent or Drafts) is only tried again when it never started, so a retry can't
    /// leave two copies.
    /// </summary>
    private async Task<T> WithImap<T>(MailAccount account, Func<ImapClient, Task<T>> job, CancellationToken cancel, bool repeatable = true)
    {
        var connection = connections.GetOrAdd(account.Id, _ => new Connection(AnswerWithin));
        await connection.Lock.WaitAsync(cancel);
        try
        {
            var password = secrets.Read(SecretName(account))
                ?? throw new MailException($"The password for {account.Address} isn't saved yet. Add it under Mail settings.");
            // Signed in as it was before its address, server or password changed: that connection reads the wrong mailbox.
            // A token's mailbox is the same one whichever token is saved: a newer one is saved now and then.
            var signedInWith = MailAccounts.UsesToken(account) ? "" : password;
            if (connection.SignedIn is { } was && (!MailAccounts.SameSignIn(was.Account, account) || was.Password != signedInWith))
                connection.Reset();
            connection.SignedIn = (account, signedInWith);
            // Asked once more before a drop has made a new sign-in needed: one still open goes on working.
            if (!connection.Client.IsAuthenticated && WaitsForPassword(account, password) is { } later)
                throw new MailException(later);
            for (var attempt = 0; ; attempt++)
            {
                var started = false;
                // Left open by an earlier job: it may have gone quiet since without either end being told.
                var reused = connection.Client.IsConnected;
                try
                {
                    if (!connection.Client.IsConnected)
                        await connection.Client.ConnectAsync(account.ImapHost, account.ImapPort, MailTls.Security(account.ImapHost, account.ImapPort), cancel);
                    if (!connection.Client.IsAuthenticated)
                    {
                        await connection.Client.SignInAsync(account, account.SignInName, await Tokens.ForSignInAsync(account, password, cancel), cancel);
                        refused.TryRemove(account.Id, out _);
                    }
                    started = true;
                    return await job(connection.Client);
                }
                catch (Exception e) when (MailRetry.TryAgain(attempt, started, repeatable, e, reused))
                {
                    // A dropped connection is common after the PC sleeps. Start a fresh one and try once more.
                    connection.Reset();
                }
                catch (AuthenticationException)
                {
                    PasswordRefused(account, password);
                    throw;
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException and not MailException)
        {
            throw Explain(e, account);
        }
        finally
        {
            connection.Lock.Release();
        }
    }

    // A token turned down is not a wrong password: the next try gets a new one, and failing that the person signs in again.
    private MailException Explain(Exception e, MailAccount account)
    {
        if (e is not AuthenticationException || !MailAccounts.UsesToken(account) || e.Message.Contains(SendingSwitchedOff, StringComparison.Ordinal))
            return Explain(e);
        Tokens.Forget(account);
        return new MailException($"Microsoft's mail server didn't let {account.Address} in. Try again in a moment. If it keeps happening, open Settings, Mail, pick the mailbox and click Sign in with Microsoft.", e);
    }

    // Microsoft 365's answer when sending from mail programs (SMTP AUTH) is off for the mailbox or the whole organisation.
    private const string SendingSwitchedOff = "5.7.139";

    private static MailException Explain(Exception e) => e switch
    {
        AuthenticationException when e.Message.Contains(SendingSwitchedOff, StringComparison.Ordinal) => new MailException(
            "Microsoft 365 has sending from mail programs switched off for this mailbox. Whoever looks after your Microsoft 365 can switch on Authenticated SMTP for it.", e),
        AuthenticationException => new MailException("The mail server didn't accept the password.", e),
        SocketException or IOException when e.Message.Contains("host", StringComparison.OrdinalIgnoreCase)
            => new MailException("Couldn't reach the mail server. Check the internet connection and the server name.", e),
        SocketException or IOException or ServiceNotConnectedException => new MailException("The connection to the mail server dropped. Try again in a moment.", e),
        TimeoutException or OperationCanceledException => new MailException("The mail server didn't answer. Check the server name and the port.", e),
        SslHandshakeException ssl => new MailException(
            "The mail server's security certificate couldn't be checked." + (MailTls.Reason(ssl) is { } why ? " " + why : ""), e),
        // Thrown when encryption was asked for and the server has none (MailTls.Security).
        NotSupportedException => new MailException(MailTls.NotEncrypted, e),
        FolderNotFoundException => new MailException("That folder is no longer on the server.", e),
        MessageNotFoundException => new MailException("That message is no longer on the server.", e),
        _ => new MailException("The mail server said: " + e.Message, e),
    };

    public async ValueTask DisposeAsync()
    {
        foreach (var id in connections.Keys)
            if (connections.TryRemove(id, out var connection))
                await connection.DisposeWhenFreeAsync();
        ownTokens?.Dispose();
    }

    private sealed class Connection(int answerWithin) : IAsyncDisposable
    {
        public ImapClient Client { get; private set; } = MailTls.Checked(new ImapClient { Timeout = answerWithin });
        public SemaphoreSlim Lock { get; } = new(1, 1);

        /// <summary>The mailbox, as it was set up, and the password this connection was made with.</summary>
        public (MailAccount Account, string Password)? SignedIn { get; set; }

        public void Reset()
        {
            Client.Dispose();
            Client = MailTls.Checked(new ImapClient { Timeout = answerWithin });
        }

        /// <summary>
        /// Waits for a job still running on this connection (up to a few seconds) before closing it, so a sync in
        /// progress isn't cut off with a confusing error.
        /// </summary>
        public async Task DisposeWhenFreeAsync()
        {
            var free = await Lock.WaitAsync(TimeSpan.FromSeconds(5));
            try
            {
                await DisposeAsync();
            }
            finally
            {
                if (free)
                    Lock.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (Client.IsConnected)
                    await Client.DisconnectAsync(true);
            }
            catch (Exception)
            {
                // Closing down: nothing useful to do if the server has already gone.
            }
            Client.Dispose();
        }
    }
}

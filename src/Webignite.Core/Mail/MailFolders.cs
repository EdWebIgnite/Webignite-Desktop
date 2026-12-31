namespace Webignite.Core.Mail;

public static class MailFolders
{
    /// <summary>
    /// Mail Eddie sent or is writing, where a list shows who it's to rather than who it's from. Decided by the
    /// folder's role, so "Sent Items" and "Sent Messages" count as well as "Sent".
    /// </summary>
    public static bool IsOutgoing(FolderRole? role) => role is FolderRole.Sent or FolderRole.Drafts;

    /// <summary>
    /// Inbox first, then drafts, sent, archive, junk and trash, then the rest A to Z, each folder followed by the
    /// folders inside it ("Finance", "Finance.Banking", then "Finance 2").
    /// </summary>
    public static IReadOnlyList<MailFolder> Sort(IEnumerable<MailFolder> folders) =>
        folders.OrderBy(f => f.Role).ThenBy(f => !f.ServerSays).ThenBy(f => f, TreeOrder.Instance).ToList();

    private sealed class TreeOrder : IComparer<MailFolder>
    {
        public static readonly TreeOrder Instance = new();

        public int Compare(MailFolder? x, MailFolder? y)
        {
            var a = FolderNames.Levels(x?.Path ?? "", x?.Separator);
            var b = FolderNames.Levels(y?.Path ?? "", y?.Separator);
            for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
                if (StringComparer.OrdinalIgnoreCase.Compare(a[i], b[i]) is not 0 and var order)
                    return order;
            return a.Length.CompareTo(b.Length);
        }
    }

    /// <summary>
    /// Works out a folder's job from its name when the server doesn't say. xneelo uses names like
    /// "INBOX.Sent" and "INBOX.Trash"; others use "Sent Items" or "Deleted Items". Only a folder at the top, directly inside
    /// Inbox or under a "[Gmail]" can be one: an Archive inside a client's folder is the person's own.
    /// </summary>
    public static FolderRole Guess(string path, char separator)
    {
        if (path.Equals("INBOX", StringComparison.OrdinalIgnoreCase))
            return FolderRole.Inbox;
        var levels = path.Split(separator == '\0' ? '/' : separator);
        if (levels.Length > 2 || levels.Length == 2 && !levels[0].Equals("INBOX", StringComparison.OrdinalIgnoreCase) && !(levels[0].StartsWith('[') && levels[0].EndsWith(']')))
            return FolderRole.Other;
        return levels[^1].Trim().ToLowerInvariant() switch
        {
            "drafts" or "draft" => FolderRole.Drafts,
            "sent" or "sent items" or "sent mail" or "sent messages" => FolderRole.Sent,
            "archive" or "archives" => FolderRole.Archive,
            "junk" or "spam" or "junk e-mail" or "junk email" => FolderRole.Junk,
            "trash" or "deleted items" or "deleted messages" or "bin" => FolderRole.Trash,
            _ => FolderRole.Other,
        };
    }

    /// <summary>
    /// Every folder's job: what the server says, or else what its name says. When the server names its own Archive, Trash or
    /// the like, a folder of that kind it says nothing about is the person's own, unless it has a name only mail programs
    /// give ("Sent Items", "Deleted Messages").
    /// </summary>
    /// <param name="allMail">
    /// Gmail's All Mail, when the mailbox is Google's. Gmail has no Archive folder: archiving there is taking a mail out
    /// of the inbox, and All Mail is where it then is. So that is the mailbox's Archive, unless it has one already (the
    /// "Archive" Ignis made under Inbox before it knew this), which goes on being used.
    /// </param>
    public static IReadOnlyDictionary<string, FolderRole> Roles(IReadOnlyCollection<(string Path, char Separator, FolderRole? Said)> folders, string? allMail = null)
    {
        var said = folders.Select(f => f.Said).OfType<FolderRole>().ToHashSet();
        var roles = new Dictionary<string, FolderRole>(StringComparer.Ordinal);
        foreach (var (path, separator, own) in folders)
        {
            var role = own ?? Guess(path, separator);
            var name = path.Split(separator == '\0' ? '/' : separator)[^1].Trim();
            roles[path] = own is null && role is not (FolderRole.Other or FolderRole.Inbox) && said.Contains(role) && !name.Contains(' ', StringComparison.Ordinal) ? FolderRole.Other : role;
        }
        if (allMail is not null && roles.GetValueOrDefault(allMail) == FolderRole.Other && !roles.ContainsValue(FolderRole.Archive))
            roles[allMail] = FolderRole.Archive;
        return roles;
    }

    /// <summary>
    /// A mailbox's folders with their unread counts moved by what was just done to mail in them, so a list of folders
    /// says the right number at once rather than when each folder is next checked (which sets it from the server
    /// again). Only the folders whose count changed are given back, and a count never goes under nought.
    /// </summary>
    public static IReadOnlyList<MailFolder> Recounted(IEnumerable<MailFolder> folders, IEnumerable<(string Path, int Change)> changes)
    {
        var by = changes.GroupBy(c => c.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(c => c.Change), StringComparer.Ordinal);
        return [.. folders.Select(f => (Was: f, Now: f with { Unread = Math.Max(0, f.Unread + by.GetValueOrDefault(f.Path)) }))
            .Where(f => f.Now.Unread != f.Was.Unread).Select(f => f.Now)];
    }

    /// <summary>What marking these mails read or unread does to their folders' unread counts; a mail already so changes nothing.</summary>
    public static IEnumerable<(string Path, int Change)> ReadChange(IEnumerable<MailSummary> asTheyWere, bool read) =>
        asTheyWere.Where(m => m.Seen != read).Select(m => (m.Folder, read ? -1 : 1));

    /// <summary>
    /// What moving mail does to the unread counts: each unread mail leaves its folder, and counts in the folder the
    /// server says it is in now. One the server didn't say (<see cref="MailMoves.Moved"/>) is only taken off.
    /// </summary>
    public static IEnumerable<(string Path, int Change)> MoveChange(IEnumerable<MailSummary> left, IEnumerable<MailMoved> moved) =>
        left.Where(m => !m.Seen).Select(m => (m.Folder, -1)).Concat(moved.Where(m => !m.Now.Seen).Select(m => (m.Now.Folder, 1)));

    /// <summary>The name to show: the last part of the path, with the usual names in plain English.</summary>
    public static string DisplayName(string path, char separator, FolderRole role) => role switch
    {
        FolderRole.Inbox => "Inbox",
        FolderRole.Drafts => "Drafts",
        FolderRole.Sent => "Sent",
        FolderRole.Archive => "Archive",
        FolderRole.Junk => "Junk",
        FolderRole.Trash => "Trash",
        _ => path.Split(separator == '\0' ? '/' : separator).Last(),
    };
}

public static class FolderNames
{
    public const int Longest = 40;

    /// <summary>
    /// What is wrong with a name for a folder you make or rename, or null when it is fine. Dots and slashes are
    /// what servers use between folder levels, so they can't be part of a name.
    /// </summary>
    public static string? Check(string name, IEnumerable<string> siblings, string? renaming = null)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
            return "Give the folder a name.";
        if (trimmed.Length > Longest)
            return $"Keep the name under {Longest} letters.";
        if (trimmed.IndexOfAny(['.', '/', '\\', '*', '%', '"']) >= 0)
            return "A folder name can't have a dot, slash, star, percent sign or quote in it.";
        if (trimmed.Equals("INBOX", StringComparison.OrdinalIgnoreCase))
            return "Inbox is taken. Pick another name.";
        if (renaming is not null && trimmed == renaming)
            return null;
        // Its own name in other capitals is the folder itself, not one it would clash with.
        if (siblings.Any(s => s != renaming && s.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            return "There is already a folder with that name here.";
        return null;
    }

    /// <summary>
    /// Why a folder made or renamed inside <paramref name="parent"/> can't have this name: at the top or in the Inbox it would
    /// be taken for the mailbox's own Archive, Sent, Trash and so on, here and in other mail programs. Null when it can.
    /// </summary>
    public static string? CheckOwn(string name, string parent, string? separator = null)
    {
        var cut = separator is { Length: > 0 } ? separator[0] : parent.Contains('/', StringComparison.Ordinal) ? '/' : '.';
        return MailFolders.Guess(parent.Length == 0 ? name.Trim() : parent + cut + name.Trim(), cut) == FolderRole.Other ? null
            : $"Mailboxes use the name {name.Trim()} for a folder of their own. Pick another name.";
    }

    // A server that uses "/" can have a dot in a folder's name ("webignite.co.za"), and the other way round. Folders read
    // before the separator was kept go by either.
    private static bool IsCut(char c, string? separator) => separator is { Length: > 0 } ? c == separator[0] : c is '.' or '/';

    private static char[] Cuts(string? separator) => separator is { Length: > 0 } ? [separator[0]] : ['.', '/'];

    /// <summary>The path taken apart, a part for each folder on the way down.</summary>
    public static string[] Levels(string path, string? separator) => path.Split(Cuts(separator));

    /// <summary>What this mailbox's server puts between folders, from the folders kept; null when none says.</summary>
    public static string? SeparatorOf(IEnumerable<MailFolder> folders) => folders.Select(f => f.Separator).FirstOrDefault(s => s is { Length: > 0 });

    /// <summary>The names of the folders directly inside a folder, e.g. inside "INBOX" for xneelo's "INBOX.Clients".</summary>
    public static IReadOnlyList<string> Children(IEnumerable<MailFolder> folders, string parent) =>
        folders.Where(f => f.Path.Length > parent.Length + 1
                && f.Path.StartsWith(parent, StringComparison.OrdinalIgnoreCase)
                && IsCut(f.Path[parent.Length], f.Separator)
                && f.Path.IndexOfAny(Cuts(f.Separator), parent.Length + 1) < 0)
            .Select(f => f.Name)
            .ToList();

    /// <summary>The folder a folder sits in: "INBOX" for "INBOX.Clients", "" for a top-level one.</summary>
    public static string Parent(string path, string? separator = null)
    {
        var cut = path.LastIndexOfAny(Cuts(separator));
        return cut < 0 ? "" : path[..cut];
    }

    /// <summary>
    /// A folder's path once it is renamed: the same parent and the same separator the server uses ("." or "/"),
    /// e.g. "INBOX.Clients" renamed to Customers is "INBOX.Customers".
    /// </summary>
    public static string Renamed(string path, string name, string? separator = null)
    {
        var parent = Parent(path, separator);
        return parent.Length == 0 ? name.Trim() : parent + path[parent.Length] + name.Trim();
    }

    /// <summary>
    /// A folder's path once it is moved into another, with the separator the server uses: "INBOX.Banking" moved into
    /// "INBOX.Finance" is "INBOX.Finance.Banking". Into "" it sits at the top.
    /// </summary>
    public static string MovedInto(string path, string into, string? separator = null)
    {
        var parent = Parent(path, separator);
        var name = parent.Length == 0 ? path : path[(parent.Length + 1)..];
        var cut = separator is { Length: > 0 } ? separator[0] : parent.Length == 0 ? (into.Contains('/', StringComparison.Ordinal) ? '/' : '.') : path[parent.Length];
        return into.Length == 0 ? name : into + cut + name;
    }

    /// <summary>Whether a path is this folder or a folder somewhere inside it.</summary>
    public static bool IsAtOrInside(string path, string folder, string? separator = null) =>
        path.Equals(folder, StringComparison.Ordinal)
        || path.Length > folder.Length + 1 && path.StartsWith(folder, StringComparison.Ordinal) && IsCut(path[folder.Length], separator);

    /// <summary>Only your own folders can be renamed or removed. Inbox, Sent, Drafts, Archive, Junk and Trash stay.</summary>
    public static bool CanChange(MailFolder folder) => folder.Role == FolderRole.Other;

    /// <summary>The Archive folder for one mailbox, if it has one.</summary>
    public static MailFolder? Archive(IEnumerable<MailFolder> folders) => folders.FirstOrDefault(f => f.Role == FolderRole.Archive);

    /// <summary>Folders a message can be moved to from where it is now: every other folder except Drafts.</summary>
    public static IReadOnlyList<MailFolder> MoveTargets(IEnumerable<MailFolder> folders, string from) =>
        folders.Where(f => f.Path != from && f.Role != FolderRole.Drafts).ToList();
}

public static class MailSearch
{
    public static bool Matches(MailSummary summary, string word) =>
        Has(summary.Subject, word) || Has(summary.Preview, word)
        || (summary.From is { } from && (Has(from.Name, word) || Has(from.Address, word)))
        || summary.To.Any(p => Has(p.Name, word) || Has(p.Address, word))
        || summary.Cc.Any(p => Has(p.Name, word) || Has(p.Address, word));

    /// <summary>Finds put together newest first, each mail once, though a server may keep it in two folders (Gmail's All Mail).</summary>
    public static IReadOnlyList<MailSummary> Newest(IEnumerable<MailSummary> found) =>
        [.. found.DistinctBy(m => (m.AccountId, string.IsNullOrWhiteSpace(m.MessageId) ? $"{m.Folder}|{m.Uid}" : m.MessageId)).OrderByDescending(m => m.Date)];

    private static bool Has(string? text, string word) => text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>
/// A mailbox in the folder list starts folded: only its name shows, and a click on the name opens its Inbox. Its
/// arrow drops its folders down: the mailbox's own (Inbox, Drafts, Sent, Archive, Junk, Trash), then a Folders row
/// that folds the person's own folders away, also folded to start with. The folder open now stays in sight while
/// folded, so it's never hidden from under you, except the Inbox, which the name itself stands for. A folder with
/// folders inside it has an arrow of its own, folded to start with. Which mailboxes and which Folders rows are opened
/// is kept by mailbox id, and which folders by <see cref="FolderKey"/>.
/// </summary>
public static class MailboxFolding
{
    /// <summary>
    /// Whether a folder shows in the list. <paramref name="underFolded"/>: one of the folders it sits in is folded,
    /// so only that folder shows, with the unread mail inside it added up.
    /// </summary>
    public static bool Shows(bool folded, bool ownFolded, FolderRole role, bool isCurrent, bool underFolded = false) => role == FolderRole.Other
        ? !folded && !ownFolded && !underFolded || isCurrent
        : !folded || isCurrent && role != FolderRole.Inbox;

    /// <summary>How a folder is known in the setting of opened folders: its mailbox and its path.</summary>
    public static string FolderKey(string mailboxId, string path) => mailboxId + "|" + path;

    /// <summary>Whether any of these folders sits inside this one, so it has an arrow to fold them away.</summary>
    public static bool HasFoldersInside(string path, IEnumerable<string> paths) =>
        paths.Any(p => p != path && FolderNames.IsAtOrInside(p, path));

    /// <summary>Whether one of the folders this one sits in is folded (not opened), hiding it.</summary>
    public static bool UnderFolded(string path, IEnumerable<string> foldedParents, string? separator = null) =>
        foldedParents.Any(p => p != path && FolderNames.IsAtOrInside(path, p, separator));

    public static bool IsFolded(IReadOnlyList<string>? opened, string mailboxId) => opened?.Contains(mailboxId, StringComparer.Ordinal) != true;

/// <summary>The opened mailboxes after one is opened or folded again.</summary>
    public static IReadOnlyList<string> Toggle(IReadOnlyList<string>? opened, string mailboxId)
    {
        var now = opened ?? [];
        return now.Contains(mailboxId, StringComparer.Ordinal)
            ? [.. now.Where(id => !string.Equals(id, mailboxId, StringComparison.Ordinal))]
            : [.. now, mailboxId];
    }
}

/// <summary>
/// The order the person dragged their mailboxes into in Mail's folder list, by id (setting <c>mail-order</c>, this
/// PC). Mailboxes not in it yet (added since) come after, in the order they were added. Only the list changes: which
/// mailbox everyday mail goes from stays as set.
/// </summary>
public static class MailboxOrder
{
    public static IReadOnlyList<MailAccount> Sort(IReadOnlyList<MailAccount> accounts, IReadOnlyList<string>? order)
    {
        if (order is not { Count: > 0 })
            return accounts;
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in order)
            rank.TryAdd(id, rank.Count);
        return [.. accounts.Select((a, i) => (a, i)).OrderBy(x => rank.TryGetValue(x.a.Id, out var r) ? r : order.Count + x.i).Select(x => x.a)];
    }

    /// <summary>
    /// The order after one mailbox is dropped before or after another; the list shown now is the starting point, so
    /// mailboxes since removed drop out. Unchanged when it's dropped on itself or either isn't in the list.
    /// </summary>
    public static IReadOnlyList<string> Move(IReadOnlyList<string> shown, string moved, string target, bool after)
    {
        if (moved == target || !shown.Contains(moved, StringComparer.Ordinal) || !shown.Contains(target, StringComparer.Ordinal))
            return shown;
        var list = shown.Where(id => id != moved).ToList();
        var at = list.IndexOf(target) + (after ? 1 : 0);
        list.Insert(at, moved);
        return list;
    }
}

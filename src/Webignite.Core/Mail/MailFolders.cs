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
        folders.OrderBy(f => f.Role).ThenBy(f => f.Path, TreeOrder.Instance).ToList();

    private sealed class TreeOrder : IComparer<string>
    {
        public static readonly TreeOrder Instance = new();

        public int Compare(string? x, string? y)
        {
            var a = (x ?? "").Split('.', '/');
            var b = (y ?? "").Split('.', '/');
            for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
                if (StringComparer.OrdinalIgnoreCase.Compare(a[i], b[i]) is not 0 and var order)
                    return order;
            return a.Length.CompareTo(b.Length);
        }
    }

    /// <summary>
    /// Works out a folder's job from its name when the server doesn't say. xneelo uses names like
    /// "INBOX.Sent" and "INBOX.Trash"; others use "Sent Items" or "Deleted Items".
    /// </summary>
    public static FolderRole Guess(string path, char separator)
    {
        if (path.Equals("INBOX", StringComparison.OrdinalIgnoreCase))
            return FolderRole.Inbox;
        var name = path.Split(separator == '\0' ? '/' : separator).Last().Trim().ToLowerInvariant();
        return name switch
        {
            "drafts" or "draft" => FolderRole.Drafts,
            "sent" or "sent items" or "sent mail" or "sent messages" => FolderRole.Sent,
            "archive" or "archives" => FolderRole.Archive,
            "junk" or "spam" or "junk e-mail" or "junk email" => FolderRole.Junk,
            "trash" or "deleted items" or "deleted messages" or "bin" => FolderRole.Trash,
            _ => FolderRole.Other,
        };
    }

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
        if (siblings.Any(s => s.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            return "There is already a folder with that name here.";
        return null;
    }

    /// <summary>The names of the folders directly inside a folder, e.g. inside "INBOX" for xneelo's "INBOX.Clients".</summary>
    public static IReadOnlyList<string> Children(IEnumerable<MailFolder> folders, string parent) =>
        folders.Where(f => f.Path.Length > parent.Length + 1
                && f.Path.StartsWith(parent, StringComparison.OrdinalIgnoreCase)
                && f.Path[parent.Length] is '.' or '/'
                && f.Path.IndexOfAny(['.', '/'], parent.Length + 1) < 0)
            .Select(f => f.Name)
            .ToList();

    /// <summary>The folder a folder sits in: "INBOX" for "INBOX.Clients", "" for a top-level one.</summary>
    public static string Parent(string path)
    {
        var cut = path.LastIndexOfAny(['.', '/']);
        return cut < 0 ? "" : path[..cut];
    }

    /// <summary>
    /// A folder's path once it is renamed: the same parent and the same separator the server uses ("." or "/"),
    /// e.g. "INBOX.Clients" renamed to Customers is "INBOX.Customers".
    /// </summary>
    public static string Renamed(string path, string name)
    {
        var parent = Parent(path);
        return parent.Length == 0 ? name.Trim() : parent + path[parent.Length] + name.Trim();
    }

    /// <summary>
    /// A folder's path once it is moved into another, with the separator the server uses: "INBOX.Banking" moved into
    /// "INBOX.Finance" is "INBOX.Finance.Banking". Into "" it sits at the top.
    /// </summary>
    public static string MovedInto(string path, string into)
    {
        var parent = Parent(path);
        var name = parent.Length == 0 ? path : path[(parent.Length + 1)..];
        var separator = parent.Length == 0 ? (into.Contains('/', StringComparison.Ordinal) ? '/' : '.') : path[parent.Length];
        return into.Length == 0 ? name : into + separator + name;
    }

    /// <summary>Whether a path is this folder or a folder somewhere inside it.</summary>
    public static bool IsAtOrInside(string path, string folder) =>
        path.Equals(folder, StringComparison.Ordinal)
        || path.Length > folder.Length + 1 && path.StartsWith(folder, StringComparison.Ordinal) && path[folder.Length] is '.' or '/';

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
    public static bool UnderFolded(string path, IEnumerable<string> foldedParents) =>
        foldedParents.Any(p => p != path && FolderNames.IsAtOrInside(path, p));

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

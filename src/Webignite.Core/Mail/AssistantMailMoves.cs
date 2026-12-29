using System.Text.Json;

namespace Webignite.Core.Mail;

/// <summary>
/// Claude and ChatGPT filing mail: the rules for a folder they make, and what is kept of each move so Settings, Claude
/// and ChatGPT, Put back can return the mail to the folders it came from. They never delete, and never put mail in
/// Trash or Junk, where a mail server may empty it by itself: mail they think should go is moved to To Delete, an
/// ordinary folder, for Eddie to look through and delete himself.
/// </summary>
public static class AssistantMailMoves
{
    /// <summary>The most moved in one go, so one mistaken request can't sweep a whole inbox.</summary>
    public const int Most = 100;

    public const int LongestName = 80;

    /// <summary>One mail moved: the folder it left, and where it is now with the number the server gave it there.</summary>
    public sealed record Moved(string Was, string Now, uint Uid, string? MessageId);

    /// <summary>What's kept in the list of changes, to put the mail back later.</summary>
    public static string Keep(IEnumerable<MailMoved> moved) =>
        JsonSerializer.Serialize(moved.Select(m => new Moved(m.Was.Folder, m.Now.Folder, m.Now.Uid, m.Now.MessageId)).ToList());

    /// <summary>
    /// The mail as it is now, grouped by the folder each goes back to, read from what <see cref="Keep"/> wrote. Empty
    /// when there's nothing readable.
    /// </summary>
    public static IReadOnlyList<(string Folder, IReadOnlyList<MailSummary> Mail)> PutBack(string accountId, string? kept)
    {
        List<Moved>? moved;
        try
        {
            moved = string.IsNullOrWhiteSpace(kept) ? null : JsonSerializer.Deserialize<List<Moved>>(kept);
        }
        catch (JsonException)
        {
            moved = null;
        }
        return [.. (moved ?? []).Where(m => !string.IsNullOrEmpty(m.Was) && !string.IsNullOrEmpty(m.Now)).GroupBy(m => m.Was, StringComparer.Ordinal)
            .Select(g => (g.Key, (IReadOnlyList<MailSummary>)[.. g.Select(m => new MailSummary
            {
                AccountId = accountId,
                Folder = m.Now,
                Uid = m.Uid,
                MessageId = m.MessageId,
            })]))];
    }

    /// <summary>A problem with a folder name an assistant asked for, in words it can act on; null when it's fine.</summary>
    public static string? CheckFolderName(string? name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0)
            return "Give the folder a name.";
        if (trimmed.Length > LongestName)
            return $"Keep the folder name under {LongestName} characters.";
        if (trimmed.IndexOfAny(['/', '\\', '.']) >= 0 || trimmed.Any(char.IsControl))
            return "Use a plain name without / \\ or a full stop. To put it inside another folder, give that folder as parent.";
        // A folder called Trash or Spam would be taken for the real one, here and by other mail programs.
        if (trimmed.Equals("INBOX", StringComparison.OrdinalIgnoreCase) || MailFolders.Guess(trimmed, '/') != FolderRole.Other)
            return $"{trimmed} is the name of one of the mailbox's own folders (Inbox, Sent, Drafts, Archive, Junk or Trash). Pick another name.";
        return null;
    }

    /// <summary>The folder mail Claude or ChatGPT think should go is moved to, made inside the inbox when it's needed.</summary>
    public const string ToDelete = "To Delete";

    /// <summary>
    /// Why mail can't be moved into a folder by an assistant, or null when it can. Trash and Junk are Eddie's alone:
    /// a mail server can empty them by itself, so mail there may be gone before he has seen it.
    /// </summary>
    public static string? CheckTarget(MailFolder folder) => folder.Role switch
    {
        FolderRole.Trash or FolderRole.Junk =>
            $"Assistants don't put mail in {folder.Name}: deleting is the user's. Move it to {ToDelete} instead (made if missing), for them to look through.",
        FolderRole.Drafts => "Mail can't be moved into Drafts.",
        _ when Snooze.IsSnoozeFolder(folder) => $"{folder.Name} is where Ignis keeps mail put away until later, and nothing would bring this back. Pick another folder.",
        _ => null,
    };

    /// <summary>The ids asked for, each once, or a problem when there are none or too many.</summary>
    public static (IReadOnlyList<string> Ids, string? Problem) CheckIds(IReadOnlyList<string>? ids)
    {
        var distinct = (ids ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count == 0)
            return ([], "Give the ids of the mail to move, from search_mail.");
        if (distinct.Count > Most)
            return ([], $"Move at most {Most} mails at a time.");
        return (distinct, null);
    }

    /// <summary>What goes in the list of changes and back to the assistant: "Moved 3 messages to Clients/Karoo in eddie@...".</summary>
    public static string Said(int count, string folder, string mailbox) => $"{MailMoves.Said("Moved", count, folder)} in {mailbox}";

    /// <summary>
    /// What the mail server said after a move, in words for the assistant: how many are in the folder now, how many
    /// are still where they were, and how many it found in neither. Null when the server couldn't be asked.
    /// </summary>
    public static string Checked(MoveCheck? check, string folder)
    {
        if (check is null)
            return $"The mail server couldn't be asked afterwards whether the mail is in {folder}. Search {folder} before removing the folder it came from.";
        if (check.Landed == check.Asked && check.StillThere == 0)
            return check.Asked == 1
                ? $"Checked on the mail server: it is in {folder} and gone from where it was."
                : $"Checked on the mail server: all {check.Asked} are in {folder} and gone from where they were.";
        var said = $"Checked on the mail server: {check.Landed} of {check.Asked} are in {folder}.";
        if (check.StillThere > 0)
            said += $" {check.StillThere} {(check.StillThere == 1 ? "is" : "are")} still in the folder {(check.StillThere == 1 ? "it" : "they")} came from too, so don't remove that folder.";
        var lost = Math.Max(0, check.Asked - check.Landed - check.StillThere);
        if (lost > 0)
            said += $" {lost} couldn't be found in either folder: tell the user, and don't remove any folder until they are found.";
        return said;
    }

    /// <summary>In the list of what assistants changed: a folder moved into another, which Put back moves back.</summary>
    public const string FolderMovedField = "mail-folder-moved";

    /// <summary>A folder made, kept by its path; Put back removes it again while it is empty.</summary>
    public const string FolderMadeField = "mail-folder-made";

    /// <summary>A folder renamed, kept by <see cref="KeepFolder"/> with its path now and its old name; Put back renames it back.</summary>
    public const string FolderRenamedField = "mail-folder-renamed";

    /// <summary>An empty folder removed, kept by its path; Put back makes it again.</summary>
    public const string FolderRemovedField = "mail-folder-removed";

    /// <summary>
    /// Why a folder can't be moved into another, or null when it can: never into itself or a folder inside it, never
    /// into Trash, Junk, Drafts or Sent, and never next to a folder of the same name.
    /// </summary>
    public static string? CheckFolderMove(MailFolder moving, MailFolder into, IEnumerable<MailFolder> folders)
    {
        if (FolderNames.IsAtOrInside(into.Path, moving.Path, moving.Separator))
            return $"{moving.Name} can't go inside itself or a folder inside it.";
        if (into.Role is FolderRole.Trash or FolderRole.Junk or FolderRole.Drafts or FolderRole.Sent)
            return $"Folders don't go inside {into.Name}. Pick Inbox or another folder.";
        if (FolderNames.Parent(moving.Path, moving.Separator) == into.Path)
            return null;
        var name = FolderNames.MovedInto(moving.Path, "", moving.Separator);
        if (FolderNames.Children(folders, into.Path).Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return $"{into.Name} already has a folder called {name}. Rename one first.";
        return null;
    }

    private sealed record FolderKept(string Path, string WasIn);

    /// <summary>What Put back needs after a folder moved: where it is now and the folder it was in.</summary>
    public static string KeepFolder(string path, string wasIn) => JsonSerializer.Serialize(new FolderKept(path, wasIn));

    /// <summary>Where a moved folder is now and the folder it goes back into, or null when it can't be read.</summary>
    public static (string Path, string Into)? FolderBack(string? kept)
    {
        try
        {
            return kept is null || JsonSerializer.Deserialize<FolderKept>(kept) is not { Path.Length: > 0 } back ? null : (back.Path, back.WasIn);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether the mail server found every mail moved in the folder it went to and none left behind.</summary>
    public static bool AllLanded(MoveCheck? check) => check is { StillThere: 0 } && check.Landed == check.Asked;
}

/// <summary>A move checked on the mail server: of the mail asked to move, how many are in the folder now and how many still where they were.</summary>
public sealed record MoveCheck(int Asked, int Landed, int StillThere);

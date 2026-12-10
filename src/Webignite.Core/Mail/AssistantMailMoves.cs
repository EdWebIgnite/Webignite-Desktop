using System.Text.Json;

namespace Webignite.Core.Mail;

/// <summary>
/// Claude and ChatGPT filing mail: the rules for a folder they make, and what is kept of each move so Settings, Claude
/// and ChatGPT, Put back can return the mail to the folders it came from. They never delete: there is no tool for
/// it, and Trash is a folder like any other, emptied only by Eddie.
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
        return null;
    }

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
}

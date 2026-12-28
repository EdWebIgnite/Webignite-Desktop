namespace Webignite.Core.Mail;

/// <summary>One mail moved to another folder: where it was, and where it is now with the number the server gave it there.</summary>
public sealed record MailMoved(MailSummary Was, MailSummary Now);

/// <summary>
/// Undo after Archive, Delete and Move in Mail: the mail goes back to the folder each came from. A server numbers
/// mail afresh in each folder, so putting it back uses the number it has now, grouped by mailbox and the folder it left.
/// </summary>
public static class MailMoves
{
    /// <summary>What is said when only some of the mail moved before the server stopped: "Only 3 of 5 moved. The connection dropped."</summary>
    public static string Partly(int moved, int asked, string why) => $"Only {moved} of {asked} moved. {why}";

    /// <summary>The mail as it is now, grouped by mailbox and the folder each goes back to.</summary>
    public static IReadOnlyList<(string AccountId, string Folder, IReadOnlyList<MailSummary> Mail)> PutBack(IEnumerable<MailMoved> moved) =>
        [.. moved.GroupBy(m => (m.Was.AccountId, m.Was.Folder))
            .Select(g => (g.Key.AccountId, g.Key.Folder, (IReadOnlyList<MailSummary>)[.. g.Select(m => m.Now)]))];

    /// <summary>The mail as it is in the folder it went to, with the new numbers the server gave; mail without one is left out.</summary>
    public static IReadOnlyList<MailMoved> Moved(IEnumerable<MailSummary> mail, string target, IReadOnlyDictionary<(string Folder, uint Uid), uint> newUids) =>
        [.. mail.Where(m => newUids.ContainsKey((m.Folder, m.Uid)))
            .Select(m => new MailMoved(m, m with { Folder = target, Uid = newUids[(m.Folder, m.Uid)] }))];

    /// <summary>The note after the change: "Archived 3 messages", "Moved 1 message to Receipts".</summary>
    public static string Said(string done, int count, string? to = null) =>
        $"{done} {(count == 1 ? "1 message" : $"{count} messages")}" + (to is null ? "" : $" to {to}");
}

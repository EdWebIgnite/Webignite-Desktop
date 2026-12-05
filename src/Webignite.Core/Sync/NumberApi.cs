namespace Webignite.Core.Sync;

/// <summary>
/// Asking the sync server for the next number in a list (a company's quotes, invoices or credit notes), so two PCs or
/// a PC and the phone never give out the same one. <see cref="List"/> is a locked name for the list, so the server
/// doesn't learn prefixes or what is billed; <see cref="For"/> is the document's id, so asking again (an answer lost
/// on the way) hands back the same number instead of using up another. <see cref="AtLeast"/> is the lowest number the
/// asking PC may be given: one past the highest it already knows of, in Xero or here, or the start set in Settings.
/// </summary>
public sealed record NumberRequest(string? List, string? For, long AtLeast);

public sealed record NumberReply(long Value);

public static class NumberLimits
{
    /// <summary>The largest number handed out: twelve digits, more than any business numbers its invoices to.</summary>
    public const long Highest = 999_999_999_999;

    /// <summary>A list name and document id the server takes: the same as a record's id.</summary>
    public static bool NameIsFine(string? name) => SyncLimits.IdIsFine(name);

    public static bool AtLeastIsFine(long atLeast) => atLeast is >= 1 and <= Highest;
}

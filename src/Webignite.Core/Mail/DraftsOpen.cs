namespace Webignite.Core.Mail;

/// <summary>A draft open in a mail being written on this PC, and since when.</summary>
public sealed record DraftOpen(string AccountId, uint Uid, DateTimeOffset Since);

/// <summary>
/// The drafts open in a mail being written (setting <c>mail-drafts-open</c>), so Claude or ChatGPT saving the same
/// mail again leaves the one being worked on alone and saves theirs beside it. An entry older than half a day is
/// taken as left behind by an app that closed without tidying up.
/// </summary>
public static class DraftsOpen
{
    public const string SettingName = "mail-drafts-open";

    public static readonly TimeSpan Stale = TimeSpan.FromHours(12);

    public static IReadOnlyList<DraftOpen> With(IEnumerable<DraftOpen> open, DraftOpen draft, DateTimeOffset now) =>
        [.. Fresh(Without(open, draft.AccountId, draft.Uid), now), draft];

    public static IReadOnlyList<DraftOpen> Without(IEnumerable<DraftOpen> open, string accountId, uint uid) =>
        [.. open.Where(d => d.AccountId != accountId || d.Uid != uid)];

    public static IReadOnlyList<DraftOpen> Fresh(IEnumerable<DraftOpen> open, DateTimeOffset now) =>
        [.. open.Where(d => now - d.Since < Stale)];

    /// <summary>Whether this draft is open in a mail being written now.</summary>
    public static bool IsOpen(IEnumerable<DraftOpen> open, string accountId, uint uid, DateTimeOffset now) =>
        Fresh(open, now).Any(d => d.AccountId == accountId && d.Uid == uid);
}

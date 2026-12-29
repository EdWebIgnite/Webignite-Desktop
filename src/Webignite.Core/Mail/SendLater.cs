using System.Globalization;

namespace Webignite.Core.Mail;

/// <summary>
/// A mail set to go at a later time. It waits as a draft in the mailbox's Drafts folder, so nothing is lost if
/// the PC is off, and Webignite sends it at the next mail check once the time has come.
/// </summary>
public sealed record ScheduledSend
{
    public required string Id { get; init; }
    public required string AccountId { get; init; }

    /// <summary>The draft's number in the Drafts folder.</summary>
    public required uint DraftUid { get; init; }

    /// <summary>
    /// The draft's Message-ID when it was set, so a different mail found at that number (the server numbered the
    /// folder afresh) is never sent in its place. Empty on sends set before this was kept.
    /// </summary>
    public string MessageId { get; init; } = "";

    public required DateTimeOffset SendAt { get; init; }
    public string To { get; init; } = "";
    public string Subject { get; init; } = "";

    /// <summary>"Nudge me if no reply" was ticked: once it has gone, the mail waits for a reply.</summary>
    public bool Nudge { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

public sealed record SendLaterSettings
{
    public IReadOnlyList<ScheduledSend> Scheduled { get; init; } = [];
}

/// <summary>
/// A copy of a mail kept on this PC from Send until it has gone (or is back in the editor), so one waiting out the Undo
/// seconds isn't lost when the app or the PC stops. Found at the next start, it is put in Drafts.
/// </summary>
public sealed record MailOnItsWay
{
    /// <summary>The setting the copies are kept in on this PC.</summary>
    public const string SettingName = "mail-on-its-way";

    public required string Id { get; init; }
    public required string AccountId { get; init; }
    public string To { get; init; } = "";
    public string Subject { get; init; } = "";

    /// <summary>The whole mail as it would have gone.</summary>
    public required byte[] Mime { get; init; }
}

public static class SendLater
{
    /// <summary>How long after Send a mail can still be taken back.</summary>
    public const int UndoSeconds = 10;

    /// <summary>The quick times to send at: the same ones snooze offers.</summary>
    public static IReadOnlyList<(string Label, DateTimeOffset When)> Choices(DateTimeOffset now, TimeZoneInfo? zone = null) => Snooze.Choices(now, zone);

    /// <summary>Mail whose time to go has come, oldest first.</summary>
    public static IReadOnlyList<ScheduledSend> Due(IEnumerable<ScheduledSend> scheduled, DateTimeOffset now) =>
        scheduled.Where(s => s.SendAt <= now).OrderBy(s => s.SendAt).ToList();

    /// <summary>The send set for a draft, if any.</summary>
    public static ScheduledSend? For(IEnumerable<ScheduledSend> scheduled, string accountId, uint draftUid) =>
        scheduled.FirstOrDefault(s => s.AccountId == accountId && s.DraftUid == draftUid);

    /// <summary>Whether the draft found at the set number is the mail that was set to go.</summary>
    public static bool IsSame(ScheduledSend item, string? messageId) =>
        item.MessageId.Length == 0 || string.Equals(item.MessageId, messageId, StringComparison.Ordinal);

    /// <summary>"today at 15:00", "tomorrow at 08:00" or "Mon 9 Nov at 08:00".</summary>
    public static string When(DateTimeOffset when, DateTimeOffset now) =>
        when.Date == now.Date ? $"today at {when.ToString("HH:mm", CultureInfo.InvariantCulture)}"
        : when.Date == now.Date.AddDays(1) ? $"tomorrow at {when.ToString("HH:mm", CultureInfo.InvariantCulture)}"
        : $"{when.ToString("ddd d MMM", CultureInfo.InvariantCulture)} at {when.ToString("HH:mm", CultureInfo.InvariantCulture)}";

    /// <summary>"Sending to Thandi in 7 seconds." while Undo is still possible.</summary>
    public static string Countdown(string to, int seconds) =>
        $"Sending to {to} in {seconds} second{(seconds == 1 ? "" : "s")}.";
}

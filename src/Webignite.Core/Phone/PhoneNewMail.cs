using System.Globalization;
using Webignite.Core.Mail;

namespace Webignite.Core.Phone;

/// <summary>A mail the phone tells about: where it is (mailbox, folder and number there), who it's from and its subject.</summary>
public sealed record ArrivedMail(string AccountId, string Mailbox, string Folder, uint Uid, string From, string Subject);

/// <summary>What tapping the notification opens: one mail, or a folder's list when <see cref="Uid"/> is null.</summary>
public sealed record MailTarget(string AccountId, string Folder, uint? Uid);

/// <summary>What the phone's new mail notification says.</summary>
public sealed record NewMailNote(string Title, string Text, IReadOnlyList<string> Lines);

/// <summary>
/// Ignis on the phone looks for new mail in each mailbox's inbox about every 15 minutes, while the app is closed too,
/// and tells about mail that is unread and newer than the last it told about.
/// </summary>
public static class PhoneNewMail
{
    /// <summary>How often it looks. Fifteen minutes is the shortest Android allows for work done in the background.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    /// <summary>At most this many mails are listed in the notification; the rest are counted.</summary>
    public const int Listed = 5;

    /// <summary>
    /// The inbox mail to tell about: unread and newer than <paramref name="lastTold"/>, newest first. The first look at
    /// a mailbox (nothing told yet) tells about nothing, so adding a mailbox doesn't announce everything already in it.
    /// </summary>
    public static IReadOnlyList<MailSummary> ToTell(IEnumerable<MailSummary> inbox, uint? lastTold) =>
        lastTold is not { } told ? [] : [.. inbox.Where(m => !m.Seen && m.Uid > told).OrderByDescending(m => m.Uid)];

    /// <summary>The newest mail the inbox has, to remember as told; what was remembered before when it has none.</summary>
    public static uint? Told(IEnumerable<MailSummary> inbox, uint? lastTold)
    {
        var newest = inbox.Select(m => (uint?)m.Uid).DefaultIfEmpty(null).Max();
        return newest is { } n && (lastTold is not { } t || n > t) ? n : lastTold;
    }

    /// <summary>
    /// What the notification says while an earlier one is still up: the new mail first, then what that one told about
    /// that hasn't been read since, so a second one doesn't lose the first.
    /// </summary>
    public static IReadOnlyList<ArrivedMail> With(IReadOnlyList<ArrivedMail> found, IEnumerable<ArrivedMail> earlier, Func<ArrivedMail, bool> stillUnread) =>
        [.. found, .. earlier.Where(e => !found.Any(f => f.AccountId == e.AccountId && f.Folder == e.Folder && f.Uid == e.Uid) && stillUnread(e))];

    /// <summary>
    /// What tapping the notification opens: the mail itself when there's one, the inbox when they all came to one
    /// mailbox, and otherwise the inbox of the mailbox with the newest.
    /// </summary>
    public static MailTarget Opens(IReadOnlyList<ArrivedMail> mail)
    {
        ArgumentNullException.ThrowIfNull(mail);
        if (mail.Count == 0)
            throw new ArgumentException("There's no new mail to open.", nameof(mail));
        var first = mail[0];
        return mail.Count == 1 ? new MailTarget(first.AccountId, first.Folder, first.Uid) : new MailTarget(first.AccountId, first.Folder, null);
    }

    /// <summary>One mail: the sender over the subject. Several: how many over who sent them, and a line for each.</summary>
    public static NewMailNote Say(IReadOnlyList<ArrivedMail> mail)
    {
        ArgumentNullException.ThrowIfNull(mail);
        if (mail.Count == 0)
            throw new ArgumentException("There's no new mail to tell about.", nameof(mail));
        static string Subject(ArrivedMail m) => string.IsNullOrWhiteSpace(m.Subject) ? "(no subject)" : m.Subject.Trim();
        static string From(ArrivedMail m) => string.IsNullOrWhiteSpace(m.From) ? "Someone" : m.From.Trim();
        if (mail.Count == 1)
            return new NewMailNote(From(mail[0]), Subject(mail[0]), []);
        var lines = mail.Take(Listed).Select(m => From(m) + ": " + Subject(m)).ToList();
        if (mail.Count > Listed)
            lines.Add(string.Format(CultureInfo.CurrentCulture, "and {0} more", mail.Count - Listed));
        var senders = mail.Select(From).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var text = senders.Count <= 3 ? string.Join(", ", senders) : string.Join(", ", senders.Take(3)) + " and others";
        return new NewMailNote(string.Format(CultureInfo.CurrentCulture, "{0} new mails", mail.Count), text, lines);
    }
}

using System.Globalization;

namespace Webignite.Core.Phone;

/// <summary>When Ignis on the phone locks itself again.</summary>
public static class PhoneLock
{
    /// <summary>How long the app may be out of sight before it asks for the fingerprint or PIN again.</summary>
    public static readonly TimeSpan Away = TimeSpan.FromMinutes(5);

    public static bool LocksAgain(DateTimeOffset wentAway, DateTimeOffset cameBack) => cameBack - wentAway >= Away;
}

/// <summary>How the phone's mail list shows when a mail came, in the phone's own region.</summary>
public static class PhoneDates
{
    /// <summary>The time for today, the day and time this week, the date this year, and the full date before that.</summary>
    public static string ForList(DateTimeOffset date, DateTimeOffset now, TimeZoneInfo zone, CultureInfo culture)
    {
        var local = TimeZoneInfo.ConvertTime(date, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var time = local.ToString(culture.DateTimeFormat.ShortTimePattern, culture);
        if (local.Date == today)
            return time;
        if (local.Date > today.AddDays(-7) && local.Date < today)
            return local.ToString("ddd", culture) + " " + time;
        if (local.Year == today.Year)
            return local.ToString("d MMM", culture);
        return local.ToString("d MMM yyyy", culture);
    }
}

/// <summary>Mail being written on the phone, as typed: compared with how it started, to know whether closing it loses anything.</summary>
public sealed record WrittenMail(string To, string Cc, string Bcc, string Subject, string Body, int Files);

/// <summary>Writing mail on the phone: what a new mail starts with, and whether anything worth keeping was typed.</summary>
public static class PhoneWriting
{
    /// <summary>How long a sent mail waits, with Undo on the screen, before it really goes.</summary>
    public static readonly TimeSpan UndoFor = TimeSpan.FromSeconds(5);

    /// <summary>A new mail's text: two empty lines to type in, then the mailbox's signature, as on the PC.</summary>
    public static string Starting(string? signature) =>
        string.IsNullOrWhiteSpace(signature) ? "" : "\n\n" + signature.Replace("\r", "", StringComparison.Ordinal).Trim();

    /// <summary>Whether anything was typed, added or taken away since the mail opened; spaces and line ends don't count.</summary>
    public static bool Changed(WrittenMail start, WrittenMail now) =>
        start.Files != now.Files
        || !Same(start.To, now.To) || !Same(start.Cc, now.Cc) || !Same(start.Bcc, now.Bcc)
        || !Same(start.Subject, now.Subject) || !Same(start.Body, now.Body);

    private static bool Same(string a, string b) =>
        string.Equals(a.Replace("\r", "", StringComparison.Ordinal).Trim().TrimEnd(',', ';').Trim(),
            b.Replace("\r", "", StringComparison.Ordinal).Trim().TrimEnd(',', ';').Trim(), StringComparison.Ordinal);
}

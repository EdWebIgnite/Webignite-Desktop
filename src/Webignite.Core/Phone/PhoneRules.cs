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
    /// <summary>
    /// Whether the phone's region tells the time on a 24-hour clock ("14:00") rather than with am and pm ("2:00 PM"),
    /// from how it writes a short time. A time picker shows the same clock as the times in the lists.
    /// </summary>
    public static bool Is24Hour(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        // What stands between quotes in the pattern is words, not the hour.
        var quoted = false;
        foreach (var c in culture.DateTimeFormat.ShortTimePattern)
        {
            if (c == '\'')
                quoted = !quoted;
            else if (!quoted && c == 'H')
                return true;
            else if (!quoted && c == 'h')
                return false;
        }
        return true;
    }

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

/// <summary>What the phone's dialler is handed for a number as people write one.</summary>
public static class PhoneCalls
{
    /// <summary>
    /// The number to ring: its digits, with a leading + kept. A "(0)" after a country code is left out, as it is only
    /// dialled from inside the country ("+27 (0)82 555 1234" is +27825551234). It stops at an extension or a second
    /// number ("x12", "ext 12", "/ 082 ..."), which would otherwise be run on to the first. Null when there's no number.
    /// </summary>
    public static string? Dial(string? written)
    {
        var text = written ?? "";
        var at = 0;
        while (at < text.Length && !char.IsAsciiDigit(text[at]) && text[at] != '+')
            at++;
        var number = new System.Text.StringBuilder();
        for (; at < text.Length; at++)
        {
            var c = text[at];
            if (char.IsAsciiDigit(c))
                number.Append(c);
            else if (c == '+' && number.Length == 0)
                number.Append(c);
            else if (c == '(' && number.Length > 1 && number[0] == '+' && text.AsSpan(at).StartsWith("(0)", StringComparison.Ordinal))
                at += 2;
            else if (c is not (' ' or '\u00a0' or '-' or '.' or '(' or ')'))
                break;
        }
        return number.Length >= 3 && number.ToString().Any(char.IsAsciiDigit) ? number.ToString() : null;
    }
}

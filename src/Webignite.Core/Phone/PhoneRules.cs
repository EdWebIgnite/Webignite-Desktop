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

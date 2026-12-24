namespace Webignite.Core.Calendar;

/// <summary>
/// Public holidays by the zone the diaries are kept in, so Find a time doesn't offer Good Friday: South Africa for
/// Johannesburg, and England for London. Any other zone has none here, and its days are all offered. Worked out from the
/// rules, so a day declared for one year only (an election) isn't known.
/// </summary>
public static class PublicHolidays
{
    /// <summary>The holiday a day is, by name; null when it is an ordinary day, or the zone's holidays aren't known.</summary>
    public static string? On(DateOnly day, string zone) => TimeZones.Iana(zone) switch
    {
        "Africa/Johannesburg" => SouthAfrica(day),
        "Europe/London" => England(day),
        _ => null,
    };

    private static string? SouthAfrica(DateOnly day)
    {
        if (Named(day) is { } name)
            return name;
        // One that falls on a Sunday is kept on the Monday after.
        return day.DayOfWeek == DayOfWeek.Monday && Fixed(day.AddDays(-1)) is { } sunday ? sunday + " (kept on the Monday)" : null;

        static string? Named(DateOnly day)
        {
            var easter = Easter(day.Year);
            return day == easter.AddDays(-2) ? "Good Friday" : day == easter.AddDays(1) ? "Family Day" : Fixed(day);
        }

        static string? Fixed(DateOnly day) => (day.Month, day.Day) switch
        {
            (1, 1) => "New Year's Day",
            (3, 21) => "Human Rights Day",
            (4, 27) => "Freedom Day",
            (5, 1) => "Workers' Day",
            (6, 16) => "Youth Day",
            (8, 9) => "National Women's Day",
            (9, 24) => "Heritage Day",
            (12, 16) => "Day of Reconciliation",
            (12, 25) => "Christmas Day",
            (12, 26) => "Day of Goodwill",
            _ => null,
        };
    }

    private static string? England(DateOnly day)
    {
        var easter = Easter(day.Year);
        if (day == easter.AddDays(-2))
            return "Good Friday";
        if (day == easter.AddDays(1))
            return "Easter Monday";
        if (day.DayOfWeek == DayOfWeek.Monday)
        {
            if (day is { Month: 5, Day: <= 7 })
                return "Early May bank holiday";
            if (day is { Month: 5, Day: >= 25 })
                return "Spring bank holiday";
            if (day is { Month: 8, Day: >= 25 })
                return "Summer bank holiday";
        }
        if (day == Weekday(new DateOnly(day.Year, 1, 1)))
            return "New Year's Day";
        // Christmas Day and Boxing Day each move off a weekend, to the first weekdays the other hasn't taken.
        var christmas = Weekday(new DateOnly(day.Year, 12, 25));
        var boxing = Weekday(new DateOnly(day.Year, 12, 26));
        if (boxing == christmas)
            boxing = boxing.AddDays(1);
        return day == new DateOnly(day.Year, 12, 25) || day == christmas ? "Christmas Day"
            : day == new DateOnly(day.Year, 12, 26) || day == boxing ? "Boxing Day" : null;

        static DateOnly Weekday(DateOnly day) => day.DayOfWeek switch
        {
            DayOfWeek.Saturday => day.AddDays(2),
            DayOfWeek.Sunday => day.AddDays(1),
            _ => day,
        };
    }

    /// <summary>Easter Sunday, in the calendar both countries go by.</summary>
    public static DateOnly Easter(int year)
    {
        var a = year % 19;
        var (b, c) = (year / 100, year % 100);
        var h = (19 * a + b - b / 4 - (b - (b + 8) / 25 + 1) / 3 + 15) % 30;
        var l = (32 + 2 * (b % 4) + 2 * (c / 4) - h - c % 4) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var n = h + l - 7 * m + 114;
        return new DateOnly(year, n / 31, n % 31 + 1);
    }
}

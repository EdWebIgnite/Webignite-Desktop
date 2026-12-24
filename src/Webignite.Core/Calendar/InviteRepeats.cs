using System.Globalization;

namespace Webignite.Core.Calendar;

/// <summary>
/// The days a repeating invite falls on, from its RRULE: every so many days, weeks (on named days) or months (the same
/// date, or a day like the second Tuesday). The calendar here has no repeating entries, so each day becomes its own. A
/// rule not understood gives the first day only, and is said to be so.
/// </summary>
public static class InviteRepeats
{
    /// <summary>How far ahead a repeating invite is added.</summary>
    public const int MonthsAhead = 6;

    private static readonly string[] DayCodes = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];

    /// <summary>The days from the first on, up to six months ahead of it or of today, whichever is later. Null when the rule isn't understood.</summary>
    public static IReadOnlyList<DateOnly>? Days(string rule, DateOnly first, IReadOnlyCollection<DateOnly> leftOut, DateOnly today)
    {
        var parts = rule.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim().ToUpperInvariant());
        if (!parts.TryGetValue("FREQ", out var frequency) || parts.ContainsKey("BYSETPOS") || parts.ContainsKey("BYMONTH"))
            return null;
        var every = parts.TryGetValue("INTERVAL", out var i) && int.TryParse(i, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 1;
        var most = parts.TryGetValue("COUNT", out var c) && int.TryParse(c, NumberStyles.None, CultureInfo.InvariantCulture, out var k) ? k : int.MaxValue;
        var last = (first > today ? first : today).AddMonths(MonthsAhead);
        if (parts.TryGetValue("UNTIL", out var until) && until.Length >= 8
            && DateOnly.TryParseExact(until[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var stops) && stops < last)
            last = stops;
        var by = parts.TryGetValue("BYDAY", out var said) ? said.Split(',', StringSplitOptions.RemoveEmptyEntries) : [];
        var all = frequency switch
        {
            "DAILY" when by.Length == 0 => Step(0, x => first.AddDays(x * every)),
            "WEEKLY" => Weekly(first, every, by),
            "MONTHLY" when by.Length == 0 && !parts.ContainsKey("BYMONTHDAY") => Monthly(first, every, m => m.AddDays(first.Day - 1).Month == m.Month ? m.AddDays(first.Day - 1) : null),
            "MONTHLY" when by is [var one] && Nth(one) is var (which, day) => Monthly(first, every, m => NthOf(m, which, day)),
            _ => null,
        };
        return all is null ? null : [.. all.TakeWhile(d => d <= last).Take(most).Where(d => !leftOut.Contains(d))];
    }

    private static IEnumerable<DateOnly> Step(int from, Func<int, DateOnly> at)
    {
        for (var x = from; ; x++)
            yield return at(x);
    }

    private static IEnumerable<DateOnly>? Weekly(DateOnly first, int every, string[] by)
    {
        var days = by.Length == 0 ? [(int)first.DayOfWeek] : by.Select(b => Array.IndexOf(DayCodes, b)).ToList();
        if (days.Contains(-1))
            return null;
        // Weeks run from Monday, as the rule does unless it says otherwise.
        var monday = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
        return Step(0, w => monday.AddDays(w * 7 * every)).SelectMany(week => days.Select(d => (d + 6) % 7).Order().Select(week.AddDays)).Where(d => d >= first);
    }

    private static IEnumerable<DateOnly> Monthly(DateOnly first, int every, Func<DateOnly, DateOnly?> dayIn) =>
        Step(0, m => Dates.MonthStart(first).AddMonths(m * every)).Select(dayIn).OfType<DateOnly>().Where(d => d >= first);

    // "2TU" is the second Tuesday, "-1FR" the last Friday.
    private static (int Which, DayOfWeek Day)? Nth(string text) =>
        text.Length > 2 && Array.IndexOf(DayCodes, text[^2..]) is >= 0 and var day
        && int.TryParse(text[..^2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var which) && which is -1 or (>= 1 and <= 4)
            ? (which, (DayOfWeek)day) : null;

    private static DateOnly? NthOf(DateOnly month, int which, DayOfWeek day)
    {
        if (which < 0)
        {
            var end = month.AddMonths(1).AddDays(-1);
            return end.AddDays(-(((int)end.DayOfWeek - (int)day + 7) % 7));
        }
        return month.AddDays((((int)day - (int)month.DayOfWeek + 7) % 7) + 7 * (which - 1));
    }
}

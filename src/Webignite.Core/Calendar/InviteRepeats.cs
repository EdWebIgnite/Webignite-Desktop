using System.Globalization;

namespace Webignite.Core.Calendar;

/// <summary>
/// The days a repeating invite falls on, from its RRULE: every so many days, weeks, months or years, on named days
/// ("every weekday"), dates ("the 4th") or a day like the second Tuesday, however Outlook or Google writes it. The
/// calendar here has no repeating entries, so each day becomes its own. A rule not understood gives the first day only,
/// and is said to be so.
/// </summary>
public static class InviteRepeats
{
    /// <summary>How far ahead a repeating invite is added, and one that comes once a year.</summary>
    public const int MonthsAhead = 6, MonthsAheadYearly = 24;

    private static readonly string[] DayCodes = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];

    // What else a rule can say that isn't read here (the 100th day of the year, week 20, every two hours).
    private static readonly string[] NotRead = ["BYYEARDAY", "BYWEEKNO", "BYHOUR", "BYMINUTE", "BYSECOND"];

    /// <summary>How many months ahead this rule's days are added.</summary>
    public static int Ahead(string rule) => Parts(rule).GetValueOrDefault("FREQ") == "YEARLY" ? MonthsAheadYearly : MonthsAhead;

    /// <summary>The same for a meeting's rules as Google gives them ("RRULE:FREQ=YEARLY", with its left out dates beside it).</summary>
    public static int Ahead(System.Text.Json.Nodes.JsonArray rules) =>
        rules.Select(r => (string?)r).FirstOrDefault(r => r?.StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase) == true) is { } rule ? Ahead(rule[6..]) : MonthsAhead;

    /// <summary>The days from the first on, as far ahead of it or of today, whichever is later, as such a rule is added. Null when the rule isn't understood.</summary>
    public static IReadOnlyList<DateOnly>? Days(string rule, DateOnly first, IReadOnlyCollection<DateOnly> leftOut, DateOnly today)
    {
        var parts = Parts(rule);
        if (!parts.TryGetValue("FREQ", out var frequency) || NotRead.Any(parts.ContainsKey))
            return null;
        var every = parts.TryGetValue("INTERVAL", out var i) && int.TryParse(i, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 1;
        var most = parts.TryGetValue("COUNT", out var c) && int.TryParse(c, NumberStyles.None, CultureInfo.InvariantCulture, out var k) ? k : int.MaxValue;
        var last = (first > today ? first : today).AddMonths(Ahead(rule));
        if (parts.TryGetValue("UNTIL", out var until) && until.Length >= 8
            && DateOnly.TryParseExact(until[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var stops) && stops < last)
            last = stops;
        if (Numbers(parts, "BYMONTH", 1, 12) is not { } months || Numbers(parts, "BYMONTHDAY", -31, 31) is not { } dates || Numbers(parts, "BYSETPOS", -366, 366) is not { } places
            || Named(parts) is not { } named)
            return null;
        var weekStart = parts.TryGetValue("WKST", out var begins) && Array.IndexOf(DayCodes, begins) is var w and >= 0 ? w : 1;
        var found = new List<DateOnly>();
        // One round of the rule at a time (a day, a week, a month, a year), so one that never falls on a day still ends.
        for (var round = 0; found.Count < most; round++)
        {
            DateOnly starts;
            IEnumerable<DateOnly> on;
            switch (frequency)
            {
                case "DAILY" when named.All(d => d.Which == 0) && places.Count == 0:
                    starts = first.AddDays(round * every);
                    on = Fits(starts, months, dates, named) ? [starts] : [];
                    break;
                case "WEEKLY" when named.All(d => d.Which == 0) && places.Count == 0 && dates.Count == 0:
                    starts = first.AddDays(-(((int)first.DayOfWeek - weekStart + 7) % 7) + round * 7 * every);
                    on = Enumerable.Range(0, 7).Select(starts.AddDays)
                        .Where(d => (months.Count == 0 || months.Contains(d.Month)) && (named.Count == 0 ? d.DayOfWeek == first.DayOfWeek : named.Any(x => x.Day == d.DayOfWeek)));
                    break;
                case "MONTHLY":
                    starts = Dates.MonthStart(first).AddMonths(round * every);
                    on = months.Count == 0 || months.Contains(starts.Month) ? Placed(InMonth(starts, first, dates, named), places) : [];
                    break;
                // "The second Tuesday" of a whole year, with no month said, isn't something a calendar offers.
                case "YEARLY" when months.Count > 0 || named.Count == 0:
                    starts = new DateOnly(first.Year, 1, 1).AddYears(round * every);
                    var year = starts;
                    on = Placed([.. (months.Count > 0 ? months : dates.Count > 0 ? Enumerable.Range(1, 12) : [first.Month]).Order().SelectMany(m => InMonth(year.AddMonths(m - 1), first, dates, named))], places);
                    break;
                default:
                    return null;
            }
            if (starts > last)
                break;
            found.AddRange(on.Where(d => d >= first && d <= last));
        }
        return [.. found.Take(most).Where(d => !leftOut.Contains(d))];
    }

    private static Dictionary<string, string> Parts(string rule) =>
        rule.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim().ToUpperInvariant());

    // "4" or "1,15,-1"; none when the rule doesn't say, null when it can't be read.
    private static List<int>? Numbers(Dictionary<string, string> parts, string name, int least, int greatest)
    {
        var numbers = new List<int>();
        foreach (var text in parts.TryGetValue(name, out var said) ? said.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [])
        {
            if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) || number == 0 || number < least || number > greatest)
                return null;
            numbers.Add(number);
        }
        return numbers;
    }

    // "MO" is every Monday (0), "2TU" the second Tuesday, "-1FR" the last Friday.
    private static List<(int Which, DayOfWeek Day)>? Named(Dictionary<string, string> parts)
    {
        var days = new List<(int, DayOfWeek)>();
        foreach (var text in parts.TryGetValue("BYDAY", out var said) ? said.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [])
        {
            var which = 0;
            if (text.Length < 2 || Array.IndexOf(DayCodes, text[^2..]) is not (>= 0 and var day)
                || (text.Length > 2 && (!int.TryParse(text[..^2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out which) || which is 0 or < -5 or > 5)))
                return null;
            days.Add((which, (DayOfWeek)day));
        }
        return days;
    }

    private static bool Fits(DateOnly day, List<int> months, List<int> dates, List<(int Which, DayOfWeek Day)> named) =>
        (months.Count == 0 || months.Contains(day.Month)) && (dates.Count == 0 || OnDate(day, dates)) && (named.Count == 0 || named.Any(d => d.Day == day.DayOfWeek));

    private static bool OnDate(DateOnly day, List<int> dates) => dates.Contains(day.Day) || dates.Contains(day.Day - DateTime.DaysInMonth(day.Year, day.Month) - 1);

    // The days of one month the rule names, in order: its dates, its weekdays, or both at once ("Friday the 13th").
    private static List<DateOnly> InMonth(DateOnly month, DateOnly first, List<int> dates, List<(int Which, DayOfWeek Day)> named)
    {
        var length = DateTime.DaysInMonth(month.Year, month.Month);
        bool IsNamed(DateOnly day) => named.Any(d => d.Day == day.DayOfWeek
            && (d.Which == 0 || (d.Which > 0 ? (day.Day - 1) / 7 + 1 == d.Which : (length - day.Day) / 7 + 1 == -d.Which)));
        return [.. Enumerable.Range(0, length).Select(month.AddDays)
            .Where(d => dates.Count == 0 && named.Count == 0 ? d.Day == first.Day : (dates.Count == 0 || OnDate(d, dates)) && (named.Count == 0 || IsNamed(d)))];
    }

    // "The first of these", "the last of these".
    private static IEnumerable<DateOnly> Placed(List<DateOnly> days, List<int> places) =>
        places.Count == 0 ? days : places.Select(p => p > 0 ? p - 1 : days.Count + p).Where(p => p >= 0 && p < days.Count).Distinct().Order().Select(p => days[p]);
}

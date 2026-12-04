using System.Globalization;
using System.Text.RegularExpressions;

namespace Webignite.Core.Tasks;

/// <summary>A due date read from words: the day, and the words it came from, where they are in the text.</summary>
public sealed record DueFound(DateOnly Due, string Phrase, int Index, int Length);

/// <summary>
/// Reads when something is wanted by from the words of a mail or a task: "by Friday", "before the 12th", "by 3 Dec",
/// "end of the month", "tomorrow", "next week", "EOD", "within 2 days". Days are worked out from the day the words
/// were written (a mail's date), not from today. Words are matched in English whatever the PC's region; a date
/// written in figures (3/12) is read in the order the PC writes dates, and only when that order is given. Anything
/// that could mean two days ("next Friday", a date that has just passed) is left alone, so nothing is guessed.
/// </summary>
public static partial class DueFromText
{
    private static readonly string[] Weekdays = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];
    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    /// <summary>
    /// Whether the PC writes the day before the month (3/12 is 3 December), from its short date pattern
    /// ("dd/MM/yyyy" for the UK, "M/d/yyyy" for the US, "yyyy-MM-dd" for ISO, which counts as day after month).
    /// </summary>
    public static bool DayFirst(string shortDatePattern)
    {
        var day = shortDatePattern.IndexOf('d', StringComparison.Ordinal);
        var month = shortDatePattern.IndexOf('M', StringComparison.Ordinal);
        return day >= 0 && month >= 0 && day < month;
    }

    /// <summary>
    /// The due date a mail asks for: the soonest found in its subject and the newest part of its body (quoted
    /// mail left out), counted from the day it was written. Null when it names none.
    /// </summary>
    public static DueFound? FromMail(string? subject, string? body, DateOnly written, bool? dayFirst)
    {
        var found = All(subject, written, dayFirst).Concat(All(Mail.ThreadSummaries.Fresh(body ?? ""), written, dayFirst)).ToList();
        return found.Count == 0 ? null : found.OrderBy(f => f.Due).First();
    }

    /// <summary>The soonest due date the words name, counted from the day they were written; null when none.</summary>
    public static DueFound? Find(string? text, DateOnly written, bool? dayFirst) =>
        All(text, written, dayFirst).OrderBy(f => f.Due).ThenBy(f => f.Index).FirstOrDefault();

    /// <summary>Every due date or date the words name, in the order they come, none before the day written.</summary>
    public static IReadOnlyList<DueFound> All(string? text, DateOnly written, bool? dayFirst)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];
        var found = new List<DueFound>();
        void Add(Match m, DateOnly? due)
        {
            if (due is { } day && day >= written && day <= written.AddYears(2))
                found.Add(new DueFound(day, m.Value.Trim(), m.Index, m.Length));
        }

        foreach (Match m in EndOfDay().Matches(text))
            Add(m, written);
        foreach (Match m in ByToday().Matches(text))
            Add(m, written);
        foreach (Match m in Tomorrow().Matches(text))
            Add(m, m.Groups["cue"].Value.Equals("before", StringComparison.OrdinalIgnoreCase) ? written : written.AddDays(1));
        foreach (Match m in WeekdayCue().Matches(text))
        {
            var cue = m.Groups["cue"].Value.ToLowerInvariant();
            if (cue == "next" || Weekday(m.Groups["day"].Value) is not { } weekday)
                continue; // "next Friday" is this week's to some and next week's to others
            var day = written.AddDays(((int)weekday - (int)written.DayOfWeek + 7) % 7);
            Add(m, cue == "before" ? day.AddDays(-1) : day);
        }
        foreach (Match m in DayOfMonthCue().Matches(text))
        {
            var number = int.Parse(m.Groups["day"].Value, CultureInfo.InvariantCulture);
            var day = NextDayOfMonth(written, number);
            Add(m, day is { } d && m.Groups["cue"].Value.Equals("before", StringComparison.OrdinalIgnoreCase) ? d.AddDays(-1) : day);
        }
        foreach (Match m in DayMonth().Matches(text))
            Add(m, Before(m, Dated(written, m.Groups["day"].Value, m.Groups["month"].Value, m.Groups["year"].Value)));
        foreach (Match m in MonthDay().Matches(text))
            Add(m, Before(m, Dated(written, m.Groups["day"].Value, m.Groups["month"].Value, m.Groups["year"].Value)));
        if (dayFirst is { } first)
            foreach (Match m in Figures().Matches(text))
            {
                var (a, b) = (m.Groups["a"].Value, m.Groups["b"].Value);
                Add(m, Before(m, Numbered(written, first ? a : b, first ? b : a, m.Groups["year"].Value)));
            }
        foreach (Match m in Iso().Matches(text))
            Add(m, Before(m, DateOnly.TryParseExact(m.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso) ? iso : null));
        foreach (Match m in EndOfMonth().Matches(text))
        {
            var month = m.Groups["next"].Success ? written.AddMonths(1) : written;
            Add(m, new DateOnly(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month)));
        }
        foreach (Match m in EndOfWeek().Matches(text))
            Add(m, Friday(written, m.Groups["next"].Success ? 1 : 0));
        foreach (Match m in NextWeek().Matches(text))
            Add(m, Friday(written, 1));
        foreach (Match m in ThisWeek().Matches(text))
            Add(m, written.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? null : Friday(written, 0));
        foreach (Match m in Within().Matches(text))
            Add(m, Ahead(written, m.Groups["count"].Value, m.Groups["unit"].Value));

        // A phrase inside a longer one ("end of the week" in "by the end of the week") counts once, as the longer.
        return [.. found.Where(f => !found.Any(o => o != f && o.Index <= f.Index && o.Index + o.Length >= f.Index + f.Length && o.Length > f.Length))
            .OrderBy(f => f.Index)];
    }

    /// <summary>The words with the phrase taken out, for a task's title: "Send the pack by the 12th" is "Send the pack".</summary>
    public static string Without(string text, DueFound found)
    {
        if (found.Index < 0 || found.Index + found.Length > text.Length)
            return text;
        var left = text[..found.Index] + " " + text[(found.Index + found.Length)..];
        return string.Join(' ', left.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().TrimEnd(',', ';', ':', '-').Trim();
    }

    // "before 3 Dec" is the day before it.
    private static DateOnly? Before(Match m, DateOnly? day) =>
        day is { } d && m.Groups["cue"].Value.Equals("before", StringComparison.OrdinalIgnoreCase) ? d.AddDays(-1) : day;

    private static DayOfWeek? Weekday(string word)
    {
        var lower = word.ToLowerInvariant();
        for (var d = 0; d < 7; d++)
            if (Weekdays[d].StartsWith(lower[..Math.Min(3, lower.Length)], StringComparison.Ordinal))
                return (DayOfWeek)d;
        return null;
    }

    private static int? Month(string word)
    {
        var lower = word.ToLowerInvariant();
        var at = Array.FindIndex(Months, m => lower.StartsWith(m, StringComparison.Ordinal));
        return at >= 0 ? at + 1 : null;
    }

    // The next time the month has that day, this month or next; null when neither does (the 31st in November and December can't both miss).
    private static DateOnly? NextDayOfMonth(DateOnly written, int day)
    {
        if (day is < 1 or > 31)
            return null;
        for (var i = 0; i < 2; i++)
        {
            var month = new DateOnly(written.Year, written.Month, 1).AddMonths(i);
            if (day <= DateTime.DaysInMonth(month.Year, month.Month))
            {
                var date = new DateOnly(month.Year, month.Month, day);
                if (date >= written)
                    return date;
            }
        }
        return null;
    }

    // A day and month (and maybe a year). With no year, this year, or next year once it is well past; one that has
    // only just passed is left alone, as it was most likely a date already gone rather than one a year away.
    private static DateOnly? Dated(DateOnly written, string dayText, string monthText, string yearText)
    {
        if (!int.TryParse(dayText, NumberStyles.None, CultureInfo.InvariantCulture, out var day) || Month(monthText) is not { } month)
            return null;
        return Make(written, day, month, yearText);
    }

    private static DateOnly? Numbered(DateOnly written, string dayText, string monthText, string yearText) =>
        int.TryParse(dayText, NumberStyles.None, CultureInfo.InvariantCulture, out var day)
        && int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out var month) && month is >= 1 and <= 12
            ? Make(written, day, month, yearText) : null;

    private static DateOnly? Make(DateOnly written, int day, int month, string yearText)
    {
        int year;
        if (yearText.Length > 0)
        {
            if (!int.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out year))
                return null;
            if (year < 100)
                year += 2000;
            return day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;
        }
        year = written.Year;
        if (day < 1 || day > DateTime.DaysInMonth(year, month) && !(month == 2 && day == 29))
            return null;
        var date = day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : (DateOnly?)null;
        if (date is { } d && d >= written)
            return d;
        if (date is { } passed && written.DayNumber - passed.DayNumber <= 60)
            return null;
        var next = year + 1;
        return day <= DateTime.DaysInMonth(next, month) ? new DateOnly(next, month, day) : null;
    }

    // The Friday of this week (0) or a later one; at the weekend, "this week" has gone, so it is the coming Friday.
    private static DateOnly Friday(DateOnly written, int weeksOn)
    {
        var monday = written.AddDays(-(((int)written.DayOfWeek + 6) % 7));
        var friday = monday.AddDays(4 + 7 * weeksOn);
        return friday < written ? friday.AddDays(7) : friday;
    }

    private static DateOnly? Ahead(DateOnly written, string countText, string unitText)
    {
        var count = countText.ToLowerInvariant() switch
        {
            "a" or "an" or "one" => 1,
            "two" or "a couple of" => 2,
            "three" => 3,
            "four" => 4,
            "five" => 5,
            "six" => 6,
            "seven" => 7,
            "ten" => 10,
            var n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0,
        };
        if (count is < 1 or > 90)
            return null;
        var unit = unitText.ToLowerInvariant();
        if (unit.StartsWith("hour", StringComparison.Ordinal))
            return written.AddDays((count + 23) / 24);
        if (unit.StartsWith("week", StringComparison.Ordinal))
            return written.AddDays(7 * count);
        if (unit.Contains("working", StringComparison.Ordinal) || unit.Contains("business", StringComparison.Ordinal))
        {
            var day = written;
            for (var left = count; left > 0;)
            {
                day = day.AddDays(1);
                if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                    left--;
            }
            return day;
        }
        return written.AddDays(count);
    }

    private const string Cue = @"(?<cue>by|before|until|till|til|for|due|no later than|not later than)";
    private const string DateCue = @"(?<cue>by|before|until|till|til|for|due|on|no later than|not later than)";
    private const string MonthName = @"(?<month>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)";
    private const string Ordinal = @"(?<day>[0-9]{1,2})(?:st|nd|rd|th)?";

    [GeneratedRegex(@"\b(?:(?:by|before|until|for)\s+)?(?:eod|cob|close of play|close of business|(?:the\s+)?end of (?:the\s+|play\s+)?(?:work(?:ing)?\s+)?day|end of play)\b(?!\s+(?:on|tomorrow|friday|monday|tuesday|wednesday|thursday))", RegexOptions.IgnoreCase)]
    private static partial Regex EndOfDay();

    [GeneratedRegex(@"\b(?:by|before|until|for)\s+(?:today|tonight|this (?:afternoon|evening|morning))\b|\b(?:later\s+)?(?:this afternoon|today if (?:you )?can|tonight)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ByToday();

    [GeneratedRegex(@"\b(?:(?<cue>by|before|until|for)\s+)?(?:tomorrow|tmrw)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Tomorrow();

    [GeneratedRegex(@"\b(?<cue>by|before|until|till|til|for|due|this|next|no later than|not later than)\s+(?:this\s+)?(?<day>monday|mon|tuesday|tues?|wednesday|wed|thursday|thurs?|friday|fri|saturday|sat|sunday|sun)\b(?!\s+week)", RegexOptions.IgnoreCase)]
    private static partial Regex WeekdayCue();

    // "by the 12th"; not "lobby 2nd" or "for the 3rd time".
    [GeneratedRegex(@"\b" + Cue + @"\s+(?:the\s+)?(?<day>[0-9]{1,2})(?:st|nd|rd|th)\b(?!\s+(?:of\s+)?(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec))(?!\s+(?:time|times|floor|year|place|round|attempt|try|reminder|request|week|quarter|term|edition|draft|version|person|party)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex DayOfMonthCue();

    [GeneratedRegex(@"\b" + DateCue + @"\s+(?:(?:mon|tue|wed|thu|fri|sat|sun)[a-z]*,?\s+)?(?:the\s+)?" + Ordinal + @"\s+(?:of\s+)?" + MonthName + @"\b(?:,?\s+(?<year>[0-9]{4}))?", RegexOptions.IgnoreCase)]
    private static partial Regex DayMonth();

    [GeneratedRegex(@"\b" + DateCue + @"\s+(?:(?:mon|tue|wed|thu|fri|sat|sun)[a-z]*,?\s+)?" + MonthName + @"\s+(?:the\s+)?" + Ordinal + @"\b(?:,?\s+(?<year>[0-9]{4}))?", RegexOptions.IgnoreCase)]
    private static partial Regex MonthDay();

    // "by 12/12" or "on 5.1.2027"; not an amount with a unit ("for 1.5 days", "for 2.5 hours", "by 0.5%").
    [GeneratedRegex(@"\b" + DateCue + @"\s+(?<a>[0-9]{1,2})[/.](?<b>[0-9]{1,2})(?:[/.](?<year>[0-9]{4}|[0-9]{2}))?\b(?!\s*(?:%|percent\b|days?\b|hours?\b|hrs?\b|weeks?\b|months?\b|years?\b|minutes?\b|mins?\b|times?\b|x\b))", RegexOptions.IgnoreCase)]
    private static partial Regex Figures();

    [GeneratedRegex(@"\b" + DateCue + @"\s+(?<date>[0-9]{4}-[0-9]{2}-[0-9]{2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex Iso();

    [GeneratedRegex(@"\b(?:(?:by|before|until|for)\s+)?(?:the\s+)?(?:end of (?:the\s+)?(?<next>next\s+)?month|month[- ]end|eom)\b", RegexOptions.IgnoreCase)]
    private static partial Regex EndOfMonth();

    // "by the end of the week", "EOW", "by the weekend"; a weekend with no cue ("a good weekend") is no deadline.
    [GeneratedRegex(@"\b(?:(?:by|before|until|for)\s+)?(?:the\s+)?(?:end of (?:the\s+)?(?<next>next\s+)?(?:working\s+)?week|eow)\b|\b(?:by|before|until|for)\s+(?:the\s+|this\s+)?weekend\b", RegexOptions.IgnoreCase)]
    private static partial Regex EndOfWeek();

    [GeneratedRegex(@"\b(?:(?:by|before|for|during|sometime|some time|early|later)\s+)?next week\b", RegexOptions.IgnoreCase)]
    private static partial Regex NextWeek();

    [GeneratedRegex(@"\b(?:by|before|for|during|sometime|some time|later)\s+this week\b", RegexOptions.IgnoreCase)]
    private static partial Regex ThisWeek();

    [GeneratedRegex(@"\b(?:within|in)\s+(?:the\s+next\s+)?(?<count>[0-9]{1,2}|an?|one|two|three|four|five|six|seven|ten|a couple of)\s+(?<unit>(?:working\s+|business\s+)?days?|weeks?|hours?)(?:'|’)?(?:\s+time)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Within();
}

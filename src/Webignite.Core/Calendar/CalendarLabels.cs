using System.Globalization;

namespace Webignite.Core.Calendar;

/// <summary>
/// The words on the calendar's grid: the weekday names across the top and the number in each day. Names and
/// date order come from the PC's region (the culture given), never typed for one country.
/// </summary>
public static class CalendarLabels
{
    private static readonly DayOfWeek[] MondayFirst =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// <summary>The seven weekday names from Monday, as the grid has them, in capitals: whole ("MONDAY") or short ("MON").</summary>
    public static IReadOnlyList<string> Weekdays(CultureInfo culture, bool full)
    {
        var format = culture.DateTimeFormat;
        return [.. MondayFirst.Select(d => (full ? format.GetDayName(d) : format.GetAbbreviatedDayName(d)).TrimEnd('.').ToUpper(culture))];
    }

    /// <summary>One weekday's name in capitals, whole or short.</summary>
    public static string Weekday(DateOnly date, CultureInfo culture, bool full)
    {
        var format = culture.DateTimeFormat;
        return (full ? format.GetDayName(date.DayOfWeek) : format.GetAbbreviatedDayName(date.DayOfWeek)).TrimEnd('.').ToUpper(culture);
    }

    /// <summary>
    /// The number in a day of the grid: just the day, except on the 1st, which names its month too ("December 1",
    /// or "1 December" where the region writes the day first), so a month that starts mid-grid is easy to see.
    /// </summary>
    public static string Day(DateOnly date, CultureInfo culture) =>
        // Some regions' pattern pads the day ("MMMM dd"); on the grid the 1st reads "December 1", not "December 01".
        date.Day == 1 ? date.ToString(culture.DateTimeFormat.MonthDayPattern.Replace("dd", "d", StringComparison.Ordinal), culture) : date.Day.ToString(culture);

    /// <summary>The month or months a run of days falls in, for the calendar's big title: "November 2026", or "November and December 2026".</summary>
    public static string Months(DateOnly first, DateOnly last, CultureInfo culture)
    {
        if (first.Year == last.Year && first.Month == last.Month)
            return first.ToString("MMMM yyyy", culture);
        return first.Year == last.Year
            ? $"{first.ToString("MMMM", culture)} and {last.ToString("MMMM yyyy", culture)}"
            : $"{first.ToString("MMMM yyyy", culture)} and {last.ToString("MMMM yyyy", culture)}";
    }
}

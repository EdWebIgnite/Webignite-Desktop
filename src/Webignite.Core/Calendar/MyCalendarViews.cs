using System.Globalization;

namespace Webignite.Core.Calendar;

/// <summary>How the phone's calendar is laid out: a month of days, a week across the top, or one day's hours.</summary>
public enum CalendarLook
{
    Month,
    Week,
    Day,
}

/// <summary>A timed entry in one day's hours: the entry and where it sits (<see cref="DayHours.Place"/>).</summary>
public sealed record HourBlock(MyCalendarEntry Entry, HourPlace Place);

/// <summary>
/// The phone's calendar views over my calendar copy (<see cref="MyCalendarCopies"/>): the days a month or week
/// shows, what's on a day, stepping a month, week or day at a time within what the phone has, the heading, and the
/// hours of a day with each entry placed. Weeks start on the phone's own first day.
/// </summary>
public static class MyCalendarViews
{
    /// <summary>The days the phone has: from a month back to two months ahead.</summary>
    public static (DateOnly From, DateOnly To) Covered(DateOnly today) =>
        (today.AddDays(-MyCalendarCopies.DaysBack), today.AddDays(MyCalendarCopies.DaysAhead));

    /// <summary>
    /// For a day the phone doesn't have: "Only 28 November to 27 February comes over to the phone." Null for a day it has.
    /// </summary>
    public static string? Outside(DateOnly day, DateOnly today, CultureInfo culture)
    {
        var (from, to) = Covered(today);
        return day >= from && day <= to ? null
            : "Only " + from.ToString("d MMMM", culture) + " to " + to.ToString("d MMMM", culture) + " comes over to the phone.";
    }

    /// <summary>The whole weeks that cover the month a day falls in, as the month grid shows them.</summary>
    public static IReadOnlyList<DateOnly> MonthDays(DateOnly day, DayOfWeek firstDay)
    {
        var first = Dates.MonthStart(day);
        var start = Dates.WeekStart(first, firstDay);
        var last = first.AddMonths(1).AddDays(-1);
        var end = Dates.WeekStart(last, firstDay).AddDays(6);
        return [.. Enumerable.Range(0, end.DayNumber - start.DayNumber + 1).Select(start.AddDays)];
    }

    /// <summary>The seven days of the week a day falls in.</summary>
    public static IReadOnlyList<DateOnly> WeekDays(DateOnly day, DayOfWeek firstDay)
    {
        var start = Dates.WeekStart(day, firstDay);
        return [.. Enumerable.Range(0, 7).Select(start.AddDays)];
    }

    /// <summary>The short weekday names across the top, from the first day of the week.</summary>
    public static IReadOnlyList<string> WeekdayNames(DayOfWeek firstDay, CultureInfo culture) =>
        [.. Enumerable.Range(0, 7).Select(i => culture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)(((int)firstDay + i) % 7)).TrimEnd('.'))];

    /// <summary>What's on a day: all-day entries first, then by time, then by name.</summary>
    public static IReadOnlyList<MyCalendarEntry> OnDay(IEnumerable<MyCalendarEntry> entries, DateOnly day) =>
        [.. entries.Where(e => e.Date == day).OrderBy(e => e.Start ?? TimeOnly.MinValue).ThenBy(e => e.Start is not null)
            .ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The first and last day a look shows around the picked day.</summary>
    public static (DateOnly First, DateOnly Last) Span(CalendarLook look, DateOnly picked, DayOfWeek firstDay) => look switch
    {
        CalendarLook.Month => (Dates.MonthStart(picked), Dates.MonthStart(picked).AddMonths(1).AddDays(-1)),
        CalendarLook.Week => (Dates.WeekStart(picked, firstDay), Dates.WeekStart(picked, firstDay).AddDays(6)),
        _ => (picked, picked),
    };

    /// <summary>
    /// The day picked after stepping a month, week or day back (-1) or on (+1); null when that would show nothing the
    /// phone has. Stepping a month keeps the day of the month where it can, a week keeps the weekday.
    /// </summary>
    public static DateOnly? Step(CalendarLook look, DateOnly picked, int by, DateOnly today, DayOfWeek firstDay)
    {
        var next = look switch
        {
            CalendarLook.Month => picked.AddMonths(by),
            CalendarLook.Week => picked.AddDays(7 * by),
            _ => picked.AddDays(by),
        };
        var (from, to) = Covered(today);
        var (first, last) = Span(look, next, firstDay);
        if (last < from || first > to)
            return null;
        // Within the span, the picked day itself is kept inside what the phone has.
        return next < from ? from : next > to ? to : next;
    }

    /// <summary>"December 2026" for a month, "14 to 20 December 2026" (or across months) for a week, the day's name for a day.</summary>
    public static string Heading(CalendarLook look, DateOnly picked, DateOnly today, DayOfWeek firstDay, CultureInfo culture)
    {
        switch (look)
        {
            case CalendarLook.Month:
                return picked.ToString("MMMM yyyy", culture);
            case CalendarLook.Week:
                var (first, last) = Span(look, picked, firstDay);
                var end = last.ToString("d MMMM yyyy", culture);
                return first.Month == last.Month ? first.Day.ToString(culture) + " to " + end
                    : first.Year == last.Year ? first.ToString("d MMMM", culture) + " to " + end
                    : first.ToString("d MMM yyyy", culture) + " to " + last.ToString("d MMM yyyy", culture); // short, to fit a phone
            default:
                return MyCalendarCopies.DayName(picked, today, culture);
        }
    }

    /// <summary>
    /// One day's hours: the hours to show (the working day, stretched to whatever falls outside it) and each timed
    /// entry placed, side by side where they share time. All-day entries aren't in it; they go above the hours.
    /// </summary>
    public static (int First, int Last, IReadOnlyList<HourBlock> Blocks) Hours(IReadOnlyList<MyCalendarEntry> day)
    {
        var timed = day.Where(e => e.Start is not null).ToList();
        var places = DayHours.Place([.. timed.Select(e => (e.Start!.Value, e.End))]);
        var (first, last) = DayHours.Shown(places.Select(p => (p.Start, p.End)));
        return (first, last, [.. timed.Select((e, i) => new HourBlock(e, places[i]))]);
    }
}

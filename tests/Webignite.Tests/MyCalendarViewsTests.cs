using System.Globalization;
using Webignite.Core.Calendar;

namespace Webignite.Tests;

/// <summary>The phone's month, week and day views of my calendar (<see cref="MyCalendarViews"/>).</summary>
public class MyCalendarViewsTests
{
    private static readonly DateOnly Today = new(2026, 12, 16); // a Wednesday
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    private static MyCalendarEntry Entry(string title, DateOnly date, int? hour = null, int? endHour = null) => new()
    {
        Id = title, Title = title, Date = date,
        Start = hour is { } h ? new TimeOnly(h, 0) : null, End = endHour is { } e ? new TimeOnly(e, 0) : null,
    };

    [Fact]
    public void A_month_shows_whole_weeks_from_the_phones_first_day()
    {
        var monday = MyCalendarViews.MonthDays(Today, DayOfWeek.Monday);
        Assert.Equal(new DateOnly(2026, 11, 30), monday[0]);
        Assert.Equal(new DateOnly(2027, 1, 3), monday[^1]);
        Assert.Equal(35, monday.Count);

        var sunday = MyCalendarViews.MonthDays(Today, DayOfWeek.Sunday);
        Assert.Equal(new DateOnly(2026, 11, 29), sunday[0]);
        Assert.Equal(DayOfWeek.Saturday, sunday[^1].DayOfWeek);
        Assert.Equal(0, sunday.Count % 7);

        Assert.Equal(["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"], MyCalendarViews.WeekdayNames(DayOfWeek.Monday, Culture));
        Assert.Equal(["Sun", "Mon"], MyCalendarViews.WeekdayNames(DayOfWeek.Sunday, Culture).Take(2));
    }

    [Fact]
    public void A_week_is_the_seven_days_around_the_picked_one()
    {
        var week = MyCalendarViews.WeekDays(Today, DayOfWeek.Monday);
        Assert.Equal(new DateOnly(2026, 12, 14), week[0]);
        Assert.Equal(new DateOnly(2026, 12, 20), week[6]);
        Assert.Equal("14 to 20 December 2026", MyCalendarViews.Heading(CalendarLook.Week, Today, Today, DayOfWeek.Monday, Culture));
        Assert.Equal("28 December 2026 to 3 January 2027", MyCalendarViews.Heading(CalendarLook.Week, new DateOnly(2026, 12, 30), Today, DayOfWeek.Monday, Culture));
        Assert.Equal("30 November to 6 December 2026", MyCalendarViews.Heading(CalendarLook.Week, new DateOnly(2026, 12, 2), Today, DayOfWeek.Monday, Culture));
        Assert.Equal("December 2026", MyCalendarViews.Heading(CalendarLook.Month, Today, Today, DayOfWeek.Monday, Culture));
        Assert.Equal("Today", MyCalendarViews.Heading(CalendarLook.Day, Today, Today, DayOfWeek.Monday, Culture));
    }

    [Fact]
    public void Stepping_stays_within_the_month_back_and_two_months_ahead_the_phone_has()
    {
        Assert.Equal(new DateOnly(2027, 1, 16), MyCalendarViews.Step(CalendarLook.Month, Today, 1, Today, DayOfWeek.Monday));
        Assert.Equal(new DateOnly(2026, 11, 16), MyCalendarViews.Step(CalendarLook.Month, Today, -1, Today, DayOfWeek.Monday));
        // October holds nothing the phone has (it starts on 15 November).
        Assert.Null(MyCalendarViews.Step(CalendarLook.Month, new DateOnly(2026, 11, 16), -1, Today, DayOfWeek.Monday));
        // February is the last month; its picked day is kept inside what came.
        Assert.Equal(new DateOnly(2027, 2, 14), MyCalendarViews.Step(CalendarLook.Month, new DateOnly(2027, 1, 16), 1, Today, DayOfWeek.Monday));
        Assert.Null(MyCalendarViews.Step(CalendarLook.Month, new DateOnly(2027, 2, 14), 1, Today, DayOfWeek.Monday));
        Assert.Equal(Today.AddDays(7), MyCalendarViews.Step(CalendarLook.Week, Today, 1, Today, DayOfWeek.Monday));
        Assert.Equal(Today.AddDays(-1), MyCalendarViews.Step(CalendarLook.Day, Today, -1, Today, DayOfWeek.Monday));
        var (from, to) = MyCalendarViews.Covered(Today);
        Assert.Null(MyCalendarViews.Step(CalendarLook.Day, from, -1, Today, DayOfWeek.Monday));
        Assert.Null(MyCalendarViews.Step(CalendarLook.Day, to, 1, Today, DayOfWeek.Monday));
    }

    [Fact]
    public void A_day_lists_all_day_first_and_its_hours_put_clashes_side_by_side()
    {
        MyCalendarEntry[] entries =
        [
            Entry("Lunch", Today, 13, 14), Entry("Leave", Today), Entry("Call", Today, 9, 10), Entry("Site visit", Today, 9, 11),
            Entry("Late", Today, 19, 20), Entry("Tomorrow", Today.AddDays(1), 9),
        ];
        var day = MyCalendarViews.OnDay(entries, Today);
        Assert.Equal(["Leave", "Call", "Site visit", "Lunch", "Late"], day.Select(e => e.Title));

        var (first, last, blocks) = MyCalendarViews.Hours(day);
        Assert.Equal(8, first);
        Assert.Equal(20, last);
        Assert.Equal(4, blocks.Count);
        Assert.DoesNotContain(blocks, b => b.Entry.Title == "Leave");
        var call = blocks.Single(b => b.Entry.Title == "Call").Place;
        var visit = blocks.Single(b => b.Entry.Title == "Site visit").Place;
        Assert.Equal(2, call.Lanes);
        Assert.NotEqual(call.Lane, visit.Lane);
        Assert.Equal(1, blocks.Single(b => b.Entry.Title == "Lunch").Place.Lanes);
    }
}

using System.Globalization;
using Webignite.Core.Calendar;

namespace Webignite.Tests;

/// <summary>The words on the calendar's grid follow the PC's region: weekday names, and the 1st of a month named.</summary>
public sealed class CalendarLabelsTests
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void Weekdays_start_on_monday_in_capitals_whole_or_short()
    {
        Assert.Equal(["MONDAY", "TUESDAY", "WEDNESDAY", "THURSDAY", "FRIDAY", "SATURDAY", "SUNDAY"], CalendarLabels.Weekdays(Uk, full: true));
        Assert.Equal(["MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN"], CalendarLabels.Weekdays(Uk, full: false));
    }

    [Fact]
    public void Weekday_names_come_from_the_region() =>
        Assert.Equal("LUNDI", CalendarLabels.Weekday(new DateOnly(2026, 11, 30), CultureInfo.GetCultureInfo("fr-FR"), full: true));

    [Fact]
    public void A_day_shows_its_number_and_the_first_names_its_month_in_the_regions_order()
    {
        Assert.Equal("30", CalendarLabels.Day(new DateOnly(2026, 11, 30), Uk));
        Assert.Equal("1 December", CalendarLabels.Day(new DateOnly(2026, 12, 1), Uk));
        Assert.Equal("December 1", CalendarLabels.Day(new DateOnly(2026, 12, 1), Us));
        Assert.Equal("December 1", CalendarLabels.Day(new DateOnly(2026, 12, 1), CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Months_name_the_month_or_both_months_a_week_falls_in()
    {
        Assert.Equal("November 2026", CalendarLabels.Months(new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 8), Uk));
        Assert.Equal("November and December 2026", CalendarLabels.Months(new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 6), Uk));
        Assert.Equal("December 2026 and January 2027", CalendarLabels.Months(new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 3), Uk));
    }
}

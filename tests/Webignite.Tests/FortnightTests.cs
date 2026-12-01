using Webignite.Core.Calendar;

namespace Webignite.Tests;

public sealed class FortnightTests
{
    private static readonly DateOnly Today = new(2026, 11, 25);
    private static readonly DiarySettings Hours = new() { WorkStart = new TimeOnly(11, 0), WorkEnd = new TimeOnly(15, 0) };

    private static AgendaItem Meeting(int day, int hour, int minutes, string title = "Meeting") =>
        new(Today.AddDays(day), AgendaKind.Event, title, new TimeOnly(hour, 0), title) { End = new TimeOnly(hour, 0).AddMinutes(minutes) };

    private static AgendaItem Task(int day, string title = "Task", TimeOnly? at = null) => new(Today.AddDays(day), AgendaKind.ProjectTask, title, at, title);

    [Fact]
    public void Fourteen_days_with_meetings_tasks_and_how_full_each_is()
    {
        var days = Fortnight.Build(Today, [Meeting(0, 11, 60), Meeting(0, 13, 90), Task(0), Task(1)], Hours);

        Assert.Equal(14, days.Count);
        Assert.Equal((2, 2.5, 1, DayLoad.Busy), (days[0].Meetings, days[0].MeetingHours, days[0].TasksDue, days[0].Load));
        Assert.Equal(DayLoad.Light, days[1].Load);
        Assert.Equal("2 meetings, 2.5 h · 1 task due", Fortnight.Summary(days[0]));
        Assert.Equal("Nothing booked", Fortnight.Summary(days[5]));
    }

    [Fact]
    public void A_full_window_or_ten_tasks_is_overloaded_and_a_task_due_in_a_meeting_clashes()
    {
        var full = Fortnight.Build(Today, [Meeting(0, 11, 240)], Hours);
        Assert.Equal(DayLoad.Overloaded, full[0].Load);

        var many = Fortnight.Build(Today, Enumerable.Range(0, 10).Select(i => Task(2, $"T{i}")), Hours);
        Assert.Equal(DayLoad.Overloaded, many[2].Load);

        var clash = Fortnight.Build(Today, [Meeting(3, 14, 60, "Bank call"), Task(3, "Send the forms", new TimeOnly(14, 30)), Meeting(3, 14, 30, "School")], Hours);
        Assert.Contains("Send the forms is due during Bank call", clash[3].Clashes);
        Assert.Contains("2 meetings overlap", clash[3].Clashes);
    }

    [Fact]
    public void Busy_peaks_are_runs_of_busy_days()
    {
        var days = Fortnight.Build(Today, [Meeting(1, 11, 180), Meeting(2, 11, 180), Meeting(5, 11, 240)], Hours);

        Assert.Equal([(Today.AddDays(1), Today.AddDays(2)), (Today.AddDays(5), Today.AddDays(5))], Fortnight.Peaks(days));
    }
}

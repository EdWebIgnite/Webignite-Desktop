using Webignite.Core.Projects;

namespace Webignite.Tests;

public class ProjectTimelineTests
{
    private static readonly DateOnly Today = new(2026, 11, 6); // a Friday

    private static ProjectTask Task(string title, DateOnly? start = null, DateOnly? due = null, string? heading = null, string? parent = null, double order = 0) =>
        new() { Id = title, ProjectId = "p", Title = title, Start = start, Due = due, HeadingId = heading, ParentId = parent, Order = order };

    [Fact]
    public void The_timeline_starts_on_a_monday_a_week_early_and_runs_at_least_six_weeks()
    {
        var (from, days) = ProjectTimeline.Range([], Today);
        Assert.Equal(new DateOnly(2026, 10, 26), from);
        Assert.Equal(DayOfWeek.Monday, from.DayOfWeek);
        Assert.Equal(42, days);

        var (later, longer) = ProjectTimeline.Range([Task("Launch", due: new DateOnly(2027, 2, 1))], Today);
        Assert.Equal(from, later);
        Assert.Equal(new DateOnly(2027, 2, 15), later.AddDays(longer - 1));
    }

    [Fact]
    public void A_bar_runs_from_start_to_due_and_tasks_without_a_date_wait_aside()
    {
        var from = new DateOnly(2026, 11, 2);
        var bar = ProjectTimeline.Bar(Task("Build", start: new DateOnly(2026, 11, 4), due: new DateOnly(2026, 11, 6)), from)!;
        Assert.Equal((2, 3), (bar.Start, bar.Length));
        Assert.Equal((4, 1), (ProjectTimeline.Bar(Task("Call", due: Today), from)!.Start, ProjectTimeline.Bar(Task("Call", due: Today), from)!.Length));
        Assert.Equal(1, ProjectTimeline.Bar(Task("Odd", start: Today.AddDays(3), due: Today), from)!.Length);
        Assert.Null(ProjectTimeline.Bar(Task("Someday"), from));

        var headings = new[] { new Heading { Id = "h1", ProjectId = "p", Name = "Design", Order = 1 }, new Heading { Id = "h2", ProjectId = "p", Name = "Empty", Order = 2 } };
        var tasks = new[] { Task("Brief", due: Today), Task("Wireframes", due: Today, heading: "h1"), Task("Mobile", due: Today, heading: "h1", parent: "Wireframes"), Task("Someday", heading: "h2") };
        Assert.Equal(["No heading", "Design"], ProjectTimeline.Lanes(headings, tasks, from).Select(l => l.Title));
        Assert.Single(ProjectTimeline.Lanes(headings, tasks, from)[1].Bars);
        Assert.Equal(["Someday"], ProjectTimeline.Unscheduled(tasks).Select(t => t.Title));
    }

    [Fact]
    public void Dragging_moves_or_stretches_a_day_at_a_time_and_a_bar_keeps_a_day()
    {
        var task = Task("Build", start: new DateOnly(2026, 11, 4), due: new DateOnly(2026, 11, 6));
        var moved = ProjectTimeline.Shift(task, 3);
        Assert.Equal((new DateOnly(2026, 11, 7), new DateOnly(2026, 11, 9)), (moved.Start!.Value, moved.Due!.Value));

        Assert.Equal(new DateOnly(2026, 11, 10), ProjectTimeline.StretchEnd(task, 4).Due);
        Assert.Equal(new DateOnly(2026, 11, 4), ProjectTimeline.StretchEnd(task, -9).Due);
        Assert.Equal(new DateOnly(2026, 11, 1), ProjectTimeline.StretchStart(task, -3).Start);
        Assert.Null(ProjectTimeline.StretchStart(task, 5).Start);
        Assert.Equal(new DateOnly(2026, 11, 4), ProjectTimeline.StretchEnd(Task("Call", due: new DateOnly(2026, 11, 3)) with { Start = null }, 1).Due);

        var dropped = ProjectTimeline.DueOn(task, new DateOnly(2026, 11, 20));
        Assert.Equal((new DateOnly(2026, 11, 18), new DateOnly(2026, 11, 20)), (dropped.Start!.Value, dropped.Due!.Value));
        Assert.Equal(Today, ProjectTimeline.DueOn(Task("Someday"), Today).Due);
    }

    [Fact]
    public void Stretching_a_one_day_bar_with_no_start_later_grows_it_from_its_day()
    {
        var call = Task("Call", due: new DateOnly(2026, 11, 3));
        var longer = ProjectTimeline.StretchEnd(call, 2);
        Assert.Equal((new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 5)), (longer.Start!.Value, longer.Due!.Value));
        Assert.Equal(3, ProjectTimeline.Bar(longer, new DateOnly(2026, 11, 2))!.Length);
        // Earlier than its one day it can't go: it stays put, with no start.
        var same = ProjectTimeline.StretchEnd(call, -2);
        Assert.Equal((null, new DateOnly(2026, 11, 3)), (same.Start, same.Due!.Value));
    }

    [Fact]
    public void A_task_with_a_start_but_no_due_date_dropped_on_a_day_keeps_its_start_when_it_can()
    {
        var started = Task("Build", start: new DateOnly(2026, 11, 4));
        var dropped = ProjectTimeline.DueOn(started, new DateOnly(2026, 11, 10));
        Assert.Equal((new DateOnly(2026, 11, 4), new DateOnly(2026, 11, 10)), (dropped.Start!.Value, dropped.Due!.Value));
        Assert.Equal(new DateOnly(2026, 11, 4), ProjectTimeline.DueOn(started, new DateOnly(2026, 11, 4)).Start);
        // Dropped before its start, the start can't stay: it's due that day alone.
        var early = ProjectTimeline.DueOn(started, new DateOnly(2026, 11, 2));
        Assert.Equal((null, new DateOnly(2026, 11, 2)), (early.Start, early.Due!.Value));
    }

    [Fact]
    public void The_timeline_starts_on_the_first_day_of_the_week_given()
    {
        Assert.Equal(new DateOnly(2026, 10, 25), ProjectTimeline.Range([], Today, DayOfWeek.Sunday).From);
        Assert.Equal(new DateOnly(2026, 10, 24), ProjectTimeline.Range([], Today, DayOfWeek.Saturday).From);
        Assert.Equal(new DateOnly(2026, 10, 26), ProjectTimeline.Range([], Today, DayOfWeek.Monday).From);
    }

    [Fact]
    public void Zoomed_out_the_columns_are_weeks_then_months_under_months_then_quarters()
    {
        // Twenty months, from a Monday in October.
        var (from, days) = ProjectTimeline.Range([Task("End", due: new DateOnly(2028, 7, 3))], Today, zoom: TimelineZoom.Quarters);
        Assert.Equal(new DateOnly(2026, 10, 26), from);
        Assert.Equal(days, ProjectTimeline.Columns(from, days, TimelineZoom.Weeks).Count);

        var weeks = ProjectTimeline.Columns(from, days, TimelineZoom.Months);
        Assert.All(weeks.SkipLast(1), w => Assert.Equal((DayOfWeek.Monday, 7), (w.From.DayOfWeek, w.Days)));
        Assert.Equal(days, weeks.Sum(w => w.Days));

        var months = ProjectTimeline.Columns(from, days, TimelineZoom.Quarters);
        Assert.Equal((new DateOnly(2026, 11, 1), 30), (months[1].From, months[1].Days));
        Assert.Equal(6, months[0].Days); // what is left of October
        Assert.Equal(months, ProjectTimeline.Heads(from, days, TimelineZoom.Months));
        var quarters = ProjectTimeline.Heads(from, days, TimelineZoom.Quarters);
        Assert.Equal(new DateOnly(2027, 1, 1), quarters[1].From);
        Assert.Equal(days, quarters.Sum(q => q.Days));
    }

    [Fact]
    public void A_short_project_still_fills_the_screen_when_zoomed_out()
    {
        Assert.Equal(42, ProjectTimeline.Range([], Today).Days);
        Assert.Equal(210, ProjectTimeline.Range([], Today, zoom: TimelineZoom.Months).Days);
        Assert.Equal(730, ProjectTimeline.Range([], Today, zoom: TimelineZoom.Quarters).Days);
    }

    [Fact]
    public void A_phase_runs_from_its_first_start_to_its_last_due_date_and_counts_every_task()
    {
        var from = new DateOnly(2026, 11, 2);
        ProjectTask[] tasks =
        [
            Task("Plan", start: new DateOnly(2026, 11, 4), due: new DateOnly(2026, 11, 6), heading: "h1") with { Done = true },
            Task("Agreed", due: new DateOnly(2026, 11, 20), heading: "h1") with { Milestone = true },
            Task("Someday", heading: "h1"), Task("Step", due: new DateOnly(2027, 1, 1), heading: "h1", parent: "Plan"),
            Task("Elsewhere", due: Today, heading: "h2"),
        ];
        var phase = ProjectTimeline.Phase("h1", tasks, from)!;
        Assert.Equal((2, 17, 1, 3), (phase.Start, phase.Length, phase.Done, phase.Total));
        Assert.Equal("1 of 3 done", phase.Count);
        Assert.Equal("Agreed", Assert.Single(phase.Milestones).Task.Title);
        Assert.Equal("Done", ProjectTimeline.Phase("h2", [tasks[4] with { Done = true }], from)!.Count);
        Assert.Null(ProjectTimeline.Phase("h1", [Task("Someday", heading: "h1")], from));
    }

    [Fact]
    public void A_month_is_six_weeks_from_the_weeks_first_day_with_tasks_on_their_due_dates()
    {
        var tasks = new[] { Task("Launch", due: new DateOnly(2026, 11, 30)), Task("Brief", due: new DateOnly(2026, 11, 3), order: 2), Task("Call", due: new DateOnly(2026, 11, 3), order: 1) };
        var month = ProjectCalendar.Month(2026, 11, tasks, DayOfWeek.Monday);
        Assert.Equal(42, month.Count);
        Assert.Equal(new DateOnly(2026, 10, 26), month[0].Day);
        Assert.False(month[0].InMonth);
        Assert.Equal(["Call", "Brief"], month.Single(c => c.Day == new DateOnly(2026, 11, 3)).Tasks.Select(t => t.Title));
        Assert.Equal(new DateOnly(2026, 11, 1), ProjectCalendar.Month(2026, 11, tasks, DayOfWeek.Sunday)[0].Day);
    }
}

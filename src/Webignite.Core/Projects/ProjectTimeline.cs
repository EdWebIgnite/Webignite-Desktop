namespace Webignite.Core.Projects;

/// <summary>A task drawn on the timeline: which day its bar starts on, counted from the timeline's first day, and how many days it spans.</summary>
public sealed record TimelineBar(ProjectTask Task, int Start, int Length);

/// <summary>A heading's dated tasks on the timeline, one row each.</summary>
public sealed record TimelineLane(string Key, string Title, IReadOnlyList<TimelineBar> Bars);

/// <summary>How far the timeline is zoomed out: a column a day, a column a week, or a column a month.</summary>
public enum TimelineZoom { Weeks, Months, Quarters }

/// <summary>A column of the timeline under its heading: the day it starts on, how many days it covers, and what it says.</summary>
public sealed record TimelineColumn(DateOnly From, int Days);

/// <summary>
/// A heading as a phase: one bar from its earliest start to its latest due date, how many of its tasks are done out of
/// them all (undated ones too), and its milestones, which stay in sight while it's folded up.
/// </summary>
public sealed record TimelinePhase(int Start, int Length, int Done, int Total, IReadOnlyList<TimelineBar> Milestones)
{
    /// <summary>"3 of 8 done", or "Done" once they all are.</summary>
    public string Count => Done == Total ? "Done" : $"{Done} of {Total} done";

    /// <summary>How much of the bar is drawn as done, 0 to 1.</summary>
    public double Share => Total == 0 ? 0 : (double)Done / Total;
}

/// <summary>
/// The rules for a project's Timeline tab, as Asana's: each dated task is a bar from its start to its due date, under
/// its heading, and dragging moves or stretches it a day at a time.
/// </summary>
public static class ProjectTimeline
{
    /// <summary>
    /// The days the timeline shows: from the start of the week (Monday, or <paramref name="firstDay"/>, which screens
    /// pass as the PC's) a week before the earliest date (or today), to two weeks past the latest, and never fewer
    /// than six weeks, so there's room to drag.
    /// </summary>
    public static (DateOnly From, int Days) Range(IEnumerable<ProjectTask> tasks, DateOnly today, DayOfWeek firstDay = DayOfWeek.Monday, TimelineZoom zoom = TimelineZoom.Weeks)
    {
        // Only what is drawn counts: a task with a due date, from its start when that comes first. A start on a task
        // with no due date, or dates on subtasks, draw no bar, and would only stretch the days into empty months.
        var dates = tasks.Where(t => t.Deleted is null && t.ParentId is null && t.Due is not null)
            .SelectMany(t => new[] { t.Start is { } start && start <= t.Due ? start : t.Due, t.Due }).OfType<DateOnly>().Append(today).ToList();
        var from = Dates.WeekStart(dates.Min().AddDays(-7), firstDay);
        var to = dates.Max().AddDays(14);
        // Zoomed out, six weeks would be a sliver: a short project gets enough days to fill the screen.
        var least = zoom switch { TimelineZoom.Months => 30 * 7, TimelineZoom.Quarters => 365 * 2, _ => 42 };
        return (from, Math.Max(least, to.DayNumber - from.DayNumber + 1));
    }

    /// <summary>
    /// The timeline's columns: days, weeks from the PC's first day of the week, or months. The first and last are cut
    /// where the timeline starts and ends.
    /// </summary>
    public static IReadOnlyList<TimelineColumn> Columns(DateOnly from, int days, TimelineZoom zoom) => zoom switch
    {
        TimelineZoom.Weeks => [.. Enumerable.Range(0, days).Select(i => new TimelineColumn(from.AddDays(i), 1))],
        // The timeline starts on the week's first day, so every seven days is a week.
        TimelineZoom.Months => Cut(from, days, day => day.AddDays(7)),
        _ => Cut(from, days, day => new DateOnly(day.Year, day.Month, 1).AddMonths(1)),
    };

    /// <summary>The band above the columns: months over days and weeks, and quarters over months.</summary>
    public static IReadOnlyList<TimelineColumn> Heads(DateOnly from, int days, TimelineZoom zoom) => zoom == TimelineZoom.Quarters
        ? Cut(from, days, day => new DateOnly(day.Year, (day.Month - 1) / 3 * 3 + 1, 1).AddMonths(3))
        : Cut(from, days, day => new DateOnly(day.Year, day.Month, 1).AddMonths(1));

    private static List<TimelineColumn> Cut(DateOnly from, int days, Func<DateOnly, DateOnly> next)
    {
        var columns = new List<TimelineColumn>();
        var end = from.AddDays(days);
        for (var day = from; day < end;)
        {
            var until = next(day) is var n && n < end ? n : end;
            columns.Add(new TimelineColumn(day, until.DayNumber - day.DayNumber));
            day = until;
        }
        return columns;
    }

    /// <summary>A heading's phase from its top-level tasks, or null while none of them has a due date.</summary>
    public static TimelinePhase? Phase(string headingId, IEnumerable<ProjectTask> tasks, DateOnly from)
    {
        var mine = tasks.Where(t => t.Deleted is null && t.ParentId is null && t.HeadingId == headingId).ToList();
        var bars = mine.Select(t => Bar(t, from)).OfType<TimelineBar>().ToList();
        if (bars.Count == 0)
            return null;
        var start = bars.Min(b => b.Start);
        return new TimelinePhase(start, bars.Max(b => b.Start + b.Length) - start, mine.Count(t => t.Done), mine.Count,
            [.. bars.Where(b => b.Task.Milestone).OrderBy(b => b.Start + b.Length)]);
    }

    /// <summary>A task's bar, or null when it has no due date. A start after the due date is read as the due date.</summary>
    public static TimelineBar? Bar(ProjectTask task, DateOnly from)
    {
        if (task.Due is not { } due)
            return null;
        var start = task.Start is { } s && s <= due ? s : due;
        return new TimelineBar(task, start.DayNumber - from.DayNumber, due.DayNumber - start.DayNumber + 1);
    }

    /// <summary>The headings in order (the tasks under none first), each with its dated tasks; subtasks aren't drawn.</summary>
    public static IReadOnlyList<TimelineLane> Lanes(IEnumerable<Heading> headings, IEnumerable<ProjectTask> tasks, DateOnly from) =>
        [.. ProjectRules.Sections(headings, tasks.Where(t => t.Deleted is null && t.ParentId is null))
            .Select(s => new TimelineLane(s.Heading?.Id ?? "", s.Heading?.Name ?? "No heading",
                [.. s.Tasks.Select(t => Bar(t, from)).OfType<TimelineBar>()]))
            .Where(l => l.Bars.Count > 0)];

    /// <summary>Tasks with no due date, waiting to be put on the timeline, as Asana's Unscheduled list.</summary>
    public static IReadOnlyList<ProjectTask> Unscheduled(IEnumerable<ProjectTask> tasks) =>
        [.. tasks.Where(t => t.Deleted is null && t.ParentId is null && t.Due is null).OrderBy(t => t.Order)];

    /// <summary>The task moved by whole days, its start and due date together.</summary>
    public static ProjectTask Shift(ProjectTask task, int days) => days == 0 ? task : task with
    {
        Start = task.Start?.AddDays(days),
        Due = task.Due?.AddDays(days),
    };

    /// <summary>
    /// Its due date dragged by whole days; never before its start, so the bar keeps at least a day. A one-day bar
    /// with no start stretched later starts on the day it was due, so it grows rather than moves.
    /// </summary>
    public static ProjectTask StretchEnd(ProjectTask task, int days)
    {
        if (task.Due is not { } due)
            return task;
        var start = task.Start is { } s && s <= due ? s : due;
        var moved = due.AddDays(days);
        if (moved <= start)
            return task with { Due = start };
        return task with { Start = start, Due = moved };
    }

    /// <summary>Its start dragged by whole days; never after its due date. A start on the due date is dropped, as a one-day bar.</summary>
    public static ProjectTask StretchStart(ProjectTask task, int days)
    {
        if (task.Due is not { } due)
            return task;
        var moved = (task.Start ?? due).AddDays(days);
        if (moved > due)
            moved = due;
        return task with { Start = moved == due ? null : moved };
    }

    /// <summary>
    /// A task dropped on a day: due then, keeping how many days it spans. One with a start but no due date keeps
    /// its start when that's on or before the day.
    /// </summary>
    public static ProjectTask DueOn(ProjectTask task, DateOnly day) => task.Due is { } due
        ? Shift(task, day.DayNumber - due.DayNumber)
        : task with { Due = day, Start = task.Start is { } start && start <= day ? start : null };
}

/// <summary>A day in the project's Calendar tab, with the tasks due on it.</summary>
public sealed record CalendarCell(DateOnly Day, bool InMonth, IReadOnlyList<ProjectTask> Tasks);

/// <summary>The rules for a project's Calendar tab, as Asana's: a month of weeks, each task on its due date.</summary>
public static class ProjectCalendar
{
    /// <summary>Six weeks starting on the week's first day, holding the month; each day with its tasks, subtasks too, in order.</summary>
    public static IReadOnlyList<CalendarCell> Month(int year, int month, IEnumerable<ProjectTask> tasks, DayOfWeek firstDay)
    {
        var first = new DateOnly(year, month, 1);
        var start = first.AddDays(-(((int)first.DayOfWeek - (int)firstDay + 7) % 7));
        var byDay = tasks.Where(t => t.Deleted is null && t.Due is not null).GroupBy(t => t.Due!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(t => t.Done).ThenBy(t => t.Order).ToList());
        return [.. Enumerable.Range(0, 42).Select(i =>
        {
            var day = start.AddDays(i);
            return new CalendarCell(day, day.Month == month, byDay.TryGetValue(day, out var list) ? list : []);
        })];
    }
}

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// The Timeline and Calendar tabs, as Asana's. Timeline: each dated task is a bar from its start to its due date,
// under its heading; drag a bar to move it, its ends to stretch it, and tasks with no date from the Unscheduled list
// onto a day. Calendar: a month of weeks with each task on its due date; drag one to another day.
public sealed partial class ProjectTimelinePart(ProjectsViewModel page) : ViewModelBase
{
    /// <summary>How wide a day is on the timeline, in pixels; the view snaps drags to it.</summary>
    public double DayWidth => WidthOf(Zoom);

    private static double WidthOf(TimelineZoom zoom) => zoom switch { TimelineZoom.Months => 7, TimelineZoom.Quarters => 2.5, _ => 36 };

    /// <summary>Headings as phases, milestones as diamonds and the zoom: while the feature is on.</summary>
    public bool HasPhases => page.HasTimelinePhases;

    // A zoom kept from before is left alone while the feature is off, for when it's on again.
    public TimelineZoom Zoom => HasPhases ? page.Layout.Zoom : TimelineZoom.Weeks;
    public bool IsWeeks => Zoom == TimelineZoom.Weeks;
    public bool IsMonths => Zoom == TimelineZoom.Months;
    public bool IsQuarters => Zoom == TimelineZoom.Quarters;

    /// <summary>The zoom changed: the days that should stay in the middle of the view, counted from the timeline's first.</summary>
    internal event Action<double>? Zoomed;

    /// <summary>How wide the view onto the timeline is, told by the view, so a zoom keeps its middle where it is.</summary>
    internal double ViewWidth { get; set; }

    [RelayCommand]
    private void ZoomTo(TimelineZoom zoom)
    {
        if (zoom == Zoom)
            return;
        var middle = (TimelineScrollX + ViewWidth / 2) / DayWidth;
        var was = timelineFrom;
        page.SaveLayout(page.Layout with { Zoom = zoom });
        page.ShowTasks();
        // A zoom can start the timeline on another day.
        Zoomed?.Invoke(middle + was.DayNumber - timelineFrom.DayNumber);
    }

    /// <summary>Puts today back in sight.</summary>
    [RelayCommand]
    private void ToToday() => Zoomed?.Invoke(TodayLeft / DayWidth);

    public bool AnyPhases => HasPhases && TimelineLanes.Any(l => l.HasPhase);
    public bool AllFolded => TimelineLanes.Where(l => l.HasPhase).All(l => l.IsFolded);
    public string FoldAllText => AllFolded ? "Open all phases" : "Fold all phases";

    [RelayCommand]
    private void FoldAll() => KeepFolded(AllFolded ? [] : [.. TimelineLanes.Where(l => l.HasPhase).Select(l => l.Key)]);

    internal void FoldPhase(TimelineLaneRow lane) => KeepFolded(lane.IsFolded
        ? [.. page.Layout.FoldedPhases.Where(k => k != lane.Key)]
        : [.. page.Layout.FoldedPhases, lane.Key]);

    private void KeepFolded(IReadOnlyList<string> folded)
    {
        page.SaveLayout(page.Layout with { FoldedPhases = folded });
        page.ShowTasks();
    }

    // Timeline

    public ObservableCollection<TimelineDay> TimelineDays { get; } = [];
    public ObservableCollection<TimelineHead> TimelineHeads { get; } = [];
    public ObservableCollection<TimelineLaneRow> TimelineLanes { get; } = [];
    public ObservableCollection<TaskRow> Unscheduled { get; } = [];

    public bool NoUnscheduled => Unscheduled.Count == 0;
    public bool NoTimelineBars => TimelineLanes.Count == 0;

    [ObservableProperty] public partial double TimelineWidth { get; private set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TodayPlace))]
    public partial double TodayLeft { get; private set; }

    public Avalonia.Thickness TodayPlace => new(TodayLeft - 1, 0, 0, 0);

    private DateOnly timelineFrom;

    /// <summary>How far the timeline is scrolled across; heading names and the month stay pinned at its left edge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LaneTitlePlace), nameof(VisibleMonth))]
    public partial double TimelineScrollX { get; set; }

    public Avalonia.Thickness LaneTitlePlace => new(TimelineScrollX + 10, 8, 0, 2);

    /// <summary>The month of the first day in view, pinned at the top left.</summary>
    public string VisibleMonth => TimelineDays.Count == 0 ? "" : TimelineHead.Say(timelineFrom.AddDays((int)(TimelineScrollX / DayWidth)), Zoom);

    internal void LoadTimeline(IReadOnlyList<ProjectTask> tasks, IReadOnlyList<Heading> headings, Func<ProjectTask, TaskRow> row,
        IReadOnlyList<ProjectTask> linked, IReadOnlyList<ProjectTask> every)
    {
        TimelineDays.Clear();
        TimelineHeads.Clear();
        TimelineLanes.Clear();
        Unscheduled.Clear();
        if (!page.IsTimeline)
            return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (zoom, width) = (Zoom, DayWidth);
        var (from, days) = ProjectTimeline.Range(tasks, today, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek, zoom);
        timelineFrom = from;
        TimelineWidth = days * width;
        TodayLeft = (today.DayNumber - from.DayNumber) * width + width / 2;
        foreach (var head in ProjectTimeline.Heads(from, days, zoom))
            TimelineHeads.Add(new TimelineHead(head, zoom, width));
        foreach (var column in ProjectTimeline.Columns(from, days, zoom))
            TimelineDays.Add(new TimelineDay(column, zoom, width, today));
        TimelineBarRow BarOf(TimelineBar bar) => new(row(bar.Task), bar, page, Elsewhere(bar.Task, linked), width, HasPhases);
        foreach (var lane in ProjectTimeline.Lanes(headings, tasks, from))
        {
            // Counted over every task under the heading, also the ones a filter keeps off the page.
            var phase = HasPhases && lane.Key.Length > 0 ? ProjectTimeline.Phase(lane.Key, every, from) : null;
            var folded = phase is not null && page.Layout.FoldedPhases.Contains(lane.Key);
            TimelineLanes.Add(new TimelineLaneRow(lane.Key, lane.Title, folded ? [] : [.. lane.Bars.Select(BarOf)], phase, folded ? [.. phase!.Milestones.Select(BarOf)] : [], folded, width, page));
        }
        foreach (var task in ProjectTimeline.Unscheduled(tasks))
            Unscheduled.Add(row(task));
        OnPropertyChanged(nameof(VisibleMonth));
        OnPropertyChanged(nameof(NoUnscheduled));
        OnPropertyChanged(nameof(NoTimelineBars));
        foreach (var name in new[] { nameof(HasPhases), nameof(IsWeeks), nameof(IsMonths), nameof(IsQuarters), nameof(AnyPhases), nameof(FoldAllText) })
            OnPropertyChanged(name);
    }

    // The tasks in other projects it waits on or holds up: no arrow can be drawn to those, so the bar has a marker.
    private IReadOnlyList<TimelineLink> Elsewhere(ProjectTask task, IReadOnlyList<ProjectTask> linked) =>
    [
        .. TaskDependencies.BlockedBy(task, linked).Where(t => t.ProjectId != task.ProjectId).Select(t => new TimelineLink(t.Id, "Waits on " + TaskDependencies.Named(t, task, page.ProjectName))),
        .. TaskDependencies.Blocking(task, linked).Where(t => t.ProjectId != task.ProjectId).Select(t => new TimelineLink(t.Id, "Holds up " + TaskDependencies.Named(t, task, page.ProjectName))),
    ];

    /// <summary>A bar dragged by whole days: moved, or stretched at its start or end.</summary>
    public void DragBar(TimelineBarRow bar, int days, BarEdge edge)
    {
        if (days == 0)
            return;
        Func<ProjectTask, ProjectTask> change = edge switch
        {
            BarEdge.Start => t => ProjectTimeline.StretchStart(t, days),
            BarEdge.End => t => ProjectTimeline.StretchEnd(t, days),
            _ => t => ProjectTimeline.Shift(t, days),
        };
        page.ChangeTask(bar.Row, change);
        page.ShowTasks();
    }

    /// <summary>Takes a task's start and due date off, back to Unscheduled.</summary>
    public void ClearDates(TaskRow row)
    {
        page.ChangeTask(row, t => t with { Start = null, Due = null });
        page.ShowTasks();
    }

    /// <summary>A task with no date dropped on a day of the timeline: due that day.</summary>
    public void Schedule(TaskRow row, TimelineDay day) => Schedule(row, day.Day);

    /// <summary>A task dropped this far across the timeline, whatever its columns stand for.</summary>
    internal void Schedule(TaskRow row, double across) => Schedule(row, timelineFrom.AddDays((int)(across / DayWidth)));

    private void Schedule(TaskRow row, DateOnly day)
    {
        page.ChangeTask(row, t => ProjectTimeline.DueOn(t, day));
        page.ShowTasks();
    }

    // Calendar

    public ObservableCollection<CalendarCellRow> CalendarCells { get; } = [];

    /// <summary>The weekday names across the top, from the PC's first day of the week.</summary>
    public IReadOnlyList<string> WeekdayNames
    {
        get
        {
            var format = CultureInfo.CurrentCulture.DateTimeFormat;
            return [.. Enumerable.Range(0, 7).Select(i => format.AbbreviatedDayNames[((int)format.FirstDayOfWeek + i) % 7])];
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalendarTitle))]
    public partial DateOnly CalendarMonth { get; private set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public string CalendarTitle => CalendarMonth.ToString("MMMM yyyy", CultureInfo.CurrentCulture);

    [RelayCommand]
    private void PreviousMonth()
    {
        CalendarMonth = CalendarMonth.AddMonths(-1);
        page.ShowTasks();
    }

    [RelayCommand]
    private void NextMonth()
    {
        CalendarMonth = CalendarMonth.AddMonths(1);
        page.ShowTasks();
    }

    [RelayCommand]
    private void ThisMonth()
    {
        CalendarMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        page.ShowTasks();
    }

    private (string? Project, DateOnly Month) calendarOf;

    internal void LoadCalendar(IReadOnlyList<ProjectTask> tasks, Func<ProjectTask, TaskRow> row)
    {
        if (!page.IsCalendar)
        {
            CalendarCells.Clear();
            return;
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        var cells = ProjectCalendar.Month(CalendarMonth.Year, CalendarMonth.Month, tasks, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek);
        // The same month of the same project again, after a tick or a sync: a task being typed on a day isn't lost.
        if (calendarOf == (page.open?.Id, CalendarMonth) && CalendarCells.Count == cells.Count)
        {
            foreach (var (shown, cell) in CalendarCells.Zip(cells))
                shown.Show([.. cell.Tasks.Select(row)], cell.Day == today);
            return;
        }
        calendarOf = (page.open?.Id, CalendarMonth);
        CalendarCells.Clear();
        foreach (var cell in cells)
            CalendarCells.Add(new CalendarCellRow(cell, [.. cell.Tasks.Select(row)], cell.Day == today, page));
    }

    /// <summary>A task dropped on another day of the calendar: due then, keeping how many days it spans.</summary>
    public void MoveToDay(TaskRow row, DateOnly day)
    {
        if (row.Task.Due == day)
            return;
        page.ChangeTask(row, t => ProjectTimeline.DueOn(t, day));
        page.ShowTasks();
    }

    /// <summary>A task typed on a day of the calendar: under no heading, due that day.</summary>
    internal void AddOnDay(DateOnly day, string title)
    {
        if (page.AddTyped(title, null, day, first: false) is not null)
            page.ShowTasks();
    }
}

/// <summary>Which part of a timeline bar is dragged: the whole bar, or one of its ends.</summary>
public enum BarEdge { Move, Start, End }

/// <summary>The band over the timeline's columns: a month, or a quarter when it's zoomed right out.</summary>
public sealed class TimelineHead(TimelineColumn column, TimelineZoom zoom, double dayWidth)
{
    public double Width { get; } = column.Days * dayWidth;

    /// <summary>Its name, left off where there's no room for it.</summary>
    public string Text => Width < 110 ? "" : Say(column.From, zoom);

    /// <summary>"March 2027", or "Jan to Mar 2027".</summary>
    public static string Say(DateOnly day, TimelineZoom zoom)
    {
        if (zoom != TimelineZoom.Quarters)
            return day.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        var first = new DateOnly(day.Year, (day.Month - 1) / 3 * 3 + 1, 1);
        return $"{first.ToString("MMM", CultureInfo.CurrentCulture)} to {first.AddMonths(2).ToString("MMM yyyy", CultureInfo.CurrentCulture)}";
    }
}

/// <summary>A column of the timeline: a day with its initial and number, a week by the day it starts on, or a month by name.</summary>
public sealed class TimelineDay(TimelineColumn column, TimelineZoom zoom, double dayWidth, DateOnly today)
{
    /// <summary>The day it starts on.</summary>
    public DateOnly Day => column.From;
    public string Number => Width < 24 ? "" : zoom == TimelineZoom.Quarters ? Day.ToString("MMM", CultureInfo.CurrentCulture) : Day.Day.ToString(CultureInfo.CurrentCulture);
    public string Initial => zoom == TimelineZoom.Weeks ? CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(Day.DayOfWeek) : "";
    public bool HasInitial => zoom == TimelineZoom.Weeks;
    public bool IsWeekend => zoom == TimelineZoom.Weeks && Day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
    public bool IsToday => Day <= today && today < Day.AddDays(column.Days);
    public double Width { get; } = column.Days * dayWidth;
}

/// <summary>A task in another project that a bar's task waits on or holds up, in words.</summary>
public sealed record TimelineLink(string TaskId, string Text);

/// <summary>
/// A heading on the timeline, with a row per dated task. As a phase it has a bar of its own from its earliest start to
/// its latest due date, filled as far as it's done, and folds up to that bar with its milestones on it.
/// </summary>
public sealed partial class TimelineLaneRow(string key, string title, IReadOnlyList<TimelineBarRow> bars, TimelinePhase? phase, IReadOnlyList<TimelineBarRow> milestones,
    bool folded, double dayWidth, ProjectsViewModel page)
{
    public string Key { get; } = key;
    public string Title { get; } = title;
    public IReadOnlyList<TimelineBarRow> Bars { get; } = bars;
    public ProjectsViewModel Page { get; } = page;

    public bool HasPhase => phase is not null;
    public bool NoPhase => phase is null;
    public string Count => phase?.Count ?? "";
    public bool IsFolded { get; } = folded;
    public bool IsOpenOut => !IsFolded;

    /// <summary>The milestones on the phase's own bar while it's folded up.</summary>
    public IReadOnlyList<TimelineBarRow> Milestones { get; } = milestones;

    public Avalonia.Thickness Place => new((phase?.Start ?? 0) * dayWidth, 0, 0, 0);
    public double Width => Math.Max((phase?.Length ?? 0) * dayWidth, 6);
    public double DoneWidth => Width * (phase?.Share ?? 0);
    public string FoldTip => IsFolded ? "Show its tasks" : "Fold up to one bar";

    [RelayCommand]
    private void Fold() => Page.TimelinePart.FoldPhase(this);
}

/// <summary>A task's bar on the timeline: placed by day, its name inside when there's room, beside it when not. A milestone is a diamond on its due date.</summary>
public sealed class TimelineBarRow(TaskRow row, TimelineBar bar, ProjectsViewModel page, IReadOnlyList<TimelineLink> elsewhere, double dayWidth, bool diamonds)
{
    /// <summary>The diamond's size across.</summary>
    public const double Diamond = 18;

    /// <summary>The tasks in other projects it waits on or holds up.</summary>
    public IReadOnlyList<TimelineLink> Elsewhere { get; } = elsewhere;
    public bool HasElsewhere => Elsewhere.Count > 0;

    /// <summary>"Waits on Copy (Brochure)", beside the bar, with how many more.</summary>
    public string ElsewhereText => Elsewhere.Count == 0 ? "" : Elsewhere[0].Text + (Elsewhere.Count > 1 ? $" and {Elsewhere.Count - 1} more" : "");

    public TaskRow Row { get; } = row;
    public TimelineBar Bar { get; } = bar;
    public ProjectsViewModel Page { get; } = page;

    public bool IsMilestone => diamonds && Bar.Task.Milestone;
    public bool IsBar => !IsMilestone;

    // A hairline between bars that follow on each other, less of it where a day is only a few pixels.
    private readonly double gap = Math.Min(2, dayWidth / 6);

    public double Left => IsMilestone ? (Bar.Start + Bar.Length - 0.5) * dayWidth - Diamond / 2 : Bar.Start * dayWidth + gap;
    public double Width => IsMilestone ? Diamond : Math.Max(Bar.Length * dayWidth - 2 * gap, 6);

    /// <summary>The narrowest the bar can be dragged to: a day.</summary>
    public double Least => Math.Max(dayWidth - 2 * gap, 6);
    public Avalonia.Thickness Place => new(Left, 0, 0, 0);

    /// <summary>Whether it can be stretched at its ends: not a milestone, nor a bar too small to have room for them.</summary>
    public bool HasEdges => IsBar && Width >= 24;
    public bool NameInside => IsBar && Width >= 140;
    public bool NameBeside => !NameInside;
    public string Title => Row.Title;
    public string Dates => !IsMilestone && Bar.Task.Start is { } start && start != Bar.Task.Due
        ? $"{start.ToString("d MMM", CultureInfo.CurrentCulture)} to {Bar.Task.Due!.Value.ToString("d MMM", CultureInfo.CurrentCulture)}"
        : Bar.Task.Due!.Value.ToString("d MMM", CultureInfo.CurrentCulture);

    /// <summary>What a pointer on it says: its dates, and its name where the name isn't written out.</summary>
    public string Tip => $"{Title}, {Dates}";
}

/// <summary>A day in the project's calendar: its number, its tasks (the first few) and a box to add one.</summary>
public sealed partial class CalendarCellRow(CalendarCell cell, IReadOnlyList<TaskRow> tasks, bool isToday, ProjectsViewModel page) : ObservableObject
{
    private const int Shown = 4;

    public DateOnly Day => cell.Day;
    public bool InMonth => cell.InMonth;
    public bool IsToday { get; private set; } = isToday;
    public string Number => cell.Day.Day == 1 ? cell.Day.ToString("d MMM", CultureInfo.CurrentCulture) : cell.Day.Day.ToString(CultureInfo.CurrentCulture);
    public IReadOnlyList<TaskRow> Tasks { get; private set; } = [.. tasks.Take(Shown)];
    public string More => more > 0 ? $"{more} more" : "";
    public bool HasMore => more > 0;
    private int more = tasks.Count - Shown;

    /// <summary>The day's tasks as they are now; its add box stays as it is, with what is typed in it.</summary>
    internal void Show(IReadOnlyList<TaskRow> now, bool today)
    {
        (Tasks, more, IsToday) = ([.. now.Take(Shown)], now.Count - Shown, today);
        foreach (var name in new[] { nameof(Tasks), nameof(More), nameof(HasMore), nameof(IsToday) })
            OnPropertyChanged(name);
    }

    [ObservableProperty] public partial string NewTitle { get; set; } = "";

    [RelayCommand]
    private void Add()
    {
        var title = NewTitle;
        NewTitle = "";
        page.TimelinePart.AddOnDay(Day, title);
    }
}

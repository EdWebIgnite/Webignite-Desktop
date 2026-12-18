using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// Step 6: the priority matrix and waiting on. The matrix is a view of a project (next to List and Board) and of
// My day: four boxes by urgent and important, and dragging a task to another box changes what puts it there
// (Matrix in Core). Waiting on lists the tasks that wait for someone outside, with a chase ready once they have
// waited long enough (Waiting in Core).
public partial class ProjectsViewModel
{
    /// <summary>The four boxes, filled when the matrix shows.</summary>
    public ObservableCollection<MatrixBoxRow> MatrixBoxes { get; } = [];

    public bool IsMatrix => Tab == ProjectTab.Matrix;

    /// <summary>My day shows its tasks as the matrix instead of the list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MyDayAsList))]
    public partial bool MyDayAsMatrix { get; set; }

    public bool MyDayAsList => !MyDayAsMatrix;

    partial void OnMyDayAsMatrixChanged(bool value) => ShowMyTasks();

    [RelayCommand]
    private void MatrixView() => ShowOnly(ProjectTab.Matrix);

    [RelayCommand]
    private void MyDayList() => MyDayAsMatrix = false;

    [RelayCommand]
    private void MyDayMatrix() => MyDayAsMatrix = true;

    /// <summary>Lays the tasks out in the four boxes; a long box shows its first few.</summary>
    internal void FillMatrix(IEnumerable<ProjectTask> tasks, IReadOnlyDictionary<string, string>? projectNames = null)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var byBox = tasks.Where(t => !t.Done && t.ParentId is null).GroupBy(t => Matrix.BoxOf(t, today)).ToDictionary(g => g.Key, g => g.ToList());
        MatrixBoxes.Clear();
        foreach (var box in Matrix.Boxes)
        {
            var inBox = byBox.GetValueOrDefault(box) ?? [];
            var rows = inBox.OrderBy(t => t.Due ?? DateOnly.MaxValue).Take(MatrixShown)
                .Select(t => new TaskRow(t, null, "", People, this) { ProjectName = projectNames?.GetValueOrDefault(t.ProjectId), IsOpen = t.Id == Detail?.Task.Id })
                .ToList();
            MatrixBoxes.Add(new MatrixBoxRow(box, rows, inBox.Count - rows.Count));
        }
    }

    /// <summary>How many tasks a box shows before "and 5 more".</summary>
    public const int MatrixShown = 12;

    /// <summary>A task dropped in another box: its priority, urgent mark and, if need be, its date change; Undo puts them back.</summary>
    public void MoveToBox(ProjectTask task, MatrixBox box)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (Matrix.BoxOf(task, today) == box)
            return;
        var (_, problems) = Ours(() => services.Projects.ChangeTask(task.Id, t => Matrix.MoveTo(t, box, today)));
        Message = problems.Count > 0 ? string.Join(" ", problems) : "";
        ShowTasks();
    }

    // Waiting on

    /// <summary>Tasks waiting for someone outside, longest first, on My day.</summary>
    public ObservableCollection<WaitingRow> WaitingRows { get; } = [];

    public bool HasWaiting => WaitingRows.Count > 0;

    internal void ListWaiting()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        WaitingRows.Clear();
        foreach (var task in services.Projects.Mine(services.Me().Id).Where(Waiting.IsWaiting).OrderByDescending(t => Waiting.DaysWaiting(t, today)).Take(MatrixShown))
            WaitingRows.Add(new WaitingRow(task, today, this));
        OnPropertyChanged(nameof(HasWaiting));
        var found = services.Settings.SweepFound.Alerts;
        SweepSummary = found.Count == 0 ? ""
            : $"The sweep found {Webignite.Core.Wording.Count(found.Count, "thing", "things")} to see to: {string.Join(", ", found.Take(2).Select(a => a.Title.ToLowerInvariant()))}{(found.Count > 2 ? " and more" : "")}.";
        SweepUrgent = found.Any(a => a.Urgent);
        SweepLine = SweepSummary.Length == 0 ? null : new SweepLineRow(SweepSummary, SweepUrgent, () => services.Go.To(Page.Overview));
        ShowMorning();
        ShowFriday();
        ShowMonthEnd();
        ShowKit();
    }

    /// <summary>The kit lists needed today ("Ella: swimming kit"), or null so nothing is built on a day with none.</summary>
    [ObservableProperty]
    public partial KitTodayRow? KitToday { get; private set; }

    private void ShowKit()
    {
        if (!IsMyDay || !services.Settings.PaTools)
            return;
        var due = Webignite.Core.Family.KitLists.Today(services.Settings.KitLists, services.Settings.Family, services.Settings.Trips, DateOnly.FromDateTime(DateTime.Today));
        KitToday = due.Count == 0 ? null : new KitTodayRow(due, () => services.Go.To(Page.Family));
    }

    /// <summary>My day's Your morning card, or null so nothing is built: the morning sweep hasn't run today, was dismissed or found nothing.</summary>
    [ObservableProperty]
    public partial MorningCardPart? Morning { get; private set; }

    // The card is kept while it shows, so an open list stays open when a button changes the result.
    private void ShowMorning()
    {
        if (!IsMyDay)
            return;
        var fresh = MorningCardPart.For(services);
        if (fresh is null)
            Morning = null;
        else if (Morning is { } card)
            card.Reload(services.Settings.Morning);
        else
            Morning = fresh;
    }

    private void MorningChanged() => ShowMorning();

    /// <summary>My day's Your Friday reconcile card, or null so nothing is built: it hasn't run in the last week, or was dismissed.</summary>
    [ObservableProperty]
    public partial FridayCardPart? Friday { get; private set; }

    // Kept while it shows, so an open list stays open when a button changes the result.
    private void ShowFriday()
    {
        if (!IsMyDay)
            return;
        var fresh = FridayCardPart.For(services);
        if (fresh is null)
            Friday = null;
        else if (Friday is { } card)
            card.Reload(services.Settings.Friday);
        else
            Friday = fresh;
    }

    private void FridayChanged() => ShowFriday();

    /// <summary>My day's Your month-end card, or null so nothing is built: it hasn't run, or was dismissed.</summary>
    [ObservableProperty]
    public partial MonthEndCardPart? MonthEnd { get; private set; }

    // Kept while it shows, so an open list stays open when a button changes the result.
    private void ShowMonthEnd()
    {
        if (!IsMyDay)
            return;
        if (!services.Settings.PaTools || !MonthEndRunner.Shows(services.Settings.MonthEndResult))
            MonthEnd = null;
        else if (MonthEnd is { } card)
            card.Reload(services.Settings.MonthEndResult);
        else
            MonthEnd = MonthEndCardPart.For(services);
    }

    private void MonthEndChanged() => ShowMonthEnd();

    /// <summary>The sweep's line as something to show, or null so nothing is built for it.</summary>
    [ObservableProperty]
    public partial SweepLineRow? SweepLine { get; private set; }

    /// <summary>My day's one line from the sweep; the whole list is on Overview.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSweepSummary))]
    public partial string SweepSummary { get; private set; } = "";

    [ObservableProperty]
    public partial bool SweepUrgent { get; private set; }

    public bool HasSweepSummary => SweepSummary.Length > 0;

    [RelayCommand]
    private void OpenSweep() => services.Go.To(Page.Overview);

    /// <summary>Opens a short chase to the person waited on (<see cref="TaskMenus.Chase"/>); nothing is sent until Send.</summary>
    internal void Chase(ProjectTask task) => TaskMenus.Chase(services, task);

    /// <summary>What was waited for came: the task stops waiting (Undo puts it back).</summary>
    internal void Received(ProjectTask task)
    {
        Ours(() => services.Projects.ChangeTask(task.Id, t => t with { WaitingFor = null, WaitingSince = null }));
        ShowTasks();
    }
}

/// <summary>One box of the matrix: what it is, its tasks, and how many more there are.</summary>
public sealed class MatrixBoxRow(MatrixBox box, IReadOnlyList<TaskRow> tasks, int more)
{
    public MatrixBox Box { get; } = box;
    public string Title => Matrix.Title(Box);
    public string Hint => Matrix.Hint(Box);
    public IReadOnlyList<TaskRow> Tasks { get; } = tasks;
    public string More => more > 0 ? $"and {more} more" : "";
    public bool HasMore => more > 0;
    public bool IsEmpty => Tasks.Count == 0;
    public string Count => (Tasks.Count + more).ToString(System.Globalization.CultureInfo.CurrentCulture);
    public bool IsDoNow => Box == MatrixBox.DoNow;
}

/// <summary>A task waiting on someone: who and how long, a chase once it's been long enough, and Got it.</summary>
public sealed partial class WaitingRow(ProjectTask task, DateOnly today, ProjectsViewModel page)
{
    public ProjectTask Task { get; } = task;
    public string Title => Task.Title;
    public string Line => Waiting.Line(Task, today);
    public bool DueANudge => Waiting.DueANudge(Task, today);

    [RelayCommand]
    private void Chase() => page.Chase(Task);

    [RelayCommand]
    private void Received() => page.Received(Task);
}

/// <summary>My day's one line from the sweep: what it found, whether any of it is urgent, and Overview to see it all.</summary>
public sealed partial class SweepLineRow(string text, bool urgent, Action open)
{
    public string Text => text;
    public bool Urgent => urgent;

    [RelayCommand]
    private void Open() => open();
}

/// <summary>My day's kit for today: each list needed and what is still to pack, and Family to tick it off.</summary>
public sealed partial class KitTodayRow(IReadOnlyList<Webignite.Core.Family.KitDue> due, Action open)
{
    public IReadOnlyList<string> Lines { get; } = [.. due.Select(d => d.Left.Count == 0 ? d.Title + ": all packed" : $"{d.Title}: {string.Join(", ", d.Left)}")];

    [RelayCommand]
    private void Open() => open();
}

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The tasks drawer: from the floating button on the right edge, over whatever page is open. A day's tasks (today to
/// start, with what's late), any other day by the arrows or the calendar, and each task ticked off, dated, moved,
/// edited or removed where it is. Adding uses the New task panel inside the drawer. Made when it opens and let go
/// when it closes; while open it follows changes made anywhere else.
/// </summary>
public sealed partial class TasksDrawerPart : ViewModelBase, IDisposable
{
    private readonly AppServices services;
    private readonly Action close;

    // While the drawer makes a change itself, the change notes it raises don't redraw the list under the pointer
    // (a ticked task stays a moment, struck through, before it goes).
    private bool quiet;

    public TasksDrawerPart(AppServices services, Action close)
    {
        this.services = services;
        this.close = close;
        Day = DateTime.Today;
        services.Projects.Changed += Changed;
        services.RepliesChanged += Heard;
        Refresh();
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>The day shown, as the calendar box holds it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DayTitle), nameof(DayLine), nameof(IsToday))]
    public partial DateTime? Day { get; set; }

    partial void OnDayChanged(DateTime? value)
    {
        if (value is null)
        {
            Day = DateTime.Today;
            return;
        }
        Refresh();
    }

    private DateOnly Shown => DateOnly.FromDateTime(Day ?? DateTime.Today);

    public bool IsToday => Shown == Today;

    /// <summary>"Today", "Tomorrow", "Yesterday" or the weekday, over the date.</summary>
    public string DayTitle => (Shown.DayNumber - Today.DayNumber) switch
    {
        0 => "Today",
        1 => "Tomorrow",
        -1 => "Yesterday",
        _ => Shown.ToString("dddd", CultureInfo.CurrentCulture),
    };

    public string DayLine => Shown.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);

    public ObservableCollection<DrawerTaskRow> Late { get; } = [];
    public ObservableCollection<DrawerTaskRow> OnDay { get; } = [];

    public bool HasLate => Late.Count > 0;
    public bool IsEmpty => Late.Count == 0 && OnDay.Count == 0;

    [ObservableProperty] public partial string Summary { get; private set; } = "";

    /// <summary>The New task panel inside the drawer while a task is being added; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListing))]
    public partial NewTaskPart? Adding { get; private set; }

    /// <summary>A task's details being changed inside the drawer; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListing))]
    public partial DrawerTaskEditor? Editing { get; private set; }

    public bool IsListing => Adding is null && Editing is null;

    /// <summary>A task being added or changed in the drawer has something typed that isn't saved.</summary>
    public bool HasTyping => Adding is { HasTyping: true, Saved: null } || Editing is { HasTyping: true };

    [RelayCommand]
    private void PreviousDay() => Day = Shown.AddDays(-1).ToDateTime(TimeOnly.MinValue);

    [RelayCommand]
    private void NextDay() => Day = Shown.AddDays(1).ToDateTime(TimeOnly.MinValue);

    [RelayCommand]
    private void GoToToday() => Day = DateTime.Today;

    /// <summary>The New task panel for the day shown, inside the drawer.</summary>
    [RelayCommand]
    internal void Add()
    {
        Editing = null;
        var part = new NewTaskPart(services, new TaskStart { Due = Shown, From = $"For {DayTitle.ToLower(CultureInfo.CurrentCulture)}, {DayLine}" }, Refresh);
        part.Finished += () =>
        {
            Adding = null;
            Refresh();
        };
        Adding = part;
    }

    internal void Edit(DrawerTaskRow row) => Edit(row.Task);

    private void Edit(DayTask task)
    {
        Adding = null;
        Editing = new DrawerTaskEditor(services, task, () =>
        {
            Editing = null;
            Refresh();
        });
    }

    /// <summary>Opens a to-do's details, on its day: from its reminder. Nothing happens if it's gone.</summary>
    public void EditToDo(string id)
    {
        // Something half-typed in the drawer isn't let go for it.
        if (Adding is { HasTyping: true } adding)
        {
            adding.SaveFirst();
            return;
        }
        if (Editing is { HasTyping: true } editing)
        {
            editing.SaveFirst();
            return;
        }
        if (services.Store.ListTasks().FirstOrDefault(t => t.Id == id && !t.Done) is not { } todo)
            return;
        if (todo.Due is { } due)
            Day = due.ToDateTime(TimeOnly.MinValue);
        Edit(new DayTask(todo, null, TaskPlace.MyTasks.Name));
    }

    /// <summary>Esc: a panel inside the drawer closes first, then the drawer.</summary>
    [RelayCommand]
    internal void Back()
    {
        // Something half typed isn't thrown away by Esc.
        if (HasTyping)
        {
            Adding?.SaveFirst();
            Editing?.SaveFirst();
        }
        else if (Adding is not null)
            Adding = null;
        else if (Editing is not null)
            Editing = null;
        else
            close();
    }

    [RelayCommand]
    private void Close() => close();

    /// <summary>
    /// A click on the page behind closes the drawer, but not while a task in it has something typed: that would lose it
    /// to a stray click, so it says to save or cancel first.
    /// </summary>
    internal void ClickedAway()
    {
        if (Adding is { HasTyping: true } adding)
            adding.SaveFirst();
        else if (Editing is { HasTyping: true } editing)
            editing.SaveFirst();
        else
            close();
    }

    private void Changed(string? projectId) => Heard();

    private void Heard()
    {
        if (!quiet)
            Refresh();
    }

    private void Quietly(Action change)
    {
        quiet = true;
        try
        {
            change();
        }
        finally
        {
            quiet = false;
        }
    }

    // The day it was when the list was last filled.
    private DateOnly filledOn = Today;

    /// <summary>Left open past midnight: Today goes on to the new day, and another day's words follow.</summary>
    internal void NewDay()
    {
        if (Today is var today && today == filledOn)
            return;
        var wasToday = Shown == filledOn;
        filledOn = today;
        if (wasToday)
            Day = today.ToDateTime(TimeOnly.MinValue);
        else
            Refresh();
        OnPropertyChanged(nameof(DayTitle));
        OnPropertyChanged(nameof(IsToday));
    }

    internal void Refresh()
    {
        var (late, onDay) = TaskDays.For(Shown, Today, services.Store.ListTasks(), services.Projects.EveryTask(), services.Projects.Projects(), services.Me().Id);
        Fill(Late, late, true);
        Fill(OnDay, onDay, false);
        Summary = TaskDays.Summary(onDay.Count, late.Count, IsToday);
        OnPropertyChanged(nameof(HasLate));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void Fill(ObservableCollection<DrawerTaskRow> rows, IReadOnlyList<DayTask> tasks, bool late)
    {
        rows.Clear();
        foreach (var task in tasks)
            rows.Add(new DrawerTaskRow(task, late, Today, this));
    }

    // What a row does, through the same services every page uses.

    internal void Tick(DayTask task)
    {
        if (task.Task is { } projectTask)
            Quietly(() => services.Projects.ChangeTask(projectTask.Id, t => t with { Done = true }));
        else if (task.Todo is { } todo)
        {
            services.Store.ChangeTask(todo.Id, t => t with { Done = true, DoneAt = DateTimeOffset.UtcNow });
            Quietly(TodosChanged);
            services.OfferUndo($"Ticked off {todo.Title}", () =>
            {
                services.Store.ChangeTask(todo.Id, t => t with { Done = false, DoneAt = null });
                TodosChanged();
            });
        }
        Feedback.After(Feedback.DoneTime(services.Settings.Appearance.Motion), Refresh);
    }

    internal void SetDue(DayTask task, DateOnly? day)
    {
        if (task.Task is { } projectTask)
            services.Projects.ChangeTask(projectTask.Id, t => t with { Due = day, DueTime = day is null ? null : t.DueTime });
        else if (task.Todo is { } todo)
        {
            var was = services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) ?? todo;
            services.Store.ChangeTask(todo.Id, t => t with { Due = day, DueTime = day is null ? null : t.DueTime });
            TodosChanged();
            services.OfferUndo(day is { } d ? $"{todo.Title} moved to {Wording.Day(d, Today)}" : $"{todo.Title} has no date now", () =>
            {
                services.Store.ChangeTask(todo.Id, t => t with { Due = was.Due, DueTime = was.DueTime });
                TodosChanged();
            });
        }
        Refresh();
    }

    internal void MoveTo(DayTask task, Project? project)
    {
        if (task.Task is { } projectTask)
        {
            if (project is null)
                TaskMoving.ToMyTasks(services, projectTask);
            else
                TaskMoving.ToProject(services, projectTask, project);
        }
        else if (task.Todo is { } todo && project is not null)
            TaskMoving.TodoToProject(services, todo, project);
        Refresh();
    }

    internal void Remove(DayTask task)
    {
        if (task.Task is { } projectTask && services.Projects.DeleteTask(projectTask.Id) is { } gone)
            services.OfferUndo($"Removed {projectTask.Title}", () => services.Projects.Restore(gone));
        else if (task.Todo is { } todo && services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) is { } current)
        {
            services.Store.DeleteTask(current.Id);
            TodosChanged();
            services.OfferUndo($"Removed {current.Title}", () =>
            {
                services.Store.SaveTask(current);
                TodosChanged();
            });
        }
        Refresh();
    }

    /// <summary>A project task opens in its project; a to-do opens My tasks. The drawer closes either way.</summary>
    internal void Open(DayTask task)
    {
        close();
        if (task.Task is { } projectTask)
            services.Go.ProjectTask(projectTask.Id);
        else
            services.Go.MyTasks();
    }

    /// <summary>The "…" menu on a row, as lines so it can be checked without a window.</summary>
    internal IReadOnlyList<MenuLine> MenuFor(DrawerTaskRow row)
    {
        var task = row.Task;
        var projects = ProjectRules.Listed(services.Projects.Projects(), false).Where(p => p.Id != task.Task?.ProjectId).ToList();
        IReadOnlyList<MenuLine> moves = task.InProject
            ? [new("My tasks", () => MoveTo(task, null)) { Tip = "Your own list, in no project" }, MenuLine.Separator, .. projects.Select(p => new MenuLine(p.Name, () => MoveTo(task, p)))]
            : [.. projects.Select(p => new MenuLine(p.Name, () => MoveTo(task, p)))];
        return
        [
            new("Edit details", () => Edit(row)) { Main = true },
            new("Due")
            {
                Main = true,
                Items =
                [
                    new("Today", () => SetDue(task, Today)),
                    new("Tomorrow", () => SetDue(task, Today.AddDays(1))),
                    new("Next week", () => SetDue(task, TaskGroups.NextMonday(Today))),
                    new("No date", () => SetDue(task, null)),
                ],
            },
            MenuLine.Sub(task.InProject ? "Move to" : "Move to a project", moves, "No other project"),
            // A to-do of your own can be given to your partner: it reaches their PC and their My tasks.
            .. task.Todo is { Done: false } todo && TaskMoving.GiveTo(services) is { } partner
                ? [new MenuLine($"Give to {partner.Name}", () => Give(todo)),
                   MenuLine.Sub($"Both tick with {partner.Name}", [.. BothTick.Every.Select(e => new MenuLine(e.Label, () => MakeBothTick(todo, e.Minutes)))], "")]
                : (IReadOnlyList<MenuLine>)[],
            new(task.InProject ? $"Open in {task.Where}" : "Open My tasks", () => Open(task)),
            MenuLine.Separator,
            new("Remove the task", () => Remove(task)),
        ];
    }

    private void MakeBothTick(TaskItem todo, int minutes)
    {
        if (TaskMoving.TodoToBothTick(services, todo, minutes) is not null)
            Refresh();
    }

    private void Give(TaskItem todo)
    {
        if (TaskMoving.TodoToPartner(services, todo) is not null)
            Refresh();
    }

    private void TodosChanged()
    {
        services.TodayChanged();
        services.AreasChanged?.Invoke(["todos"]);
    }

    public void Dispose()
    {
        services.Projects.Changed -= Changed;
        services.RepliesChanged -= Heard;
    }
}

/// <summary>A task in the drawer: tick it off, open its details, or use its menu.</summary>
public sealed partial class DrawerTaskRow : ObservableObject
{
    private readonly TasksDrawerPart drawer;

    public DrawerTaskRow(DayTask task, bool late, DateOnly today, TasksDrawerPart drawer)
    {
        Task = task;
        IsLate = late;
        this.drawer = drawer;
        var bits = new List<string> { task.Where };
        if (late && task.Due is { } due)
            bits.Add("was due " + Wording.Day(due, today));
        if (task.DueTime is { } time)
            bits.Add(time.ToString("t", CultureInfo.CurrentCulture));
        if (task.Priority == TaskPriority.High)
            bits.Add("high priority");
        Line = string.Join(" · ", bits);
    }

    public DayTask Task { get; }
    public string Title => Task.Title;

    /// <summary>"Bosveld website · 09:00", "My tasks · was due yesterday".</summary>
    public string Line { get; }

    public bool IsLate { get; }

    [ObservableProperty] public partial bool Done { get; set; }

    partial void OnDoneChanged(bool value)
    {
        if (value)
            drawer.Tick(Task);
    }

    [RelayCommand]
    private void Edit() => drawer.Edit(this);

    internal IReadOnlyList<MenuLine> Menu() => drawer.MenuFor(this);
}

/// <summary>
/// A task's details changed inside the drawer: its words, day, notes and where it lives. Saving changes the task as
/// stored now and moves it if another place was picked. Subtasks, comments and files stay in its project's own page.
/// </summary>
public sealed partial class DrawerTaskEditor : ViewModelBase
{
    private readonly AppServices services;
    private readonly DayTask task;
    private readonly Action done;
    private readonly TaskPlace startPlace;

    public DrawerTaskEditor(AppServices services, DayTask task, Action done)
    {
        this.services = services;
        this.task = task;
        this.done = done;
        Title = task.Title;
        Notes = task.Notes;
        Due = task.Due?.ToDateTime(TimeOnly.MinValue);
        Time = new TaskTimePart(services, task.DueTime, task.RemindBefore);
        var clientId = task.Task?.ClientId ?? services.Clients.Find(task.Todo?.Customer)?.Id;
        Places = NewTasks.Places(services.Projects.Projects(), services.Clients.List(), clientId);
        startPlace = Places.FirstOrDefault(p => p.ProjectId == task.Task?.ProjectId) ?? Places[0];
        Place = startPlace;
        opened = Typed;
    }

    // As it was opened, to know whether anything was changed.
    private readonly (string, string, DateTime?, string, RemindChoice?, TaskPlace) opened;
    private (string, string, DateTime?, string, RemindChoice?, TaskPlace) Typed => (Title, Notes, Due, Time.Text, Time.Remind, Place);

    internal bool HasTyping => Typed != opened;

    internal void SaveFirst() => Problem = "Save it or Cancel first.";

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Notes { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDue))]
    public partial DateTime? Due { get; set; }

    /// <summary>A day is set, so a time and reminder can be.</summary>
    public bool HasDue => Due is not null;

    /// <summary>Its time and reminder.</summary>
    public TaskTimePart Time { get; }

    public IReadOnlyList<TaskPlace> Places { get; }

    [ObservableProperty] public partial TaskPlace Place { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = "";

    public bool HasProblem => Problem.Length > 0;

    public bool InProject => task.InProject;

    /// <summary>"Subtasks, comments and files are on its page in Bosveld website."</summary>
    public string MoreLine => task.InProject
        ? $"Subtasks, comments and files are on its page in {task.Where}."
        : "A to-do in My tasks, in no project.";

    [RelayCommand]
    internal void Save()
    {
        if (NewTasks.Problem(Title) is { } problem)
        {
            Problem = problem;
            return;
        }
        if (Time.HasProblem)
        {
            Problem = Time.Problem;
            return;
        }
        var title = Title.Trim();
        var notes = Notes.Trim();
        var due = Due is { } d ? DateOnly.FromDateTime(d) : (DateOnly?)null;
        var time = due is null ? null : Time.Time;
        var remind = Time.RemindBefore;
        if (task.Task is { } projectTask)
        {
            // The formatted copy goes only when the words were changed here, or the task's own page would go on showing the old ones.
            var (_, problems) = services.Projects.ChangeTask(projectTask.Id, t => t with { Title = title, Notes = notes == t.Notes.Trim() ? t.Notes : notes,
                NotesHtml = notes == t.Notes.Trim() ? t.NotesHtml : "", Due = due, DueTime = time, RemindBefore = remind });
            if (problems.Count > 0)
            {
                Problem = string.Join(" ", problems);
                return;
            }
            if (Place != startPlace && services.Projects.GetTask(projectTask.Id) is { } current)
            {
                if (Place.ProjectId is { } to && services.Projects.Get(to) is { } target)
                    TaskMoving.ToProject(services, current, target);
                else
                    TaskMoving.ToMyTasks(services, current);
            }
        }
        else if (task.Todo is { } todo && services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) is { } before)
        {
            services.Store.ChangeTask(todo.Id, t => t with { Title = title, Notes = notes.Length == 0 ? null : notes, Due = due, DueTime = time, RemindBefore = remind });
            services.TodayChanged();
            services.AreasChanged?.Invoke(["todos"]);
            services.OfferUndo($"Changed {title}", () =>
            {
                services.Store.ChangeTask(todo.Id, t => t with { Title = before.Title, Notes = before.Notes, Due = before.Due, DueTime = before.DueTime, RemindBefore = before.RemindBefore });
                services.TodayChanged();
                services.AreasChanged?.Invoke(["todos"]);
            });
            if (Place.ProjectId is { } to && services.Projects.Get(to) is { } target && services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) is { } changed)
                TaskMoving.TodoToProject(services, changed, target);
        }
        done();
    }

    [RelayCommand]
    internal void Cancel() => done();

    /// <summary>Opens it in its project's own page, for what the drawer doesn't hold.</summary>
    [RelayCommand]
    private void OpenFull()
    {
        done();
        if (task.Task is { } projectTask)
            services.Go.ProjectTask(projectTask.Id);
        else
            services.Go.MyTasks();
    }
}

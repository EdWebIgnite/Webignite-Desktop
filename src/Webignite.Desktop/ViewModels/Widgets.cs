using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Core.Time;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// What a widget shows. Each kind of widget has its own; it reads what it needs when built and when the page comes
/// back on screen, and lets go of anything it follows when the widget or the page closes.
/// </summary>
public abstract partial class WidgetBody : ObservableObject, IDisposable
{
    /// <summary>The widget's heading; null uses the name of its kind.</summary>
    public virtual string? Title => null;

    /// <summary>Reads again; the page calls it when it comes back on screen.</summary>
    public virtual void Refresh()
    {
    }

    /// <summary>Saves anything typed and not yet kept.</summary>
    public virtual void Keep()
    {
    }

    public virtual void Dispose() => GC.SuppressFinalize(this);

    /// <param name="focus">The page's project or client, for the widgets that keep to it; null shows everything.</param>
    public static WidgetBody For(Widget widget, PageFocus? focus, AppServices services, MyPagesViewModel page) => widget.Kind switch
    {
        WidgetKind.MyTasks => new TasksBody(services, null, focus),
        WidgetKind.Project => new TasksBody(services, widget.Target),
        WidgetKind.Today => new TodayBody(services, focus),
        WidgetKind.Month => new MonthBody(services, focus),
        WidgetKind.Note => new NoteBody(widget, page),
        WidgetKind.Calculator => new CalculatorBody(page.Tools),
        WidgetKind.Colours => new ColoursBody(page.Tools),
        WidgetKind.Timer => new TimerBody(services),
        WidgetKind.Client => new ClientBody(services, widget.Target),
        WidgetKind.NeedsYou => new NeedsYouBody(services, focus),
        WidgetKind.Mail => focus is null ? new MailBody(services) : new MailBody(services, focus),
        WidgetKind.ClientMail => new MailBody(services, widget.Target),
        WidgetKind.ClientMoney => new ClientMoneyBody(services, widget.Target),
        WidgetKind.ProjectProgress => new ProgressBody(services, widget.Target),
        WidgetKind.MoneySums => new ToolBody(page.Tools.MoneySums),
        WidgetKind.Launcher => new ToolBody(page.Tools.Launcher),
        WidgetKind.Clock => new ToolBody(page.Tools.Clock),
        WidgetKind.Converter => new ToolBody(page.Tools.Converter),
        WidgetKind.Files => new FilesBody(widget, services, page, focus),
        _ => new SoonBody(),
    };
}

/// <summary>
/// The page's project or client, looked up once for a widget's read: which diary items and Needs you lines belong
/// to it (<see cref="FocusFilters"/>).
/// </summary>
public sealed class FocusLookup
{
    private readonly PageFocus focus;
    private readonly Dictionary<string, Webignite.Core.Projects.ProjectTask> tasks;
    private readonly Dictionary<string, string?> clientOf;
    private readonly Dictionary<string, Webignite.Core.Calendar.CalendarEvent> events;
    private readonly Dictionary<string, Webignite.Core.Documents.StoredDocument> documents;
    private readonly Func<Webignite.Core.Mail.MailSummary, bool>? clientMail;

    /// <param name="events">The diary entries in the dates being shown.</param>
    public FocusLookup(AppServices services, PageFocus focus, IEnumerable<Webignite.Core.Calendar.CalendarEvent> events)
    {
        this.focus = focus;
        var projects = services.Projects.Projects();
        clientOf = projects.ToDictionary(p => p.Id, p => p.ClientId);
        var clientId = focus.ClientId ?? (focus.ProjectId is { } id ? clientOf.GetValueOrDefault(id) : null);
        Client = clientId is null ? null : services.Clients.Get(clientId);
        tasks = services.Projects.Mine(services.Me().Id).ToDictionary(t => t.Id);
        this.events = events.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        documents = services.Documents.List().ToDictionary(d => d.Id);
        names = Client is null ? null : Webignite.Core.Clients.ClientNames.Keys(services.Clients.List(), Client);
        if (Client is { } client && new Webignite.Core.Mail.ClientMail(client) is { IsEmpty: false } theirs)
            clientMail = theirs.Matches;
    }

    // What the client goes by, now and before being renamed.
    private readonly IReadOnlySet<string>? names;

    /// <summary>The page's client, or its project's; null when there is none.</summary>
    public Client? Client { get; }

    public bool Keeps(Webignite.Core.Calendar.AgendaItem item) => FocusFilters.Keeps(focus, item, Client,
        tasks.GetValueOrDefault, id => clientOf.GetValueOrDefault(id), events.GetValueOrDefault, documents.GetValueOrDefault, names);

    public bool Keeps(Webignite.Core.Overview.SummaryLine line) => FocusFilters.Keeps(focus, line, Client, clientMail, names);
}

/// <summary>A kind this version doesn't know (from a newer one); kept on the page so nothing is lost.</summary>
public sealed class SoonBody : WidgetBody;

/// <summary>A line in a list of tasks: tick it off, or click it to open it in Projects.</summary>
public sealed partial class TaskLine : ObservableObject
{
    private readonly AppServices services;
    private readonly Webignite.Core.Tasks.TaskItem? todo;
    private bool loading = true;

    /// <param name="todo">For one of the person's own to-dos, which is in no project: <paramref name="task"/> is then just how it reads.</param>
    public TaskLine(ProjectTask task, string about, bool overdue, AppServices services, Webignite.Core.Tasks.TaskItem? todo = null)
    {
        this.services = services;
        this.todo = todo;
        Task = task;
        About = about;
        Overdue = overdue;
        Done = task.Done;
        EditTitle = task.Title;
        Due = task.Due?.ToDateTime(TimeOnly.MinValue);
        TimeText = task.DueTime is { } time ? time.ToString("t", CultureInfo.CurrentCulture) : "";
        loading = false;
    }

    public ProjectTask Task { get; private set; }
    public string Title => Task.Title;
    public string About { get; }
    public bool HasAbout => About.Length > 0;
    public bool Overdue { get; }

    [ObservableProperty] public partial bool Done { get; set; }

    partial void OnDoneChanged(bool value)
    {
        if (!loading)
            Change(t => t with { Done = value });
    }

    /// <summary>The task's name, to type over right on the widget. Kept when the typing leaves it; an empty name puts the old one back.</summary>
    [ObservableProperty] public partial string EditTitle { get; set; }

    partial void OnEditTitleChanged(string value)
    {
        if (loading)
            return;
        var typed = value.Trim();
        if (typed.Length == 0)
        {
            loading = true;
            EditTitle = Task.Title;
            loading = false;
            return;
        }
        if (typed != Task.Title)
            Change(t => t with { Title = typed });
    }

    /// <summary>The day it is due, picked right on the widget; cleared for no due date, which clears its time too.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDue))]
    public partial DateTime? Due { get; set; }

    public bool HasDue => Due is not null;

    partial void OnDueChanged(DateTime? value)
    {
        if (loading)
            return;
        var day = value is { } picked ? DateOnly.FromDateTime(picked) : (DateOnly?)null;
        if (day is null && TimeText.Length > 0)
        {
            loading = true;
            TimeText = "";
            loading = false;
        }
        Change(t => t with { Due = day, DueTime = day is null ? null : t.DueTime });
    }

    /// <summary>The time it is due by, as typed ("14:00", "2pm", "9"); empty for any time that day.</summary>
    [ObservableProperty] public partial string TimeText { get; set; }

    /// <summary>What was typed isn't a time; the task's time is left as it was.</summary>
    [ObservableProperty] public partial bool TimeProblem { get; private set; }

    partial void OnTimeTextChanged(string value)
    {
        if (loading)
            return;
        var time = ProjectRules.DueTimeTyped(value, CultureInfo.CurrentCulture, out var ok);
        TimeProblem = !ok;
        if (ok && HasDue && time != Task.DueTime)
            Change(t => t with { DueTime = time });
    }

    private void Change(Func<ProjectTask, ProjectTask> change)
    {
        if (todo is not null)
        {
            ChangeTodo(change(Task));
            return;
        }
        if (services.Projects.ChangeTask(Task.Id, change).Saved is { } saved)
            Task = saved;
    }

    private void ChangeTodo(ProjectTask changed)
    {
        if (services.Store.ListTasks().FirstOrDefault(t => t.Id == todo!.Id) is not { } before)
            return;
        services.Store.ChangeTask(before.Id, t => t with
        {
            Title = changed.Title, Due = changed.Due, DueTime = changed.DueTime, Done = changed.Done, DoneAt = changed.Done ? t.DoneAt ?? DateTimeOffset.UtcNow : null,
        });
        Task = changed;
        TaskMoving.TodosChanged(services);
        services.OfferUndo(changed.Done && !before.Done ? $"Ticked off {changed.Title}" : $"Changed {changed.Title}", () =>
        {
            services.Store.ChangeTask(before.Id, t => t with { Title = before.Title, Due = before.Due, DueTime = before.DueTime, Done = before.Done, DoneAt = before.DoneAt });
            TaskMoving.TodosChanged(services);
        });
    }

    [RelayCommand]
    private void Open()
    {
        if (todo is not null)
            services.Go.EditToDo(todo.Id);
        else
            services.Go.ProjectTask(Task.Id);
    }
}

/// <summary>A heading inside a project's widget.</summary>
public sealed record TaskHeadingLine(string Name);

/// <summary>My tasks across projects by when they're due, or one project's open tasks under their headings.</summary>
public sealed partial class TasksBody : WidgetBody
{
    private readonly AppServices services;
    private readonly string? projectId;
    private readonly PageFocus? focus;

    /// <param name="focus">On a page for a project or client, my tasks only there.</param>
    public TasksBody(AppServices services, string? projectId, PageFocus? focus = null)
    {
        this.services = services;
        this.projectId = projectId;
        this.focus = projectId is null ? focus : null;
        services.Projects.Changed += ProjectsChanged;
        // My own to-dos are in no project, so they are heard of another way.
        if (projectId is null)
            services.RepliesChanged += Refresh;
        Refresh();
    }

    private bool typing, waiting;

    /// <summary>
    /// A name or time is being typed on the widget: a change from elsewhere waits until the cursor leaves it, as listing
    /// the tasks again would throw the typing away.
    /// </summary>
    public void SetTyping(bool now)
    {
        typing = now;
        if (typing || !waiting)
            return;
        waiting = false;
        Refresh();
    }

    public ObservableCollection<object> Lines { get; } = [];

    [ObservableProperty] public partial string Heading { get; private set; } = "";
    [ObservableProperty] public partial string Empty { get; private set; } = "";

    public override string? Title => projectId is null && focus is null ? null : Heading;

    private void ProjectsChanged(string? id)
    {
        if (projectId is null || id is null || id == projectId)
            Refresh();
    }

    public override void Refresh()
    {
        if (typing)
        {
            waiting = true;
            return;
        }
        Lines.Clear();
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (projectId is null)
            ShowMine(today);
        else
            ShowProject(today);
        OnPropertyChanged(nameof(Title));
    }

    private void ShowMine(DateOnly today)
    {
        var projects = services.Projects.Projects().ToDictionary(p => p.Id);
        var mine = services.Projects.Mine(services.Me().Id);
        if (focus is { } only)
        {
            mine = [.. mine.Where(t => only.Holds(t, id => projects.GetValueOrDefault(id)?.ClientId))];
            Heading = "My tasks, " + FocusName(services, only);
        }
        // My own to-dos too, as My tasks has them; on a page for a client, those about that client.
        var todos = services.Store.ListTasks().Where(t => !t.Done && (focus is null
            || (focus.ProjectId is null && focus.ClientId is { } client && services.Clients.Find(t.Customer)?.Id == client))).ToList();
        foreach (var (group, items) in MyWork.ByWhen(mine, todos, today, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek))
        {
            Lines.Add(new TaskHeadingLine(group));
            foreach (var item in items)
            {
                if (item.Todo is { } todo)
                {
                    Lines.Add(new TaskLine(MyWork.ToTask(todo, "", services.Me().Id, null, todo.Id), todo.Customer ?? "", group == "Overdue", services, todo));
                    continue;
                }
                var task = item.Task!;
                // On a project's page every task is that project's, so it isn't named on each line.
                Lines.Add(new TaskLine(task, focus?.ProjectId is null ? projects.GetValueOrDefault(task.ProjectId)?.Name ?? "" : "", group == "Overdue", services));
            }
        }
        Empty = Lines.Count > 0 ? "" : focus is null ? "Nothing given to you right now." : "Nothing given to you here right now.";
    }

    /// <summary>The page's project by name, or its client's.</summary>
    public static string FocusName(AppServices services, PageFocus focus) =>
        (focus.ProjectId is { } project ? services.Projects.Get(project)?.Name : null)
        ?? (focus.ClientId is { } client ? services.Clients.Get(client)?.Name : null)
        ?? "this page";

    private void ShowProject(DateOnly today)
    {
        if (services.Projects.Get(projectId!) is not { } project)
        {
            Heading = "A project";
            Empty = "This project was deleted. Remove the widget, or pick another.";
            return;
        }
        Heading = project.Name;
        var tasks = services.Projects.AllTasks(project.Id).Where(t => t.ParentId is null).ToList();
        foreach (var (heading, list) in ProjectRules.Sections(services.Projects.Headings(project.Id), tasks))
        {
            var open = list.Where(t => !t.Done).ToList();
            if (open.Count == 0)
                continue;
            if (heading is not null)
                Lines.Add(new TaskHeadingLine(heading.Name));
            foreach (var task in open)
                Lines.Add(new TaskLine(task, "", task.Due < today, services));
        }
        var done = tasks.Count(t => t.Done);
        Empty = Lines.Count > 0 ? "" : tasks.Count == 0 ? "No tasks yet." : $"All {done} done.";
    }

    public override void Dispose()
    {
        services.Projects.Changed -= ProjectsChanged;
        services.RepliesChanged -= Refresh;
        base.Dispose();
    }
}

/// <summary>What's booked and due today, like Overview's Today.</summary>
public sealed partial class TodayBody : WidgetBody
{
    private readonly AppServices services;

    private readonly PageFocus? focus;

    /// <param name="focus">On a page for a project or client, only what is theirs today.</param>
    public TodayBody(AppServices services, PageFocus? focus = null)
    {
        this.services = services;
        this.focus = focus;
        Rows = new(Items, FirstShown);
        Refresh();
    }

    public override string? Title => focus is null ? null : "Today, " + TasksBody.FocusName(services, focus);

    private const int FirstShown = 12;

    /// <summary>Show more and Show fewer under the list: a long day shows its first few until asked for all.</summary>
    public FirstFewList<AgendaItemViewModel> Rows { get; }

    public ObservableCollection<AgendaItemViewModel> Items { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    public override void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var keep = focus is null ? null : new FocusLookup(services, focus, services.Store.ListEvents(today, today));
        Rows.Set(TodayList.Items(services, Refresh, keep is null ? null : keep.Keeps));
        IsEmpty = Items.Count == 0;
    }
}

/// <summary>A day in the month widget: its number, and a dot for each thing on it (up to three).</summary>
public sealed record MonthDay(DateOnly Date, bool IsToday, bool IsOtherMonth, int Count)
{
    public string Number => Date.Day.ToString(CultureInfo.CurrentCulture);
    public bool HasItems => Count > 0;
    public string Tip => Count switch
    {
        0 => Date.ToString("dddd d MMMM", CultureInfo.CurrentCulture),
        1 => Date.ToString("dddd d MMMM", CultureInfo.CurrentCulture) + ": 1 thing",
        _ => Date.ToString("dddd d MMMM", CultureInfo.CurrentCulture) + $": {Count} things",
    };
}

/// <summary>This month at a glance: each day with a dot where something is on. A click opens Calendar.</summary>
public sealed partial class MonthBody : WidgetBody
{
    private readonly AppServices services;

    private readonly PageFocus? focus;

    /// <param name="focus">On a page for a project or client, only what is theirs counts.</param>
    public MonthBody(AppServices services, PageFocus? focus = null)
    {
        this.services = services;
        this.focus = focus;
        Refresh();
    }

    public ObservableCollection<MonthDay> Days { get; } = [];

    [ObservableProperty] public partial string MonthTitle { get; private set; } = "";

    public override string? Title => MonthTitle;

    public static IReadOnlyList<string> WeekdayLetters => CalendarViewModel.WeekdayNames;

    public override void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (first, last) = Agenda.MonthGrid(today.Year, today.Month);
        var events = services.Store.ListEvents(first, last);
        var keep = focus is null ? null : new FocusLookup(services, focus, events);
        var counts = Agenda.Build(first, last, events, services.Store.ListTasks(), services.Documents.List(),
                services.Projects.Agenda(first, last, services.Me().Id))
            .Where(i => !i.Done && (keep is null || keep.Keeps(i))).GroupBy(i => i.Date).ToDictionary(g => g.Key, g => g.Count());
        Days.Clear();
        for (var day = first; day <= last; day = day.AddDays(1))
            Days.Add(new MonthDay(day, day == today, day.Month != today.Month, counts.GetValueOrDefault(day)));
        MonthTitle = today.ToString("MMMM yyyy", CultureInfo.CurrentCulture) + (focus is null ? "" : ", " + TasksBody.FocusName(services, focus));
        OnPropertyChanged(nameof(Title));
    }

    [RelayCommand]
    private void OpenCalendar() => services.Go.To(Page.Calendar);
}

/// <summary>A note on the page: what's typed is kept a moment after typing stops.</summary>
public sealed partial class NoteBody : WidgetBody
{
    private readonly string widgetId;
    private readonly MyPagesViewModel page;
    private readonly DispatcherTimer typing = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private bool loading = true;

    public NoteBody(Widget widget, MyPagesViewModel page)
    {
        widgetId = widget.Id;
        this.page = page;
        Document = MyPages.NoteOf(widget);
        loading = false;
        typing.Tick += (_, _) => Keep();
    }

    /// <summary>The note with its formatting, as the Notes page's editor works on it: bold, lists, checklists, links.</summary>
    [ObservableProperty] public partial Webignite.Core.Writing.RichDocument Document { get; set; }

    /// <summary>Goes up each time the editor changes the note, which is when it is kept.</summary>
    [ObservableProperty] public partial int Revision { get; set; }

    /// <summary>The note as plain words. Setting it replaces the note, as typing it afresh would.</summary>
    public string Text
    {
        get => Webignite.Core.Writing.RichText.ToText(Document).TrimEnd();
        set
        {
            Document = Webignite.Core.Writing.RichText.FromText(value);
            Revision++;
        }
    }

    public bool HasTyped { get; private set; }

    partial void OnRevisionChanged(int value)
    {
        if (loading || value <= 0)
            return;
        HasTyped = true;
        typing.Stop();
        typing.Start();
    }

    public override void Keep()
    {
        typing.Stop();
        if (!HasTyped)
            return;
        HasTyped = false;
        page.SetNote(widgetId, Text, Webignite.Core.Writing.RichHtml.Write(Document, Webignite.Core.Writing.RichHtml.ToDataAddress));
    }

    public override void Dispose()
    {
        Keep();
        typing.Stop();
        base.Dispose();
    }
}

/// <summary>The calculator, as in its own window.</summary>
public sealed class CalculatorBody(ToolsViewModel tools) : WidgetBody
{
    public CalculatorToolViewModel Tools { get; } = tools.Calculator;
}

/// <summary>A small tool, as in its own window; the page's template picks its screen by what <see cref="Tool"/> is.</summary>
public sealed class ToolBody(ViewModelBase tool) : WidgetBody
{
    public ViewModelBase Tool { get; } = tool;
}

/// <summary>
/// How far a project is: the share of its tasks done, its milestones in order, and its late tasks. A click opens the
/// project or the task.
/// </summary>
public sealed partial class ProgressBody : WidgetBody
{
    private readonly AppServices services;
    private readonly string? projectId;

    public ProgressBody(AppServices services, string? projectId)
    {
        this.services = services;
        this.projectId = projectId;
        services.Projects.Changed += ProjectsChanged;
        Refresh();
    }

    public string? Name { get; private set; }
    public override string? Title => Name ?? "A project's progress";
    public bool IsMissing => Name is null;

    public double Share { get; private set; }
    public string Percent => $"{Math.Floor(Share * 100):0}%";

    /// <summary>"12 of 20 tasks done", "No tasks yet".</summary>
    public string Done { get; private set; } = "";

    public IReadOnlyList<ProgressLine> Milestones { get; private set; } = [];
    public bool HasMilestones => Milestones.Count > 0;
    public IReadOnlyList<ProgressLine> Late { get; private set; } = [];
    public bool HasLate => Late.Count > 0;
    public string LateText => Webignite.Core.Wording.Count(Late.Count, "task") + " late";

    private void ProjectsChanged(string? id)
    {
        if (id is null || id == projectId)
            Refresh();
    }

    public override void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var project = services.Projects.Projects().FirstOrDefault(p => p.Id == projectId && p.Deleted is null);
        Name = project?.Name;
        var tasks = project is null ? [] : services.Projects.EveryTask().Where(t => t.ProjectId == project.Id && t.Deleted is null).ToList();
        var progress = Webignite.Core.Projects.ProjectOverview.Progress(tasks, today);
        Share = progress.Share;
        Done = progress.Total == 0 ? "No tasks yet" : $"{progress.Done} of {Webignite.Core.Wording.Count(progress.Total, "task")} done";
        Milestones = [.. Webignite.Core.Projects.ProjectOverview.Milestones(tasks).Select(t => new ProgressLine(t, today, services))];
        // A late milestone is already marked among the milestones.
        Late = [.. tasks.Where(t => !t.Done && !t.Milestone && t.Due < today).OrderBy(t => t.Due).Select(t => new ProgressLine(t, today, services))];
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Open()
    {
        if (Name is not null && projectId is not null)
            services.Go.Project(projectId);
    }

    public override void Dispose()
    {
        services.Projects.Changed -= ProjectsChanged;
        base.Dispose();
    }
}

/// <summary>A milestone or a late task on the progress widget.</summary>
public sealed partial class ProgressLine(Webignite.Core.Projects.ProjectTask task, DateOnly today, AppServices services)
{
    public string Name => task.Title;
    public bool IsDone => task.Done;
    public bool IsLate => !task.Done && task.Due < today;
    public bool IsAhead => !task.Done && !IsLate;
    public string When => task.Done ? "Done" : task.Due is { } due ? IsLate ? Webignite.Core.Wording.Days(today.DayNumber - due.DayNumber) + " late" : due.ToString("d MMM", CultureInfo.CurrentCulture) : "No date";

    [RelayCommand]
    private void Open() => services.Go.ProjectTask(task.Id);
}

/// <summary>The colours tool, as in its own window.</summary>
public sealed class ColoursBody(ToolsViewModel tools) : WidgetBody
{
    public ColoursToolViewModel Tools { get; } = tools.Colours;
}

/// <summary>The time timer: start it with a note, stop it to keep the time, as on the Time page.</summary>
public sealed partial class TimerBody(AppServices services) : WidgetBody
{
    public TimerClock Timer { get; } = services.Timer;

    [ObservableProperty] public partial string Note { get; set; } = "";
    [ObservableProperty] public partial string Message { get; private set; } = "";

    [RelayCommand]
    private void Start()
    {
        if (Timer.IsRunning)
            return;
        Timer.Start(new RunningTimer { Started = DateTimeOffset.Now, Note = Note.Trim() });
        Message = "";
    }

    [RelayCommand]
    private void Stop()
    {
        var entry = Timer.StopAndKeep(Note.Trim());
        Message = entry is null ? "Stopped within half a minute, so nothing was kept." : $"Kept {TimeRules.Format(entry.Minutes)}.";
        if (entry is not null)
            Note = "";
    }
}

/// <summary>One client's card: who to talk to and how, with a way to their page or a new mail.</summary>
public sealed partial class ClientBody : WidgetBody
{
    private readonly AppServices services;
    private readonly string? clientId;

    public ClientBody(AppServices services, string? clientId)
    {
        this.services = services;
        this.clientId = clientId;
        Refresh();
    }

    [ObservableProperty] public partial Client? Client { get; private set; }

    public override string? Title => Client?.Name ?? "A client";

    public bool IsMissing => Client is null;
    public string Person => Client?.ContactPerson ?? "";
    public string Email => Client?.Email ?? "";
    public string Phone => Client?.Phone ?? "";
    public string Website => Client?.Website ?? "";
    public string Notes => Client?.Notes ?? "";

    public override void Refresh()
    {
        Client = clientId is null ? null : services.Clients.List().FirstOrDefault(c => c.Id == clientId);
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Open()
    {
        if (Client is { } client)
            services.Go.Client(client);
    }

    [RelayCommand]
    private void Write()
    {
        if (Client is { } client && Webignite.Core.Mail.Recipients.Of(client) is { Count: > 0 } people)
            services.Go.WriteMail(people);
    }
}

/// <summary>
/// A client's quotes and invoices that want something: late and owed invoices with a reminder to draft, quotes
/// waiting with a follow-up to draft, and drafts not sent yet. A click opens one. Nothing is sent from here.
/// </summary>
public sealed partial class ClientMoneyBody : WidgetBody
{
    private const int Shown = 20;
    private readonly AppServices services;
    private readonly string? clientId;

    public ClientMoneyBody(AppServices services, string? clientId)
    {
        this.services = services;
        this.clientId = clientId;
        Refresh();
    }

    public ObservableCollection<FigureRow> Rows { get; } = [];

    [ObservableProperty] public partial string Heading { get; private set; } = "A client's quotes and invoices";
    [ObservableProperty] public partial string Summary { get; private set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial string EmptyText { get; private set; } = "";

    public Client? Client { get; private set; }

    public override string? Title => Heading;

    public override void Refresh()
    {
        Rows.Clear();
        Client = clientId is null ? null : services.Clients.Get(clientId);
        if (Client is not { } client)
        {
            Heading = "A client's quotes and invoices";
            Summary = "";
            EmptyText = "This client is no longer in the app.";
            IsEmpty = true;
            OnPropertyChanged(nameof(Title));
            return;
        }
        var today = DateOnly.FromDateTime(DateTime.Today);
        var rows = Webignite.Core.Overview.BusinessCards.ForClient(services.Documents.List(), client, today, services.Clients.List());
        foreach (var (stored, state) in rows.Take(Shown))
            Rows.Add(FigureRow.ForDocument(services, stored, Webignite.Core.Overview.BusinessCards.ClientDetail(stored, state, today),
                state == Webignite.Core.Overview.ClientDocumentState.Late,
                state switch
                {
                    Webignite.Core.Overview.ClientDocumentState.Late => "Draft a reminder",
                    Webignite.Core.Overview.ClientDocumentState.QuoteWaiting => "Draft a follow-up",
                    _ => null,
                }));
        Heading = "Quotes and invoices, " + client.Name;
        Summary = Webignite.Core.Overview.BusinessCards.ClientLine(rows);
        EmptyText = "Nothing owed, waiting or in draft for this client.";
        IsEmpty = Rows.Count == 0;
        OnPropertyChanged(nameof(Title));
    }

    [RelayCommand]
    private void OpenClient()
    {
        if (Client is { } client)
            services.Go.Client(client);
    }
}

/// <summary>Overview's Needs you: what wants doing, each with a way to it.</summary>
public sealed partial class NeedsYouBody : WidgetBody
{
    private readonly AppServices services;

    private readonly PageFocus? focus;

    /// <param name="focus">On a page for a project or client, only the lines about them.</param>
    public NeedsYouBody(AppServices services, PageFocus? focus = null)
    {
        this.services = services;
        this.focus = focus;
        services.RepliesChanged += Refresh;
        Refresh();
    }

    public ObservableCollection<SummaryLineViewModel> Lines { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    public override string? Title => focus is null ? null : "Needs you, " + TasksBody.FocusName(services, focus);

    public override void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        Lines.Clear();
        var keep = focus is null ? null : new FocusLookup(services, focus, []);
        foreach (var line in Webignite.Core.Overview.MorningSummary.Build(Summaries.Input(services, today, services.Documents.List())))
            if (keep is null || keep.Keeps(line))
                Lines.Add(new SummaryLineViewModel(line, services));
        OnPropertyChanged(nameof(Title));
        IsEmpty = Lines.Count == 0;
    }

    public override void Dispose()
    {
        services.RepliesChanged -= Refresh;
        base.Dispose();
    }
}

/// <summary>A mail in the inbox widget: who from, what about, when; a click opens it in Mail.</summary>
public sealed partial class MailLine(Webignite.Core.Mail.MailSummary mail, AppServices services)
{
    public string From => mail.From is { } from ? string.IsNullOrWhiteSpace(from.Name) ? from.Address : from.Name! : "";
    public string Subject => mail.Subject.Length > 0 ? mail.Subject : "(no subject)";
    public bool Unread => !mail.Seen;

    public string When => mail.Date.LocalDateTime.Date == DateTime.Today
        ? mail.Date.LocalDateTime.ToString("HH:mm", CultureInfo.CurrentCulture)
        : mail.Date.LocalDateTime.ToString("d MMM", CultureInfo.CurrentCulture);

    [RelayCommand]
    private void Open() => services.Go.Mail(mail);
}

/// <summary>The newest mail across every inbox, unread in bold; or, given a client, the newest mail to and from that client in any folder.</summary>
public sealed partial class MailBody : WidgetBody
{
    private const int Shown = 30;
    private readonly AppServices services;
    private readonly string? clientId;
    private readonly bool forClient;
    private readonly string? projectId;

    public MailBody(AppServices services)
    {
        this.services = services;
        Refresh();
    }

    /// <summary>
    /// The inbox widget on a page for a project or client: the mail filed under the project, or with only a
    /// client, the mail to and from them.
    /// </summary>
    public MailBody(AppServices services, PageFocus focus)
    {
        this.services = services;
        projectId = focus.ProjectId;
        clientId = focus.ClientId;
        forClient = projectId is null;
        Refresh();
    }

    public MailBody(AppServices services, string? clientId)
    {
        this.services = services;
        this.clientId = clientId;
        forClient = true;
        Refresh();
    }

    public ObservableCollection<MailLine> Lines { get; } = [];

    [ObservableProperty] public partial string Heading { get; private set; } = "Mail inbox";
    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    /// <summary>What to say when there is nothing to list.</summary>
    [ObservableProperty] public partial string EmptyText { get; private set; } = "No mail here yet. Add a mailbox under Mail.";

    /// <summary>The client whose mail this is; null for the inbox widget, or when the client has gone.</summary>
    public Client? Client { get; private set; }
    public bool IsForClient => forClient;
    public bool CanWrite => Client is { Email.Length: > 0 };
    public string OpenText => projectId is not null ? "Open in Mail" : forClient ? "Open the client" : "Open Mail";

    public override string? Title => Heading;

    public override void Refresh()
    {
        Lines.Clear();
        if (projectId is not null)
            ShowProject();
        else if (forClient)
            ShowClient();
        else
        {
            var inbox = Summaries.Inbox(services, Shown);
            foreach (var mail in inbox.OrderByDescending(m => m.Date).Take(Shown))
                Lines.Add(new MailLine(mail, services));
            var unread = inbox.Count(m => !m.Seen);
            Heading = unread == 0 ? "Mail inbox" : $"Mail inbox, {unread} unread";
        }
        IsEmpty = Lines.Count == 0;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanWrite));
    }

    // Mail filed under the project, in whichever folder it sits, newest first.
    private void ShowProject()
    {
        Client = clientId is null ? null : services.Clients.Get(clientId);
        var project = services.Projects.Get(projectId!);
        var name = project?.Name ?? "this project";
        var focus = new PageFocus(clientId, projectId);
        var found = services.Store.FindMail(services.Store.ListMailAccounts().Select(a => a.Id), m => focus.Holds(m, null), Shown);
        foreach (var mail in found.OrderByDescending(m => m.Date).Take(Shown))
            Lines.Add(new MailLine(mail, services));
        var unread = found.Count(m => !m.Seen);
        Heading = unread == 0 ? $"Mail, {name}" : $"Mail, {name}, {unread} unread";
        EmptyText = project is null
            ? "This project is no longer in the app."
            : "No mail filed under this project yet. In Mail, right-click a mail and pick File under a project.";
    }

    // Mail to or from the client's own addresses and domain, wherever it was filed, newest first.
    private void ShowClient()
    {
        Client = clientId is null ? null : services.Clients.List().FirstOrDefault(c => c.Id == clientId);
        if (Client is not { } client)
        {
            Heading = "A client's mail";
            EmptyText = "This client is no longer in the app.";
            return;
        }
        var theirs = new Webignite.Core.Mail.ClientMail(client);
        var found = theirs.IsEmpty ? [] : services.Store.FindMail(services.Store.ListMailAccounts().Select(a => a.Id), theirs.Matches, Shown);
        foreach (var mail in found.OrderByDescending(m => m.Date).Take(Shown))
            Lines.Add(new MailLine(mail, services));
        var unread = found.Count(m => !m.Seen);
        Heading = unread == 0 ? $"Mail, {client.Name}" : $"Mail, {client.Name}, {unread} unread";
        EmptyText = theirs.IsEmpty
            ? "This client has no email address or website yet, so their mail can't be told apart. Add one on the client."
            : "No mail to or from this client yet.";
    }

    [RelayCommand]
    private void OpenMail()
    {
        if (projectId is not null)
            services.Go.MailGroup(Webignite.Core.Mail.MailProjects.Keyword(projectId));
        else if (!forClient)
            services.Go.To(Page.Mail);
        else if (Client is { } client)
            services.Go.Client(client);
    }

    /// <summary>A new mail to the client. Nothing is sent until Send is clicked.</summary>
    [RelayCommand]
    private void Write()
    {
        if (Client is { } client && Webignite.Core.Mail.Recipients.Of(client) is { Count: > 0 } people)
            services.Go.WriteMail(people);
    }
}

/// <summary>
/// A small file explorer: a folder's files and folders, folders first. A folder opens in place and the arrow goes
/// back up; a file opens in its program, and drags out to mail or another program. It remembers its folder and
/// follows changes to it while the page is open; closing the page lets the watcher go.
/// </summary>
public sealed partial class FilesBody : WidgetBody
{
    private readonly string widgetId;
    private readonly AppServices services;
    private readonly MyPagesViewModel page;
    private Webignite.Desktop.Files.FolderWatch? watcher;
    private readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private int reading;

    // Set once the page lets the widget go: changes still on their way from the watcher, and reads still going,
    // then do nothing, so the timer isn't started again after it's been stopped.
    private bool disposed;

    /// <param name="focus">On a page for a project or client, a new widget starts in the project's or client's folder.</param>
    public FilesBody(Widget widget, AppServices services, MyPagesViewModel page, PageFocus? focus = null)
    {
        widgetId = widget.Id;
        this.services = services;
        this.page = page;
        settle.Tick += (_, _) =>
        {
            settle.Stop();
            if (!disposed)
                Refresh();
        };
        Folder = MyPages.StartFolder(widget.Target, Directory.Exists, FocusFolder(services, focus) ?? Webignite.Desktop.Files.FileOps.ClientRoot(services.Settings.Files),
            Webignite.Data.OwnPlaces.Folder(Environment.SpecialFolder.MyDocuments));
        services.FilesMoved += Follow;
        Watch();
        Refresh();
    }

    // Renamed or moved in Files: the widget goes along.
    private void Follow(IReadOnlyList<(string From, string To)> moves) => Go(Webignite.Core.Files.FilePaths.Follow(Folder, moves));

    // The project's folder when it is known for sure, else its client's.
    private static string? FocusFolder(AppServices services, PageFocus? focus)
    {
        if (focus is null)
            return null;
        if (focus.ProjectId is { } id && services.Projects.Get(id) is { } project
            && Webignite.Desktop.Files.FolderOffers.Of(services, project) is { Fit: Webignite.Core.Files.ClientFolders.Fit.Sure, Folder: { } folder } && Directory.Exists(folder))
            return folder;
        return Webignite.Desktop.Files.FolderOffers.FolderOf(services, focus.ClientId is { } client ? services.Clients.Get(client) : null);
    }

    public ObservableCollection<FileLine> Lines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderName), nameof(CanGoUp))]
    public partial string Folder { get; private set; }

    public string FolderName => Webignite.Core.Files.FilePaths.Crumbs(Folder) is { Count: > 0 } crumbs ? crumbs[^1].Name : Folder;
    public bool CanGoUp => Webignite.Core.Files.FilePaths.Parent(Folder) is not null;

    public override string? Title => FolderName;

    [ObservableProperty] public partial string Empty { get; private set; } = "";

    public bool IsEmpty => Empty.Length > 0;

    partial void OnEmptyChanged(string value) => OnPropertyChanged(nameof(IsEmpty));

    /// <summary>Reads the folder off the screen's thread; a newer read wins over one still going.</summary>
    public override void Refresh() => ReadAsync().Forget("Reading a folder for the Files widget");

    private async Task ReadAsync()
    {
        if (disposed)
            return;
        var mine = ++reading;
        var folder = Folder;
        IReadOnlyList<Webignite.Core.Files.FileEntry>? entries = null;
        var problem = "";
        await Task.Run(() =>
        {
            try
            {
                entries = Webignite.Core.Files.FileLists.Sort(Webignite.Desktop.Files.FileOps.List(folder), Webignite.Core.Files.FileSort.Name, false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                problem = Directory.Exists(folder) ? "This folder can't be read." : "This folder isn't there any more. Pick another.";
            }
        });
        if (mine != reading || disposed)
            return;
        Lines.Clear();
        foreach (var entry in entries ?? [])
            Lines.Add(new FileLine(entry, this));
        Empty = problem.Length > 0 ? problem : Lines.Count == 0 ? "Nothing in this folder yet." : "";
    }

    /// <summary>Shows another folder, and keeps it with the page.</summary>
    public void Go(string folder)
    {
        if (string.Equals(folder, Folder, StringComparison.OrdinalIgnoreCase))
            return;
        Folder = folder;
        OnPropertyChanged(nameof(Title));
        page.SetTarget(widgetId, folder);
        Watch();
        Refresh();
    }

    [RelayCommand]
    private void Up()
    {
        if (Webignite.Core.Files.FilePaths.Parent(Folder) is { } parent)
            Go(parent);
    }

    [RelayCommand]
    private void OpenInFiles() => services.Go.Folder(Folder);

    internal void OpenInFiles(string folder) => services.Go.Folder(folder);

    private void Watch()
    {
        watcher?.Dispose();
        watcher = null;
        if (!Directory.Exists(Folder))
            return;
        try
        {
            Webignite.Desktop.Files.FolderWatch? watching = null;
            // Too many changes at once, or the folder gone or unreachable for a moment: read it again and watch
            // it afresh, unless the widget has moved on to another folder or been let go meanwhile.
            watching = watcher = new Webignite.Desktop.Files.FolderWatch(Folder, _ => Dispatcher.UIThread.Post(Settle), e => Dispatcher.UIThread.Post(() =>
            {
                if (disposed || !ReferenceEquals(watcher, watching))
                    return;
                Webignite.Data.AppLog.Write("Watching a folder for the Files widget", e);
                Watch();
                Refresh();
            }));
        }
        catch (Exception e) when (Webignite.Desktop.Files.FolderWatch.CantWatch(e))
        {
            Webignite.Data.AppLog.Write("Watching a folder for the Files widget", e);
        }
    }

    // A change seen: read the folder once things have been quiet a moment.
    private void Settle()
    {
        if (disposed)
            return;
        settle.Stop();
        settle.Start();
    }

    public override void Dispose()
    {
        disposed = true;
        settle.Stop();
        services.FilesMoved -= Follow;
        watcher?.Dispose();
        watcher = null;
        base.Dispose();
    }
}

/// <summary>A file or folder in the Files widget.</summary>
public sealed partial class FileLine(Webignite.Core.Files.FileEntry entry, FilesBody body) : ObservableObject
{
    public Webignite.Core.Files.FileEntry Entry { get; } = entry;
    public FilesBody Body { get; } = body;
    public string Name => Entry.Name;
    public string Path => Entry.Path;
    public bool IsFolder => Entry.IsFolder;
    public bool IsFile => !Entry.IsFolder;
    public string About => Entry.IsFolder ? "Folder" : Webignite.Core.Files.FileSizes.Format(Entry.Size);

    /// <summary>A folder opens in the widget; a file opens in its program.</summary>
    [RelayCommand]
    private void Open()
    {
        if (IsFolder)
            Body.Go(Path);
        else if (File.Exists(Path))
            Webignite.Desktop.Files.FileOps.Open(Path);
        else
            Body.Refresh();
    }

    /// <summary>The Files page, at the folder or the folder the file is in.</summary>
    [RelayCommand]
    private void ShowInFiles() => Body.OpenInFiles(IsFolder ? Path : Webignite.Core.Files.FilePaths.Parent(Path) ?? Path);
}

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Layout;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// The Client tab of a project: what goes back and forth with the client while the work runs, a card for each, shown
// while its feature is switched on. Overview has a line for each that leads here.
public sealed partial class ProjectClientPart(AppServices services, ProjectsViewModel page) : ViewModelBase
{
    public ProjectNeedsPart Needs { get; } = new(services, page);
    public ProjectFormsPart Forms { get; } = new(services, page);
    public ProjectFeedbackPart Feedback { get; } = new(services, page);
    public ProjectSessionsPart Sessions { get; } = new(services, page);

    /// <summary>The tab is there: one of its cards is switched on, and the project has a client or something kept here.</summary>
    public bool Shows => (Needs.Shows || Forms.Shows || Feedback.Shows || Sessions.Shows) && page.open is { } project
        && (Sessions.HasAny(services.Projects.Get(project.Id) ?? project) || project.ClientId is not null || project.People.Count > 0 || project.NeedsMailed is not null
            || services.Projects.AllTasks(project.Id).Any(t => (t.ClientNeed && Needs.Shows) || (t.IsForm && Forms.Shows)));

    /// <summary>This part while the tab is on screen, else null so nothing is built for it.</summary>
    [ObservableProperty] public partial ProjectClientPart? OnScreen { get; private set; }

    /// <summary>Overview's lines: where each card stands.</summary>
    public ObservableCollection<ClientLine> Lines { get; } = [];

    public bool HasLines => Lines.Count > 0;

    /// <summary>Fills the cards, while the tab shows.</summary>
    internal void Load()
    {
        OnPropertyChanged(nameof(Shows));
        OnScreen = page.IsClient && page.open is not null ? this : null;
        if (OnScreen is null)
            return;
        Needs.Load();
        Forms.Load();
        Feedback.Load();
        Sessions.Load();
    }

    /// <summary>What was half typed here for the project.</summary>
    internal void BringBack(string projectId)
    {
        Needs.BringBack(projectId);
        Forms.BringBack(projectId);
        Sessions.BringBack(projectId);
        Load();
    }

    internal void LoadLines()
    {
        Lines.Clear();
        if (page.open is { } project && Shows)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var tasks = services.Projects.AllTasks(project.Id);
            if (Needs.Shows)
                Lines.Add(new ClientLine("Needed from the client", ClientNeeds.Count(tasks, today), tasks.Any(t => ClientNeeds.IsLate(t, today))));
            if (Forms.Shows)
                Lines.Add(new ClientLine("Forms and surveys", ProjectForms.Count(tasks), tasks.Any(t => ProjectForms.IsPast(t, today))));
            if (Feedback.Shows && services.Projects.Get(project.Id) is { } stored)
                Lines.Add(new ClientLine("Feedback", ProjectFeedback.Summary(stored), false));
            if (Sessions.Shows && services.Projects.Get(project.Id) is { Sessions.Count: > 0 } withMeetings)
                Lines.Add(new ClientLine("Meetings", ProjectSessions.Summary(withMeetings, DateTime.Now), false));
        }
        OnPropertyChanged(nameof(Shows));
        OnPropertyChanged(nameof(HasLines));
    }
}

/// <summary>A card of the Client tab on Overview: its name and where it stands.</summary>
public sealed record ClientLine(string Title, string Text, bool Late);

// Needed from the client (ClientNeeds in Core): what the project waits on, who was asked and by when it's needed. Each
// is a task under its own heading, so its note and files are in the task pane and it shows on My day's Waiting on others.
public sealed partial class ProjectNeedsPart(AppServices services, ProjectsViewModel page) : ViewModelBase
{
    /// <summary>How many that came in show before Show all.</summary>
    public const int CameInShown = 5;

    public ObservableCollection<NeedRow> Outstanding { get; } = [];
    public ObservableCollection<NeedRow> CameIn { get; } = [];

    public bool Shows => services.Settings.Features.Has(Feature.ClientNeeds);

    public bool NothingYet => Outstanding.Count == 0 && CameIn.Count == 0;
    public bool HasOutstanding => Outstanding.Count > 0;
    public bool HasCameIn => CameIn.Count > 0;

    [ObservableProperty] public partial string CountText { get; private set; } = "";

    /// <summary>"List mailed yesterday", or empty while it hasn't been.</summary>
    [ObservableProperty] public partial string MailedText { get; private set; } = "";

    [ObservableProperty] public partial string MoreText { get; private set; } = "";
    [ObservableProperty] public partial bool AllCameIn { get; private set; }

    public bool HasMore => MoreText.Length > 0;

    partial void OnMoreTextChanged(string value) => OnPropertyChanged(nameof(HasMore));

    [ObservableProperty] public partial string NewWhat { get; set; } = "";
    [ObservableProperty] public partial string NewWho { get; set; } = "";
    [ObservableProperty] public partial DateTime? NewBy { get; set; }

    partial void OnNewWhatChanged(string value) => page.HalfTyped("need", value);

    /// <summary>Who it can be asked of: the project's people, then the client's.</summary>
    public ObservableCollection<string> WhoChoices { get; } = [];

    internal void BringBack(string projectId)
    {
        NewWhat = services.HalfTyped("need:" + projectId);
        NewWho = "";
        NewBy = null;
        AllCameIn = false;
    }

    internal void Load()
    {
        OnPropertyChanged(nameof(Shows));
        Outstanding.Clear();
        CameIn.Clear();
        if (page.open is not { } project || !Shows)
            return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var tasks = services.Projects.AllTasks(project.Id);
        foreach (var task in ClientNeeds.Outstanding(tasks))
            Outstanding.Add(new NeedRow(task, today, this));
        var came = ClientNeeds.CameIn(tasks);
        foreach (var task in AllCameIn ? came : came.Take(CameInShown))
            CameIn.Add(new NeedRow(task, today, this));
        MoreText = came.Count <= CameInShown ? "" : AllCameIn ? "Show fewer" : $"Show all {came.Count}";
        CountText = NothingYet ? "" : ClientNeeds.Count(tasks, today);
        MailedText = services.Projects.Get(project.Id)?.NeedsMailed is { } at
            ? $"List mailed {Webignite.Core.Wording.Ago(Math.Max(0, today.DayNumber - DateOnly.FromDateTime(at.LocalDateTime).DayNumber))}" : "";
        FillWho(project);
        OnPropertyChanged(nameof(NothingYet));
        OnPropertyChanged(nameof(HasOutstanding));
        OnPropertyChanged(nameof(HasCameIn));
    }

    private void FillWho(Project project)
    {
        WhoChoices.Clear();
        var on = project.People.Select(p => p.ContactId).OfType<string>().Select(services.Contacts.Get).OfType<Webignite.Core.Clients.Person>();
        var theirs = project.ClientId is { } id ? services.Contacts.List().Where(c => c.ClientId == id) : [];
        foreach (var name in on.Concat(theirs).Select(p => p.Name).Distinct(StringComparer.CurrentCultureIgnoreCase))
            WhoChoices.Add(name);
        if (NewWho.Length == 0 && ProjectMailing.WhoGetsIt(services, project) is { } usual && !usual.Contains('@', StringComparison.Ordinal))
            NewWho = usual;
        else if (NewWho.Length == 0 && project.ClientId is { } client)
            NewWho = services.Clients.Get(client)?.Name ?? "";
    }

    [RelayCommand]
    private void Add()
    {
        if (page.open is not { } project)
            return;
        var (saved, problems) = page.Ours(() => services.Projects.AddNeed(project.Id, NewWhat, NewWho, NewBy is { } by ? DateOnly.FromDateTime(by) : null, DateOnly.FromDateTime(DateTime.Today)));
        page.Message = saved is null ? string.Join(" ", problems) : "";
        if (saved is null)
            return;
        NewWhat = "";
        NewBy = null;
        page.ShowTasks();
    }

    /// <summary>Opens the outstanding list as a mail to the client's people on the project; nothing goes until Send.</summary>
    [RelayCommand]
    private void MailList()
    {
        if (page.open is not { } project)
            return;
        var open = ClientNeeds.Outstanding(services.Projects.AllTasks(project.Id));
        if (open.Count == 0)
            return;
        var ids = open.Select(t => t.Id).ToList();
        var who = ProjectMailing.WhoGetsIt(services, project);
        ProjectMailing.Draft(services, project, services.Settings.ProjectMails.Needs,
            new Dictionary<string, string> { ["List"] = ClientNeeds.MailLines(open) },
            () =>
            {
                services.Projects.NeedsMailed(project.Id, ids, who, DateOnly.FromDateTime(DateTime.Today));
                page.ShowTasks();
            });
    }

    [RelayCommand]
    private void ShowAll()
    {
        AllCameIn = !AllCameIn;
        Load();
    }

    internal void SetCame(ProjectTask task, bool came)
    {
        page.Ours(() => services.Projects.ChangeTask(task.Id, t => t with { Done = came }));
        page.ShowTasks();
    }

    internal void Open(ProjectTask task) => page.OpenTaskById(task.Id);

    internal void Chase(ProjectTask task) => TaskMenus.Chase(services, task);

    internal void Remove(ProjectTask task) => page.DeleteTask(task);

    /// <summary>What came in, kept with it, and it's ticked as in.</summary>
    internal void Attach(ProjectTask task, IReadOnlyList<string> paths)
    {
        var problem = "";
        foreach (var path in paths)
            if (page.Ours(() => services.Projects.Attach(task.Id, path)).Problem is { } wrong)
                problem = wrong;
        if (problem.Length == 0 && paths.Count > 0)
            SetCame(task, true);
        else
            Load();
        page.Message = problem;
    }
}

/// <summary>Something needed from the client: what, who was asked and when, and the day it's needed by; or when it came in.</summary>
public sealed partial class NeedRow(ProjectTask task, DateOnly today, ProjectNeedsPart part)
{
    public ProjectTask Task { get; } = task;
    public string Title => Task.Title;
    public string Line => Task.Done
        ? $"Came in {Webignite.Core.Wording.Ago(Math.Max(0, today.DayNumber - DateOnly.FromDateTime(ClientNeeds.CameAt(Task).LocalDateTime).DayNumber))}"
        : ClientNeeds.AskedLine(Task, today);

    public bool IsLate => ClientNeeds.IsLate(Task, today);
    public string By => Task.Done || Task.Due is not { } due ? "" : IsLate ? $"Needed {Webignite.Core.Wording.DayPut(due, today)}, late" : $"Needed by {Webignite.Core.Wording.Day(due, today)}";
    public bool HasBy => By.Length > 0;

    /// <summary>The note's first line, when it has one.</summary>
    public string Note => Task.Notes.Trim().Split('\n')[0].Trim();
    public bool HasNote => Note.Length > 0;

    public string Files => Task.Attachments.Count switch { 0 => "", 1 => Task.Attachments[0].FileName, var n => $"{n} files" };
    public bool HasFiles => Files.Length > 0;

    public bool IsOut => !Task.Done;
    public bool CanChase => IsOut && Waiting.IsWaiting(Task);

    public bool Came
    {
        get => Task.Done;
        set => part.SetCame(Task, value);
    }

    [RelayCommand]
    private void Open() => part.Open(Task);

    [RelayCommand]
    private void Chase() => part.Chase(Task);

    [RelayCommand]
    private void Remove() => part.Remove(Task);

    public void Attach(IReadOnlyList<string> paths) => part.Attach(Task, paths);
}

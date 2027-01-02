using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Calendar;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Core.Writing;

namespace Webignite.Desktop.ViewModels;

// Meetings (ProjectSessions in Core): what is coming up and what has been, each with notes. A line of the notes marked as
// an action becomes a task of the project, and the notes go out as a mail the person checks and sends.
public sealed partial class ProjectSessionsPart(AppServices services, ProjectsViewModel page) : ViewModelBase
{
    /// <summary>How many that have been show before Show all.</summary>
    public const int PastShown = 5;

    internal static readonly object NotesTyped = new();

    private string? editing;
    private string? open;

    public ObservableCollection<SessionRow> Ahead { get; } = [];
    public ObservableCollection<SessionRow> Past { get; } = [];

    public bool Shows => services.Settings.Features.Has(Feature.Sessions);
    public bool NothingYet => Ahead.Count + Past.Count == 0;
    public bool HasAhead => Ahead.Count > 0;
    public bool HasPast => Past.Count > 0;

    /// <summary>The project has meetings, or one is being added.</summary>
    internal bool HasAny(Project project) => Shows && (IsEditing || project.Sessions.Count > 0);

    [ObservableProperty] public partial string SummaryText { get; private set; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasMore))] public partial string MoreText { get; private set; } = "";
    [ObservableProperty] public partial bool AllPast { get; private set; }
    public bool HasMore => MoreText.Length > 0;

    // The boxes of a new meeting, or of the one being changed.
    [ObservableProperty] public partial bool IsEditing { get; private set; }
    public bool IsNew => editing is null;
    public string SaveText => IsNew ? "Add" : "Save";

    /// <summary>The one being changed is in the diary, where its title, day and time are changed.</summary>
    [ObservableProperty] public partial bool FromDiary { get; private set; }

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial DateTime? Day { get; set; }
    [ObservableProperty] public partial string From { get; set; } = "";
    [ObservableProperty] public partial string To { get; set; } = "";
    [ObservableProperty] public partial string Place { get; set; } = "";
    [ObservableProperty] public partial string Who { get; set; } = "";
    [ObservableProperty] public partial bool InDiary { get; set; } = true;

    partial void OnTitleChanged(string value)
    {
        if (IsEditing && IsNew)
            page.HalfTyped("meeting", value);
    }

    private Project? Project => page.open is { } project ? services.Projects.Get(project.Id) : null;

    internal void BringBack(string projectId)
    {
        open = null;
        AllPast = false;
        Ahead.Clear();
        Past.Clear();
        Fill(null);
        Title = services.HalfTyped("meeting:" + projectId);
        IsEditing = Title.Length > 0;
    }

    internal void Load()
    {
        OnPropertyChanged(nameof(Shows));
        if (Project is not { } project || !Shows)
        {
            Ahead.Clear();
            Past.Clear();
            return;
        }
        page.Ours(() =>
        {
            MeetingLinks.Refresh(services, project);
            return true;
        });
        project = Project!;
        var now = DateTime.Now;
        var tasks = services.Projects.AllTasks(project.Id);
        var past = ProjectSessions.Past(project, now);
        Put(Ahead, ProjectSessions.Ahead(project, now), tasks);
        Put(Past, AllPast ? past : [.. past.Where((s, i) => i < PastShown || s.Id == open)], tasks);
        MoreText = past.Count <= PastShown ? "" : AllPast ? "Show fewer" : $"Show all {past.Count}";
        SummaryText = NothingYet ? "" : ProjectSessions.Summary(project, now);
        OnPropertyChanged(nameof(NothingYet));
        OnPropertyChanged(nameof(HasAhead));
        OnPropertyChanged(nameof(HasPast));
    }

    // The rows already there stay when the same meetings show in the same order, so notes being written keep their place.
    private void Put(ObservableCollection<SessionRow> rows, IReadOnlyList<ProjectSession> sessions, IReadOnlyList<ProjectTask> tasks)
    {
        if (!rows.Select(r => r.Session.Id).SequenceEqual(sessions.Select(s => s.Id)))
        {
            var were = Ahead.Concat(Past).DistinctBy(r => r.Session.Id).ToDictionary(r => r.Session.Id);
            rows.Clear();
            foreach (var session in sessions)
                rows.Add(were.GetValueOrDefault(session.Id) ?? new SessionRow(session, this));
        }
        foreach (var (row, session) in rows.Zip(sessions))
        {
            row.Show(session, ProjectSessions.Tasks(session, tasks), page.IsWaiting(NotesTyped));
            row.IsOpen = session.Id == open;
        }
    }

    private void Fill(ProjectSession? session)
    {
        static string T(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
        editing = session?.Id;
        FromDiary = session?.EventId is { } id && services.Store.GetEvent(id) is not null;
        Title = session?.Title ?? "";
        Day = session?.Date.ToDateTime(TimeOnly.MinValue);
        From = T(session?.Start);
        To = T(session?.End);
        Place = session?.Place ?? "";
        Who = session?.Who ?? "";
        InDiary = true;
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(SaveText));
    }

    [RelayCommand]
    private void StartAdd()
    {
        Fill(null);
        if (Project is { } project)
            Who = string.Join(", ", project.People.Select(p => p.ContactId).OfType<string>().Select(services.Contacts.Get).OfType<Webignite.Core.Clients.Person>().Select(p => p.Name));
        IsEditing = true;
    }

    /// <summary>Add a meeting from the project's menu, on a project with no Client tab yet too.</summary>
    internal void StartFromMenu()
    {
        if (!IsEditing)
            StartAdd();
        page.ClientPart.Load();
        page.ClientViewCommand.Execute(null);
    }

    internal void Edit(ProjectSession session)
    {
        Fill(session);
        IsEditing = true;
    }

    [RelayCommand]
    private void Cancel()
    {
        page.HalfTyped("meeting", "");
        IsEditing = false;
        Fill(null);
        page.Message = "";
        page.ClientPart.Load();
    }

    /// <summary>The last adding of a meeting, for tests.</summary>
    internal Task Saving { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    private void Save() => (Saving = SaveAsync()).Forget("Adding a meeting", tell: true);

    private async Task SaveAsync()
    {
        if (Project is not { } project)
            return;
        page.Message = "";
        if (Typed() is not { } typed)
            return;
        if (editing is { } id)
        {
            page.Ours(() =>
            {
                MeetingLinks.Change(services, project.Id, id, s => s with { Title = typed.Title, Date = typed.Date, Start = typed.Start, End = typed.End, Place = typed.Place, Who = typed.Who });
                return true;
            });
        }
        else
        {
            if (InDiary)
            {
                var diary = services.Settings.Diaries.Calendars.FirstOrDefault(c => !c.Family)?.Key;
                // Nobody is invited from here: that is a mail, and this only writes it in the diary.
                var (made, problem) = await services.GoogleDiaries.AddAsync([new CalendarEvent
                {
                    Id = CalendarEvent.NewId(), Title = typed.Title, Date = typed.Date, Start = typed.Start, End = typed.End, Location = typed.Place.Length > 0 ? typed.Place : null,
                    Attendees = ProjectSessions.People(typed), Customer = project.ClientId is { } client ? services.Clients.Get(client)?.Name : null, Calendar = diary,
                }], [], $"Added {typed.Title} to the project and the diary", () =>
                {
                    MeetingLinks.Drop(services, project.Id, typed.Id);
                    page.Refresh();
                });
                if (made.Count == 0)
                {
                    page.Message = problem ?? "It couldn't be added to the diary.";
                    return;
                }
                typed = typed with { EventId = made[0].Id };
            }
            page.Ours(() => services.Projects.Change(project.Id, p => p with { Sessions = [.. p.Sessions, typed] }));
        }
        if (page.open?.Id != project.Id)
            return;
        Cancel();
        page.ShowTasks();
    }

    // What was typed as a meeting, or null with why said.
    private ProjectSession? Typed()
    {
        if (Title.Trim().Length == 0)
        {
            page.Message = "Type what the meeting is called.";
            return null;
        }
        if (Day is not { } day)
        {
            page.Message = "Pick the day it's on.";
            return null;
        }
        TimeOnly? start = null, end = null;
        if (From.Trim().Length > 0)
        {
            if (!CalendarEvents.TryParseTime(From, out var from))
            {
                page.Message = "Type the time like 9:30 or 14:00, or leave it empty for the whole day.";
                return null;
            }
            start = from;
            end = CalendarEvents.EndOf(from);
            if (To.Trim().Length > 0)
            {
                if (!CalendarEvents.TryParseTime(To, out var to) || to <= from)
                {
                    page.Message = "The end has to be a time after the start, like 11:00.";
                    return null;
                }
                end = to;
            }
        }
        return new ProjectSession
        {
            Id = ProjectRules.NewId(), Title = Title.Trim(), Date = DateOnly.FromDateTime(day), Start = start, End = end, Place = Place.Trim(), Who = ProjectSessions.Names([Who]),
        };
    }

    [RelayCommand]
    private void ShowAll()
    {
        AllPast = !AllPast;
        Load();
    }

    internal void Toggle(SessionRow row)
    {
        page.SaveTyped();
        open = row.IsOpen ? null : row.Session.Id;
        foreach (var other in Ahead.Concat(Past))
            other.IsOpen = other.Session.Id == open;
    }

    /// <summary>Opens a meeting's notes (the calendar's Open the notes, a task's meeting).</summary>
    internal void OpenNotes(string sessionId)
    {
        page.SaveTyped();
        open = sessionId;
        Load();
    }

    internal void NotesChanged() => page.Typed(NotesTyped);

    /// <summary>The notes as typed, saved a moment after typing stops.</summary>
    internal void SaveNotes()
    {
        if (page.open is not { } project || Ahead.Concat(Past).FirstOrDefault(r => r.IsOpen) is not { } row)
            return;
        var notes = row.Document.Clone();
        page.Ours(() =>
        {
            MeetingLinks.Change(services, project.Id, row.Session.Id, s => ProjectSessions.WithNotes(s, notes));
            return true;
        });
        if (Project?.Sessions.FirstOrDefault(s => s.Id == row.Session.Id) is { } saved)
            row.Show(saved, row.Made, keepTyped: true);
    }

    internal void Remove(ProjectSession session)
    {
        if (page.open is not { } project)
            return;
        page.SaveTyped();
        if (Project?.Sessions.FirstOrDefault(s => s.Id == session.Id) is { } now)
            MeetingLinks.Unlink(services, project.Id, now, page.Refresh);
    }

    internal void OpenInDiary(ProjectSession session) => services.Go.Diary(session.Date);

    internal bool IsInDiary(ProjectSession session) => session.EventId is { } id && services.Store.GetEvent(id) is not null;

    internal void Brief(ProjectSession session)
    {
        if (session.EventId is { } id)
            services.Go.Brief(id);
    }

    internal void OpenTask(ProjectTask task) => page.OpenTaskById(task.Id);

    /// <summary>Who an action can be for: the two of us, then the others who were there.</summary>
    internal IReadOnlyList<Choice<ActionFor>> Takers(ProjectSession session)
    {
        var ours = page.People.Where(p => p.Value is not null).ToList();
        return [new Choice<ActionFor>("No one", new ActionFor(null, null)), .. ours.Select(p => new Choice<ActionFor>(p.Label, new ActionFor(p.Value, null))),
            .. ProjectSessions.People(session).Where(n => ours.All(o => !string.Equals(o.Label, n, StringComparison.OrdinalIgnoreCase))).Select(n => new Choice<ActionFor>(n, new ActionFor(null, n)))];
    }

    internal string Me => services.Me().Id;

    /// <summary>
    /// The actions as tasks of the project, in one step with one Undo. One for somebody at the client goes on the list of what
    /// is needed from them, while that is switched on; else it waits on them.
    /// </summary>
    internal void MakeTasks(SessionRow row)
    {
        if (page.open is not { } project || row.Actions.Count == 0)
            return;
        page.SaveTyped();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var needs = services.Settings.Features.Has(Feature.ClientNeeds);
        var made = new List<(string Id, string Action)>();
        var problem = "";
        page.Ours(() =>
        {
            foreach (var action in row.Actions.ToList())
            {
                DateOnly? due = action.Due is { } day ? DateOnly.FromDateTime(day) : null;
                var taker = action.For?.Value;
                var (saved, problems) = taker?.Name is { } name && needs
                    ? services.Projects.AddNeed(project.Id, action.Text, name, due, today)
                    : services.Projects.AddTask(new ProjectTask
                    {
                        Id = ProjectRules.NewId(), ProjectId = project.Id, Title = action.Text, Due = due, SessionId = row.Session.Id,
                        AssignedTo = taker?.Name is not null ? Me : taker?.UserId, WaitingFor = taker?.Name, WaitingSince = taker?.Name is null ? null : today,
                    });
                if (saved is null)
                {
                    problem = string.Join(" ", problems);
                    continue;
                }
                if (saved.SessionId is null)
                    services.Projects.ChangeTask(saved.Id, t => t with { SessionId = row.Session.Id });
                made.Add((saved.Id, action.Text));
            }
            MeetingLinks.Change(services, project.Id, row.Session.Id, s => ProjectSessions.WithMade(s, made.Select(m => m.Action)));
            return true;
        });
        page.ShowTasks();
        page.Message = problem;
        if (made.Count > 0)
            services.OfferUndo($"Made {Wording.Count(made.Count, "task")} from {row.Session.Title}", () =>
            {
                foreach (var (id, _) in made)
                    services.Projects.DeleteTask(id);
                MeetingLinks.Change(services, project.Id, row.Session.Id, s => ProjectSessions.WithoutMade(s, [.. made.Select(m => m.Action)]));
                page.Refresh();
            });
    }

    /// <summary>Opens the notes and actions as a mail to the people who were there; nothing goes until Send.</summary>
    internal void Mail(SessionRow row)
    {
        page.SaveTyped();
        if (Project is not { } project || project.Sessions.FirstOrDefault(s => s.Id == row.Session.Id) is not { } session)
            return;
        var team = services.Team();
        var (notes, actions) = ProjectSessions.MailText(session, services.Projects.AllTasks(project.Id), t => t.WaitingFor ?? (t.AssignedTo is { } id ? team.NameOf(id) : null));
        var (addresses, _) = MeetingLinks.Addresses(services, session);
        ProjectMailing.Draft(services, project, services.Settings.ProjectMails.Meeting, new Dictionary<string, string>
        {
            ["Meeting"] = session.Title, ["Date"] = session.Date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture), ["Notes"] = notes, ["Actions"] = actions,
        }, () =>
        {
            MeetingLinks.Change(services, project.Id, session.Id, s => s with { Mailed = DateTimeOffset.Now });
            page.ShowTasks();
        }, addresses.Count > 0 ? (addresses[0], addresses.Count > 1 ? string.Join(", ", addresses.Skip(1)) : null) : null);
    }
}

/// <summary>Who an action is for: one of us, somebody else by name, or nobody yet.</summary>
public sealed record ActionFor(string? UserId, string? Name);

/// <summary>A meeting of the project: when, who was there, its notes and what came out of it.</summary>
public sealed partial class SessionRow(ProjectSession session, ProjectSessionsPart part) : ObservableObject
{
    public ProjectSession Session { get; private set; } = session;

    public string Title => Session.Title;
    public string When => ProjectSessions.When(Session, CultureInfo.CurrentCulture);
    public string Who => Session.Who;
    public bool HasWho => Who.Length > 0;
    public bool IsInDiary => part.IsInDiary(Session);

    [ObservableProperty] public partial string About { get; private set; } = "";
    public bool HasAbout => About.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText), nameof(Opened))]
    public partial bool IsOpen { get; set; }

    /// <summary>The notes' part while it's open, else null so no editor is built for it.</summary>
    public SessionRow? Opened => IsOpen ? this : null;

    public string ToggleText => IsOpen ? "Close the notes" : Session.Notes.Length > 0 || Session.NotesHtml.Length > 0 ? "Open the notes" : "Write notes";

    [ObservableProperty] public partial RichDocument Document { get; set; } = ProjectSessions.Notes(session);

    /// <summary>Goes up as the notes are typed in, so they're saved a moment later; 0 when they were loaded.</summary>
    [ObservableProperty] public partial int Revision { get; set; }

    private bool showing;

    partial void OnRevisionChanged(int value)
    {
        if (value > 0 && !showing)
            part.NotesChanged();
    }

    /// <summary>The actions in the notes that aren't tasks yet.</summary>
    public ObservableCollection<ActionRow> Actions { get; } = [];
    public bool HasActions => Actions.Count > 0;
    public string MakeText => Actions.Count == 1 ? "Make a task" : $"Make {Actions.Count} tasks";

    /// <summary>The tasks that came out of it.</summary>
    public IReadOnlyList<ProjectTask> Made { get; private set; } = [];
    public IReadOnlyList<MadeTaskRow> MadeRows => [.. Made.Select(t => new MadeTaskRow(t, part))];
    public bool HasMade => Made.Count > 0;

    /// <summary>Shows it as stored now. Notes still being typed stay as typed; they are saved in a moment.</summary>
    internal void Show(ProjectSession now, IReadOnlyList<ProjectTask> made, bool keepTyped)
    {
        var before = Session;
        Session = now;
        Made = made;
        if (!keepTyped && (before.Notes, before.NotesHtml) != (now.Notes, now.NotesHtml))
        {
            showing = true;
            Document = ProjectSessions.Notes(now);
            Revision = 0;
            showing = false;
        }
        // Who and when picked for an action stay while its line does.
        var left = ProjectSessions.ActionsLeft(now, ProjectSessions.Notes(now));
        var takers = part.Takers(now);
        if (!Actions.Select(a => a.Text).SequenceEqual(left) || before.Who != now.Who)
        {
            var were = Actions.ToDictionary(a => a.Text, StringComparer.OrdinalIgnoreCase);
            Actions.Clear();
            foreach (var text in left)
            {
                var was = were.GetValueOrDefault(text);
                Actions.Add(new ActionRow(text, takers, was?.For?.Value ?? new ActionFor(part.Me, null)) { Due = was?.Due });
            }
        }
        var open = made.Count(t => !t.Done);
        var parts = new List<string>();
        if (left.Count > 0)
            parts.Add($"{Wording.Count(left.Count, "action")} to make into tasks");
        if (made.Count > 0)
            parts.Add(open == 0 ? $"all {made.Count} done" : $"{made.Count - open} of {Wording.Count(made.Count, "task")} done");
        if (now.Mailed is { } at)
            parts.Add($"notes mailed {Wording.Ago(Math.Max(0, DateOnly.FromDateTime(DateTime.Today).DayNumber - DateOnly.FromDateTime(at.LocalDateTime).DayNumber))}");
        About = Wording.Capital(string.Join(", ", parts));
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Toggle() => part.Toggle(this);

    [RelayCommand]
    private void Edit() => part.Edit(Session);

    [RelayCommand]
    private void Remove() => part.Remove(Session);

    [RelayCommand]
    private void OpenInDiary() => part.OpenInDiary(Session);

    [RelayCommand]
    private void Brief() => part.Brief(Session);

    [RelayCommand]
    private void MakeTasks() => part.MakeTasks(this);

    [RelayCommand]
    private void Mail() => part.Mail(this);
}

/// <summary>An action in the notes that isn't a task yet: what, who it's for and by when.</summary>
public sealed partial class ActionRow : ObservableObject
{
    public ActionRow(string text, IReadOnlyList<Choice<ActionFor>> takers, ActionFor taker)
    {
        (Text, Takers) = (text, takers);
        For = takers.FirstOrDefault(t => t.Value == taker) ?? takers[0];
    }

    public string Text { get; }
    public IReadOnlyList<Choice<ActionFor>> Takers { get; }
    [ObservableProperty] public partial Choice<ActionFor>? For { get; set; }
    [ObservableProperty] public partial DateTime? Due { get; set; }
}

/// <summary>A task that came out of a meeting.</summary>
public sealed partial class MadeTaskRow(ProjectTask task, ProjectSessionsPart part)
{
    public string Title => task.Title;
    public bool Done => task.Done;
    public string About => task.Done ? "Done" : task.Due is { } due ? "Due " + Wording.Day(due, DateOnly.FromDateTime(DateTime.Today)) : "";

    [RelayCommand]
    private void Open() => part.OpenTask(task);
}

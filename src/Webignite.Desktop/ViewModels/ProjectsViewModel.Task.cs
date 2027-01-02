using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// The open task, in the third pane: its notes, subtasks, who it's for, dates, heading, and what it's about.
public sealed partial class ProjectsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTask), nameof(CanGoBack))]
    public partial TaskDetail? Detail { get; private set; }

    public bool HasTask => Detail is not null;

    [RelayCommand]
    private void OpenTask(TaskRow row) => OpenTaskById(row.Task.Id);

    /// <summary>Opens a task by id, from the list or (later) My tasks.</summary>
    public void OpenTaskById(string id)
    {
        SaveTyped();
        if (services.Projects.GetTask(id) is not { } task)
            return;
        // A subtask opens its task, where it's listed.
        if (task.ParentId is { } parentId)
        {
            if (services.Projects.GetTask(parentId) is not { } parent)
                return;
            (task, id) = (parent, parentId);
        }
        // In My tasks the task opens beside the list; otherwise beside its project. A to-do given between partners
        // (Everyday) is never shown as a project, so it opens in My tasks.
        if (!IsMyTasks && Everyday.Is(task.ProjectId))
            ShowMine();
        else if (!IsMyTasks && open?.Id != task.ProjectId && services.Projects.Get(task.ProjectId) is { } project)
            Show(project);
        Detail = new TaskDetail(task, this, services);
        foreach (var row in Rows.OfType<TaskRow>().Concat(MyRows.OfType<TaskRow>()))
            row.IsOpen = row.Task.Id == id;
        if (!Panels["task"].IsShown)
            Panels["task"].IsShown = true;
        OnPropertyChanged(nameof(HoldsWork));
    }

    [RelayCommand]
    private void CloseTask()
    {
        SaveTyped();
        Detail = null;
        foreach (var row in Rows.OfType<TaskRow>().Concat(MyRows.OfType<TaskRow>()))
            row.IsOpen = false;
        if (Panels.CanHide("task"))
            Panels["task"].IsShown = false;
    }

    /// <summary>A change made in the task pane: saved, then shown in the list too.</summary>
    internal void ChangeOpenTask(Func<ProjectTask, ProjectTask> change, bool typed = false)
    {
        if (Detail is not { } detail)
            return;
        var beforeTick = BeforeTick(detail.Task);
        var (saved, problems) = Ours(() => services.Projects.ChangeTask(detail.Task.Id, change));
        if (saved is null)
        {
            detail.Problem = string.Join(" ", problems);
            detail.Reload();
            return;
        }
        var tagsBefore = detail.Task.Tags;
        // A repeating task ticked off stays the one task: done for now, with the day it comes back.
        var tickedOff = beforeTick.Count > 0 && saved.BackOn is not null;
        detail.Problem = "";
        detail.Saved(saved, typed);
        // Typing in the title only renames the row; new tags change the filter's list, so everything is shown again.
        if (typed && saved.Tags.SequenceEqual(tagsBefore) && Rows.OfType<TaskRow>().Concat(MyRows.OfType<TaskRow>()).FirstOrDefault(r => r.Task.Id == saved.Id) is { } row)
        {
            row.Task = saved;
            row.Reset();
        }
        else
        {
            ShowTasks();
        }
        if (tickedOff)
        {
            detail.Reload();
            SayDoneForNow(beforeTick, saved);
        }
    }

    internal void AddSubtask(string title)
    {
        if (Detail is not { } detail || title.Trim().Length == 0)
            return;
        var parent = detail.Task;
        var (saved, problems) = Ours(() => services.Projects.AddTask(new ProjectTask
        {
            Id = ProjectRules.NewId(), ProjectId = parent.ProjectId, HeadingId = parent.HeadingId, ParentId = parent.Id, Title = title,
        }));
        detail.Problem = saved is null ? string.Join(" ", problems) : "";
        if (saved is null)
            return;
        ShowTasks();
        detail.LoadSubtasks();
    }

    /// <summary>A project's name, for a task shown beside another project's.</summary>
    internal string? ProjectName(string id) => services.Projects.Get(id)?.Name;

    /// <summary>Finds mail to link, by words in its subject, sender or text. Read off the screen's thread.</summary>
    internal async Task<IReadOnlyList<MailSummary>> FindMailAsync(string words)
    {
        var accounts = services.Store.ListMailAccounts().Select(a => a.Id).ToList();
        if (accounts.Count == 0 || words.Trim().Length < 2)
            return [];
        return await Task.Run(() => services.Store.SearchMail(accounts, words.Trim(), limit: 8));
    }

    internal void OpenMail(TaskMail link)
    {
        var accounts = services.Store.ListMailAccounts().Select(a => a.Id).ToList();
        // Found again by its message id when it has moved; else where it was.
        var found = link.MessageId is { } id ? services.Store.FindMail(accounts, m => m.MessageId == id, limit: 1).FirstOrDefault() : null;
        services.Go.Mail(found ?? new MailSummary { AccountId = link.AccountId, Folder = link.Folder, Uid = link.Uid, MessageId = link.MessageId, Subject = link.Subject, Date = link.Date });
    }

    /// <summary>The meeting a task came from, while meetings are switched on.</summary>
    internal ProjectSession? MeetingOf(ProjectTask task) =>
        task.SessionId is { } id && HasMeetings ? services.Projects.Get(task.ProjectId)?.Sessions.FirstOrDefault(s => s.Id == id) : null;

    internal void OpenMeeting(string projectId, string sessionId) => services.Go.ProjectClient(projectId, sessionId);

    internal void OpenClient(Client client) => services.Go.Client(client);

    internal void OpenDocument(StoredDocument stored) => services.Go.Document(stored);

    /// <summary>The headings a task can go under in its project, for the task pane.</summary>
    internal IReadOnlyList<Choice<string?>> HeadingChoices(string projectId) =>
        [new Choice<string?>("Not under a heading", null), .. services.Projects.Headings(projectId).Select(h => new Choice<string?>(h.Name, h.Id))];

    /// <summary>Starts the Time page's timer on a task, with its client; one timer runs at a time.</summary>
    internal void StartTimer(ProjectTask task)
    {
        SaveTyped();
        if (services.Timer.Running is { } running)
        {
            services.ShowNote?.Invoke("A timer is running already", $"Stop \"{running.Note}\" on the Time page first.", () => services.Go.To(Page.Time));
            return;
        }
        var project = services.Projects.Get(task.ProjectId);
        var clientId = task.ClientId ?? project?.ClientId;
        services.Timer.Start(new Webignite.Core.Time.RunningTimer
        {
            Started = DateTimeOffset.Now,
            Note = ProjectRules.TimerNote(task, project?.Name),
            ClientId = clientId,
            // Under its project as well when that is the client's own, so the project's rate counts.
            ProjectId = clientId is not null && project?.ClientId == clientId ? project.Id : null,
        });
        services.ShowNote?.Invoke("Timer started", ProjectRules.TimerNote(task, project?.Name), () => services.Go.To(Page.Time));
    }
}

/// <summary>The task open in the third pane. Changes go through the page, which keeps the list in step.</summary>
public sealed partial class TaskDetail : ObservableObject
{
    private readonly ProjectsViewModel page;
    private readonly AppServices services;
    internal bool loading;
    private int searching;

    public TaskDetail(ProjectTask task, ProjectsViewModel page, AppServices services)
    {
        this.page = page;
        this.services = services;
        Task = task;
        People = page.People;
        ForChoices = page.ForChoices;
        CompanyChoices = page.CompanyChoices;
        Clients = page.ClientChoices;
        // A comment or subtask typed here before and not posted is still there, also after another task was opened.
        NewComment = services.HalfTyped("comment:" + task.Id);
        if (NewComment.Length > 0 && services.HalfTyped("comment-changed:" + task.Id) is { Length: > 0 } changing
            && services.Projects.Comments(task.Id).Any(c => c.Id == changing))
            EditingCommentId = changing;
        NewSubtask = services.HalfTyped("subtask:" + task.Id);
        AddingSubtask = NewSubtask.Length > 0;
        Reload();
    }

    partial void OnNewSubtaskChanged(string value) => services.SetHalfTyped("subtask:" + Task.Id, value);

    partial void OnEditingCommentIdChanged(string? value) => services.SetHalfTyped("comment-changed:" + Task.Id, value ?? "");

    public ProjectTask Task { get; private set; }

    public IReadOnlyList<Choice<string?>> People { get; }
    public IReadOnlyList<Choice<string?>> ForChoices { get; }
    public IReadOnlyList<Choice<string?>> CompanyChoices { get; }
    public IReadOnlyList<Choice<Client?>> Clients { get; }
    public IReadOnlyList<Choice<string?>> Headings { get; private set; } = [];
    public IReadOnlyList<Choice<StoredDocument?>> Documents { get; private set; } = [];

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial bool Done { get; set; }
    /// <summary>The description as plain text: what it says, for checks. The editor works on <see cref="Description"/>.</summary>
    public string Notes
    {
        get => Webignite.Core.Writing.RichText.ToText(Description).TrimEnd();
        set
        {
            Description = Webignite.Core.Writing.RichText.FromText(value);
            DescriptionRevision++;
        }
    }

    /// <summary>The description with its formatting, as Asana's: bold, lists, links. Saved a moment after typing stops.</summary>
    [ObservableProperty] public partial Webignite.Core.Writing.RichDocument Description { get; set; } = Webignite.Core.Writing.RichDocument.Empty();

    [ObservableProperty] public partial int DescriptionRevision { get; set; }

    /// <summary>"0/1" by the Subtasks heading, as Asana's.</summary>
    [ObservableProperty] public partial string SubtaskTally { get; private set; } = "";

    /// <summary>Who it's for and what project and heading it's in, for the fields at the top.</summary>
    public string ProjectName => services.Projects.Get(Task.ProjectId)?.Name ?? page.OpenProjectName;

    [ObservableProperty] public partial Choice<string?>? AssignedTo { get; set; }

    /// <summary>Who it is done for, and its company.</summary>
    [ObservableProperty] public partial Choice<string?>? For { get; set; }
    [ObservableProperty] public partial Choice<string?>? Company { get; set; }

    /// <summary>Who it waits on outside, and since when; giving a name starts it today.</summary>
    [ObservableProperty] public partial string WaitingFor { get; set; } = "";
    [ObservableProperty] public partial DateTime? WaitingSince { get; set; }
    [ObservableProperty] public partial DateTime? Start { get; set; }
    [ObservableProperty] public partial DateTime? Due { get; set; }
    [ObservableProperty] public partial Choice<string?>? Heading { get; private set; }
    [ObservableProperty] public partial Choice<Client?>? Client { get; private set; }
    [ObservableProperty] public partial Choice<StoredDocument?>? Document { get; private set; }
    [ObservableProperty] public partial string History { get; private set; } = "";
    [ObservableProperty] public partial string Problem { get; set; } = "";
    [ObservableProperty] public partial string NewSubtask { get; set; } = "";
    [ObservableProperty] public partial string MailSearch { get; set; } = "";
    [ObservableProperty] public partial Choice<TaskPriority>? Priority { get; set; }

    /// <summary>How long it should take, for Plan my day; the first choice is none (half an hour is used).</summary>
    [ObservableProperty] public partial Choice<int?>? Minutes { get; set; }

    public static IReadOnlyList<Choice<int?>> MinuteChoices { get; } =
        [new("Not said", null), new("15 min", 15), new("30 min", 30), new("45 min", 45), new("1 hour", 60), new("1½ hours", 90), new("2 hours", 120), new("3 hours", 180)];
    [ObservableProperty] public partial Choice<TaskRepeat>? Repeat { get; set; }

    public IReadOnlyList<Choice<TaskRepeat>> Repeats => ProjectsViewModel.Repeats;

    // How it repeats beyond every one: every so many, and for a monthly one by the day of the month or by its
    // weekday ("the 1st Monday"), which is read from the due date so the two can never disagree.

    /// <summary>1 to 12: every week, every 2 weeks, every 3 months.</summary>
    public IReadOnlyList<int> RepeatCounts { get; } = [.. Enumerable.Range(1, ProjectRules.MostRepeatEvery)];

    [ObservableProperty] public partial int RepeatEvery { get; set; } = 1;
    [ObservableProperty] public partial bool RepeatByWeekday { get; set; }

    public bool HasDue => Due is not null;
    public bool IsRepeating => Repeat is { Value: not TaskRepeat.None };
    public bool IsMonthlyRepeat => Repeat is { Value: TaskRepeat.Monthly } && Due is not null;
    public bool RepeatByDay => !RepeatByWeekday;

    /// <summary>"days", "weeks", "months" or "years", after the count.</summary>
    public string RepeatUnit => (Repeat?.Value ?? TaskRepeat.None) switch
    {
        TaskRepeat.Daily => RepeatEvery == 1 ? "day" : "days",
        TaskRepeat.Weekly => RepeatEvery == 1 ? "week" : "weeks",
        TaskRepeat.Monthly => RepeatEvery == 1 ? "month" : "months",
        _ => RepeatEvery == 1 ? "year" : "years",
    };

    public string RepeatDayLabel => Due is { } due ? $"On day {due.Day}" : "On the same day";

    public string RepeatWeekdayLabel => Due is { } due && ProjectRules.WeekdayOf(DateOnly.FromDateTime(due)) is var on
        ? $"On the {ProjectRules.NthWord(on.Nth)} {on.Day}"
        : "On the same weekday";

    /// <summary>How it repeats, in words, under the choices: "Every 2 months on the 1st Monday".</summary>
    public string RepeatWords => ProjectRules.Label(Task);

    /// <summary>The time it is due by, as typed: "14:00". Empty for any time that day.</summary>
    [ObservableProperty] public partial string DueTimeText { get; set; } = "";
    [ObservableProperty] public partial string DueTimeProblem { get; private set; } = "";

    /// <summary>The reminder before the time: the usual, none, or how long before.</summary>
    public IReadOnlyList<RemindChoice> RemindChoices => field ??= RemindChoice.All(services);

    [ObservableProperty] public partial RemindChoice? Remind { get; set; }

    /// <summary>A time is set, so a reminder can be picked.</summary>
    public bool HasDueTime => Task.DueTime is not null;

    partial void OnRemindChanged(RemindChoice? value)
    {
        if (loading || value is null)
            return;
        Change(t => t with { RemindBefore = value.Minutes });
    }

    /// <summary>After the date in the due box: its time, and how it repeats.</summary>
    public string DueNote => string.Join(", ", new[]
    {
        Task.DueTime is { } time ? time.ToString("t", System.Globalization.CultureInfo.CurrentCulture) : "",
        Task.Repeat == TaskRepeat.None ? "" : ProjectRules.Label(Task).ToLowerInvariant(),
    }.Where(part => part.Length > 0));

    private void ShowRepeat()
    {
        foreach (var name in new[] { nameof(HasDue), nameof(IsRepeating), nameof(IsMonthlyRepeat), nameof(RepeatByDay), nameof(RepeatUnit), nameof(RepeatDayLabel), nameof(RepeatWeekdayLabel), nameof(RepeatWords), nameof(DueNote), nameof(HasDueTime) })
            OnPropertyChanged(name);
    }

    partial void OnRepeatEveryChanged(int value)
    {
        Change(t => t with { RepeatEvery = ProjectRules.Every(value) });
        ShowRepeat();
    }

    partial void OnRepeatByWeekdayChanged(bool value)
    {
        Change(t => t with { RepeatOn = value && t.Due is { } due ? ProjectRules.WeekdayOf(due) : null });
        ShowRepeat();
    }

    [RelayCommand]
    private void RepeatOnDay() => RepeatByWeekday = false;

    [RelayCommand]
    private void RepeatOnWeekday() => RepeatByWeekday = true;

    partial void OnDueTimeTextChanged(string value)
    {
        if (loading)
            return;
        // Saved when the box is left: "1" may be on its way to 14:30.
        dueTimeTyped = true;
        DueTimeProblem = "";
    }

    private bool dueTimeTyped;

    /// <summary>Saves the time typed, when its box is left, Enter is pressed or the task closes.</summary>
    public void SaveDueTime()
    {
        if (!dueTimeTyped)
            return;
        var time = ProjectRules.DueTimeTyped(DueTimeText, System.Globalization.CultureInfo.CurrentCulture, out var ok);
        if (!ok)
        {
            DueTimeProblem = "A time like 14:00.";
            return;
        }
        dueTimeTyped = false;
        DueTimeProblem = "";
        Change(t => t with { DueTime = time });
        DueTimeText = Shown(Task.DueTime);
        dueTimeTyped = false;
        ShowRepeat();
    }

    private static string Shown(TimeOnly? time) => time?.ToString("t", System.Globalization.CultureInfo.CurrentCulture) ?? "";

    [ObservableProperty] public partial string TagsText { get; set; } = "";

    public IReadOnlyList<Choice<TaskPriority>> Priorities => ProjectsViewModel.Priorities;

    /// <summary>Tags used elsewhere in the project and not on this task yet, to add with a click.</summary>
    public IReadOnlyList<string> OtherTags { get; private set; } = [];
    public bool HasOtherTags => OtherTags.Count > 0;

    public ObservableCollection<TaskRow> Subtasks { get; } = [];

    /// <summary>Files attached to the task, as tiles, pictures shown small.</summary>
    public ObservableCollection<AttachmentRow> Attachments { get; } = [];

    public bool HasAttachments => Attachments.Count > 0;
    public ObservableCollection<MailHit> MailFound { get; } = [];

    public bool HasProblem => Problem.Length > 0;
    public bool HasMail => Task.Mail is not null;
    public bool NoMail => Task.Mail is null;
    public string MailSubject => Task.Mail is { } mail ? (mail.Subject.Length > 0 ? mail.Subject : "(no subject)") : "";
    public string MailAbout => Task.Mail is { } mail ? string.Join(" · ", new[] { mail.From, mail.Date.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) }.Where(t => !string.IsNullOrEmpty(t))) : "";
    private ProjectSession? Meeting => page.MeetingOf(Task);
    public bool HasMeeting => Meeting is not null;
    public string MeetingText => Meeting is { } meeting ? $"From {meeting.Title}, {meeting.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}" : "";
    public bool HasClient => Client?.Value is not null;
    public bool HasDocument => Document?.Value is not null;
    public bool HasMailFound => MailFound.Count > 0;

    partial void OnProblemChanged(string value) => OnPropertyChanged(nameof(HasProblem));

    /// <summary>
    /// Shows the task as stored now, with its subtasks. A title, description or tags still being typed are left as
    /// typed, to be saved a moment later as usual: another change in the pane (a tick, a date, a person) reloads it,
    /// and would otherwise throw the typing away.
    /// </summary>
    public void Reload()
    {
        if (services.Projects.GetTask(Task.Id) is { } fresh)
            Task = fresh;
        loading = true;
        if (!titleTyped)
            Title = Task.Title;
        Done = Task.Done;
        if (!descriptionTyped)
        {
            Description = ProjectRules.Description(Task);
            DescriptionRevision = 0;
        }
        AssignedTo = People.FirstOrDefault(p => p.Value == Task.AssignedTo) ?? People.FirstOrDefault();
        For = ForChoices.FirstOrDefault(p => p.Value == Task.For) ?? ForChoices.FirstOrDefault();
        Company = CompanyChoices.FirstOrDefault(c => c.Value == Task.CompanyId) ?? CompanyChoices.FirstOrDefault();
        WaitingFor = Task.WaitingFor ?? "";
        WaitingSince = Task.WaitingSince?.ToDateTime(TimeOnly.MinValue);
        Start = Task.Start?.ToDateTime(TimeOnly.MinValue);
        Due = Task.Due?.ToDateTime(TimeOnly.MinValue);
        Priority = ProjectsViewModel.Priorities.First(p => p.Value == Task.Priority);
        Minutes = MinuteChoices.FirstOrDefault(m => m.Value == Task.Minutes) ?? (Task.Minutes is { } m ? new Choice<int?>($"{m} min", m) : MinuteChoices[0]);
        Repeat = ProjectsViewModel.Repeats.First(r => r.Value == Task.Repeat);
        RepeatEvery = ProjectRules.Every(Task.RepeatEvery);
        RepeatByWeekday = Task.RepeatOn is not null;
        if (!dueTimeTyped)
        {
            DueTimeText = Shown(Task.DueTime);
            DueTimeProblem = "";
        }
        Remind = RemindChoice.For(RemindChoices, Task.RemindBefore);
        OnPropertyChanged(nameof(HasDueTime));
        if (!tagsTyped)
            TagsText = string.Join(", ", Task.Tags);
        ShowOtherTags();
        Headings = page.HeadingChoices(Task.ProjectId);
        OnPropertyChanged(nameof(Headings));
        Heading = Headings.FirstOrDefault(h => h.Value == Task.HeadingId) ?? Headings.FirstOrDefault();
        OnPropertyChanged(nameof(Heading));
        Client = Clients.FirstOrDefault(c => c.Value?.Id == Task.ClientId) ?? Clients.FirstOrDefault();
        LoadDocuments();
        loading = false;
        ShowRepeat();
        ShowLinksAndHistory();
        LoadSubtasks();
        LoadDependencies();
        LoadFieldEditors();
        Attachments.Clear();
        foreach (var attachment in Task.Attachments)
            Attachments.Add(new AttachmentRow(Task, attachment, page, 120));
        OnPropertyChanged(nameof(HasAttachments));
    }

    /// <summary>After a save: the stamps and links shown again; what's being typed is left as it is.</summary>
    internal void Saved(ProjectTask saved, bool typed)
    {
        Task = saved;
        if (!typed)
        {
            Reload();
            return;
        }
        ShowLinksAndHistory();
        ShowOtherTags();
    }

    private void ShowLinksAndHistory()
    {
        var team = services.Team();
        var names = new Dictionary<string, string>
        {
            [team.Me!.Id] = team.Me.Name,
            [team.Partner!.Id] = team.Partner.Name,
            [Actors.Claude] = Actors.Name(Actors.Claude)!,
            [Actors.ChatGpt] = Actors.Name(Actors.ChatGpt)!,
        };
        History = ProjectRules.History(Task, names, TimeZoneInfo.Local, CultureInfo.CurrentCulture);
        ShowLikesAndFollowers();
        LoadFeed();
        OnPropertyChanged(nameof(HasMail));
        OnPropertyChanged(nameof(HasMeeting));
        OnPropertyChanged(nameof(MeetingText));
        OnPropertyChanged(nameof(NoMail));
        OnPropertyChanged(nameof(MailSubject));
        OnPropertyChanged(nameof(MailAbout));
        OnPropertyChanged(nameof(HasClient));
        OnPropertyChanged(nameof(HasDocument));
    }

    // The quotes and invoices of the task's client, or else the project's.
    private void LoadDocuments()
    {
        var clientId = Task.ClientId ?? services.Projects.Get(Task.ProjectId)?.ClientId;
        var client = clientId is null ? null : services.Clients.Get(clientId);
        Documents = [new Choice<StoredDocument?>("None", null), .. ProjectRules.DocumentsFor(client, services.Documents.List(), services.Clients.List())
            .Select(d => new Choice<StoredDocument?>(ProjectRules.DocumentLabel(d), d))];
        OnPropertyChanged(nameof(Documents));
        Document = Documents.FirstOrDefault(d => d.Value?.Id == Task.DocumentId) ?? Documents[0];
        // The list was rebuilt, so the drop-down needs its pick again.
        OnPropertyChanged(nameof(Document));
    }

    internal void LoadSubtasks()
    {
        Subtasks.Clear();
        var subs = services.Projects.AllTasks(Task.ProjectId).Where(t => t.ParentId == Task.Id).ToList();
        foreach (var sub in subs)
            Subtasks.Add(new TaskRow(sub, null, "", People, page));
        SubtaskTally = ProjectRules.SubtaskTally(subs);
        OnPropertyChanged(nameof(HasSubtasks));
        OnPropertyChanged(nameof(ShowSubtaskBox));
    }

    public bool HasSubtasks => Subtasks.Count > 0;

    /// <summary>The "2/3" by Subtasks worked out again, after one is ticked off or on.</summary>
    internal void CountSubtasks() => SubtaskTally = ProjectRules.SubtaskTally(Subtasks.Select(r => r.Task));

    /// <summary>The box to type a subtask: shown once there are some, or after + is clicked.</summary>
    public bool ShowSubtaskBox => HasSubtasks || AddingSubtask;

    public bool HasAssignee => AssignedTo?.Value is not null;

    partial void OnAddingSubtaskChanged(bool value) => OnPropertyChanged(nameof(ShowSubtaskBox));

    /// <summary>The subtask box is shown: always once there are subtasks, or after + is clicked.</summary>
    [ObservableProperty] public partial bool AddingSubtask { get; set; }

    /// <summary>The + by Subtasks, as Asana's: shows the box to type the first (or next) subtask.</summary>
    [RelayCommand]
    private void StartSubtask() => AddingSubtask = true;

    // Which of the typed fields changed since the last save, so saving writes only those and leaves the rest as stored
    // (a description changed meanwhile by Claude or another tab isn't put back).
    private bool titleTyped, descriptionTyped, tagsTyped;

    /// <summary>Whether something typed here isn't saved yet.</summary>
    internal bool IsTyping => titleTyped || descriptionTyped || tagsTyped;

    partial void OnTitleChanged(string value)
    {
        if (loading)
            return;
        titleTyped = true;
        page.Typed(this);
    }

    partial void OnDescriptionRevisionChanged(int value)
    {
        if (loading || value <= 0)
            return;
        descriptionTyped = true;
        page.Typed(this);
    }

    partial void OnTagsTextChanged(string value)
    {
        if (loading)
            return;
        tagsTyped = true;
        page.Typed(this);
    }

    partial void OnRepeatChanged(Choice<TaskRepeat>? value)
    {
        if (value is { } picked)
            Change(t => t with { Repeat = picked.Value });
        ShowRepeat();
    }

    partial void OnPriorityChanged(Choice<TaskPriority>? value)
    {
        if (value is { } picked)
            Change(t => t with { Priority = picked.Value });
    }

    partial void OnMinutesChanged(Choice<int?>? value)
    {
        if (value is { } picked)
            Change(t => t with { Minutes = picked.Value });
    }

    private void ShowOtherTags()
    {
        var mine = ProjectRules.Tags(TagsText, page.ProjectTags);
        OtherTags = [.. page.ProjectTags.Where(t => !mine.Contains(t, StringComparer.OrdinalIgnoreCase))];
        OnPropertyChanged(nameof(OtherTags));
        OnPropertyChanged(nameof(HasOtherTags));
    }

    [RelayCommand]
    private void AddTag(string tag)
    {
        TagsText = string.Join(", ", ProjectRules.Tags(TagsText + "," + tag, page.ProjectTags));
        page.Keep();
    }

    /// <summary>Saves the title and notes typed, a moment after typing stops.</summary>
    internal void SaveTyped()
    {
        // With no title the rest is still saved: the task keeps the title it had, and says it needs one.
        var untitled = Title.Trim().Length == 0;
        var (title, description) = (Title, Description.Clone());
        var tags = ProjectRules.Tags(TagsText, page.ProjectTags);
        var (withTitle, withDescription, withTags) = (titleTyped && !untitled, descriptionTyped, tagsTyped);
        (titleTyped, descriptionTyped, tagsTyped) = (untitled && titleTyped, false, false);
        page.ChangeOpenTask(t =>
        {
            var changed = withDescription ? ProjectRules.WithDescription(t, description) : t;
            return changed with { Title = withTitle ? title : t.Title, Tags = withTags ? tags : t.Tags };
        }, typed: true);
        if (untitled)
            Problem = "Give the task a title.";
    }

    partial void OnDoneChanged(bool value)
    {
        Change(t => t with { Done = value });
        if (value && !loading && TaskDependencies.WaitingOn(Task, services.Projects.LinkTasks(Task.ProjectId), page.ProjectName) is { Length: > 0 } waiting)
            page.Tell($"Done, though it was still waiting on {waiting}.");
    }
    partial void OnAssignedToChanged(Choice<string?>? value)
    {
        OnPropertyChanged(nameof(HasAssignee));
        Change(t => t with { AssignedTo = value?.Value });
        OnPropertyChanged(nameof(NotReachingPartner));
        OnPropertyChanged(nameof(NotReachingText));
    }

    /// <summary>
    /// Given to your partner in a project only on this PC: it would never reach them, so a line under Assignee says
    /// so, with Share the project. Nothing is shared until that's clicked.
    /// </summary>
    public bool NotReachingPartner => services.MaySync && services.Team().Partner is { } partner
        && services.Projects.Get(Task.ProjectId) is { } project && ProjectRules.GivenButNotShared(project, Task, partner.Id);

    public string NotReachingText => $"Only on your PC: {services.Team().Partner?.Name ?? "your partner"} won't get this task until {ProjectName} is shared.";

    [RelayCommand]
    private void ShareProject()
    {
        services.ShareProject(Task.ProjectId);
        OnPropertyChanged(nameof(NotReachingPartner));
    }
    partial void OnWaitingForChanged(string value)
    {
        var who = value.Trim();
        WaitingContact = ContactRules.Named(services.Contacts.List(), who);
        Change(t => t with
        {
            WaitingFor = who.Length > 0 ? who : null,
            WaitingSince = who.Length == 0 ? null : t.WaitingSince ?? DateOnly.FromDateTime(DateTime.Today),
        });
        if (!loading)
            WaitingSince = who.Length == 0 ? null : (Task.WaitingSince ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
    }

    partial void OnWaitingSinceChanged(DateTime? value)
    {
        if (WaitingFor.Trim().Length > 0)
            Change(t => t with { WaitingSince = value is { } d ? DateOnly.FromDateTime(d) : DateOnly.FromDateTime(DateTime.Today) });
    }

    partial void OnForChanged(Choice<string?>? value)
    {
        Change(t => t with { For = value?.Value });
        ForContact = value?.Value is null ? null : ContactRules.Named(services.Contacts.List(), value.Label);
    }

    /// <summary>The person in Contacts the task is for, when one has that name: the For field's Open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasForContact))]
    public partial Person? ForContact { get; private set; }

    public bool HasForContact => ForContact is not null;

    /// <summary>The person in Contacts it waits on, when one has that name or address: the Waiting for field's Open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWaitingContact))]
    public partial Person? WaitingContact { get; private set; }

    public bool HasWaitingContact => WaitingContact is not null;

    [RelayCommand]
    private void OpenForContact()
    {
        if (ForContact is { } person)
            services.Go.Person(person.Id);
    }

    [RelayCommand]
    private void OpenWaitingContact()
    {
        if (WaitingContact is { } person)
            services.Go.Person(person.Id);
    }
    partial void OnCompanyChanged(Choice<string?>? value) => Change(t => t with { CompanyId = value?.Value });
    partial void OnStartChanged(DateTime? value) => Change(t => t with { Start = value is { } d ? DateOnly.FromDateTime(d) : null });
    partial void OnDueChanged(DateTime? value)
    {
        Change(t => t with { Due = value is { } d ? DateOnly.FromDateTime(d) : null });
        ShowRepeat();
    }

    private void Change(Func<ProjectTask, ProjectTask> change)
    {
        if (!loading)
            page.ChangeOpenTask(change);
    }

    // The lists below are one-way, so only a real pick counts.

    public void PickHeading(Choice<string?> choice)
    {
        Heading = choice;
        Change(t => t with { HeadingId = choice.Value });
    }

    public void PickClient(Choice<Client?> choice)
    {
        Client = choice;
        Change(t => t with { ClientId = choice.Value?.Id });
    }

    public void PickDocument(Choice<StoredDocument?> choice)
    {
        Document = choice;
        Change(t => t with { DocumentId = choice.Value?.Id });
    }

    [RelayCommand]
    private void AddSubtask()
    {
        var title = NewSubtask;
        NewSubtask = "";
        page.AddSubtask(title);
    }

    [RelayCommand]
    private void Close() => page.CloseTaskCommand.Execute(null);

    [RelayCommand]
    private void StartTimer() => page.StartTimer(Task);

    [RelayCommand]
    private void Delete() => page.DeleteTask(Task);

    [RelayCommand]
    private void OpenMeeting()
    {
        if (Meeting is { } meeting)
            page.OpenMeeting(Task.ProjectId, meeting.Id);
    }

    [RelayCommand]
    private void OpenClient()
    {
        if (Client?.Value is { } client)
            page.OpenClient(client);
    }

    [RelayCommand]
    private void OpenDocument()
    {
        if (Document?.Value is { } stored)
            page.OpenDocument(stored);
    }

    // Mail

    partial void OnMailSearchChanged(string value) => Search(value).Forget("Finding mail to link");

    /// <summary>The search's finish, for the screenshot tool to wait on.</summary>
    public Task Searched { get; private set; } = System.Threading.Tasks.Task.CompletedTask;

    private Task Search(string words) => Searched = SearchAsync(words, ++searching);

    private async Task SearchAsync(string words, int run)
    {
        var found = await page.FindMailAsync(words);
        if (run != searching)
            return;
        MailFound.Clear();
        foreach (var mail in found)
            MailFound.Add(new MailHit(mail, this));
        OnPropertyChanged(nameof(HasMailFound));
    }

    internal void LinkMail(MailSummary mail)
    {
        MailSearch = "";
        MailFound.Clear();
        OnPropertyChanged(nameof(HasMailFound));
        page.ChangeOpenTask(t => t with { Mail = TaskMail.Of(mail) });
    }

    [RelayCommand]
    private void OpenMail()
    {
        if (Task.Mail is { } link)
            page.OpenMail(link);
    }

    [RelayCommand]
    private void RemoveMail() => page.ChangeOpenTask(t => t with { Mail = null });
}

/// <summary>A mail found to link to a task.</summary>
public sealed partial class MailHit(MailSummary mail, TaskDetail task)
{
    public MailSummary Mail { get; } = mail;
    public string Subject => Mail.Subject.Length > 0 ? Mail.Subject : "(no subject)";
    public string About => string.Join(" · ", new[] { Mail.From?.Display, Mail.Date.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) }.Where(t => !string.IsNullOrEmpty(t)));

    [RelayCommand]
    private void Link() => task.LinkMail(Mail);
}

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Time;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Desktop.ViewModels;

/// <summary>One client's page: their details, and the quotes, invoices, to-dos and events that carry their name.</summary>
public partial class ClientDetailViewModel : ViewModelBase
{
    private readonly AppServices services;
    private readonly Action close;
    private Client client;
    private bool isNew;

    public ClientDetailViewModel(Client client, bool isNew, AppServices services, Action close)
    {
        this.client = client;
        this.isNew = isNew;
        this.services = services;
        this.close = close;
        EditingDetails = isNew;
        ShowDetails(client);
        Refresh();
    }

    // The details as stored, e.g. after the contact person changed in Contacts.
    private void ShowDetails(Client shown)
    {
        client = shown;
        Name = shown.Name;
        Company = shown.Company ?? "";
        Direct = shown.Direct;
        ContactPerson = shown.ContactPerson ?? "";
        Email = shown.Email ?? "";
        Phone = shown.Phone ?? "";
        Website = shown.Website ?? "";
        Address = shown.Address ?? "";
        Notes = shown.Notes ?? "";
        HourlyRate = shown.HourlyRate is { } rate ? rate.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "";
        VatNumber = shown.VatNumber ?? "";
        ZeroRated = shown.ZeroRated;
        OnPropertyChanged(nameof(Facts));
        OnPropertyChanged(nameof(HasFacts));
        OnPropertyChanged(nameof(ShownNotes));
        OnPropertyChanged(nameof(HasShownNotes));
    }

    /// <summary>
    /// The details as a short read-only list, the way a saved client is shown, so the page leads with them and their
    /// work rather than a form. Edit opens the form; a new client starts in it.
    /// </summary>
    [ObservableProperty] public partial bool EditingDetails { get; set; }

    public IReadOnlyList<ClientFact> Facts => ClientFacts.Of(client);
    public bool HasFacts => Facts.Count > 0;
    public string ShownNotes => client.Notes?.Trim() ?? "";
    public bool HasShownNotes => ShownNotes.Length > 0;

    [RelayCommand]
    private void EditDetails() => EditingDetails = true;

    /// <summary>Puts the details back as stored and closes the form.</summary>
    [RelayCommand]
    private void CancelEdit()
    {
        if (isNew)
            return;
        Problems.Clear();
        OnPropertyChanged(nameof(HasProblems));
        ShowDetails(services.Clients.Get(client.Id) ?? client);
        EditingDetails = false;
    }

    /// <summary>The client's hourly rate as typed, e.g. "650". Blank means none.</summary>
    [ObservableProperty] public partial string HourlyRate { get; set; } = "";

    /// <summary>Their VAT number, printed on our tax invoices to them.</summary>
    [ObservableProperty] public partial string VatNumber { get; set; } = "";

    /// <summary>They are outside South Africa, so our VAT on their invoices is 0%.</summary>
    [ObservableProperty] public partial bool ZeroRated { get; set; }

    public string Title => isNew ? "New client" : client.Called;
    public bool IsSaved => !isNew;

    [ObservableProperty] public partial string Name { get; set; } = "";
    /// <summary>The business they are known by when the name is the person who is billed; their folder takes it.</summary>
    [ObservableProperty] public partial string Company { get; set; } = "";

    /// <summary>We work with them ourselves, not through another studio.</summary>
    [ObservableProperty] public partial bool Direct { get; set; }

    [ObservableProperty] public partial string ContactPerson { get; set; } = "";
    [ObservableProperty] public partial string Email { get; set; } = "";
    [ObservableProperty] public partial string Phone { get; set; } = "";
    [ObservableProperty] public partial string Website { get; set; } = "";
    [ObservableProperty] public partial string Address { get; set; } = "";
    [ObservableProperty] public partial string Notes { get; set; } = "";
    [ObservableProperty] public partial string SaveState { get; set; } = "";

    /// <summary>Counts up on each save, so the short "Saved" note shows again.</summary>
    [ObservableProperty] public partial int SavedStamp { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwed))]
    public partial string Owed { get; set; } = "";

    public bool HasOwed => Owed.Length > 0;
    public bool HasProblems => Problems.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddTaskCommand))]
    public partial string NewTask { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingClient))]
    public partial DocumentEditorViewModel? Editor { get; set; }

    // Whatever replaces an open editor, what was typed in it is saved first.
    partial void OnEditorChanging(DocumentEditorViewModel? oldValue, DocumentEditorViewModel? newValue) => oldValue?.Keep();

    public bool IsShowingClient => Editor is null;

    public ObservableCollection<string> Problems { get; } = [];
    public ObservableCollection<DocumentRow> Documents { get; } = [];
    public ObservableCollection<ClientTaskViewModel> Tasks { get; } = [];
    public ObservableCollection<ClientEventViewModel> Events { get; } = [];
    public ObservableCollection<ClientMailRow> Mail { get; } = [];
    public bool HasMail => Mail.Count > 0;
    public bool HasMailboxes => services.Store.ListMailAccounts().Count > 0;
    public bool CanWriteMail => HasMailboxes && Recipients.Parse(Email).People.Count > 0;
    public string MailEmptyText => !HasMailboxes ? "Add a mailbox under Mail to see mail with this client here."
        : new ClientMail(client).IsEmpty ? "Add an email address or website above to find their mail."
        : AskingForMail ? "Asking the mail server…"
        : askedForMail ? "No mail with them yet."
        : "No mail with them on this PC yet.";

    /// <summary>The mail servers are being asked for mail with this client that isn't on this PC.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MailEmptyText))]
    public partial bool AskingForMail { get; private set; }

    private bool askedForMail; // every mailbox's server has answered
    private Action? stopAsking;

    /// <summary>Done once the client's mail is read here and asked for, for tests.</summary>
    public Task MailLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>This client's page was left: the mail servers aren't asked any further, and their mailbox is let go.</summary>
    internal void Left()
    {
        stopAsking?.Invoke();
        left = true;
        FitParts();
    }

    [RelayCommand]
    private void WriteMail() => services.Go.WriteMail(Recipients.Parse(Email).People);

    /// <summary>Builds this month's statement from Xero and opens it in Mail.</summary>
    [RelayCommand]
    private async Task DraftStatement()
    {
        DraftingStatement = true;
        try
        {
            var (message, problem) = await Statementing.DraftAsync(services, client.Name);
            if (message is not null)
                services.ShowNote?.Invoke(problem ? "Couldn't draft it" : "Nothing owed", message, null);
        }
        finally
        {
            DraftingStatement = false;
        }
    }

    [ObservableProperty] public partial bool DraftingStatement { get; set; }

    public bool HasDocuments => Documents.Count > 0;
    public bool HasTasks => Tasks.Count > 0;
    public bool HasEvents => Events.Count > 0;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private Client Edited() => client with
    {
        Name = Name.Trim(),
        Company = Blank(Company),
        Direct = Direct,
        ContactPerson = Blank(ContactPerson),
        Email = Blank(Email),
        Phone = Blank(Phone),
        Website = Blank(Website),
        Address = Blank(Address),
        Notes = Blank(Notes),
        HourlyRate = TimeRules.TryParseRate(HourlyRate, out var rate) ? rate : client.HourlyRate,
        VatNumber = Blank(VatNumber),
        ZeroRated = ZeroRated,
        Created = client.Created == default ? DateTimeOffset.UtcNow : client.Created,
    };

    private static string? Blank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [RelayCommand]
    private void Save()
    {
        if (TrySave())
            EditingDetails = false;
    }

    private bool TrySave()
    {
        var edited = Edited();
        Problems.Clear();
        var rateOk = TimeRules.TryParseRate(HourlyRate, out _);
        var (saved, problems) = rateOk ? services.Clients.SaveDetails(edited, isNew ? null : client) : (null, []);
        foreach (var problem in problems)
            Problems.Add(problem);
        if (!rateOk)
            Problems.Add("The hourly rate doesn't look right. Type it as a number, e.g. 45, or leave it empty.");
        OnPropertyChanged(nameof(HasProblems));
        if (saved is null)
        {
            SaveState = "";
            return false;
        }

        var renamed = !isNew && ClientDirectory.Key(client.Name) != ClientDirectory.Key(edited.Name);
        var (wasNew, before) = (isNew, client);
        // What's stored now, which may hold a change made elsewhere meanwhile, so the next save doesn't undo it.
        ShowDetails(saved);
        isNew = false;
        // Their folder, for a person who has that switched on: offered for a new client, and to rename when the name changed.
        if (wasNew)
            Files.FolderOffers.Offer(services, saved, Refresh);
        else
            Files.FolderOffers.OfferRename(services, before, saved, Refresh);
        SaveState = renamed
            ? "Quotes and invoices are matched by name, so older ones under the old name no longer show here."
            : "";
        SavedStamp++;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsSaved));
        OnPropertyChanged(nameof(CanStartOnboarding));
        AddLogEntryCommand.NotifyCanExecuteChanged();
        Refresh();
        return true;
    }

    [RelayCommand]
    private void Back()
    {
        if (Leave())
            close();
    }

    /// <summary>
    /// Gets ready to close or switch to another client: saves what was typed. A brand new client with nothing
    /// typed is simply dropped. Returns false when something needs fixing first; the problems are showing.
    /// </summary>
    internal bool Leave()
    {
        Editor?.Keep();
        // Deleted elsewhere while only being looked at: saving would bring the client back, here and on the other PC.
        if (!isNew && services.Clients.Get(client.Id) is null && !DetailsTyped())
            return true;
        return (isNew && string.IsNullOrWhiteSpace(Name)) || TrySave() && KeepLogin();
    }

    /// <summary>The client this page is for, so the list can mark it as the open one.</summary>
    internal string ClientId => client.Id;

    [RelayCommand]
    private void Delete()
    {
        // Only the client page goes. Quotes, invoices and to-dos stay as they are. It asked first, in a flyout on the button,
        // and Undo still brings it back.
        // As it is stored now, which may hold more than this page has read since it opened.
        var gone = services.Clients.Get(client.Id) ?? client;
        var logins = services.Clients.Delete(gone.Id);
        close();
        services.OfferUndo($"Deleted {gone.Name}", () =>
        {
            services.Clients.Restore(gone, logins);
            services.Go.Client(gone);
        });
    }

    [RelayCommand]
    private void NewQuote() => StartDocument(DocumentKind.Quote);

    [RelayCommand]
    private void NewInvoice() => StartDocument(DocumentKind.Invoice);

    private void StartDocument(DocumentKind kind)
    {
        if (!TrySave())
            return;
        var editor = new DocumentEditorViewModel(kind, services, CloseEditor);
        editor.CustomerName = client.Name;
        Editor = editor;
    }

    [RelayCommand]
    private void OpenDocument(DocumentRow row) => Editor = new DocumentEditorViewModel(row.Stored, services, CloseEditor);

    internal void ShowDocument(StoredDocument document) => Editor = new DocumentEditorViewModel(document, services, CloseEditor);

    private void CloseEditor()
    {
        Editor = null;
        Refresh();
    }

    private bool CanAddTask() => !isNew;

    /// <summary>Set by the view: puts the cursor in the add-task box.</summary>
    public Action? TaskBoxWanted { get; set; }

    /// <summary>Asked for before the view was there to take it; the view takes it when it arrives.</summary>
    public bool WantsTaskBox { get; set; }

    /// <summary>New task for them (the clients list's right-click): Tasks opened out, the cursor in its add box.</summary>
    public void StartTask()
    {
        if (!Sections.IsOpen("todo"))
            Sections.Toggle("todo");
        WantsTaskBox = true;
        TaskBoxWanted?.Invoke();
    }

    /// <summary>
    /// The New task panel for them, with what's typed in the box: it goes to their project when they have just one
    /// running, else My tasks, and the panel shows which before it is saved.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAddTask))]
    private void AddTask() =>
        services.Go.NewTask(new TaskStart
        {
            Title = NewTask.Trim(), ClientId = client.Id, Customer = client.Name, From = $"For {client.Name}",
        }, _ =>
        {
            NewTask = "";
            TasksChanged();
        }, TasksChanged);

    private void TasksChanged()
    {
        Refresh();
        services.AreasChanged?.Invoke(["todos"]);
    }

    /// <summary>
    /// A task's title clicked: the quote or invoice it is about opens here; any other to-do opens My day, where
    /// to-dos are listed and changed.
    /// </summary>
    public void OpenTask(TaskItem task)
    {
        if (task.DocumentId is { } id && services.Documents.Get(id) is { } stored)
            Editor = new DocumentEditorViewModel(stored, services, CloseEditor);
        else
            services.Go.MyTasks();
    }

    /// <summary>A task in one of their projects clicked: it opens in its project.</summary>
    public void OpenTask(ProjectTask task) => services.Go.ProjectTask(task.Id);

    /// <summary>Something coming up clicked: the diary at its day.</summary>
    public void OpenEvent(CalendarEvent ev) => services.Go.Diary(ev.Date);

    /// <summary>A task in one of their projects ticked off, with Undo.</summary>
    public void Finish(ProjectTask task)
    {
        var (saved, _) = TaskTicks.Tick(services, task.Id, true, TasksChanged);
        TasksChanged();
        if (saved?.BackOn is not null)
            return;
        services.OfferUndo($"Ticked off {task.Title}", () =>
        {
            services.Projects.ChangeTask(task.Id, t => t with { Done = false });
            TasksChanged();
        });
    }

    public void Finish(TaskItem task)
    {
        services.Store.ChangeTask(task.Id, t => t with { Done = true, DoneAt = DateTimeOffset.UtcNow });
        TasksChanged();
        services.OfferUndo($"Ticked off {task.Title}", () =>
        {
            services.Store.ChangeTask(task.Id, t => t with { Done = false, DoneAt = null });
            TasksChanged();
        });
    }

    private int mailRead; // counts up per read, so an older read finishing late is dropped

    /// <summary>
    /// The latest mail with this client, read off the screen's thread: finding it means unlocking cached mail
    /// one message at a time, which mustn't hold up typing or saving. What is on this PC shows first; the mail servers
    /// are asked for the rest (<see cref="MailBeyond"/>).
    /// </summary>
    private async Task LoadMail()
    {
        var matcher = new ClientMail(client);
        if (matcher.IsEmpty)
            return;
        var read = ++mailRead;
        var accounts = services.Store.ListMailAccounts();
        var found = await Task.Run(() => services.Store.FindMail(accounts.Select(a => a.Id), matcher.Matches, limit: 12));
        if (read != mailRead)
            return;
        ShowMail(found, accounts);
        var unanswered = await Task.Run(() => MailWaiting.Find(services, DateTimeOffset.Now).Where(u => u.Mail.To.Any(matcher.Matches)).ToList());
        if (read != mailRead)
            return;
        ShowGlanceMail(found, unanswered);
        if (!services.MailBeyond.CanAsk)
            return;
        stopAsking?.Invoke();
        using var asking = new CancellationTokenSource();
        Action stop = asking.Cancel;
        stopAsking = stop;
        AskingForMail = true;
        IReadOnlyList<MailSummary>? more = null;
        try
        {
            more = await services.MailBeyond.WithAsync(MailAsks.Of(matcher), matcher.Matches, 12, asking.Token);
        }
        finally
        {
            if (stopAsking == stop)
                stopAsking = null;
        }
        if (read != mailRead)
            return;
        askedForMail = more is not null;
        AskingForMail = false;
        if (more is not { Count: > 0 })
            return;
        IReadOnlyList<MailSummary> both = [.. MailSearch.Newest([.. found, .. more]).Take(12)];
        ShowMail(both, accounts);
        ShowGlanceMail(both);
    }

    private void ShowMail(IReadOnlyList<MailSummary> found, IReadOnlyList<MailAccount> accounts)
    {
        Mail.Clear();
        foreach (var mail in found)
            if (accounts.FirstOrDefault(a => a.Id == mail.AccountId) is { } account)
                Mail.Add(new ClientMailRow(mail, account, services.Store));
        OnPropertyChanged(nameof(HasMail));
    }

    /// <summary>What Claude or ChatGPT changed on this client that should be checked: their email or name.</summary>
    public string? CheckText => isNew ? null : services.Clients.Get(client.Id)?.Check is { } check ? $"{check.What} Check it's right before anything is emailed or sent to Xero." : null;

    public bool HasCheck => CheckText is not null;

    /// <summary>The change was right: the email and Xero steps carry on as normal.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ItsRight()
    {
        services.Clients.Change(client.Id, c => c with { Check = null });
        OnPropertyChanged(nameof(CheckText));
        OnPropertyChanged(nameof(HasCheck));
    }

    // Whether any detail on screen differs from the client as it was shown.
    private bool DetailsTyped()
    {
        var edited = Edited();
        return edited.Name != client.Name.Trim() || edited.Company != Blank(client.Company ?? "") || edited.Direct != client.Direct || edited.ContactPerson != Blank(client.ContactPerson ?? "") || edited.Email != Blank(client.Email ?? "")
            || edited.Phone != Blank(client.Phone ?? "") || edited.Website != Blank(client.Website ?? "") || edited.Address != Blank(client.Address ?? "")
            || edited.Notes != Blank(client.Notes ?? "") || edited.HourlyRate != client.HourlyRate
            || edited.VatNumber != Blank(client.VatNumber ?? "") || edited.ZeroRated != client.ZeroRated;
    }

    public void Refresh()
    {
        // Details changed elsewhere (by Claude or ChatGPT, or in Contacts) show here when nothing has been typed over them.
        if (!isNew && !DetailsTyped() && services.Clients.Get(client.Id) is { } fresh)
            ShowDetails(fresh);
        OnPropertyChanged(nameof(CheckText));
        OnPropertyChanged(nameof(HasCheck));
        LoadSuggestions();
        LoadOnboarding();
        LoadRecords();
        LoadProjects();
        Documents.Clear();
        Tasks.Clear();
        Events.Clear();
        Mail.Clear();
        if (!isNew)
        {
            MailLoaded = LoadMail();
            MailLoaded.Forget("Reading the client's mail");
            var summary = ClientDirectory.Summarise(client, services.Documents.List(), services.Store.ListTasks(),
                services.Store.ListEvents(Today, Today.AddDays(90)), Today, services.Clients.List());
            foreach (var doc in summary.Documents)
                Documents.Add(new DocumentRow(doc, Today) { UsesXero = services.UsesXero });
            foreach (var task in summary.OpenTasks)
                Tasks.Add(new ClientTaskViewModel(task, this));
            var inProjects = ClientPlanner.OpenTasks(services.Projects.Projects(), services.Projects.EveryTask(), client.Id);
            foreach (var (task, project) in inProjects)
                Tasks.Add(new ClientTaskViewModel(task, project, this));
            foreach (var ev in summary.UpcomingEvents)
                Events.Add(new ClientEventViewModel(ev, this));
            Owed = summary.Owed == 0 ? "" : $"{summary.OwedShown} invoiced and not yet marked paid";
            LoadMoney(summary.Documents);
            ShowGlance(summary, [.. inProjects]);
        }
        else
            ShowMoney = false;
        OnPropertyChanged(nameof(HasDocuments));
        OnPropertyChanged(nameof(HasTasks));
        OnPropertyChanged(nameof(HasEvents));
        OnPropertyChanged(nameof(HasMail));
        OnPropertyChanged(nameof(HasMailboxes));
        OnPropertyChanged(nameof(CanWriteMail));
        OnPropertyChanged(nameof(MailEmptyText));
        FitParts();
        Mailbox?.Mail.Reload(); // their address may have changed
        AddTaskCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>
/// One of the client's tasks on their page: a to-do in My tasks, or a task in one of their projects, with where it
/// lives said under its name.
/// </summary>
public partial class ClientTaskViewModel : ViewModelBase
{
    private readonly TaskItem? todo;
    private readonly ProjectTask? task;
    private readonly ClientDetailViewModel owner;

    public ClientTaskViewModel(TaskItem todo, ClientDetailViewModel owner)
    {
        this.todo = todo;
        this.owner = owner;
        Title = todo.Title;
        Due = todo.Due;
        Where = "My tasks";
    }

    public ClientTaskViewModel(ProjectTask task, Project project, ClientDetailViewModel owner)
    {
        this.task = task;
        this.owner = owner;
        Title = task.Title;
        Due = task.Due;
        Where = project.Name;
    }

    public string Title { get; }
    private DateOnly? Due { get; }

    /// <summary>"My tasks", or the project's name.</summary>
    public string Where { get; }

    public string DueText => Due?.ToString("d MMM", System.Globalization.CultureInfo.CurrentCulture) ?? "";
    public bool IsOverdue => Due is { } due && due < DateOnly.FromDateTime(DateTime.Today);

    [RelayCommand]
    private void Finish()
    {
        if (task is not null)
            owner.Finish(task);
        else if (todo is not null)
            owner.Finish(todo);
    }

    [RelayCommand]
    private void Open()
    {
        if (task is not null)
            owner.OpenTask(task);
        else if (todo is not null)
            owner.OpenTask(todo);
    }
}

public sealed partial class ClientEventViewModel(CalendarEvent ev, ClientDetailViewModel owner)
{
    public string Title => ev.Title;

    [RelayCommand]
    private void Open() => owner.OpenEvent(ev);
    public string When => ev.Start is { } start ? $"{ev.Date:ddd d MMM}, {start:HH\\:mm}" : ev.Date.ToString("ddd d MMM");
}

/// <summary>A mail with the client, shown on their page.</summary>
public sealed class ClientMailRow(MailSummary summary, MailAccount account, Webignite.Data.LocalStore store)
{
    public MailSummary Summary => summary;
    public string Subject => string.IsNullOrWhiteSpace(summary.Subject) ? "(no subject)" : summary.Subject;
    public bool IsUnread => !summary.Seen;

    public string Detail
    {
        get
        {
            var folder = store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == summary.Folder);
            var outgoing = MailFolders.IsOutgoing(folder?.Role);
            var who = outgoing ? "To " + string.Join(", ", summary.To.Select(p => p.Display)) : summary.From?.Display ?? "";
            return $"{who}  ·  {folder?.Name ?? summary.Folder}, {account.Address.Split('@')[0]}@";
        }
    }

    public string When => summary.Date.ToLocalTime().ToString(summary.Date.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy");
}

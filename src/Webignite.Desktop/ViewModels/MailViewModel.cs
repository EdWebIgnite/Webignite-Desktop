using System.Collections.ObjectModel;
using Avalonia.Controls.Selection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The Mail module: mailboxes, folders and categories on the left, messages in the middle, the open message on
/// the right. Everything shown comes from the copy on this PC; the servers are checked in the background.
/// What you can do to the selected mail (mark, move, archive, categories) is in MailViewModel.Actions.cs, and
/// making folders and categories in MailViewModel.Editors.cs.
/// </summary>
public partial class MailViewModel : ViewModelBase, IHasSpot, IHoldsWork, IHasPanes, IDisposable, IGoesBack
{
    public bool HoldsWork => HasMailGoing || ShowSetup && Setup.HasTyped;

    /// <summary>A mail is being written or is on its way.</summary>
    public bool HasMailGoing => Composer is not null || SendingPart.HasPendingSend || SendingPart.IsSending;

    /// <summary>A line of each mail under its subject in the list; off by default, so a row is just sender and subject.</summary>
    public bool ShowPreview
    {
        get => services.Settings.MailPreview;
        set
        {
            services.Settings.MailPreview = value;
            OnPropertyChanged();
        }
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void TogglePreview() => ShowPreview = !ShowPreview;

    private readonly AppServices services;

    // Each part with state of its own is its own class; this holds them and the screen binds to them by name.
    public MailSendingPart SendingPart { get; }
    public MailSnoozePart SnoozePart { get; }
    public MailEditorsPart EditorsPart { get; }
    public MailRulesPart RulesPart { get; }
    public MailTaskPart TaskPart { get; }
    public MailFocusPart FocusPart { get; }
    public MailSummaryPart SummaryPart { get; }

    /// <summary>From Claude and ChatGPT: what they prepared to be sent, shown in the list's place while it is open.</summary>
    public MailAssistantsPart AssistantsPart { get; }

    /// <summary>From Claude and ChatGPT is open (and no search typed): its own list shows instead of the mail.</summary>
    public bool ShowsAssistants => CurrentFolder is { Kind: FolderKind.FromAssistants } && Search.Trim().Length == 0;

    public bool ShowsMailList => !ShowsAssistants;

    // Confirmed or declined on Overview, or prepared by Claude or ChatGPT: the count and the list follow.
    private void AssistantsChanged()
    {
        if (!letGo)
            Reload();
    }
    private readonly MailboxViewModel? box;

    /// <summary>The working part of a mailbox on another page, not the Mail page itself.</summary>
    internal bool InBox => box is not null;

    /// <summary>Lists what the mailbox on another page found.</summary>
    internal void ShowFound(IReadOnlyList<MailSummary> found) => ShowMessages(found);

    private bool readAgain;

    // Mail was marked, moved or filed on another page: read again, once for a few changes together.
    private void ChangedElsewhere(MailViewModel by)
    {
        if (by == this || readAgain)
            return;
        readAgain = true;
        DispatcherTimer.RunOnce(() =>
        {
            readAgain = false;
            if (!letGo && !syncing)
                Reload();
        }, TimeSpan.FromSeconds(1));
    }

    private IReadOnlyList<MailAccount> accounts = [];
    private IReadOnlyList<MailCategory> categories = [];
    private bool syncing;
    private bool rebuilding;

    public MailViewModel(AppServices services) : this(services, null)
    {
    }

    /// <param name="box">The mailbox on another page that this is the working part of (<see cref="MailboxViewModel"/>); null for the Mail page.</param>
    internal MailViewModel(AppServices services, MailboxViewModel? box)
    {
        this.services = services;
        this.box = box;
        SendingPart = new(services, this);
        SnoozePart = new(services, this);
        EditorsPart = new(services, this);
        RulesPart = new(services, this);
        TaskPart = new(services, this);
        FocusPart = new(services, this);
        SummaryPart = new(services, this);
        AssistantsPart = new(services, this);
        services.Proposals.Changed += AssistantsChanged;
        Setup = new MailSetupViewModel(services, OnSetupDone);
        Panels = new PanelsViewModel(services.Settings, "mail",
            [("folders", "Folders"), ("messages", "Messages"), ("reader", "Reading pane")]);
        Selection = new SelectionModel<MailRowViewModel> { SingleSelect = false, Source = Messages };
        Selection.SelectionChanged += (_, _) => OnSelectionChanged();
        Filters = Enum.GetValues<MailFilter>().Select(f => new FilterChip(MailFilters.Label(f), () => Filter = f) { IsOn = f == MailFilter.All }).ToList();
        if (box is not null)
            return; // it reads once it is ready itself
        services.MailChanged += ChangedElsewhere;
        Reload();
    }

    /// <summary>Folders, messages and the reading pane: which show, in what order, how wide.</summary>
    public PanelsViewModel Panels { get; }

    public ObservableCollection<MailboxNodeViewModel> Mailboxes { get; } = [];
    public ObservableCollection<CategoryNodeViewModel> Categories { get; } = [];
    public ObservableCollection<MailRowViewModel> Messages { get; } = [];

    /// <summary>Which messages are selected. A click selects one, Ctrl and Shift select more.</summary>
    public SelectionModel<MailRowViewModel> Selection { get; }

    /// <summary>
    /// The selected rows, read by their place in the list as it is now. Selection.SelectedItems throws when a place it
    /// holds is no longer in the list, which would stop every later refresh, so the page never reads that.
    /// </summary>
    internal IReadOnlyList<MailRowViewModel> PickedRows => [.. Selection.SelectedIndexes.Where(i => i >= 0 && i < Messages.Count).Select(i => Messages[i])];

    public IReadOnlyList<FilterChip> Filters { get; }
    public MailSetupViewModel Setup { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListTitle), nameof(CanLoadOlder), nameof(ShowsAssistants), nameof(ShowsMailList))]
    public partial FolderNodeViewModel? CurrentFolder { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListTitle), nameof(CanLoadOlder))]
    public partial CategoryNodeViewModel? CurrentCategory { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReader), nameof(ShowReader), nameof(ShowNothing), nameof(HasTargets), nameof(ShowActions), nameof(RowActions))]
    public partial MailReaderViewModel? Reader { get; set; }

    // A reader replaced by another lets go of any attachment preview it was showing.
    partial void OnReaderChanged(MailReaderViewModel? oldValue, MailReaderViewModel? newValue)
    {
        oldValue?.ClosePreview();
        // Another mail opened: the line about the task just made and a summary of the last conversation go.
        if (newValue is not null && oldValue is not null && Key(newValue.Summary) != Key(oldValue.Summary))
        {
            if (!FocusPart.IsOn)
                TaskPart.Close();
            SummaryPart.Close();
        }
        FocusPart.ReaderChanged();
    }

    private bool letGo; // an Undo after the page was let go changes the mail but not this page

    /// <summary>The page is let go: a preview's pictures, a search still running and the send countdown go with it.</summary>
    public void Dispose()
    {
        letGo = true;
        services.Proposals.Changed -= AssistantsChanged;
        services.MailChanged -= ChangedElsewhere;
        searching?.Cancel();
        searching?.Dispose();
        searching = null;
        Reader = null;
        SendingPart.Stop();
        GC.SuppressFinalize(this);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasComposer), nameof(ShowReader), nameof(ShowNothing), nameof(ShowMany), nameof(ShowActions), nameof(RowActions), nameof(CanGoBack))]
    public partial ComposeViewModel? Composer { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMany), nameof(ShowNothing), nameof(ManyText), nameof(HasTargets), nameof(ShowActions), nameof(RowActions))]
    public partial int SelectedCount { get; set; }

    [ObservableProperty] public partial MailFilter Filter { get; set; } = MailFilter.All;

    /// <summary>"All clients", then each client with an address or website, for showing only one client's mail.</summary>
    public IReadOnlyList<Choice<Webignite.Core.Clients.Client?>> ClientChoices { get; private set; } = [];
    public bool HasClientChoices => ClientChoices.Count > 1;

    [ObservableProperty] public partial Choice<Webignite.Core.Clients.Client?>? ClientFilter { get; set; }

    partial void OnClientFilterChanged(Choice<Webignite.Core.Clients.Client?>? value)
    {
        if (loadingClients)
            return;
        OnPropertyChanged(nameof(EmptyText));
        ShowMessages();
    }

    private bool loadingClients;

    // The drop-down empties its pick when its list is replaced. That isn't the person changing the filter, so the
    // mail list isn't rebuilt for it (Reload shows it once, at the end) and the client picked before stays picked.
    private void LoadClientChoices()
    {
        var before = ClientFilter;
        loadingClients = true;
        try
        {
            ClientChoices = ClientPicker.Choices("All clients", services.Clients.List().Where(c => !new ClientMail(c).IsEmpty));
            OnPropertyChanged(nameof(ClientChoices));
            OnPropertyChanged(nameof(HasClientChoices));
            ClientFilter = ClientPicker.Keep(ClientChoices, before);
        }
        finally
        {
            loadingClients = false;
        }
    }

    public bool HasComposer => Composer is not null;

    /// <summary>The mail being written is in a window of its own, so this page goes on showing the mail being read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowComposerHere), nameof(ShowReader), nameof(ShowNothing), nameof(ShowMany), nameof(ShowActions), nameof(RowActions))]
    public partial bool ComposerOut { get; private set; }

    public bool ShowComposerHere => Composer is not null && !ComposerOut;

    partial void OnComposerChanged(ComposeViewModel? oldValue, ComposeViewModel? newValue)
    {
        oldValue?.Left();
        if (oldValue is not null && ComposerOut)
            services.HideComposer?.Invoke(oldValue);
        ComposerOut = newValue is not null && services.ShowComposer?.Invoke(newValue) == true;
        OnPropertyChanged(nameof(ShowComposerHere));
        FocusPart.ComposerChanged();
    }

    public bool ShowReader => Reader is not null && !ShowComposerHere && SelectedCount <= 1;
    public bool ShowMany => SelectedCount > 1 && !ShowComposerHere;
    public bool ShowNothing => Reader is null && !ShowComposerHere && SelectedCount <= 1;
    public string ManyText => $"{SelectedCount} messages selected";

    /// <summary>Whether the buttons for marking, moving and deleting have something to work on.</summary>
    public bool HasTargets => SelectedCount > 0 || Reader is not null;
    public bool ShowActions => HasTargets && !ShowComposerHere;

    /// <summary>The window's ribbon has the buttons (Mail is the page on screen under the tabs), so the page leaves them out. Set by the window.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowActions))]
    public partial bool ActionsInRibbon { get; set; }

    /// <summary>Where the open mail starts, across the window, so the ribbon's buttons sit over it; null while it isn't on screen. Said by the view.</summary>
    [ObservableProperty] public partial double? ReaderLeft { get; set; }

    /// <summary>This page while the row of buttons over the mail shows, else null, so the row is only built where it is used.</summary>
    public MailViewModel? RowActions => ShowActions && !ActionsInRibbon ? this : null;

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial bool StatusIsProblem { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMail), nameof(ShowPanes))]
    public partial bool ShowSetup { get; set; }

    public bool ShowMail => !ShowSetup && !RulesPart.ShowRules;

    /// <summary>The three panes show, unless Focus fills the page.</summary>
    public bool ShowPanes => ShowMail && FocusPart.Showing is null;

    internal void FocusChanged()
    {
        OnPropertyChanged(nameof(ShowPanes));
        OnPropertyChanged(nameof(CanGoBack));
    }

    internal void RulesShownChanged()
    {
        OnPropertyChanged(nameof(ShowMail));
        OnPropertyChanged(nameof(ShowPanes));
        OnPropertyChanged(nameof(CanGoBack));
    }

    // Back from what is over the mail, the one on top first: Mail rules, then Focus, then a mail being written, which
    // is kept as a draft when anything was typed. Setting up a mailbox has its own Cancel, so a password half typed is
    // never dropped by a stray Esc.
    public bool CanGoBack => RulesPart.ShowRules || FocusPart.Showing is not null || Composer is not null;

    private string ListSpot => (CurrentCategory?.Key ?? CurrentFolder?.Key ?? "").Replace('/', '|');

    public string Spot => RulesPart.ShowRules ? "rules" : FocusPart.Showing is not null ? "focus" : ShowComposerHere ? "writing" : ListSpot
        + (Reader is { } open ? $"/{open.Summary.AccountId}/{open.Summary.Uid}/{open.Summary.Folder}" : "");

    /// <summary>
    /// A list, or a mail as it was opened from one. A mail moved or deleted since is passed over, and so are Mail rules,
    /// Focus and a mail that was being written, which are closed on the way.
    /// </summary>
    public bool ShowSpot(string spot)
    {
        if (spot is "rules" or "focus" or "writing")
            return false;
        for (var i = 0; i < 3 && (RulesPart.ShowRules || FocusPart.Showing is not null || ShowComposerHere); i++)
            GoBack();
        var parts = spot.Split('/', 4);
        MailSummary? mail = null;
        if (parts.Length == 4 && (!uint.TryParse(parts[2], out var uid) || (mail = services.Store.GetMailSummary(parts[1], parts[3], uid)) is null))
            return false;
        if (ListSpot != parts[0])
        {
            if (Mailboxes.SelectMany(m => m.Folders).FirstOrDefault(f => f.Key.Replace('/', '|') == parts[0]) is { } folder)
                Open(folder);
            else if (KeywordNodes.FirstOrDefault(c => c.Key.Replace('/', '|') == parts[0]) is { } category)
                Open(category);
            else
                return false;
        }
        if (mail is null)
        {
            Selection.Clear();
            Reader = null;
        }
        else if (Messages.FirstOrDefault(r => Key(r.Summary) == Key(mail)) is { } row)
            Select(row).Forget("Opening a mail");
        else if (accounts.FirstOrDefault(a => a.Id == mail.AccountId) is { } account)
            Select(new MailRowViewModel(mail, account, false, this)).Forget("Opening a mail");
        return true;
    }

    public void GoBack()
    {
        if (RulesPart.ShowRules)
            RulesPart.CloseRules();
        else if (FocusPart.Showing is not null)
            FocusPart.Leave();
        else if (Composer is { HasChanges: true } writing)
            writing.SaveAndCloseCommand.Execute(null);
        else if (Composer is { } empty)
            CloseComposer(empty);
    }
    public bool HasReader => Reader is not null;
    public bool NoMessages => Messages.Count == 0 && !ShowsAssistants;
    public bool HasCategories => Categories.Count > 0;

    /// <summary>The projects picked for the folder list, under their clients, each a list of the mail filed under it.</summary>
    public ObservableCollection<MailProjectGroupNode> ProjectGroups { get; } = [];
    public bool HasProjectGroups => ProjectGroups.Count > 0;

    /// <summary>Projects still going that aren't on the list, to add one: "Client · Project".</summary>
    public ObservableCollection<MailProjectChoice> ProjectsToAdd { get; } = [];
    public bool HasProjectsToAdd => ProjectsToAdd.Count > 0;

    /// <summary>The Categories list folded up to its heading (kept).</summary>
    public bool CategoriesFolded => services.Settings.MailCategoriesFolded;
    public bool CategoriesOpen => !CategoriesFolded;

    [RelayCommand]
    private void ToggleCategories()
    {
        services.Settings.MailCategoriesFolded = !CategoriesFolded;
        OnPropertyChanged(nameof(CategoriesFolded));
        OnPropertyChanged(nameof(CategoriesOpen));
    }

    /// <summary>The Projects list folded up to its heading (kept).</summary>
    public bool ProjectsFolded => services.Settings.MailProjects.Folded;
    public bool ProjectsOpen => !ProjectsFolded;

    [RelayCommand]
    private void ToggleProjects()
    {
        services.Settings.MailProjects = services.Settings.MailProjects with { Folded = !ProjectsFolded };
        OnPropertyChanged(nameof(ProjectsFolded));
        OnPropertyChanged(nameof(ProjectsOpen));
    }

    /// <summary>Puts a project on Mail's list, or takes it off (its mail stays filed under it).</summary>
    internal void ShowProject(string projectId, bool shown)
    {
        services.Settings.MailProjects = services.Settings.MailProjects.With(projectId, shown) with { Folded = shown ? false : ProjectsFolded };
        if (!shown && CurrentCategory?.ProjectId == projectId)
            CurrentCategory = null;
        LoadCategories();
        OnPropertyChanged(nameof(ProjectsFolded));
        OnPropertyChanged(nameof(ProjectsOpen));
    }

    // Categories and projects alike: both show the mail carrying their keyword.
    private IEnumerable<CategoryNodeViewModel> KeywordNodes => Categories.Concat(ProjectGroups.SelectMany(g => g.Projects));

    internal void OpenProject(string id) => services.Go.Project(id);

    public string EmptyText => ClientFilter?.Value is { } client ? $"No mail from or to {client.Name} in this list."
        : Search.Trim().Length > 0 ? "Nothing matches that search."
        : CurrentCategory is { ProjectId: not null } && Filter == MailFilter.All ? "No mail filed under this project yet. Right-click a mail and pick the project under Projects, or drag it here."
        : CurrentCategory is not null && Filter == MailFilter.All ? "No mail in this category yet. Right-click a message to add it, or drag it here."
        : CurrentFolder is { Kind: FolderKind.Important } && Filter == MailFilter.All ? "Nothing is marked important."
        : MailFilters.Empty(Filter);

    public string ListTitle => Search.Trim().Length > 0 ? "Search results"
        : CurrentCategory is { } category ? category.Name
        : CurrentFolder is { } f ? f.Kind switch
        {
            FolderKind.AllInboxes => "All inboxes",
            FolderKind.Important => "Important",
            FolderKind.FromAssistants => Webignite.Core.Assistants.AssistantMailbox.Name,
            _ => $"{f.Name}  ·  {f.Mailbox.Address}",
        }
        : "";

    /// <summary>The key the open list is known by, for settings kept per list.</summary>
    private string? ListKey => box is not null ? "box:" + box.Scope.Kind : Search.Trim().Length > 0 ? null : CurrentCategory?.Key ?? CurrentFolder?.Key;

    /// <summary>Replies grouped under the first mail, one row per conversation. Each list can switch it off; search never groups.</summary>
    public bool Conversations => ListKey is { } key && services.Settings.MailView.ConversationsIn(key);
    public bool CanGroup => ListKey is not null;

    [RelayCommand]
    private void ToggleConversations()
    {
        if (ListKey is not { } key)
            return;
        services.Settings.MailView = services.Settings.MailView.WithConversations(key, !Conversations);
        OnPropertyChanged(nameof(Conversations));
        ShowMessages();
    }

    /// <summary>Older mail can only be fetched for a real folder, not for Important or a category.</summary>
    public bool CanLoadOlder => CurrentFolder is { Kind: FolderKind.Folder } && CurrentCategory is null;

    internal IReadOnlyList<MailAccount> Accounts => accounts;

    /// <summary>The role of the folder a mail is in (Inbox, Sent, Drafts and so on), from the folder list.</summary>
    internal FolderRole? RoleOf(MailSummary mail) => Mailboxes.SelectMany(m => m.Folders)
        .FirstOrDefault(f => f.Kind == FolderKind.Folder && f.Mailbox.Id == mail.AccountId && f.Path == mail.Folder)?.Role;
    internal IReadOnlyList<MailCategory> CategoryList => categories;

    /// <summary>Your categories, then the projects mail can be filed under, as the reader shows them on a mail.</summary>
    internal IReadOnlyList<MailCategory> CategoriesAndProjects => [.. categories, .. ProjectGroups.SelectMany(g => g.Projects).Select(p => p.Category)];
    internal AppServices Services => services;

    private CancellationTokenSource? searching;

    partial void OnSearchChanged(string value)
    {
        OnPropertyChanged(nameof(ListTitle));
        OnPropertyChanged(nameof(ShowsAssistants));
        OnPropertyChanged(nameof(ShowsMailList));
        OnPropertyChanged(nameof(EmptyText));
        ServerSearchChanged();
        searching?.Cancel();
        searching = null;
        var query = value.Trim();
        if (query.Length == 0)
        {
            ShowMessages();
            return;
        }
        searching = new CancellationTokenSource();
        SearchSoon(query, searching.Token).Forget("Searching mail");
    }

    /// <summary>
    /// Searches once typing pauses, off the screen's thread, since every cached mail has to be unlocked to be
    /// read. A newer key press cancels the search still running.
    /// </summary>
    private async Task SearchSoon(string query, CancellationToken cancel)
    {
        await Task.Delay(SearchPause, cancel);
        var ids = accounts.Select(a => a.Id).ToList();
        var found = await Task.Run(() => services.Store.SearchMail(ids, query, cancel: cancel), cancel);
        if (!cancel.IsCancellationRequested && Search.Trim() == query)
            ShowMessages(found);
    }

    private static readonly TimeSpan SearchPause = TimeSpan.FromMilliseconds(250);

    partial void OnFilterChanged(MailFilter value)
    {
        var filters = Enum.GetValues<MailFilter>();
        for (var i = 0; i < Filters.Count; i++)
            Filters[i].IsOn = filters[i] == value;
        OnPropertyChanged(nameof(EmptyText));
        ServerSearchChanged();
        ShowMessages();
    }

    /// <summary>Re-reads mailboxes, folders and categories from this PC, keeping the open folder if it still exists.</summary>
    public void Reload() => Reload(null);

    /// <param name="openKey">The folder to have open afterwards, when the one that is open goes by another name now.</param>
    internal void Reload(string? openKey)
    {
        Composer?.LookForNewerVersion();
        accounts = services.Store.ListMailAccounts();
        var before = CurrentCategory;
        var currentKey = before?.Key ?? openKey ?? CurrentFolder?.Key;
        Mailboxes.Clear();
        Mailboxes.Add(MailboxNodeViewModel.Smart(this, accounts.Count > 1
            ? accounts.Sum(a => services.Store.ListMailFolders(a.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Unread ?? 0)
            : (int?)null, AssistantsPart.Count(), assistantsOpen: currentKey == "!assistants"));
        var opened = services.Settings.OpenedMailboxes;
        var ownOpened = services.Settings.OpenedMailboxFolders;
        var foldersOpened = services.Settings.OpenedMailFolders;
        foreach (var account in MailboxOrder.Sort(accounts, services.Settings.MailboxOrder))
        {
            var inMailbox = services.Store.ListMailFolders(account.Id);
            var othersSnoozed = inMailbox.FirstOrDefault(Snooze.IsSnoozeFolder) is { } snoozed
                && Snooze.HoldsOthers(services.Store.ListMailSummaries(account.Id, snoozed.Path), services.Settings.Snooze.Snoozed);
            var node = new MailboxNodeViewModel(account, inMailbox, this, othersSnoozed)
            {
                IsFolded = MailboxFolding.IsFolded(opened, account.Id),
                IsOwnFolded = MailboxFolding.IsFolded(ownOpened, account.Id),
            };
            node.OpenFolders(foldersOpened);
            Mailboxes.Add(node);
        }
        LoadCategories();
        LoadClientChoices();

        var folders = Mailboxes.SelectMany(m => m.Folders).ToList();
        // A project opened from its own page needn't be on the list to stay open.
        CurrentCategory = KeywordNodes.FirstOrDefault(c => c.Key == currentKey)
            ?? (before is { ProjectId: { } project } && services.Projects.Get(project) is not null ? before : null);
        CurrentFolder = CurrentCategory is not null ? null
            : folders.FirstOrDefault(f => f.Key == currentKey)
              ?? folders.FirstOrDefault(f => f.Kind == FolderKind.AllInboxes)
              ?? folders.FirstOrDefault(f => f.Kind == FolderKind.Folder);
        MarkCurrent();
        // The folder counts just read are the ones Mail in the sidebar should show too.
        if (box is null)
            services.MailCountsChanged?.Invoke();
        if (box is not null)
        {
            CurrentFolder = null;
            box.Load();
            return;
        }
        ShowSetup = accounts.Count == 0 || ShowSetup && Setup.IsOpen;
        // A first mailbox half typed stays as it is.
        if (accounts.Count == 0 && (!Setup.IsOpen || Setup.IsEditing))
            Setup.StartNew();
        ShowCurrent();
    }

    /// <summary>
    /// Shows the list again: a search typed in runs in the background (every cached mail is unlocked to read it),
    /// so a mail check never holds up the screen.
    /// </summary>
    private void ShowCurrent()
    {
        var query = Search.Trim();
        if (query.Length == 0)
        {
            ShowMessages();
            return;
        }
        searching?.Cancel();
        searching = new CancellationTokenSource();
        SearchNow(query, searching.Token).Forget("Searching mail");
    }

    private async Task SearchNow(string query, CancellationToken cancel)
    {
        var ids = accounts.Select(a => a.Id).ToList();
        var found = await Task.Run(() => services.Store.SearchMail(ids, query, cancel: cancel), cancel);
        if (!cancel.IsCancellationRequested && Search.Trim() == query)
            ShowMessages(found);
    }

    internal void LoadCategories()
    {
        categories = services.Settings.MailCategories;
        Categories.Clear();
        foreach (var category in categories)
            Categories.Add(new CategoryNodeViewModel(category, this));
        OnPropertyChanged(nameof(HasCategories));
        // Only the projects picked for the list: what's being worked on now, so it stays short.
        var shown = services.Settings.MailProjects.Shown.ToHashSet(StringComparer.Ordinal);
        var projects = Webignite.Core.Projects.Everyday.Hidden(services.Projects.Projects()).ToList();
        var clients = services.Clients.List();
        ProjectGroups.Clear();
        foreach (var group in MailProjects.Groups(projects, clients, p => shown.Contains(p.Id)))
            ProjectGroups.Add(new MailProjectGroupNode(group.Client, [.. group.Projects.Select(p =>
                new CategoryNodeViewModel(new MailCategory(MailProjects.Keyword(p.Id), Webignite.Core.Clients.ClientPlanner.Title(p), "grey"), this) { ProjectId = p.Id })]));
        ProjectsToAdd.Clear();
        foreach (var group in MailProjects.Groups(projects, clients, p => !shown.Contains(p.Id)))
            foreach (var p in group.Projects)
                ProjectsToAdd.Add(new MailProjectChoice($"{group.Client} · {Webignite.Core.Clients.ClientPlanner.Title(p)}", p.Id, this));
        OnPropertyChanged(nameof(HasProjectGroups));
        OnPropertyChanged(nameof(HasProjectsToAdd));
    }

    internal void MarkCurrent()
    {
        foreach (var f in Mailboxes.SelectMany(m => m.Folders))
            f.IsCurrent = CurrentCategory is null && f == CurrentFolder;
        foreach (var c in KeywordNodes)
            c.IsCurrent = c == CurrentCategory;
        foreach (var mailbox in Mailboxes)
            mailbox.ShowFolders();
    }

    /// <summary>Drops a mailbox's folders down in the folder list, or folds them away again, and keeps that.</summary>
    internal void FoldMailbox(MailboxNodeViewModel mailbox)
    {
        services.Settings.OpenedMailboxes = MailboxFolding.Toggle(services.Settings.OpenedMailboxes, mailbox.Account!.Id);
        mailbox.IsFolded = !mailbox.IsFolded;
    }

    /// <summary>Drops the folders the person made down under a mailbox's Folders row, or folds them away, and keeps that.</summary>
    internal void FoldOwnFolders(MailboxNodeViewModel mailbox)
    {
        services.Settings.OpenedMailboxFolders = MailboxFolding.Toggle(services.Settings.OpenedMailboxFolders, mailbox.Account!.Id);
        mailbox.IsOwnFolded = !mailbox.IsOwnFolded;
    }

    /// <summary>Folds away the folders inside one of the person's folders, or drops them down again; kept for next time.</summary>
    internal void FoldFolder(FolderNodeViewModel folder)
    {
        services.Settings.OpenedMailFolders = MailboxFolding.Toggle(services.Settings.OpenedMailFolders, MailboxFolding.FolderKey(folder.Mailbox.Id, folder.Path));
        folder.IsFolderFolded = !folder.IsFolderFolded;
        Mailboxes.FirstOrDefault(m => m.Account?.Id == folder.Mailbox.Id)?.ShowFolders();
    }

    /// <summary>A mailbox dragged above or below another in the folder list; the order is kept.</summary>
    public void MoveMailbox(string moved, string target, bool after)
    {
        var shown = Mailboxes.Where(m => m.Account is not null).Select(m => m.Account!.Id).ToList();
        var order = MailboxOrder.Move(shown, moved, target, after);
        if (order.SequenceEqual(shown))
            return;
        services.Settings.MailboxOrder = order;
        var node = Mailboxes.First(m => m.Account?.Id == moved);
        var top = Mailboxes.Count(m => m.Account is null); // All inboxes and Important stay first
        Mailboxes.Move(Mailboxes.IndexOf(node), top + order.ToList().IndexOf(moved));
    }

    public void Open(FolderNodeViewModel folder)
    {
        CurrentCategory = null;
        CurrentFolder = folder;
        OpenView();
        if (folder.Kind == FolderKind.Folder)
            Run(() => services.Mail.SyncFolderAsync(folder.Mailbox, folder.Path)).Forget("Checking a mail folder");
    }

    /// <summary>Shows every mail in a category, from all mailboxes and folders except Trash and Junk.</summary>
    public void Open(CategoryNodeViewModel category)
    {
        CurrentCategory = category;
        CurrentFolder = null;
        OpenView();
    }

    /// <summary>Opens a category or sorting group by its keyword, as clicking it in the side list does.</summary>
    public void OpenGroup(string keyword)
    {
        if (Categories.FirstOrDefault(c => string.Equals(c.Keyword, Triage.Normalize(keyword), StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Keyword, keyword, StringComparison.OrdinalIgnoreCase)) is { } node)
            Open(node);
        else if (MailProjects.ProjectId(keyword) is { } projectId)
            // A project's mail: from the side list when the project is on it, else shown all the same.
            Open(ProjectGroups.SelectMany(g => g.Projects).FirstOrDefault(p => p.ProjectId == projectId)
                ?? new CategoryNodeViewModel(new MailCategory(keyword, services.Projects.Get(projectId) is { } project
                    ? Webignite.Core.Clients.ClientPlanner.Title(project) : "A project", "grey"), this) { ProjectId = projectId });
    }

    private void OpenView()
    {
        MarkCurrent();
        rebuilding = true;
        try
        {
            Selection.Clear();
        }
        finally
        {
            rebuilding = false;
        }
        SelectedCount = 0;
        Search = "";
        Reader = null;
        ShowMessages();
        OnPropertyChanged(nameof(EmptyText));
    }

    /// <summary>An answer was found on the server: Waiting for a reply shows without what it answered.</summary>
    internal void WaitingChanged()
    {
        if (Filter == MailFilter.Waiting)
            ShowMessages();
    }

    // Waiting for a reply reads the words of the mail sent, which takes a moment, so it is found off the screen's thread.
    private async Task FindWaiting()
    {
        var found = await Task.Run(() => MailWaiting.Find(services, DateTimeOffset.Now).Select(u => u.Mail).ToList());
        waitingFound = found;
        if (Filter == MailFilter.Waiting && !letGo)
            ShowMessages(waitingRead: true);
    }

    private IReadOnlyList<MailSummary> waitingFound = [];

    /// <summary>Done once Waiting for a reply shows what was found, for tests and the screenshot tool.</summary>
    public Task FindingWaiting { get; private set; } = Task.CompletedTask;

    private void ShowMessages(IReadOnlyList<MailSummary>? searched = null, bool waitingRead = false)
    {
        if (box is not null && searched is null)
        {
            box.Load();
            return;
        }
        if (Filter == MailFilter.Waiting && !waitingRead)
        {
            FindingWaiting = FindWaiting();
            FindingWaiting.Forget("Finding mail waiting for a reply");
        }
        var picked = PickedRows.Select(r => Key(r.Summary)).ToHashSet();
        if (picked.Count == 0 && Reader is { } reader)
            picked.Add(Key(reader.Summary));

        bins = null;
        IEnumerable<MailSummary> list;
        var ids = accounts.Select(a => a.Id).ToList();
        if (Filter == MailFilter.Waiting)
            list = waitingFound; // sent mail from every mailbox, whatever folder is open
        else if (box is not null)
            list = searched ?? [];
        else if (Search.Trim().Length > 0)
            list = WithServerFinds(searched ?? services.Store.SearchMail(ids, Search.Trim()));
        else if (CurrentCategory is { } category)
            list = services.Store.FindMail(ids, s => MailCategories.Has(s, category.Keyword) && !InBin(s), 500);
        else if (CurrentFolder is { Kind: FolderKind.Important })
            list = services.Store.FindMail(ids, s => s.Flagged && !InBin(s), 500);
        else if (CurrentFolder is { Kind: FolderKind.FromAssistants })
        {
            list = [];
            AssistantsPart.Load();
        }
        else if (CurrentFolder is { Kind: FolderKind.AllInboxes })
            list = accounts
                .SelectMany(a => services.Store.ListMailFolders(a.Id).Where(f => f.Role == FolderRole.Inbox)
                    .SelectMany(f => services.Store.ListMailSummaries(a.Id, f.Path)))
                .OrderByDescending(s => s.Date).Take(500);
        else if (CurrentFolder is { } folder)
            list = services.Store.ListMailSummaries(folder.Mailbox.Id, folder.Path,
                olderIn == (folder.Mailbox.Id, folder.Path) ? MailShown + olderShown : MailShown);
        else
            list = [];

        var showMailbox = accounts.Count > 1 && (box is not null || Filter == MailFilter.Waiting || Search.Trim().Length > 0 || CurrentCategory is not null || CurrentFolder is { Kind: not FolderKind.Folder });
        var kept = list.Where(s => MailFilters.Keep(s, Filter));
        if (ClientFilter?.Value is { } onlyClient)
        {
            var theirs = new ClientMail(onlyClient);
            kept = kept.Where(theirs.Matches);
        }
        var clientOf = ClientMail.Finder(services.Clients.List());
        var arrival = SnoozePart.Arrival();
        var threads = Conversations ? MailThreads.Group(kept, arrival, accounts.Select(a => a.Address)) : MailThreads.Single(kept, arrival);
        rebuilding = true;
        try
        {
            Messages.Clear();
            foreach (var thread in threads)
            {
                if (accounts.FirstOrDefault(a => a.Id == thread.Latest.AccountId) is not { } account)
                    continue;
                Messages.Add(new MailRowViewModel(thread.Latest, account, showMailbox, this)
                {
                    Thread = thread.Messages,
                    Client = clientOf(thread.Latest) ?? thread.Messages.Select(clientOf).FirstOrDefault(c => c is not null),
                });
            }
            for (var i = 0; i < Messages.Count; i++)
                if (Messages[i].Thread.Any(m => picked.Contains(Key(m))))
                    Selection.Select(i);
        }
        finally
        {
            rebuilding = false;
        }
        SelectedCount = PickedRows.Count;
        OnPropertyChanged(nameof(NoMessages));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(Conversations));
        OnPropertyChanged(nameof(CanGroup));
    }

    private HashSet<(string, string)>? bins;

    /// <summary>Whether a mail sits in Trash or Junk, which Important and the categories leave out.</summary>
    private bool InBin(MailSummary mail)
    {
        bins ??= accounts.SelectMany(a => services.Store.ListMailFolders(a.Id)
                .Where(f => f.Role is FolderRole.Trash or FolderRole.Junk).Select(f => (a.Id, f.Path)))
            .ToHashSet();
        return bins.Contains((mail.AccountId, mail.Folder));
    }

    internal static (string, string, uint) Key(MailSummary mail) => (mail.AccountId, mail.Folder, mail.Uid);

    private void OnSelectionChanged()
    {
        if (rebuilding)
            return;
        var rows = PickedRows;
        SelectedCount = rows.Count;
        if (rows.Count == 1)
        {
            // Opened once the list has finished with the click, never during it: a draft from Claude opens the editor,
            // which reads the page again, and a list emptied halfway through its own selection change is left holding
            // a row that is gone.
            // In a mailbox with no room beside the list, it opens on a click let go (MailboxView) instead.
            if (box is not { Beside: false } && (Reader is null || Key(Reader.Summary) != Key(rows[0].Summary)))
                Dispatcher.UIThread.Post(OpenPicked);
        }
        else if (rows.Count > 1)
        {
            Reader = null;
        }
    }

    // Opens the row picked by now, if it is still only one and isn't open already.
    private void OpenPicked()
    {
        if (!letGo && PickedRows is [var row] && (Reader is null || Key(Reader.Summary) != Key(row.Summary)))
            Show(row).Forget("Opening a mail");
    }

    /// <summary>Picks one message in the list and opens it.</summary>
    public async Task Select(MailRowViewModel row)
    {
        var index = Messages.IndexOf(row);
        rebuilding = true;
        try
        {
            Selection.Clear();
            if (index >= 0)
                Selection.Select(index);
        }
        finally
        {
            rebuilding = false;
        }
        SelectedCount = PickedRows.Count;
        await Show(row);
    }

    private Task Show(MailRowViewModel row) => ShowInThread(row.Summary, row.Account, row.Thread);

    /// <summary>
    /// Opens one mail in the reader, with the rest of its conversation stacked above it. Opening a conversation
    /// marks all of it read.
    /// </summary>
    internal async Task ShowInThread(MailSummary summary, MailAccount account, IReadOnlyList<MailSummary> thread)
    {
        var reader = new MailReaderViewModel(summary, account, services, this) { Thread = thread };
        Reader = reader;
        await reader.Load();
        // A draft Claude or ChatGPT saved opens straight into the editor with one click, unless it is set to go later:
        // editing takes that off, so it shows with its time and is only changed when asked.
        if (Reader == reader && reader is { IsDraft: true, HasDraftedBy: true, IsScheduled: false } && SelectedCount <= 1)
            reader.EditDraftCommand.Execute(null);
        var unread = thread.Where(m => !m.Seen).ToList();
        if (unread.Count > 0 && Reader == reader)
        {
            var seen = new List<MailSummary>();
            await Run(async () => seen.AddRange(await services.Mail.MarkAsync(account, unread, MailMark.Read, true)), quiet: true);
            Updated(seen);
        }
    }

    /// <summary>Brings the mail being written to the front: its own window, or this page when it is written here.</summary>
    public void ShowWriting()
    {
        Reader?.ClearWritingElsewhere();
        if (box is not null)
            services.Go.ShowWriting();
        if (Composer is { } writing && ComposerOut)
            services.BringComposerForward?.Invoke(writing);
    }

    [RelayCommand]
    private Task Refresh() => SyncAll();

    /// <summary>A new mail from the mailbox you're looking at, or the everyday one from a list of them all.</summary>
    [RelayCommand]
    private void Write()
    {
        if (accounts.Count == 0)
            return;
        var from = CurrentFolder is { Kind: FolderKind.Folder } folder ? folder.Mailbox : Webignite.Core.Mail.MailAccounts.ForEveryday(accounts)!;
        Compose(new OutgoingMail { AccountId = from.Id });
    }

    /// <summary>A new mail to these people, from Eddie's own mailbox rather than the accounts one.</summary>
    public void WriteTo(IReadOnlyList<MailPerson> to)
    {
        if (accounts.Count == 0)
            return;
        var from = Webignite.Core.Mail.MailAccounts.ForEveryday(accounts)!;
        Compose(new OutgoingMail { AccountId = from.Id, To = to });
    }

    /// <summary>An address clicked in a mail: a new mail to it, from the mailbox that mail came to. True when the link was one.</summary>
    public bool WriteToLink(string link)
    {
        if (MailtoLink.Parse(link) is not { } asked || accounts.Count == 0)
            return false;
        var from = Reader?.Account ?? MailAccounts.ForEveryday(accounts)!;
        Compose(new OutgoingMail { AccountId = from.Id, To = asked.To, Cc = asked.Cc, Subject = asked.Subject, Body = asked.Body });
        return true;
    }

    /// <summary>Shows one mail, opening its folder first. Used from client pages.</summary>
    public void OpenMessage(MailSummary summary)
    {
        if (Mailboxes.SelectMany(m => m.Folders).FirstOrDefault(f => f.Kind == FolderKind.Folder && f.Mailbox.Id == summary.AccountId && f.Path == summary.Folder) is { } folder)
            Open(folder);
        var row = Messages.FirstOrDefault(r => Key(r.Summary) == Key(summary));
        if (row is null && accounts.FirstOrDefault(a => a.Id == summary.AccountId) is { } account)
            row = new MailRowViewModel(summary, account, false, this);
        if (row is not null)
            Select(row).Forget("Opening a mail");
    }

    public bool Compose(OutgoingMail mail, byte[]? source = null, MailSummary? answering = null, Func<IReadOnlyList<MailPerson>, Task>? afterSent = null,
        Func<OutgoingMail, Task<OutgoingMail>>? beforeSend = null, bool aside = false)
    {
        // Written from a mailbox on another page: the Mail page holds it, in a window of its own.
        if (box is not null)
        {
            if (services.Go.ComposeAside(mail, source, answering))
                return true;
            Reader?.SayWritingElsewhere();
            return false;
        }
        if (Composer is { HoldsWork: true } open)
        {
            open.Message = "Finish or close this mail before starting another.";
            open.MessageIsProblem = true;
            // Said where the person is looking too: the mail open in the reader, with a way to the one being written.
            if (ComposerOut)
                Reader?.SayWritingElsewhere();
            return false;
        }
        Reload();
        Composer = new ComposeViewModel(services, this, accounts, mail, source, answering, afterSent, beforeSend) { Aside = aside };
        return true;
    }

    internal void CloseComposer(ComposeViewModel composer)
    {
        if (Composer == composer)
            Composer = null;
    }

    internal void Sent(ComposeViewModel composer, string note)
    {
        CloseComposer(composer);
        SetStatus(note, note.StartsWith("Sent, but", StringComparison.Ordinal));
        SyncAll().Forget("Checking mail");
    }

    /// <summary>
    /// A draft was saved: the list shows the new copy. A reading pane on the copy it replaced (now gone from the
    /// server) is closed, so Edit draft can't open the old text again.
    /// </summary>
    internal void DraftSaved(string accountId, uint? replaced)
    {
        if (replaced is { } old && Reader is { IsDraft: true } reader && reader.Summary.AccountId == accountId && reader.Summary.Uid == old)
            Reader = null;
        ShowCurrent();
    }

    /// <summary>Checks every mailbox for new mail. Safe to call often; a check already running is not doubled.</summary>
    public async Task SyncAll()
    {
        if (syncing || accounts.Count == 0)
            return;
        syncing = true;
        try
        {
            IsBusy = true;
            var ran = await services.MailCheck.RunAsync();
            while (ran is null)
            {
                // One was going already, and may have passed what this was asked for: it finishes, then all is checked.
                await services.MailCheck.Running;
                ran = await services.MailCheck.RunAsync();
            }
            var failed = ran.ToList();
            IsBusy = false;
            if (CurrentFolder is { Kind: FolderKind.Folder } folder && folder.Role is not (FolderRole.Inbox or FolderRole.Sent or FolderRole.Drafts))
                await Run(() => services.Mail.SyncFolderAsync(folder.Mailbox, folder.Path), quiet: true, onError: e => failed.Add(e));
            Reload();
            if (failed.Count == 0)
            {
                if (StatusIsProblem && Status == checkProblem)
                    SetStatus("", false);
                UpToDate();
            }
            else
                SetStatus(checkProblem = string.Join("  ·  ", failed), true);
        }
        finally
        {
            syncing = false;
        }
        if (checkAgain && !letGo)
        {
            checkAgain = false;
            await SyncAll();
        }
    }

    // What the last check that failed said: a check that goes well takes it away again, and leaves any other problem to be read.
    private string? checkProblem;

    private bool checkAgain; // a mailbox was added or changed while a check ran

    private const int MailShown = 500;
    private const int OlderStep = 300; // what one Load older fetches

    // A folder lists its newest 500. Each Load older lets that folder show 300 more, so the mail just fetched is
    // seen; moving to another folder starts again at 500.
    private (string AccountId, string Path) olderIn;
    private int olderShown;

    [RelayCommand]
    private Task LoadOlder()
    {
        if (CurrentFolder is not { Kind: FolderKind.Folder } folder || CurrentCategory is not null)
            return Task.CompletedTask;
        var key = (folder.Mailbox.Id, folder.Path);
        olderShown = olderIn == key ? olderShown + OlderStep : OlderStep;
        olderIn = key;
        return Run(() => services.Mail.SyncFolderAsync(folder.Mailbox, folder.Path, older: true));
    }

    [RelayCommand]
    private void ManageMailboxes()
    {
        Setup.StartNew();
        ShowSetup = true;
    }

    public void EditMailbox(MailAccount account)
    {
        Setup.Edit(account);
        ShowSetup = true;
    }

    private void OnSetupDone(bool changed)
    {
        ShowSetup = false;
        Reload();
        checkAgain = changed && syncing;
        if (changed)
            SyncAll().Forget("Checking mail");
    }

    /// <summary>Takes mail that was moved or deleted off the list, and opens the next one, as Apple Mail does.</summary>
    internal void Removed(IReadOnlyCollection<MailSummary> gone)
    {
        var keys = gone.Select(Key).ToHashSet();
        ServerFindsGone(keys);
        box?.Gone(keys);
        services.SayMailChanged(this);
        // A conversation goes when all its mail has gone; otherwise it keeps what is left.
        foreach (var row in Messages.Where(r => r.Thread.Count > 1 && r.Thread.Any(m => keys.Contains(Key(m)))).ToList())
        {
            var left = row.Thread.Where(m => !keys.Contains(Key(m))).ToList();
            if (left.Count > 0)
                row.SetThread(left);
        }
        var rows = Messages.Where(r => r.Thread.All(m => keys.Contains(Key(m)))).ToList();
        var next = rows.Count == 0 ? -1 : Messages.IndexOf(rows[0]);
        rebuilding = true;
        try
        {
            foreach (var row in rows)
                Messages.Remove(row);
        }
        finally
        {
            rebuilding = false;
        }
        if (Reader is { } reader && keys.Contains(Key(reader.Summary)))
            Reader = null;
        OnPropertyChanged(nameof(NoMessages));
        // Unread mail that went away comes off its folder's count.
        AdjustCounts(gone.Where(m => !m.Seen).Select(m => (m.AccountId, m.Folder, -1)), []);
        // Where the open mail takes the list's place, the list shows again instead.
        if (next >= 0 && Messages.Count > 0 && PickedRows.Count == 0 && box is not { Beside: false })
            Select(Messages[Math.Min(next, Messages.Count - 1)]).Forget("Opening the next mail");
        else
            SelectedCount = PickedRows.Count;
    }

    /// <summary>Shows new marks and categories on mail that changed, without rebuilding the list.</summary>
    internal void Updated(IReadOnlyCollection<MailSummary> changed)
    {
        if (changed.Count == 0)
            return;
        var byKey = changed.ToDictionary(Key);
        ServerFindsChanged(byKey);
        box?.Changed(byKey);
        services.SayMailChanged(this);
        // How each mail was before, from the list, so the unread counts move by the difference.
        var before = Messages.SelectMany(r => r.Thread).Where(m => byKey.ContainsKey(Key(m)))
            .GroupBy(Key).ToDictionary(g => g.Key, g => g.First());
        if (Reader is { } shown && byKey.ContainsKey(Key(shown.Summary)))
            before.TryAdd(Key(shown.Summary), shown.Summary);
        foreach (var row in Messages)
            if (row.Thread.Any(m => byKey.ContainsKey(Key(m))))
                row.Update(byKey);
        if (Reader is { } reader && byKey.TryGetValue(Key(reader.Summary), out var open))
            reader.Update(open);
        var known = changed.Where(m => before.ContainsKey(Key(m))).ToList();
        AdjustCounts(
            known.Select(m => (m.AccountId, m.Folder, (m.Seen ? 0 : 1) - (before[Key(m)].Seen ? 0 : 1))),
            changed.Where(m => !before.ContainsKey(Key(m))).Select(m => (m.AccountId, m.Folder)));
        // In a filtered list or the Important view, mail that no longer fits stays until the list is next shown,
        // so it doesn't jump away under the mouse.
    }

    /// <summary>
    /// Moves folder unread counts by what changed, so marking one mail read doesn't unlock the whole folder to
    /// count it again. Folders in <paramref name="recount"/> (mail whose earlier state isn't known) are counted.
    /// </summary>
    private void AdjustCounts(IEnumerable<(string AccountId, string Folder, int Change)> changes, IEnumerable<(string AccountId, string Folder)> recount)
    {
        var folders = Mailboxes.SelectMany(m => m.Folders).Where(f => f.Kind == FolderKind.Folder).ToList();
        var moved = new List<FolderNodeViewModel>();
        foreach (var group in changes.Where(c => c.Change != 0).GroupBy(c => (c.AccountId, c.Folder)))
            if (folders.FirstOrDefault(f => f.Mailbox.Id == group.Key.AccountId && f.Path == group.Key.Folder) is { } folder)
            {
                folder.Unread = Math.Max(0, folder.Unread + group.Sum(c => c.Change));
                moved.Add(folder);
            }
        foreach (var (accountId, path) in recount.Distinct())
            if (folders.FirstOrDefault(f => f.Mailbox.Id == accountId && f.Path == path) is { } folder)
            {
                folder.Unread = services.Store.ListMailSummaries(accountId, path).Count(m => !m.Seen);
                moved.Add(folder);
            }
        if (Mailboxes.SelectMany(m => m.Folders).FirstOrDefault(f => f.Kind == FolderKind.AllInboxes) is { } all)
            all.Unread = folders.Where(f => f.Role == FolderRole.Inbox).Sum(f => f.Unread);
        if (moved.Count == 0)
            return;
        // The counts are kept too, so Mail in the sidebar (and the taskbar) shows the same number straight away
        // rather than at the next mail check; the next check sets them from the server again.
        foreach (var byAccount in moved.Distinct().GroupBy(f => f.Mailbox.Id))
        {
            var stored = services.Store.ListMailFolders(byAccount.Key);
            foreach (var folder in byAccount)
                if (stored.FirstOrDefault(f => f.Path == folder.Path) is { } kept && kept.Unread != folder.Unread)
                    services.Store.SaveMailFolder(kept with { Unread = folder.Unread });
        }
        services.MailCountsChanged?.Invoke();
    }

    /// <summary>When mail was last checked, for Check for mail's tooltip; it no longer takes a line above the list.</summary>
    [ObservableProperty] public partial string CheckedTip { get; private set; } = "Check every mailbox for new mail";

    private void UpToDate()
    {
        CheckedTip = $"Up to date at {DateTime.Now:HH:mm}. Click to check again.";
        if (!StatusIsProblem)
            Status = "";
    }

    internal void SetStatus(string text, bool problem)
    {
        Status = text;
        StatusIsProblem = problem;
    }

    /// <summary>Runs a server job with a busy marker, turning failures into a plain message. Returns whether it worked.</summary>
    internal async Task<bool> Run(Func<Task> job, bool quiet = false, Action<string>? onError = null)
    {
        IsBusy = true;
        try
        {
            await job();
            if (!quiet)
            {
                Reload();
                UpToDate();
            }
            return true;
        }
        catch (MailException e)
        {
            if (onError is not null)
                onError(e.Message);
            else
                SetStatus(e.Message, true);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}

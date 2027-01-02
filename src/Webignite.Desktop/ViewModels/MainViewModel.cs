using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Documents;

namespace Webignite.Desktop.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly AppServices services;

    // Each part with state of its own is its own class; this holds them and the screen binds to them by name.
    public MainWelcomePart WelcomePart { get; }
    public MainDockBarPart DockBarPart { get; }
    public MainMenuPart MenuPart { get; }

    /// <summary>The ribbon under the tabs across the top, as Word has one.</summary>
    public MainDrawerPart DrawerPart { get; }

    public MainWhatsNewPart WhatsNewPart { get; }

    /// <summary>A page nobody has looked at for this long is let go, and built again when next opened.</summary>
    public static readonly TimeSpan PageIdle = TimeSpan.FromMinutes(10);

    /// <summary>Mail checks, payments, website checks and backups: they run whichever pages are built.</summary>
    public BackgroundJobs Jobs { get; }

    /// <summary>Reads payments from Xero, refreshes the pages that show money owed and announces what came in.</summary>
    public async Task CheckPaymentsAsync(bool byHand = false)
    {
        var (news, problem) = await services.Work.Run("Checking Xero for payments", () => services.Payments.RunAsync());
        if (byHand && problem is not null)
            services.ShowNote?.Invoke("Couldn't check payments", problem, null);
        foreach (var payment in news.Take(3))
            services.Notify(payment.Title, payment.Text, () => Selected = this[Page.Invoices]);
        if (news.Count > 3)
            services.ShowNote?.Invoke($"{news.Count - 3} more payments came in", "Open Invoices to see them.", () => Selected = this[Page.Invoices]);
        if (byHand && problem is null && news.Count == 0)
            services.ShowNote?.Invoke("Payments checked", "No new payments in Xero.", null);
        // Only pages already built need telling; the rest read the latest when opened.
        foreach (var page in Built<IRefreshable>(Page.Overview, Page.Invoices, Page.Quotes))
            page.Refresh();
    }

    /// <summary>Tells the open to-do, calendar, planner and overview pages that something was added from elsewhere.</summary>
    public void RefreshPlanning()
    {
        foreach (var page in Built<IRefreshable>(Page.Calendar, Page.Overview))
            page.Refresh();
    }

    /// <summary>
    /// Claude or ChatGPT changed something, or a sync brought your partner's changes in: the pages already built
    /// that show it read it again. Projects tell their own listeners (sidebar, Home, widgets, the Projects pages);
    /// the rest are refreshed here.
    /// </summary>
    private void ShowAssistantChanges(IReadOnlyList<string> areas)
    {
        var pages = new HashSet<Page>();
        // Settings lists what they changed, also while that page is open.
        foreach (var settings in Built<SettingsViewModel>(Page.Settings))
            settings.AssistantChanges.LoadAssistantChanges();
        foreach (var area in areas)
        {
            // Claude or ChatGPT filed mail: the open Mail pages show the folders as they are now.
            if (area == "mail")
                foreach (var mail in Built<MailViewModel>(Page.Mail))
                    mail.Reload();
            // What Claude or ChatGPT prepared shows on Overview and in Mail's From Claude and ChatGPT.
            if (area == "proposals")
                services.Proposals.ChangedElsewhere();
            if (area == "projects")
            {
                services.Projects.ChangedElsewhere();
                UpdateInboxBadgeAsync().Forget("Counting what's new in Inbox");
            }
            pages.UnionWith(area switch
            {
                "projects" => [Page.Calendar, Page.Overview, Page.MyPages, Page.Inbox],
                "todos" => [Page.Calendar, Page.Overview, Page.Home, Page.Projects, Page.MyPages],
                "clients" => [Page.Clients, Page.Overview, Page.Retainers],
                "documents" => [Page.Quotes, Page.Invoices, Page.Money, Page.Overview, Page.Retainers],
                "contacts" => [Page.Contacts],
                "notes" => [Page.Notes],
                "calendar" => [Page.Calendar, Page.Overview, Page.Home],
                "time" => [Page.Time, Page.Overview],
                "renewals" => [Page.Renewals, Page.Calendar, Page.Overview],
                "proposals" => [Page.Overview],
                _ => [],
            });
        }
        // Settings holds its boxes, so it is only told of settings that came in: what is typed and not saved stays.
        if (areas.Contains("settings"))
            foreach (var settings in Built<SettingsViewModel>(Page.Settings))
                settings.LoadShared();
        // A page with work open (a note being written, a client being edited) is left alone so nothing typed is lost.
        foreach (var page in Built<IRefreshable>([.. pages]).Where(p => p is not IHoldsWork { HoldsWork: true }))
            page.Refresh();
    }

    /// <summary>Brings Xero's customers in as clients and tells the Clients pages that are open.</summary>
    private async Task CheckXeroClientsAsync()
    {
        if (services.WaitsForFirstSync)
            return;
        var news = await services.Work.Run("Bringing clients in from Xero", () => services.XeroClients.RunAsync());
        if (news.Added + news.Filled == 0)
            return;
        foreach (var page in Built<ClientsViewModel>(Page.Clients))
            page.Refresh();
        if (news.Added > 0)
            services.ShowNote?.Invoke("Clients from Xero", news.Summary + ".", () => Selected = this[Page.Clients]);
    }

    /// <summary>Brings in quotes and invoices made in Xero itself and has the pages that show money read again.</summary>
    private async Task CheckXeroDocumentsAsync()
    {
        if (services.WaitsForFirstSync)
            return;
        var news = await services.Work.Run("Bringing in quotes and invoices from Xero", () => services.XeroDocuments.RunAsync());
        if (news.Problem is { } problem)
            Webignite.Data.AppLog.Write(problem);
        if (news.Added + news.Refreshed == 0)
            return;
        RefreshMoneyPages();
        if (news.Added > 0)
            services.ShowNote?.Invoke("From Xero", news.Summary, () => Selected = this[Page.Invoices]);
    }

    private async Task CheckXeroBillsAsync()
    {
        if (await services.Work.Run("Reading bills from Xero", () => services.XeroBills.RunAsync()) is { } problem)
        {
            Webignite.Data.AppLog.Write(problem);
            return;
        }
        foreach (var page in Built<IRefreshable>([Page.Overview, Page.Money]).Where(p => p is not IHoldsWork { HoldsWork: true }))
            page.Refresh();
    }

    /// <summary>The pages that list or count quotes and invoices, read again.</summary>
    internal void RefreshMoneyPages()
    {
        foreach (var page in Built<IRefreshable>([Page.Quotes, Page.Invoices, Page.Overview, Page.Money, Page.Clients])
                     .Where(p => p is not IHoldsWork { HoldsWork: true }))
            page.Refresh();
    }

    /// <summary>Shows a note for each site that went down, came back, or has a certificate about to run out.</summary>
    private async Task CheckSitesAsync()
    {
        AnnounceSites(await services.SiteWatch.RunAsync());
        foreach (var page in Built<SiteCheckViewModel>(Page.SiteCheck))
            page.RefreshWatched();
    }

    private void AnnounceSites(IReadOnlyList<Webignite.Core.Web.UptimeAlert> alerts)
    {
        foreach (var alert in alerts.Take(3))
            services.Notify(alert.Title, alert.Text, () => Selected = this[Page.SiteCheck]);
        if (alerts.Count > 3)
            services.ShowNote?.Invoke($"{alerts.Count - 3} more sites changed", "Open Site check to see them.", () => Selected = this[Page.SiteCheck]);
        if (alerts.Any(a => a.Problem) && WindowIsActive?.Invoke() != true)
            FlashTaskbar?.Invoke();
    }
    private bool checkingMail;
    private bool checkAgain;
    private readonly Module mailModule;
    private readonly Module inboxModule;

    /// <summary>Unread in Inbox, beside it in the Planner sidebar. Worked out off the screen's thread.</summary>
    private async Task UpdateInboxBadgeAsync() => inboxModule.Badge = await Task.Run(services.Inbox.Unread);

    /// <summary>Set by the main window: whether it's the window in front, so a note isn't shown for mail already on screen.</summary>
    public Func<bool>? WindowIsActive { get; set; }

    /// <summary>The page in a window of its own that is in front; null when none is.</summary>
    public Func<Page?>? PageInFront { get; set; }

    /// <summary>Set by the main window: makes the taskbar button flash when new mail comes in while the app is behind.</summary>
    public Action? FlashTaskbar { get; set; }

    /// <summary>Unread mail across all inboxes, shown beside Mail in the sidebar.</summary>
    public void UpdateMailBadge() =>
        mailModule.Badge = services.Store.ListMailAccounts().Sum(a =>
            services.Store.ListMailFolders(a.Id).FirstOrDefault(f => f.Role == Webignite.Core.Mail.FolderRole.Inbox)?.Unread ?? 0);

    private bool watchingMail;

    /// <summary>Running on demo data: the banner across the top says so.</summary>
    public bool IsDemo => services.IsDemo;

    /// <summary>Under the version: whether what is kept here also goes to the sync server.</summary>
    public string DataPlace => services.MaySync ? "Synced, locked before it leaves this PC" : "Data stays on this PC";

    /// <summary>The demo is a copy of Ignis beside the real one, so back to my own data is closing it.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void CloseDemo()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow?.Close();
    }

    /// <summary>
    /// Has the mail server say when mail lands (IMAP IDLE), so it shows within seconds; the check every few minutes
    /// stays. Started by the app itself, not by tests or the screenshot tool, which have no real mail server.
    /// </summary>
    public void WatchMail()
    {
        if (services.IsDemo)
            return;
        watchingMail = true;
        services.MailWatch.NewMail = _ => Avalonia.Threading.Dispatcher.UIThread.Post(() => CheckMailAsync().Forget("Checking mail"));
        services.MailWatch.Keep(services.Store.ListMailAccounts());
    }

    /// <summary>Fetches new mail, updates the unread count and announces mail that just arrived.</summary>
    public async Task CheckMailAsync()
    {
        // The demo's mail is already in the store, and its mailboxes are made up.
        if (services.IsDemo)
            return;
        if (checkingMail)
        {
            // Mail the server says has landed while a check runs is fetched straight after it, not minutes later.
            checkAgain = true;
            return;
        }
        checkingMail = true;
        checkAgain = false;
        Jobs.LastMailCheck = DateTimeOffset.Now;
        try
        {
            // With Mail open its list and status update too; otherwise the check runs on its own.
            using (services.Work.Start("Checking mail"))
            {
                var open = Built<MailViewModel>(Page.Mail).ToList();
                if (open.Count > 0)
                {
                    await open[0].SyncAll();
                    foreach (var other in open.Skip(1))
                        other.Reload();
                }
                else
                {
                    await services.MailCheck.RunAsync();
                }
            }
            var settings = services.Settings.MailCheck;
            var inboxes = new List<(string, IReadOnlyList<Webignite.Core.Mail.MailSummary>)>();
            foreach (var account in services.Store.ListMailAccounts())
            {
                if (services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == Webignite.Core.Mail.FolderRole.Inbox) is { } inbox)
                    inboxes.Add((account.Id, services.Store.ListMailSummaries(account.Id, inbox.Path, 200)));
            }
            UpdateMailBadge();
            // A mailbox added or its password saved since: watched from now on.
            if (watchingMail)
                services.MailWatch.Keep(services.Store.ListMailAccounts());

            var found = Webignite.Core.Mail.NewMail.Find(settings.Announced, inboxes);
            services.Settings.MailCheck = settings with { Announced = found.Announced };
            var active = WindowIsActive?.Invoke() == true;
            // Reading mail already, in this window, on either side, or in a window of its own.
            if (found.Fresh.Count == 0 || (active && (Current.Key == Page.Mail || Beside?.Key == Page.Mail)) || PageInFront?.Invoke() == Page.Mail)
                return;
            if (!active)
                FlashTaskbar?.Invoke();
            if (settings.Notify)
            {
                var (title, text) = Webignite.Core.Mail.NewMail.Note(found.Fresh);
                var first = found.Fresh[0];
                services.Notify(title, text, () => services.Go.Mail(first));
            }
        }
        finally
        {
            checkingMail = false;
            if (checkAgain)
            {
                checkAgain = false;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => CheckMailAsync().Forget("Checking mail"));
            }
        }
    }

    public UpdateViewModel Updates { get; }

    public WorkInProgress Work => services.Work;

    public MainViewModel(AppServices services)
    {
        this.services = services;
        Updates = new(() => new GitHubUpdates(() => services.Settings.EarlyMacVersions));
        WelcomePart = new(services, this);
        WhatsNewPart = new(services);
        // Meetings read from Google, or a change made there, show on the Calendar and Overview at once.
        services.GoogleDiaries.Changed += () => ShowAssistantChanges(["calendar"]);
        // The mail servers knew of an answer, or of mail with someone who looked due: the lists of both are made again.
        services.MailBeyond.Changed += () =>
        {
            foreach (var overview in Built<OverviewViewModel>(Page.Overview))
                overview.Refresh();
            foreach (var mail in Built<MailViewModel>(Page.Mail))
                mail.WaitingChanged();
        };
        DockBarPart = new(services, this);
        MenuPart = new(services, this);
        DrawerPart = new(this, services);
        DrawerPart.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainDrawerPart.ShowsRibbon))
                OnPropertyChanged(nameof(ShowBillingStrip));
        };
        services.CatchUp();
        Updates.BeforeRestart = () =>
        {
            services.ChatGpt.Dispose();
            if (AssistantSetup.CanRunPrograms)
            {
                ChatGptTunnelRunner.StopStrays();
                AssistantSetup.StopConnectors();
            }
        };
        // The walkthrough is a second copy beside the one running: putting an update in place is for the real one.
        Updates.IsOff = services.IsDemo;
        Updates.CheckAsync().Forget("Checking for an update");
        // What the menus behind More and the dock list, in groups that are the ribbon's tabs, in the tabs' order and
        // named as the tabs are; the pages and tools under each are the ones its ribbon shows. Each page is built the
        // first time it is opened, so starting the app builds Overview and nothing else.
        Dictionary<string, AppArea> areas = [];
        NavGroup Tab(AppArea area, string key)
        {
            areas[key] = area;
            return new(key, ToolCatalogue.AreaTitle(area).ToUpperInvariant()) { Icon = ToolCatalogue.AreaIcon(area) };
        }
        object[] nav =
        [
            // Overview first, above the groups: the page the app opens on is no area's, and it stays at the top
            // (Sidebar.First), as it is the first tab across the top and the first on the dock.
            new Module(Page.Overview, "Overview", () => BuildOverview(services), "Overview"),
            Tab(AppArea.Mail, "mail"),
            new Module(Page.Mail, "Mail", () => new MailViewModel(services), "Mail", fullBleed: true),
            new Module(Page.Contacts, "Contacts", () => new ContactsViewModel(services), "Contacts", fullBleed: true),
            Tab(AppArea.Planner, PlannerKey),
            plannerSection,
            new Module(Page.Home, "My day", () => new ProjectsViewModel(services, myDay: true), "Home", fullBleed: true) { InPlanner = true },
            new Module(Page.Inbox, "Inbox", () => new InboxViewModel(services), "Inbox") { InPlanner = true },
            new Module(Page.Projects, "Projects", () => new ProjectsViewModel(services), "Projects", fullBleed: true) { InPlanner = true },
            // A list for each person worked for: one of the personal assistant tools.
            new Module(Page.Lists, "Lists", () => new PersonListsViewModel(services), "Lists") { InPlanner = true, ForPa = true },
            new Module(Page.Calendar, "Calendar", () => new CalendarViewModel(services), "Calendar", fullBleed: true) { InPlanner = true },
            new Module(Page.Briefs, "Briefs", () => new MeetingBriefsViewModel(services), "Briefs") { InPlanner = true },
            new Module(Page.FindTime, "Find a time", () => new FindTimeViewModel(services), "FindTime") { InPlanner = true },
            new Module(Page.Renewals, "Renewals", () => new RenewalsViewModel(services), "Renewals") { InPlanner = true },
            // Tucked away: the work isn't billed by the hour, so Time is off the ribbon, last under More and in search.
            new Module(Page.Time, "Time", () => new TimeViewModel(services), "Time") { InPlanner = true, OffRibbon = true, Feature = Webignite.Core.Layout.Feature.Time },
            new Module(Page.MyPages, "My pages", () => new MyPagesViewModel(services), "Tiles"),
            Tab(AppArea.Business, "accounts"),
            // The pages behind the tabs across the top: everything in an area as tiles. The tabs open them; they
            // aren't on the menus themselves.
            new Module(Page.Business, "Business", () => new AreaViewModel(services, AppArea.Business), "Money") { IsArea = true },
            // Clients and billing is one entry: clients, quotes, invoices, money and what recurs are its tabs, so a
            // client and what they're billed are never in different places. It has no page of its own; opening it
            // opens the tab used last. The five pages are as they were, only not on the menus themselves.
            new Module(Page.Billing, "Clients and billing", () => new TabsOnlyViewModel(), "Clients") { Tabs = BillingTabPages },
            new Module(Page.Clients, "Clients", () => new ClientsViewModel(services), "Clients", fullBleed: true) { Under = Page.Billing },
            new Module(Page.Quotes, "Quotes", () => new DocumentsViewModel(DocumentKind.Quote, services), "Quotes") { Under = Page.Billing },
            new Module(Page.Invoices, "Invoices", () => new DocumentsViewModel(DocumentKind.Invoice, services), "Invoices") { Under = Page.Billing },
            new Module(Page.Money, "Money", () => new MoneyViewModel(services), "Money") { Under = Page.Billing },
            new Module(Page.Retainers, "Recurring", () => new RetainersViewModel(services), "Retainers") { Under = Page.Billing },
            new Module(Page.Studio, "Studio", () => new StudioViewModel(services), "Studio", fullBleed: true),
            Tab(AppArea.Computer, "computer"),
            new Module(Page.Computer, "Computer", () => new AreaViewModel(services, AppArea.Computer), "Folder") { IsArea = true },
            new Module(Page.Files, "Files", () => new FilesViewModel(services, offerSecondPane: true), "Folder", fullBleed: true),
            new Module(Page.Notes, "Notes", () => new NotesViewModel(services), "Notes", fullBleed: true),
            new Module(Page.Pdf, "PDF tools", () => new PdfViewModel(services), "Quotes", fullBleed: true),
            ToolCatalogue.Link(ToolKind.Letters),
            // The small tools live on their area's page; the ones pinned there show here too, under their heading.
            ToolCatalogue.Link(ToolKind.Compare),
            ToolCatalogue.Link(ToolKind.Duplicates),
            ToolCatalogue.Link(ToolKind.Tidy),
            ToolCatalogue.Link(ToolKind.Calculator),
            ToolCatalogue.Link(ToolKind.MoneySums),
            ToolCatalogue.Link(ToolKind.Converter),
            ToolCatalogue.Link(ToolKind.Clock),
            ToolCatalogue.Link(ToolKind.Launcher),
            ToolCatalogue.Link(ToolKind.Passwords),
            ToolCatalogue.Link(ToolKind.Snippets),
            ToolCatalogue.Link(ToolKind.Ruler),
            ToolCatalogue.Link(ToolKind.ScreenText),
            new Module(Page.Markup, "Mark-up", () => new MarkupViewModel(services), "Markup"),
            Tab(AppArea.Tools, "tools"),
            new Module(Page.Tools, "Tools", () => new AreaViewModel(services, AppArea.Tools), "Tools") { IsArea = true },
            ToolCatalogue.Link(ToolKind.Browser),
            new Module(Page.SiteCheck, "Site check", () => BuildSiteCheck(services), "SiteCheck"),
            new Module(Page.Crawler, "Site crawler", () => new CrawlerViewModel(services), "Crawler"),
            ToolCatalogue.Link(ToolKind.PageCapture),
            ToolCatalogue.Link(ToolKind.Domains),
            ToolCatalogue.Link(ToolKind.Dns),
            ToolCatalogue.Link(ToolKind.WebHelpers),
            ToolCatalogue.Link(ToolKind.Qr),
            ToolCatalogue.Link(ToolKind.Images),
            ToolCatalogue.Link(ToolKind.Logos),
            ToolCatalogue.Link(ToolKind.Social),
            ToolCatalogue.Link(ToolKind.Colours),
            new NavGroup("end", ""),
            new Module(Page.Settings, "Settings", () => new SettingsViewModel(services), "Settings", readingWidth: true),
        ];
        nav = [.. nav.Where(item => item is not ToolLink link || ToolCatalogue.IsHere(link.Kind))];
        NavGroup? group = null;
        foreach (var item in nav)
        {
            if (item is NavGroup heading)
                group = heading;
            else if (item is Module module)
                module.Group = group;
        }
        Modules = [.. nav.OfType<Module>()];
        // The page of tiles with everything in an area, for the menus to offer where there are no tabs to open it.
        foreach (var heading in nav.OfType<NavGroup>().Where(g => areas.ContainsKey(g.Key)))
        {
            if (Modules.FirstOrDefault(m => m.IsArea && m.Key == ToolCatalogue.AreaPage(areas[heading.Key])) is not { } everything)
                continue;
            heading.Everything = everything;
            heading.OpenEverythingCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => Selected = everything);
        }
        // The areas' own pages are opened by the tabs only: they are never on the menus, nor among what can be put there.
        // Nor are the pages that are tabs of another (Billing's): their entry is the one on the menus.
        // When the rest moves to the areas' pages, someone who has made pages of their own keeps them on the sidebar,
        // and someone who uses the dock keeps what is on it.
        IReadOnlyList<string> Keep(IReadOnlyList<string> defaults)
        {
            var appearance = services.Settings.Appearance;
            return
            [
                .. services.Settings.MyPages.Count > 0 ? [SidebarViewModel.KeyOf(Page.MyPages)] : Array.Empty<string>(),
                .. appearance.Menu == Webignite.Core.Layout.MenuKind.Dock ? Webignite.Core.Layout.Sidebar.OnDock(Webignite.Core.Layout.DockPages.Moved(appearance.Dock ?? Webignite.Core.Layout.DockPages.Usual), defaults) : [],
            ];
        }
        Sidebar = new SidebarViewModel(services.Settings, [.. nav.Where(item => item is not Module { IsArea: true } and not Module { Under: not null })], ToolCatalogue.OffToStart, Keep) { EditAsked = () => MenuPart.EditMenuCommand.Execute(null) };
        // The personal assistant tools are left off the menus unless switched on, and follow at once when they are.
        // So are the features switched off in Settings, Features, here or on the other PC.
        // Inbox holds what others do on shared projects, so, as on the ribbon, it waits until there is someone to share with.
        sharing = services.MaySync;
        Sidebar.Hides = item => item is Module module && (module.IsOff(services.Settings) || module.Key == Page.Inbox && !sharing);
        Sidebar.Drawn += () =>
        {
            OnPropertyChanged(nameof(SelectedNav));
            OnPropertyChanged(nameof(SelectedIcon));
        };
        services.Settings.PaToolsChanged += () =>
        {
            Sidebar.Refresh();
            DrawerPart.Refresh();
            MenuPart.FillDock();
            LeavePagesOff();
        };
        services.Settings.FeaturesChanged += () =>
        {
            if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                FeaturesChanged();
            else
                Avalonia.Threading.Dispatcher.UIThread.Post(FeaturesChanged);
        };
        // Xero switched on or off, here or on the other PC: pages built already are let go so they're built again
        // with or without Xero's parts, and the one on screen reads again.
        services.Settings.XeroSwitched += () => Avalonia.Threading.Dispatcher.UIThread.Post(XeroSwitched);
        services.Go.IsOnMenusAsked = Sidebar.IsOnMenus;
        services.Go.ShowOnMenusAction = Sidebar.ShowOnMenus;
        AreaTabs = [.. ToolCatalogue.TabOrder.Select(area => new AreaTab(area, a => GoTo(ToolCatalogue.AreaPage(a)), a => OpenInWindow(this[ToolCatalogue.AreaPage(a)]), PeekArea))];
        OverviewTab = new BarTab("Overview", "Overview", () => GoTo(Page.Overview), () => OpenInWindow(this[Page.Overview]));
        BillingTabs = [.. BillingTabPages.Select(page => new PageTab(this[page], module => Selected = module, OpenInWindow))];
        Sidebar.LayoutChanged += MenuPart.MenusChanged;
        services.Go.EditMenuAction = () => MenuPart.EditMenuCommand.Execute(null);
        Open = [.. Modules.Select(m => m.Main)];
        // The app opens on Overview.
        Current = this[Page.Overview].Main;
        Selected = this[Page.Overview];
        mailModule = this[Page.Mail];
        inboxModule = this[Page.Inbox];
        services.Inbox.Changed += () => UpdateInboxBadgeAsync().Forget("Counting what's new in Inbox");
        services.MailCountsChanged = () => { if (mailModule is not null) UpdateMailBadge(); };
        ListProjects();
        services.Projects.Changed += _ => ListProjects();
        ListMyPages();
        services.MyPagesChanged += _ => ListMyPages();
        Jobs = new BackgroundJobs(services)
        {
            CheckMail = CheckMailAsync,
            CheckPayments = () => CheckPaymentsAsync(),
            CheckSites = CheckSitesAsync,
            CheckXeroClients = CheckXeroClientsAsync,
            CheckXeroDocuments = CheckXeroDocumentsAsync,
            CheckXeroBills = CheckXeroBillsAsync,
            SyncProjects = () => services.SyncNowAsync(),
            ChatOpen = () => services.ChatOpen,
            EveryMinute = () =>
            {
                // The chat's status goes by the clock as well as by what arrives: online turns to last seen once the
                // other PC has gone quiet, without waiting for something new to come.
                services.TellPresence();
                ReleaseIdle(PageIdle);
                TasksDrawer?.NewDay();
                Remind(DateTime.Now);
                NagBothTicks(DateTimeOffset.Now);
                // A new version is looked for every hour while Webignite stays open, not only at start.
                if (Updates.CheckDue(DateTimeOffset.Now))
                    Updates.CheckAsync().Forget("Checking for an update");
                // ChatGPT's tunnel, when it's connected, runs while Webignite is open and starts again if it stops.
                if (AssistantSetup.CanRunPrograms)
                    services.ChatGpt.KeepRunning();
            },
            AssistantChanged = ShowAssistantChanges,
        };
        services.AreasChanged = ShowAssistantChanges;
        services.Signal.Changed = () =>
        {
            foreach (var page in Built<IRefreshable>(Page.Overview, Page.Invoices, Page.Quotes))
                page.Refresh();
        };
        Jobs.Start();
        services.AlarmClock.Start();
        if (AssistantSetup.CanRunPrograms && services.Settings.ChatGptTunnel.On)
            services.ChatGpt.KeepRunning();
        WelcomePart.Welcome();
        WhatsNewPart.OfferIfNew();
        UpdateInboxBadgeAsync().Forget("Counting what's new in Inbox");

        // How other pages get here. Each one lands on the right page first, then opens the thing.
        var go = services.Go;
        go.OpenPage = GoTo;
        go.OpenMailAction = summary =>
        {
            Selected = mailModule;
            Mail.OpenMessage(summary);
        };
        go.WriteMailAction = to =>
        {
            Selected = mailModule;
            Mail.WriteTo(to);
        };
        go.ComposeMailAction = (mail, note, afterSent, beforeSend) =>
        {
            Selected = mailModule;
            if (!Mail.Compose(mail, afterSent: afterSent, beforeSend: beforeSend))
                return false;
            if (note is not null && Mail.Composer is { } composer)
            {
                composer.Message = note.Text;
                composer.MessageIsProblem = note.IsProblem;
            }
            return true;
        };
        go.ComposeAsideAction = (mail, source, answering) =>
        {
            if (!Mail.Compose(mail, source, answering, aside: true))
                return false;
            if (!Mail.ComposerOut)
                Selected = mailModule;
            return true;
        };
        go.IsWritingAction = () => Mail.Composer is { HoldsWork: true };
        go.SendWritingAction = () =>
        {
            if (Mail.Composer is not { } composer)
                return false;
            composer.SendCommand.Execute(null);
            return Mail.Composer != composer; // it closes once it is in its undo wait
        };
        go.SendInvoiceAction = async draft =>
        {
            go.Document(draft);
            if (Invoices.Editor is not { } editor || await editor.SendNowAsync() is not { } said)
                return null;
            Selected = this[Page.Retainers];
            return said;
        };
        go.ShowWritingAction = () =>
        {
            Selected = mailModule;
            Mail.ShowWriting();
        };
        go.OpenDocumentAction = stored =>
        {
            var list = stored.Document.Kind == DocumentKind.Quote ? Quotes : Invoices;
            Selected = this[stored.Document.Kind == DocumentKind.Quote ? Page.Quotes : Page.Invoices];
            list.OpenDocument(stored);
        };
        go.OpenClientAction = client =>
        {
            Selected = this[Page.Clients];
            Clients.OpenClient(services.Clients.Get(client.Id) ?? client);
        };
        go.OpenClientInNewTabAction = client =>
            ((ClientsViewModel)OpenInNewTab(this[Page.Clients]).Page).OpenClient(services.Clients.Get(client.Id) ?? client);
        go.OpenClientInNewWindowAction = client =>
        {
            var host = OpenInNewTab(this[Page.Clients]);
            ((ClientsViewModel)host.Page).OpenClient(services.Clients.Get(client.Id) ?? client);
            PopOut(host);
        };
        go.OpenMailInNewTabAction = summary => ((MailViewModel)OpenInNewTab(mailModule).Page).OpenMessage(summary);
        go.OpenMailInNewWindowAction = summary =>
        {
            var host = OpenInNewTab(mailModule);
            ((MailViewModel)host.Page).OpenMessage(summary);
            PopOut(host);
        };
        go.OpenPdfAction = paths =>
        {
            // Opened in a PDF tools tab of its own when one already has work in it.
            var host = LastUsed(this[Page.Pdf]);
            if (host.IsBuilt && host.Page is PdfViewModel { HasPages: true })
                host = OpenInNewTab(this[Page.Pdf]);
            else
                Selected = this[Page.Pdf];
            ((PdfViewModel)host.Page).Open(paths).Forget("Opening PDFs", tell: true);
        };
        go.OpenNoteAction = id =>
        {
            Selected = this[Page.Notes];
            PageOf<NotesViewModel>(Page.Notes).OpenNote(id);
        };
        go.OpenPersonAction = (id, clientId) =>
        {
            Selected = this[Page.Contacts];
            var contacts = PageOf<ContactsViewModel>(Page.Contacts);
            if (id is not null)
                contacts.OpenPerson(id);
            else
                contacts.New(clientId);
        };
        go.OpenProjectTaskAction = id =>
        {
            Selected = this[Page.Projects];
            PageOf<ProjectsViewModel>(Page.Projects).OpenTaskById(id);
        };
        go.SiteCheckAction = address =>
        {
            Selected = this[Page.SiteCheck];
            var check = PageOf<SiteCheckViewModel>(Page.SiteCheck);
            check.Address = address;
            if (check.CheckDomainCommand.CanExecute(null))
                check.CheckDomainCommand.ExecuteAsync(null).Forget("Checking a site from the browser", tell: true);
        };
        go.OpenDiaryAction = day =>
        {
            Selected = this[Page.Calendar];
            PageOf<CalendarViewModel>(Page.Calendar).ShowDiary(day);
        };
        go.OpenBriefAction = id =>
        {
            Selected = this[Page.Briefs];
            PageOf<MeetingBriefsViewModel>(Page.Briefs).ShowMeeting(id);
        };
        go.FindTimeAction = start =>
        {
            Selected = this[Page.FindTime];
            PageOf<FindTimeViewModel>(Page.FindTime).Start(start);
        };
        go.OpenPersonListAction = id =>
        {
            Selected = this[Page.Lists];
            PageOf<PersonListsViewModel>(Page.Lists).Show(id);
        };
        go.OpenCardsAction = () =>
        {
            Selected = this[Page.Money];
            PageOf<MoneyViewModel>(Page.Money).IsCards = true;
        };
        go.MailSearchAction = text =>
        {
            Selected = mailModule;
            Mail.Search = text;
        };
        go.MailGroupAction = keyword =>
        {
            Selected = mailModule;
            Mail.OpenGroup(keyword);
        };
        go.NewDocumentForAction = (client, kind) =>
        {
            Selected = this[Page.Clients];
            Clients.OpenClient(services.Clients.Get(client.Id) ?? client);
            (kind == DocumentKind.Quote ? Clients.Detail?.NewQuoteCommand : Clients.Detail?.NewInvoiceCommand)?.Execute(null);
        };
        go.OpenMoneyMonthAction = month =>
        {
            Selected = this[Page.Money];
            PageOf<MoneyViewModel>(Page.Money).OpenMonth(month);
        };
        go.OpenProjectAction = id =>
        {
            Selected = this[Page.Projects];
            PageOf<ProjectsViewModel>(Page.Projects).OpenProject(id);
        };
        go.OpenProjectMessagesAction = id =>
        {
            Selected = this[Page.Projects];
            var projects = PageOf<ProjectsViewModel>(Page.Projects);
            projects.OpenProject(id);
            projects.MessagesViewCommand.Execute(null);
        };
        go.OpenProjectClientAction = (id, session) =>
        {
            Selected = this[Page.Projects];
            var projects = PageOf<ProjectsViewModel>(Page.Projects);
            projects.OpenProject(id);
            if (projects.ClientPart.Shows)
                projects.ClientViewCommand.Execute(null);
            if (session is not null)
                projects.ClientPart.Sessions.OpenNotes(session);
        };
        go.MyTasksAction = () => Selected = this[Page.Home];
        go.EditToDoAction = id =>
        {
            OpenTasksDrawer();
            TasksDrawer?.EditToDo(id);
        };
        // Create project opens the template gallery, with a blank project as its first choice, as in Asana.
        go.NewProjectAction = () =>
        {
            Selected = this[Page.Projects];
            PageOf<ProjectsViewModel>(Page.Projects).ShowTemplates();
        };
        go.ClientNotesAction = (id, name) =>
        {
            Selected = this[Page.Notes];
            PageOf<NotesViewModel>(Page.Notes).ShowClient(id, name);
        };
        go.ProjectNotesAction = (id, name) =>
        {
            Selected = this[Page.Notes];
            PageOf<NotesViewModel>(Page.Notes).ShowProject(id, name);
        };
        go.SetupGuideAction = () => WelcomePart.StartGuide();
        go.OpenSettingsAction = section =>
        {
            Selected = this[Page.Settings];
            PageOf<SettingsViewModel>(Page.Settings).Open(section);
        };
        go.OpenFolderAction = (path, newTab) =>
        {
            if (newTab)
            {
                ((FilesViewModel)OpenInNewTab(this[Page.Files]).Page).GoTo(path);
                return;
            }
            Selected = this[Page.Files];
            PageOf<FilesViewModel>(Page.Files).GoTo(path);
        };
        go.OpenFolderInNewWindowAction = path =>
        {
            var host = OpenInNewTab(this[Page.Files]);
            ((FilesViewModel)host.Page).GoTo(path);
            PopOut(host);
        };
        go.MarkupPictureAction = path =>
        {
            Selected = this[Page.Markup];
            Markup.Show(new Avalonia.Media.Imaging.Bitmap(path));
        };
        go.ShowFileAction = path =>
        {
            Selected = this[Page.Files];
            PageOf<FilesViewModel>(Page.Files).Reveal(path);
        };
        go.AddToInvoiceAction = (amount, description) =>
        {
            if (Invoices.Editor is { } open && !open.AddAmount(amount, description))
                return "The open invoice is already in Xero, so it can't be changed here. Close it first, then try again.";
            if (Invoices.Editor is null)
            {
                Invoices.NewCommand.Execute(null);
                Invoices.Editor!.AddAmount(amount, description);
            }
            Selected = this[Page.Invoices];
            return null;
        };
        Search = new QuickSearchViewModel(services, OpenHit, page => Modules.FirstOrDefault(m => m.Key == page)?.IsOff(services.Settings) == true);
        // The menu's kind and the dock's pages are part of the look; whichever is picked follows it at once.
        services.Settings.AppearanceChanged += _ => MenuPart.MenuKindChanged();
        MenuPart.FillDock();
        DockBarPart.FillBar();
        // Time switched off on the other PC while this one was closed: a timer left running here is stopped and kept.
        if (!ShowsTime && services.Timer.IsRunning)
            services.Timer.StopAndKeep("");
    }

    /// <summary>Ctrl+Z away from a box: undoes the newest change made anywhere. False when there was nothing.</summary>
    public bool UndoLast() => services.UndoLast();

    /// <summary>
    /// Opens a page. One that was folded into another opens there on its own view: Domains and hosting is a tab
    /// on Recurring, so going to it shows that tab, and going to Retainers shows the other.
    /// </summary>
    public void GoTo(Page page)
    {
        Selected = this[page];
        if (page is Page.Domains or Page.Retainers && Current.Page is RetainersViewModel recurring && recurring.IsListing)
            recurring.IsRenewals = page == Page.Domains;
    }

    /// <summary>
    /// The page to open for a name. An entry that is several pages in one (Billing) has no page of its own, so its
    /// name gives the tab used last.
    /// </summary>
    public Module this[Page page] => Lands(Modules.Single(m => m.Key == NowIn(page)));

    /// <summary>Where opening an entry lands: the page itself, or for one that is several pages in one, the tab used last.</summary>
    public Module Lands(Module entry) => entry.Tabs is null ? entry : Modules.Single(m => m.Key == lastTab[entry.Key]);

    /// <summary>Where a page lives now: one that was folded into another (Week and Diary into Calendar) opens that one, so a tab or layout saved before still works.</summary>
    public static Page NowIn(Page page) => page switch
    {
        Page.Planner => Page.Calendar,
        Page.Diary => Page.Calendar,
        Page.Reports => Page.Money,
        Page.Approvals => Page.Overview,
        Page.Domains => Page.Retainers,
        _ => page,
    };

    private OverviewViewModel BuildOverview(AppServices services)
    {
        var page = new OverviewViewModel(services) { CheckPayments = () => CheckPaymentsAsync(byHand: true) };
        // What waits to be approved shows as a count on Billing, and on its Quotes and Invoices tabs.
        page.Approvals.Counted = (quotes, invoices) =>
        {
            this[Page.Quotes].Badge = quotes;
            this[Page.Invoices].Badge = invoices;
            Modules.First(m => m.Key == Page.Billing).Badge = quotes + invoices;
            foreach (var tab in BillingTabs)
                tab.Title = Webignite.Core.Layout.PageTabs.Title(tab.Module.Title, tab.Module.Badge);
        };
        page.Approvals.Refresh();
        return page;
    }

    private SiteCheckViewModel BuildSiteCheck(AppServices services)
    {
        var page = new SiteCheckViewModel(services) { Announce = AnnounceSites };
        page.RefreshWatched();
        return page;
    }

    /// <summary>
    /// Every open copy of every page: each module's own, plus any opened again alongside it. The tabs show these.
    /// </summary>
    public ObservableCollection<PageHost> Open { get; }

    /// <summary>The page on screen: the copy shown is the one jumps land on.</summary>
    [ObservableProperty]
    public partial PageHost Current { get; set; }

    /// <summary>The copy of a module used last, which is where the sidebar and jumps take you.</summary>
    private PageHost LastUsed(Module module)
    {
        if (Current?.Module == module && Open.Contains(Current) && !IsElsewhere(Current))
            return Current;
        // A page popped out into its own window, or shown beside, stays there; the main side gets its own copy.
        if (Open.Where(h => h.Module == module && !IsElsewhere(h)).MaxBy(h => h.LastSeen) is { } here)
            return here;
        if (!IsElsewhere(module.Main))
            return module.Main;
        var copy = module.NewHost();
        Open.Add(copy);
        return copy;
    }

    /// <summary>A page, built now if it hasn't been: the copy on screen, or the one used last.</summary>
    internal T PageOf<T>(Page key) where T : ViewModelBase => (T)LastUsed(this[key]).Page;

    /// <summary>Every built copy of these pages, for telling open pages something changed.</summary>
    private IEnumerable<T> Built<T>(params Page[] keys) => Open.Where(h => keys.Contains(h.Key) && h.IsBuilt).Select(h => h.Page).OfType<T>();

    /// <summary>Opens another copy of a page alongside the ones already open, and shows it.</summary>
    public PageHost OpenAnother(Page key)
    {
        var host = this[key].NewHost();
        Open.Add(host);
        Current = host;
        return host;
    }

    /// <summary>
    /// Closes an extra copy of a page and frees it. The module's own copy is never closed (only let go when
    /// idle), and a copy with work that would be lost (<see cref="PageHost.ReadyToClose"/>) stays. Returns true when it closed.
    /// </summary>
    public bool Close(PageHost host, bool quietly = false)
    {
        if (host.IsMain || !Open.Contains(host) || !host.ReadyToClose())
            return false;
        var showing = Current == host;
        host.Release(closing: true);
        Open.Remove(host);
        if (Tabs.Contains(host) && !showing)
            Tabs.Remove(host);
        if (showing && !quietly)
            Current = LastUsed(host.Module);
        OnPropertyChanged(nameof(ShowTabs));
        return true;
    }

    /// <summary>Whether a feature is switched on (Settings, Features), for the parts of the window that show it.</summary>
    public bool ShowsTime => services.Settings.Features.Has(Webignite.Core.Layout.Feature.Time);

    /// <summary>
    /// A feature was switched on or off, here or on the other PC: the menus follow, a running timer is stopped and kept
    /// when Time goes off, a page that went off isn't left on screen, and pages built already are built again with or
    /// without its parts, as when Xero is switched.
    /// </summary>
    private void FeaturesChanged()
    {
        if (!ShowsTime && services.Timer.IsRunning)
            services.Timer.StopAndKeep("");
        OnPropertyChanged(nameof(ShowsTime));
        ListProjects();
        Sidebar.Refresh();
        DrawerPart.Refresh();
        MenuPart.FillDock();
        DockBarPart.FillBar();
        LeavePagesOff();
        XeroSwitched();
    }

    // A page just switched off isn't left open, on screen, in a tab, beside or in a window of its own.
    private void LeavePagesOff()
    {
        if (Beside?.Module.IsOff(services.Settings) == true)
            CloseBeside();
        foreach (var window in PoppedOut.Where(h => h.Module.IsOff(services.Settings)).ToList())
            PoppedOutClosed(window);
        if (Selected.IsOff(services.Settings))
            Selected = this[Page.Overview];
        foreach (var tab in Tabs.Where(t => t.Module.IsOff(services.Settings)).ToList())
            CloseTab(tab);
    }

    private void XeroSwitched()
    {
        foreach (var host in Open.Where(h => h != Current && !IsElsewhere(h) && h.IsBuilt).ToList())
            host.Release();
        // What is on screen is read again: the page here, one beside it and the ones in windows of their own.
        foreach (var host in Open.Append(Current).Distinct().Where(h => h.IsBuilt).ToList())
            if (host.Page is IRefreshable page and not IHoldsWork { HoldsWork: true })
                page.Refresh();
    }

    /// <summary>Lets go of pages nobody has looked at for a while, unless they hold open work.</summary>
    public int ReleaseIdle(TimeSpan idle)
    {
        var now = DateTimeOffset.Now;
        return Open.Count(h => h != Current && !IsElsewhere(h) && h.IsBuilt && now - h.LastSeen >= idle && h.Page is not IHoldsWork { WorthKeeping: true } && h.Release());
    }

    public QuickSearchViewModel Search { get; }

    /// <summary>The running time-tracking timer, for the sidebar.</summary>
    public TimerClock Timer => services.Timer;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenTime()
    {
        if (ShowsTime)
            Selected = this[Page.Time];
    }

    private void OpenHit(Webignite.Core.Search.SearchHit hit)
    {
        switch (hit.Kind)
        {
            case Webignite.Core.Search.HitKind.Client:
                services.Go.Client(hit.Client!);
                break;
            case Webignite.Core.Search.HitKind.Quote:
            case Webignite.Core.Search.HitKind.Invoice:
                services.Go.Document(hit.Document!);
                break;
            case Webignite.Core.Search.HitKind.Mail:
                services.Go.Mail(hit.Mail!);
                break;
            case Webignite.Core.Search.HitKind.Todo:
                services.Go.MyTasks();
                break;
            case Webignite.Core.Search.HitKind.Project:
                services.Go.Project(hit.Project!.Id);
                break;
            case Webignite.Core.Search.HitKind.ProjectTask:
                services.Go.ProjectTask(hit.ProjectTask!.Id);
                break;
            case Webignite.Core.Search.HitKind.Person:
                services.Go.Person(hit.Person!.Id);
                break;
            case Webignite.Core.Search.HitKind.Note:
                services.Go.Note(hit.Note!.Id);
                break;
            case Webignite.Core.Search.HitKind.Login:
                services.Go.Client(hit.LoginClient!); // the login is on their page, with its copy buttons
                break;
            case Webignite.Core.Search.HitKind.File when Directory.Exists(hit.FilePath):
                services.Go.Folder(hit.FilePath!);
                break;
            case Webignite.Core.Search.HitKind.File:
                services.Go.ShowFile(hit.FilePath!);
                break;
            case Webignite.Core.Search.HitKind.Page or Webignite.Core.Search.HitKind.Setting when hit.Place is { } place:
                switch (QuickSearchViewModel.PlaceOpens(place))
                {
                    case ({ } page, _, _):
                        services.Go.To(page);
                        break;
                    case (_, { } tool, _):
                        services.Go.Tool(tool);
                        break;
                    case (_, _, { } section):
                        services.Go.Settings(section);
                        break;
                }
                break;
            default:
                break;
        }
    }

    // Each of these builds its page if it isn't built yet, so a jump from elsewhere always lands on it.
    public DocumentsViewModel Quotes => PageOf<DocumentsViewModel>(Page.Quotes);
    public DocumentsViewModel Invoices => PageOf<DocumentsViewModel>(Page.Invoices);
    public OverviewViewModel Overview => PageOf<OverviewViewModel>(Page.Overview);
    public ClientsViewModel Clients => PageOf<ClientsViewModel>(Page.Clients);
    public FilesViewModel Files => PageOf<FilesViewModel>(Page.Files);
    public PdfViewModel Pdf => PageOf<PdfViewModel>(Page.Pdf);
    public NotesViewModel Notes => PageOf<NotesViewModel>(Page.Notes);
    public MailViewModel Mail => PageOf<MailViewModel>(Page.Mail);
    public ApprovalsViewModel Approvals => Overview.Approvals;
    public SiteCheckViewModel SiteCheck => PageOf<SiteCheckViewModel>(Page.SiteCheck);
    public MarkupViewModel Markup => PageOf<MarkupViewModel>(Page.Markup);
    public TimeViewModel Time => PageOf<TimeViewModel>(Page.Time);
    public IReadOnlyList<Module> Modules { get; }

    /// <summary>Messages from your partner not read yet, for the Chat button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChatUnread))]
    public partial int ChatUnread { get; private set; }

    public bool HasChatUnread => ChatUnread > 0;

    public void UpdateChatUnread() => ChatUnread = services.Chat.Unread;

    /// <summary>My partner's chat status, as the dot on the Chat button.</summary>
    [ObservableProperty] public partial Webignite.Core.Chat.PresenceState ChatPartnerShown { get; private set; } = Webignite.Core.Chat.PresenceState.Offline;

    public string ChatPartnerTip => $"Chat with {services.Chat.PartnerName}: {Webignite.Core.Chat.PresenceRules.Word(ChatPartnerShown).ToLowerInvariant()}";

    partial void OnChatPartnerShownChanged(Webignite.Core.Chat.PresenceState value) => OnPropertyChanged(nameof(ChatPartnerTip));

    public void UpdateChatPresence() => ChatPartnerShown = services.Chat.PartnerShown;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenChat() => services.Go.ToggleChat();

    /// <summary>The sync icon on the bar is turning: a sync asked for by hand is under way.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SyncTip))]
    public partial bool IsSyncing { get; private set; }

    public string SyncTip => IsSyncing ? "Syncing…"
        : services.MaySync && services.SyncHeld ? "Syncing is waiting, as a backup was restored. Start it from Settings, Account and sync."
        : services.MaySync ? $"Sync now: send your changes to {services.Chat.PartnerName} and fetch theirs"
        : "Sync now (sign in under Settings, Account and sync first)";

    /// <summary>
    /// The sync icon on the bar: sends what changed here and fetches what your partner sent, now, waiting for a sync
    /// already running rather than skipping, then reads the open pages again and says how it went.
    /// </summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private async Task SyncNow()
    {
        if (IsSyncing)
            return;
        if (!services.MaySync)
        {
            services.ShowNote?.Invoke("Not signed in", "Sign in under Settings, Account and sync to share work with your partner.", () => GoTo(Page.Settings));
            return;
        }
        // After a restore this would undo it, so it is started from Settings, where that is said.
        if (services.SyncHeld)
        {
            services.ShowNote?.Invoke("Syncing is waiting", AppServices.SyncHeldText, () => GoTo(Page.Settings));
            return;
        }
        IsSyncing = true;
        try
        {
            var result = await services.SyncNowAsync(byHand: true);
            // What came in is shown already; this also reads again pages that only show what's on this PC.
            services.ReadAgain(["projects", "todos", "clients", "documents", "contacts"]);
            services.ShowNote?.Invoke(result.Worked && result.Unreadable == 0 ? "Synced" : "Sync didn't finish", result.Summary(), null);
        }
        finally
        {
            IsSyncing = false;
        }
    }

    /// <summary>The Browser, from the bar at the top: it opens in a window of its own, as from the Tools tab.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenBrowser() => services.Go.Tool(ToolKind.Browser);

    /// <summary>The key of the Planner tab's group on the menus; on the dock it is the whole of Planner.</summary>
    public const string PlannerKey = "planner";

    /// <summary>What is on the menus behind More and the dock, and in what order.</summary>
    public SidebarViewModel Sidebar { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedNav), nameof(SelectedIcon))]
    public partial Module Selected { get; set; }

    // Whether there was someone to share with when the menus were last made.
    private bool sharing;

    /// <summary>
    /// What is marked on the side menu's icon strip: the page, or the icon of the group it's in, as a group is one
    /// icon there. In the main list a Planner page is Planner's entry.
    /// </summary>
    public object? SelectedIcon
    {
        get
        {
            var page = OnMenusFor(Selected);
            if (Sidebar.IsPlanner)
                return page;
            var group = page.InPlanner ? plannerSection.Group : page.Group;
            return group is { CanFold: true } && Sidebar.IconPages.Contains(group) ? group : page.InPlanner ? plannerSection : page;
        }
    }

    /// <summary>What the menus mark as on screen, and what picking an entry there opens. Headings can't be picked.</summary>
    public object? SelectedNav
    {
        get => Selected is { InPlanner: true } && !Sidebar.IsPlanner && MenuPart?.IsSidebarMenu == true ? plannerSection
            : (object?)ShownProjectLink() ?? (object?)ShownMyPageLink() ?? OnMenusFor(Selected);
        set
        {
            // A list that doesn't hold the page on screen clears its pick; that's not a choice.
            if (value is null)
                return;
            if (value is Module module)
            {
                // Projects, clicked while a project, My tasks or Templates is open there, goes back to all projects.
                if (module.Key == Page.Projects && Selected == module && Current.Page is ProjectsViewModel { Showing: not null } projects)
                    projects.ShowAll();
                Selected = module;
                return;
            }
            if (value is ProjectLink link)
                OpenProjectLink(link);
            if (value is MyPageLink pageLink)
                OpenMyPageLink(pageLink);
            if (value is MyPageGroupLink pageGroup)
                OpenMyPageGroup(pageGroup);
            // The Planner entry opens My day, unless a Planner page is on screen already; in the side menu it brings
            // up Planner's own list, and the arrow at the top of that goes back to the main one.
            if (value is SectionLink)
            {
                if (!Selected.InPlanner)
                    Selected = this[Page.Home];
                Sidebar.EnterPlanner();
            }
            if (value is SidebarBack)
                Sidebar.LeavePlanner();
            // A tool opens in a window of its own; the page on screen stays picked.
            if (value is ToolLink tool)
                services.Go.Tool(tool.Kind);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Runs when the window is closed: saves open quotes, invoices and the open client, sends a mail still in its
    /// undo wait and saves the mail being written. Returns what couldn't be kept, or null when nothing is lost.
    /// </summary>
    public async Task<string?> PrepareToCloseAsync() => await FinishBeforeCloseAsync(KeepOpenWork());

    /// <summary>
    /// The first half of closing, done at once on this PC: everything typed and not yet saved is kept. Returns what
    /// couldn't be saved and needs the person, or null.
    /// </summary>
    public string? KeepOpenWork()
    {
        // Only built pages can hold anything unsaved, and every open copy of a page is saved.
        foreach (var money in Built<MoneyViewModel>(Page.Money))
            money.SaveTyped();
        foreach (var documents in Built<DocumentsViewModel>(Page.Invoices, Page.Quotes))
            documents.Editor?.Keep();
        foreach (var notes in Built<NotesViewModel>(Page.Notes))
            notes.Keep();
        // My day is the same page under its own key.
        foreach (var projects in Built<ProjectsViewModel>(Page.Projects, Page.Home))
            projects.Keep();
        foreach (var pages in Built<MyPagesViewModel>(Page.MyPages))
            pages.Keep();
        // A note typed into a widget on Overview.
        foreach (var overview in Built<OverviewViewModel>(Page.Overview))
            overview.Board?.Keep();
        foreach (var calendar in Built<CalendarViewModel>(Page.Calendar))
            calendar.Keep();
        // All of it is looked at and said: stopping at the first would leave the rest unsaved, without a word.
        List<string> problems = [];
        void Say(string? problem)
        {
            if (problem is not null)
                problems.Add(problem);
        }
        foreach (var contacts in Built<ContactsViewModel>(Page.Contacts))
        {
            if (!contacts.Keep())
                Say($"{contacts.TabTitle} has something to fix before it can be saved.");
        }
        foreach (var clients in Built<ClientsViewModel>(Page.Clients))
        {
            if (clients.Detail is { } client && !client.Leave())
                Say($"{client.Title} has something to fix before it can be saved.");
        }
        foreach (var recurring in Built<RetainersViewModel>(Page.Retainers, Page.Renewals))
            Say(recurring.Keep());
        foreach (var domains in Built<DomainsViewModel>(Page.Domains))
            Say(domains.Unsaved());
        foreach (var renewals in Built<RenewalsViewModel>(Page.Renewals))
            Say(renewals.Unsaved());
        // These are saved where the person says, so they are asked about, not saved for them.
        foreach (var pdf in Built<PdfViewModel>(Page.Pdf))
            if (pdf.HoldsWork)
                Say($"{pdf.TabTitle ?? "A PDF"} has changes in PDF tools that aren't saved.");
        foreach (var markup in Built<MarkupViewModel>(Page.Markup))
        {
            if (markup.HasUnsavedMarks)
                Say("The picture in Mark-up has notes or drawings that aren't saved.");
            if (markup.HasUnsavedRecording)
                Say("The screen recording in Mark-up isn't saved.");
        }
        foreach (var settings in Built<SettingsViewModel>(Page.Settings))
            Say(settings.Unsaved());
        if (services.CopyQueue.IsWorking)
            Say("Files is still copying or moving files. Closing now stops it part way.");
        if (Built<OverviewViewModel>(Page.Overview).Any(o => o.HasAppointmentTyped))
            Say("The appointment on Overview isn't saved.");
        if (TasksDrawer?.HasTyping == true)
            Say("A task in the tasks drawer isn't saved.");
        services.ChatDraft.Keep();
        if (services.ChatDraft.Files.Count > 0)
            Say(services.ChatDraft.Files.Count == 1 ? "A file added in the chat hasn't been sent." : "Files added in the chat haven't been sent.");
        return problems.Count == 0 ? null : string.Join(" ", problems);
    }

    /// <summary>
    /// The second half of closing, which can take a few seconds and needs nothing on screen: a mail in its undo
    /// wait goes, the mail being written is saved to Drafts, and the last changes go to your partner.
    /// </summary>
    public async Task<string?> FinishBeforeCloseAsync(string? problem)
    {
        problem = await FinishMailAsync() ?? problem;
        // What changed since the last full sync goes to your partner now, waiting a few seconds at most.
        if (problem is null && services.MaySync)
            await Task.WhenAny(services.SyncNowAsync(full: true), Task.Delay(TimeSpan.FromSeconds(5)));
        return problem;
    }

    /// <summary>A mail is waiting to go, on its way or being written.</summary>
    public bool HasMailGoing => Built<MailViewModel>(Page.Mail).Any(m => m.HasMailGoing);

    /// <summary>Sends the mail that waits and saves the one being written. Returns what couldn't be done, or null.</summary>
    public async Task<string?> FinishMailAsync()
    {
        string? problem = null;
        foreach (var mail in Built<MailViewModel>(Page.Mail))
            problem = await mail.SendingPart.PrepareToCloseAsync() ?? problem;
        return problem;
    }

    // The sidebar picks a module; the copy of it used last goes on screen.
    /// <summary>
    /// The tabs across the top of the window: Mail, Planner, Accounts, Computer, Tools. Mail opens Mail and Planner its
    /// Home; the others open their area's page of tiles. The tab of the area the page on screen belongs to is lit.
    /// </summary>
    public IReadOnlyList<AreaTab> AreaTabs { get; private set; } = [];

    /// <summary>Overview, a tab of its own before the areas: it is no area's page.</summary>
    public BarTab OverviewTab { get; private set; } = null!;

    /// <summary>The row of tabs across the top: Overview, then the areas.</summary>
    public IReadOnlyList<BarTab> TopTabs => [OverviewTab, .. AreaTabs];

    /// <summary>
    /// A single click on a tab across the top: its ribbon shows that area's pages and tools, the tab lit, while the
    /// page on screen stays. Picking from the ribbon opens the page; opening any page puts the ribbon back to its area.
    /// </summary>
    public void PeekArea(AppArea area)
    {
        OverviewTab.IsOn = false;
        foreach (var tab in AreaTabs)
            tab.IsOn = tab.Area == area;
        DrawerPart.RibbonFolded = false;
        DrawerPart.Follow(area, Selected?.Key);
    }

    private void ShowArea(Module? on)
    {
        OverviewTab.IsOn = on?.Key == Page.Overview;
        var area = on is null ? null : ToolCatalogue.AreaOf(on.Key, on.InPlanner);
        foreach (var tab in AreaTabs)
            tab.IsOn = tab.Area == area;
        // Overview has no ribbon: the page gets the room. A click on a tab still shows that tab's ribbon over it.
        if (on?.Key == Page.Overview)
            DrawerPart.Clear();
        else
            DrawerPart.Follow(area, on?.Key);
    }

    /// <summary>
    /// The tabs across the top of Billing's pages: Clients, Quotes, Invoices, Money and Recurring, the one on screen lit, with
    /// how many wait to be approved after Quotes and Invoices.
    /// </summary>
    public IReadOnlyList<PageTab> BillingTabs { get; private set; } = [];

    /// <summary>One of Billing's pages is on screen, so its tabs show above it.</summary>
    public bool ShowBillingTabs => Selected?.Under == Page.Billing;

    /// <summary>The billing pages' own row of tabs: not while the ribbon shows them already.</summary>
    public bool ShowBillingStrip => ShowBillingTabs && !(MenuPart.HasTopTabs && DrawerPart.ShowsRibbon);

    private static readonly Page[] BillingTabPages = [Page.Clients, Page.Quotes, Page.Invoices, Page.Money, Page.Retainers];

    // The tab each several-pages-in-one entry was last on, so opening the entry goes back there. Clients to begin with.
    private readonly Dictionary<Page, Page> lastTab = new() { [Page.Billing] = Page.Clients };

    /// <summary>The entry on the menus that stands for a page: the page itself, or the entry it is a tab of (Billing, for Invoices).</summary>
    public Module OnMenusFor(Module module) => module.Under is { } lead ? Modules.First(m => m.Key == lead) : module;

    /// <summary>Whether a menu entry is the one for the page on screen: the page, or the entry the page is a tab of.</summary>
    public bool IsOnScreen(Module entry) => Selected == entry || Selected?.Under == entry.Key;

    partial void OnSelectedChanged(Module value)
    {
        // A feature switched off in Settings stays shut, however it was reached (a link, a note's button).
        if (value.Feature is { } feature && !services.Settings.Features.Has(feature))
        {
            Selected = this[Page.Overview];
            return;
        }
        // An entry that is several pages in one (Billing) has no page of its own: it opens the tab used last.
        if (value.Tabs is not null)
        {
            Selected = Lands(value);
            return;
        }
        if (value.Under is { } lead)
            lastTab[lead] = value.Key;
        foreach (var tab in BillingTabs)
            tab.IsOn = tab.Module == value;
        OnPropertyChanged(nameof(ShowBillingTabs));
        OnPropertyChanged(nameof(ShowBillingStrip));
        ShowArea(value);
        if (Current?.Module != value)
            Current = TabFor(value) ?? LastUsed(value);
        // In the side menu, a Planner page brings Planner's own list up; any other page puts the main one back.
        if (value.InPlanner)
            Sidebar?.EnterPlanner();
        else
            Sidebar?.LeavePlanner();
    }

    partial void OnCurrentChanging(PageHost value)
    {
        leaving = Current;
        if (leaving is not null)
            leaving.LastSeen = DateTimeOffset.Now;
    }

    // These pages show things other pages change, so they look again whenever they're opened.
    partial void OnCurrentChanged(PageHost value)
    {
        KeepInTabs(value);
        // A page opened by a shortcut or a note is what the person wants to see, not the whole menu over it.
        MenuPart.IsMenuOpen = false;
        if (sharing != services.MaySync)
        {
            sharing = services.MaySync;
            Sidebar.Refresh();
        }
        MenuPart.FillDock();
        WatchPlace(value);
        WatchProjects(value);
        WatchMyPages(value);
        leaving = null;
        value.LastSeen = DateTimeOffset.Now;
        if (Selected != value.Module)
            Selected = value.Module;
        services.CatchUp();
        if (mailModule is not null)
            UpdateMailBadge();
        if (value.Page is MailViewModel mail)
        {
            mail.Reload();
            mail.SyncAll().Forget("Checking mail");
        }
        else if (value.Page is IRefreshable page)
            page.Refresh();
        DrawerPart.FollowMail();
    }
}

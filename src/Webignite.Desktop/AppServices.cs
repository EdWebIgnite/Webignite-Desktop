using System.Diagnostics;
using System.Runtime.InteropServices;
using Webignite.Core.Writing;
using Webignite.Core.Backups;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;
using Webignite.Services.Google;
using Webignite.Xero.Auth;

using Webignite.Core.Documents;

namespace Webignite.Desktop;

/// <summary>
/// What the screens share: the local database, the settings, the Xero and mail connections, and the way
/// from one page to another. Rules live in Core; this only holds the pieces together.
/// </summary>
public sealed class AppServices : IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private XeroSession? xero;

    /// <summary>
    /// Services over the demo's own data folder. Secrets and the Xero sign-in are kept in memory only, so nothing
    /// saved on this PC for the real data (mailbox passwords, Xero, the backup password) is ever read.
    /// </summary>
    public static AppServices ForDemo(LocalStore store) =>
        new(store) { IsDemo = true, Secrets = new MemorySecretStore(), TokenStore = new MemoryTokenStore() };

    /// <summary>Running on demo data: nothing connects to anything real, and a banner says so.</summary>
    public bool IsDemo { get; init; }

    public AppServices(LocalStore store)
    {
        Store = store;
        store.SharedChanged += SendSoon;
        Documents = new DocumentService(store);
        Clients = new ClientService(store);
        Contacts = new ContactService(store);
        Contacts.Changed += () => addressBook = null;
        Settings = new AppSettings(store);
        Settings.XeroClientChanged += () => xero = null;
        Payments = new PaymentWatch(store, XeroApiFor);
        XeroClients = new XeroClientWatch(store, () => XeroApi);
        XeroDocuments = new XeroDocumentWatch(store, () => XeroApi, company: () => CompanyBilling.ForOrganisation(Settings.Companies, Settings.Xero.TenantId)?.Id);
        XeroBills = new XeroBillWatch(store, () => XeroApi);
        SiteWatch = new UptimeWatch(store.ListClients, () => Settings.Uptime, s => Settings.Uptime = s);
    }

    /// <summary>Reads payments from Xero every half hour.</summary>
    public PaymentWatch Payments { get; }

    /// <summary>Brings Xero's customers in as clients, on start and every few hours.</summary>
    public XeroClientWatch XeroClients { get; }

    /// <summary>Brings in quotes and invoices made in Xero itself, on start and every few hours.</summary>
    public XeroDocumentWatch XeroDocuments { get; }

    /// <summary>The bills in Xero still to approve or pay, read every few hours.</summary>
    public XeroBillWatch XeroBills { get; }

    /// <summary>Visits watched websites every 15 minutes.</summary>
    public UptimeWatch SiteWatch { get; }

    /// <summary>Domain, certificate and speed checks for the Site check page.</summary>
    public SiteChecker SiteChecker { get; init; } = SiteChecker.Default;

    /// <summary>Walks a website for the Site crawler page.</summary>
    public SiteCrawler Crawler { get; init; } = SiteCrawler.Default;

    /// <summary>
    /// A browser for a web tool's window, or null where there is none (Linux). Each call makes a new
    /// one; the tool that asked disposes it when its window closes. Nothing of it exists until a tool asks.
    /// </summary>
    public Func<Web.IWebEngine?> NewBrowser { get; init; } = () =>
        OperatingSystem.IsWindows() ? new Web.WebView2Engine(Path.Combine(Webignite.Data.DataPaths.Root(), "browser"))
        : OperatingSystem.IsMacOS() ? new Web.MacWebEngine() : null;

    /// <summary>
    /// A browser nobody sees, for reading pages that scripts build, or null where there is none. Each call makes
    /// a new one; whoever asked disposes it when the job is done. It has a folder of its own, apart from the Browser's,
    /// so a site is read as a visitor sees it and never with somebody's sign-in.
    /// </summary>
    public Func<Web.IPageReader?> NewPageReader { get; init; } = () =>
        OperatingSystem.IsWindows() ? new Web.WebView2Reader(Path.Combine(Webignite.Data.DataPaths.Root(), "browser-reader")) : null;

    /// <summary>DNS lookups for the DNS records tool.</summary>
    public DnsClient Dns { get; init; } = DnsClient.Default;

    public LocalStore Store { get; }

    /// <summary>Everything the person has set up, by area.</summary>
    public AppSettings Settings { get; }

    /// <summary>Opens pages, clients, documents and mail from anywhere. Wired by the main window.</summary>
    /// <summary>Quotes and invoices: pages read and change them here, never on the store directly.</summary>
    public DocumentService Documents { get; }

    /// <summary>Clients: pages read and change them here, never on the store directly.</summary>
    public ClientService Clients { get; }

    /// <summary>People in Contacts, linked to clients; what pages read and change them through.</summary>
    public ContactService Contacts { get; }

    /// <summary>Projects, headings and tasks, stamped with who changed them (<see cref="Me"/>) and when.</summary>
    public ProjectService Projects => projects ??= WithUndo(new ProjectService(Store, () => Me().Id));

    private const string HalfTypedName = "half-typed";
    private Webignite.Core.Projects.HalfTyped? halfTyped;

    /// <summary>Words left in a box on a project or task, not sent or added yet (<see cref="Webignite.Core.Projects.HalfTyped"/>).</summary>
    public string HalfTyped(string box) => (halfTyped ??= Store.GetSetting<Webignite.Core.Projects.HalfTyped>(HalfTypedName) ?? new())[box];

    /// <summary>What a box holds now; written down by <see cref="KeepHalfTyped"/>, not at each letter.</summary>
    public void SetHalfTyped(string box, string text)
    {
        _ = HalfTyped(box); // read first
        var next = halfTyped!.With(box, text);
        halfTypedChanged |= !ReferenceEquals(next, halfTyped);
        halfTyped = next;
    }

    private bool halfTypedChanged;

    public void KeepHalfTyped()
    {
        if (!halfTypedChanged)
            return;
        halfTypedChanged = false;
        Store.SetSetting(HalfTypedName, halfTyped!);
    }

    // A task ticked off, dated, given to someone or moved can be undone, from the note or with Ctrl+Z.
    private ProjectService WithUndo(ProjectService service)
    {
        // What changes here goes to your partner in moments, not at the next 15-minute sync.
        service.Changed += _ => SendSoon();
        service.Given += CheckGivenReaches;
        service.Undoable += (before, after) =>
        {
            OfferUndo(
                Webignite.Core.Projects.TaskUndo.Describe(before, after, DateOnly.FromDateTime(DateTime.Today), id => Team().NameOf(id)),
                () => service.UndoChange(before, after));
            FeedbackMail.OfferAfter(this, before, after);
        };
        return service;
    }

    /// <summary>Signing in to the Webignite sync server; made the first time Settings, Account and sync needs it.</summary>
    public AccountClient Account => account ??= new AccountClient(Store, Secrets);
    private AccountClient? account;
    private ChatGptTunnelRunner? chatGpt;
    private ChatService? chat;

    /// <summary>Chat between the two of you; messages go with the sync.</summary>
    public ChatService Chat => chat ??= new ChatService(Store) { LastActive = IdleClock.LastActive, AppVersion = AppVersion(), ServerAhead = () => account?.ServerAhead ?? TimeSpan.Zero };

    /// <summary>What is being written in the chat, kept while its window is closed.</summary>
    public ChatDraft ChatDraft => chatDraft ??= new ChatDraft(Store);
    private ChatDraft? chatDraft;

    // "0.2.384" from the version the release was built with; a test build says none.
    private static string? AppVersion() =>
        typeof(AppServices).Assembly.GetName().Version is { } v && (v.Major > 0 || v.Minor > 0) ? $"{v.Major}.{v.Minor}.{v.Build}" : null;

    /// <summary>The chat was read on this PC, so the sidebar's unread count can be updated.</summary>
    public Action? ChatRead { get; set; }

    /// <summary>A sync brought changes, perhaps new messages: the open chat and the unread count are brought up to date.</summary>
    public Action? ChatArrived { get; set; }

    /// <summary>OpenAI's tunnel, run in the background so ChatGPT can reach the connector on this PC.</summary>
    public ChatGptTunnelRunner ChatGpt => chatGpt ??= new ChatGptTunnelRunner(Settings, Secrets);
    private ProjectService? projects;

    /// <summary>Bringing in a bank statement and recording what was confirmed.</summary>
    public BankImport Bank => bank ??= new BankImport(Store, Documents);
    private BankImport? bank;

    /// <summary>Receipts kept with expenses, in the receipts folder on this PC.</summary>
    public ReceiptFiles Receipts => receipts ??= new ReceiptFiles();
    private ReceiptFiles? receipts;

    /// <summary>Inbox: what your partner did on tasks you follow, mentions and likes.</summary>
    public InboxService Inbox => inbox ??= new InboxService(Store, () => Me().Id, Team);
    private InboxService? inbox;

    /// <summary>Shared projects going to and from the workspace on the sync server.</summary>
    public SyncService Sync => sync ??= new SyncService(Store, Account)
    {
        MyPresence = () => Chat.Mine(),
        PresenceArrived = p => Chat.TakeIn(p),
        AttachmentsFolder = Projects.AttachmentsFolder,
        MailPassword = a => Secrets.Read(MailService.SecretName(a)),
    };
    private SyncService? sync;

    /// <summary>Quote, invoice and credit note numbers from the sync server while signed in, so every PC counts in one list.</summary>
    public NumberGiver Numbers => numbers ??= new NumberGiver(Store, () => Account, () => MaySync);
    private NumberGiver? numbers;

    /// <summary>Asks for a document's number (list, company, the next one here, document id); tests answer it themselves.</summary>
    internal Func<string, string?, string, string, Task<GivenNumber>> AskNumber
    {
        get => askNumber ??= (list, companyId, next, id) => Numbers.AskAsync(list, companyId, next, id);
        set => askNumber = value;
    }
    private Func<string, string?, string, string, Task<GivenNumber>>? askNumber;

    /// <summary>Quotes and invoices made final here with no signal: numbered and mailed once the sync server can be reached.</summary>
    public SignalQueue Signal => signal ??= new SignalQueue(this);
    private SignalQueue? signal;

    /// <summary>Old chat and task files cleared by the workspace's owner, off the sync server and every PC.</summary>
    public FileClearer Clearing => clearing ??= new FileClearer(Store, () => Account, Projects.AttachmentsFolder,
        Path.Combine(Webignite.Data.DataPaths.Root(), "chat-files"), TimeProvider.System);
    private FileClearer? clearing;

    /// <summary>Signed in to a sync server on this PC; looked at without making the account client when there's none set up.</summary>
    public bool MaySync => !IsDemo && (account is not null || Store.GetSetting<AccountSettings>("account") is { ServerAddress.Length: > 0 }) && Account.IsSignedIn;

    /// <summary>
    /// A backup was restored here while signed in to sync, so syncing waits for the person: the server still has
    /// everything changed since the backup, and would bring it all straight back. Sync now in Settings lets it go.
    /// </summary>
    public bool SyncHeld
    {
        get => syncHeld ??= Store.GetSetting<bool?>("sync-held") == true;
        set => Store.SetSetting("sync-held", syncHeld = value);
    }

    private bool? syncHeld;

    /// <summary>What the person is told while syncing waits.</summary>
    public const string SyncHeldText = "A backup was restored, so syncing is waiting. Sync now brings back everything changed since the backup, "
        + "also what you wanted undone, so copy out what you need first. Signing out instead keeps this PC as the backup has it.";

    /// <summary>Set by the main window: tells the pages that are open which parts changed, e.g. projects after a sync.</summary>
    public Action<IReadOnlyList<string>>? AreasChanged { get; set; }

    /// <summary>
    /// Syncs shared projects now, off the screen's thread, and has the open pages read again when something came in.
    /// Problems are logged; the result says what happened for whoever asked.
    /// </summary>
    /// <summary>
    /// Signed in but not synced yet on this PC: Xero's clients, quotes and invoices wait to come in until the other
    /// PC's copies have, so the same one from Xero isn't kept twice.
    /// </summary>
    public bool WaitsForFirstSync => Account.IsSignedIn && Sync.State.LastSynced is null;

    /// <summary>
    /// Syncs now. Chat and your status go every time; everything else goes when a full sync is due (every 15
    /// minutes), asked for, or by hand (Sync now), when the licence is fetched again too, so a change to the plan shows at once.
    /// </summary>
    public async Task<SyncResult> SyncNowAsync(bool byHand = false, bool full = false)
    {
        if (SyncHeld)
        {
            if (!byHand)
                return new SyncResult(Skipped: true);
            SyncHeld = false;
        }
        var result = await SyncOnceAsync(byHand, full);
        // Asked for by hand, on closing or after a change here: a sync already running (the chat's, every few seconds
        // while you're at the PC, which only carries chat) is waited for and this one runs after it, rather than being
        // skipped and leaving your tasks unsent.
        for (var tries = 0; (byHand || full) && result.Skipped && tries < 60 && MaySync && !disposed; tries++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500));
            result = await SyncOnceAsync(byHand, full);
        }
        return result;
    }

    private async Task<SyncResult> SyncOnceAsync(bool byHand, bool full)
    {
        var xeroApp = Settings.Xero.ClientId;
        var usedXero = Settings.UsesXero;
        var features = Settings.Features;
        var quick = !byHand && !full && !Webignite.Core.Sync.SyncTiming.FullDue(lastFullSync, DateTimeOffset.UtcNow);
        var result = await Task.Run(() => Sync.SyncAsync(quick));
        if (!quick && result.Worked)
        {
            lastFullSync = DateTimeOffset.UtcNow;
            // When Ignis was last used here, every 15 minutes with the full sync, for the workspace owner. A server from
            // before this answers 404, which changes nothing.
            var lastUsed = AppUse.LastUsed;
            await Task.Run(() => Account.SendActivityAsync(lastUsed));
        }
        // The Xero app can arrive from the other PC: a sign-in for another app is started afresh.
        if (Settings.Xero.ClientId != xeroApp)
            xero = null;
        // Xero switched on or off on the other PC: its parts show or hide here too, and anything open in Xero is taken over.
        if (Settings.UsesXero != usedXero)
        {
            if (!Settings.UsesXero)
                TakeOverFromXero();
            Settings.SayXeroSwitched();
        }
        // A feature switched on or off on the other PC: it shows or hides here too.
        if (!Settings.Features.Equals(features))
            Settings.SayFeaturesChanged();
        // The licence is fetched again twice a day while signed in, and at once from Sync now, so a renewal, a lapse or a
        // change of plan reaches this PC.
        if (!result.Skipped && result.Problem is null)
            await Task.Run(() => Account.RefreshLicenceAsync(byHand ? TimeSpan.Zero : TimeSpan.FromHours(12), DateTimeOffset.UtcNow));
        // The owner cleared old files: this PC takes its own copies off too, before the pages read again.
        if (result.Kinds.Contains(Webignite.Core.Sync.SyncKinds.Setting) && await Task.Run(Clearing.ApplyHere))
            TakeIn(["chat", "projects"]);
        // Another currency picked on the other PC: every page that shows money reads again in it.
        if (TakeCurrency())
            TakeIn(["documents", "clients", "renewals", "time"]);
        if (result.Changed > 0)
        {
            // Only the pages that show what came in read again; one chat message doesn't refresh Invoices.
            TakeIn(Webignite.Core.Sync.SyncKinds.Areas(result.Kinds));
            ChatArrived?.Invoke();
            AnnounceChat(await Task.Run(Chat.NewlyArrived));
            AnnounceInbox(await Task.Run(Inbox.NewlyArrived));
        }
        if (!result.Skipped && (phoneWaits || result.Kinds.Contains(Webignite.Core.Sync.SyncKinds.PhoneChanges)))
            DoPhoneChangesAsync().Forget("Doing what was changed on the phone");
        if (!result.Skipped)
            TellPresence();
        // Logged once when it starts going wrong, not every minute while the internet is down.
        if (result.Problem != lastSyncProblem && result.Problem is { } problem)
            Webignite.Data.AppLog.Write($"Syncing shared projects: {problem}");
        if (!result.Skipped)
        {
            lastSyncProblem = result.Problem;
            NoteSyncTrouble(Webignite.Core.Sync.SyncTroubles.After(syncTrouble, result.Problem, DateTimeOffset.UtcNow));
        }
        return result;
    }

    // Looked at after the first sync too, for what came in just before Ignis was closed.
    private bool phoneWaits = true;
    private bool doingPhoneChanges;

    /// <summary>
    /// Does what my phone changed to my tasks and calendar and asked of Xero (<see cref="PhoneChangesTaker"/>), then sends
    /// the answers and the new lists back. What Google or Xero can't be reached for is tried again after the next sync.
    /// </summary>
    internal async Task DoPhoneChangesAsync()
    {
        if (doingPhoneChanges || disposed)
            return;
        doingPhoneChanges = true;
        phoneWaits = false;
        try
        {
            // Once more for what a sync brought while the last ones were being done: nothing else would look at those.
            for (var round = 0; round < 5 && !disposed && await DoPhoneChangesOnceAsync(); round++)
            {
            }
        }
        finally
        {
            doingPhoneChanges = false;
            // Whatever is left, for whatever reason, is looked at again after the next sync.
            if (!disposed)
                phoneWaits = new PhoneInbox(Store).ToDo().Count > 0;
        }
    }

    // True when more came in meanwhile and nothing is waiting for Google or Xero.
    private async Task<bool> DoPhoneChangesOnceAsync()
    {
        var done = await new PhoneChangesTaker(Store, new ProjectService(Store, () => Me().Id, null, Projects.AttachmentsFolder), GoogleDiaries, new PhoneXero(this)).ApplyAsync();
        if (done.Tasks)
        {
            Projects.ChangedElsewhere();
            TaskMoving.TodosChanged(this);
        }
        if (done.Calendar)
        {
            GoogleDiaries.ChangedFromPhone();
            AreasChanged?.Invoke(["calendar"]);
        }
        if (done.Documents)
            AreasChanged?.Invoke(["documents", "clients"]);
        // The answers go even when nothing changed here, or the phone would keep waiting for them.
        if (!done.Waiting && new PhoneInbox(Store).Answers().Count > 0)
            SendSoon();
        return !done.Waiting && new PhoneInbox(Store).ToDo().Count > 0;
    }

    /// <summary>Shows amounts in the currency as saved now. True when that is another one than before.</summary>
    internal bool TakeCurrency()
    {
        var before = Webignite.Core.Documents.Money.Currency;
        Webignite.Core.Documents.Money.Currency = Settings.Documents.Currency;
        return Webignite.Core.Documents.Money.Currency != before;
    }

    private string? lastSyncProblem;

    // What came in from the partner, shown on the pages. The pages' reading again raises the same "projects changed"
    // as a change made here, so while it runs nothing is sent back: only what's changed on this PC goes.
    private bool takingIn;

    /// <summary>The pages showing these areas read again, as after a sync, without that counting as a change made here.</summary>
    public void ReadAgain(IReadOnlyList<string> areas) => TakeIn(areas);

    private void TakeIn(IReadOnlyList<string> areas)
    {
        takingIn = true;
        try
        {
            AreasChanged?.Invoke(areas);
        }
        finally
        {
            takingIn = false;
        }
    }

    private CancellationTokenSource? sendSoon;
    private readonly Lock sendSoonLock = new();
    private bool disposed;

    /// <summary>
    /// A task, project, quote, invoice, client or anything else shared changed here: it goes to your partner in a few seconds (<see cref="Webignite.Core.Sync.SyncTiming.SendAfter"/>),
    /// and whatever they sent comes in at the same time, rather than waiting for the 15-minute sync. Changes close
    /// together go as one.
    /// </summary>
    public void SendSoon()
    {
        if (takingIn || disposed || !MaySync)
            return;
        CancellationToken wait;
        // Changes can come from more than one thread (a page, a background check), so one wait is swapped at a time.
        lock (sendSoonLock)
        {
            sendSoon?.Cancel();
            sendSoon?.Dispose();
            sendSoon = new CancellationTokenSource();
            wait = sendSoon.Token;
        }
        SendAfterWait(wait).Forget("Sending a change to your partner");
    }

    private async Task SendAfterWait(CancellationToken cancel)
    {
        try
        {
            await Task.Delay(Webignite.Core.Sync.SyncTiming.SendAfter, cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        // A sync already running may have started before the change: this one goes straight after it.
        if (!disposed)
            await SyncNowAsync(full: true);
    }

    /// <summary>
    /// A task was just given to your partner in a project that isn't shared, so it would never reach them: a note asks
    /// whether to share the project, and only a click shares it.
    /// </summary>
    private void CheckGivenReaches(Webignite.Core.Projects.ProjectTask task)
    {
        if (!MaySync || Team().Partner is not { } partner || Projects.Get(task.ProjectId) is not { } project
            || !Webignite.Core.Projects.ProjectRules.GivenButNotShared(project, task, partner.Id))
            return;
        // Asked once per project while the app is open: a template or a pasted list giving them ten tasks is one question.
        lock (askedToShare)
            if (!askedToShare.Add(project.Id))
                return;
        void Ask() => ShowNote?.Invoke($"{partner.Name} won't get this yet",
            $"{project.Name} is only on your PC. Click to share it with {partner.Name}, so {task.Title} reaches them.",
            () => ShareProject(project.Id));
        // Notes show on the screen's thread; a task can be given from a background job too.
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
            Ask();
        else
            Avalonia.Threading.Dispatcher.UIThread.Post(Ask);
    }

    private readonly HashSet<string> askedToShare = [];

    /// <summary>Shares a project with your partner, with Undo, and sends it straight away.</summary>
    public void ShareProject(string projectId)
    {
        if (Projects.Change(projectId, p => p with { Shared = true }).Saved is not { } shared)
            return;
        // Undone and given again later: asked again then.
        lock (askedToShare)
            askedToShare.Remove(projectId);
        var partner = Team().Partner?.Name ?? "your partner";
        OfferUndo($"Shared {shared.Name} with {partner}", () => Projects.Change(projectId, p => p with { Shared = false }));
    }

    /// <summary>The last sync didn't get through to the server; the chat then waits for the minute's sync instead of trying every few seconds.</summary>
    public bool SyncInTrouble => lastSyncProblem is not null;

    private Webignite.Core.Sync.SyncTrouble? syncTrouble;
    private bool syncTroubleSaid;

    /// <summary>
    /// Sync isn't working on this PC, and has not for long enough to say so: what is wrong and since when. Also a PC
    /// that synced before and is now signed out, which tries nothing and so has no failed sync to go by. Null while
    /// all is well. The chat window and Overview show it, as otherwise nothing on this PC looks wrong.
    /// </summary>
    public Webignite.Core.Sync.SyncTrouble? SyncTrouble
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            if (!Account.IsSignedIn && Sync.State.LastSynced is { } last)
                return new Webignite.Core.Sync.SyncTrouble(Webignite.Core.Sync.SyncTroubles.SignedOut, last);
            return Webignite.Core.Sync.SyncTroubles.IsWorthSaying(syncTrouble, now) ? syncTrouble : null;
        }
    }

    /// <summary>The trouble in one line for the person, or null while all is well.</summary>
    public string? SyncTroubleLine => SyncTrouble is { } trouble
        ? Webignite.Core.Sync.SyncTroubles.Line(trouble, TimeZoneInfo.Local, System.Globalization.CultureInfo.CurrentCulture) : null;

    // Kept as it goes on, said once when it has lasted (a note that opens Account and sync), and cleared when a sync gets through.
    private void NoteSyncTrouble(Webignite.Core.Sync.SyncTrouble? now)
    {
        var was = SyncTrouble;
        syncTrouble = now;
        if (now is null)
            syncTroubleSaid = false;
        var said = SyncTrouble;
        if (said is not null && !syncTroubleSaid)
        {
            syncTroubleSaid = true;
            Notify("Sync has stopped on this PC", said.Problem + " Click to open Account and sync.", () => Go.Settings("account"));
        }
        // Overview's Needs you says it too, and stops saying it when a sync gets through.
        if (was != said)
            RepliesChanged?.Invoke();
    }
    private DateTimeOffset? lastFullSync;

    /// <summary>
    /// New messages from the partner, for the main window to show as a pop-up in the corner of the screen with a
    /// sound; when it isn't set (tests), a note each instead.
    /// </summary>
    public Action<IReadOnlyList<Webignite.Core.Chat.ChatMessage>>? ChatPopUp { get; set; }

    /// <summary>The chat window is open: chat is looked for every few seconds rather than every minute.</summary>
    public bool ChatOpen { get; set; }

    /// <summary>
    /// Sends a chat message (or status) now. When a sync is already running it waits for it to finish and goes
    /// straight after, rather than until the next one.
    /// </summary>
    public async Task SendChatNowAsync()
    {
        for (var tries = 0; tries < 40 && MaySync && !SyncHeld; tries++)
        {
            if (!(await SyncNowAsync()).Skipped)
                return;
            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }
    }

    /// <summary>Mail was read or marked unread on the Mail page: the sidebar's count is read again at once.</summary>
    public Action? MailCountsChanged { get; set; }

    /// <summary>Mail was marked, moved, deleted or filed on a page (the one given): the other lists of mail read theirs again.</summary>
    public event Action<ViewModels.MailViewModel>? MailChanged;

    internal void SayMailChanged(ViewModels.MailViewModel by) => MailChanged?.Invoke(by);

    /// <summary>After each sync, as the partner's status may have changed (or gone Offline).</summary>
    public event Action? PresenceChanged;

    public void TellPresence() => PresenceChanged?.Invoke();

    // A note for each new message from the partner (the newest two, then a count), opening the chat when clicked.
    private void AnnounceChat(IReadOnlyList<Webignite.Core.Chat.ChatMessage> fresh)
    {
        if (fresh.Count == 0)
            return;
        if (ChatPopUp is { } popUp)
        {
            popUp(fresh);
            return;
        }
        foreach (var message in fresh.TakeLast(2))
            Notify($"Message from {Chat.NameOf(message.From)}", Webignite.Core.Chat.ChatRules.Preview(message), () => Go.Chat());
        if (fresh.Count > 2)
            ShowNote?.Invoke($"{fresh.Count - 2} more messages", "Open the chat to see them.", () => Go.Chat());
    }

    // A note for each new thing in Inbox (two at most, then one saying how many more), opening the task.
    private void AnnounceInbox(IReadOnlyList<Webignite.Core.Projects.InboxItem> fresh)
    {
        foreach (var item in fresh.Take(2))
            Notify(Webignite.Core.Projects.InboxRules.Headline(item), item.Snippet,
                () =>
                {
                    if (item.MessageId is not null)
                        Go.ProjectMessages(item.ProjectId);
                    else if (item.Kind == Webignite.Core.Projects.InboxKind.Added)
                        Go.Project(item.ProjectId);
                    else
                        Go.ProjectTask(item.TaskId);
                });
        if (fresh.Count > 2)
            ShowNote?.Invoke($"{fresh.Count - 2} more in Inbox", "Open Inbox in Planner to see them.", () => Go.To(Page.Inbox));
    }

    /// <summary>
    /// You and your partner, made the first time they're needed: "Me" and "Partner" until named in Settings, or
    /// named from the workspace's emails once signed in (<see cref="Webignite.Core.Projects.PeopleRules.Named"/>).
    /// Ids stay the same, so names can change; the one exception is the partner's PC taking on the workspace
    /// owner's ids the first time it syncs.
    /// </summary>
    public Webignite.Core.Projects.TeamSettings Team()
    {
        var team = Settings.Team;
        var made = team.Me is not null && team.Partner is not null ? team : Webignite.Core.Projects.ProjectRules.Ensure(team, null);
        if (account?.Account is { } signedIn)
            made = Webignite.Core.Projects.PeopleRules.Named(made, signedIn.Email, signedIn.Workspace.Members.Select(m => m.Email));
        if (!ReferenceEquals(made, team))
            Settings.Team = made;
        return made;
    }

    /// <summary>The person using this PC, for "who changed it".</summary>
    public Webignite.Core.Projects.Teammate Me() => Team().Me!;

    /// <summary>Notebooks and notes: the Notes page, the client page and the quick note change them here.</summary>
    public NoteService Notes => notes ??= new NoteService(Store);
    private NoteService? notes;

    public Navigator Go { get; } = new();

    private MailDrafts? drafts;

    /// <summary>Prepares mail for the person to send: invoices, reminders, statements, onboarding and mark-ups.</summary>
    public MailDrafts Drafts => drafts ??= new MailDrafts(this);

    /// <summary>Background jobs, shown with a spinner in the sidebar.</summary>
    public WorkInProgress Work { get; } = new();

    /// <summary>The sweep: what needs doing, checked at the times chosen and told in notes (<see cref="SweepWatch"/>).</summary>
    public SweepWatch Sweep => sweep ??= new SweepWatch(this);
    private SweepWatch? sweep;

    /// <summary>The morning sweep: once a day it sorts the inboxes, finds mail gone quiet, checks the diaries and matches receipts (<see cref="MorningSweeper"/>).</summary>
    public MorningSweeper MorningSweep => morningSweep ??= new MorningSweeper(this);
    private MorningSweeper? morningSweep;

    /// <summary>The Friday reconcile: once a week it goes over the card spends, receipts, budgets and money in (<see cref="FridayReconciler"/>).</summary>
    public FridayReconciler FridayReconcile => fridayReconcile ??= new FridayReconciler(this);
    private FridayReconciler? fridayReconcile;

    /// <summary>The month-end: once a month each company's pack, what is still missing and the accountant's mail (<see cref="MonthEndRunner"/>).</summary>
    public MonthEndRunner MonthEnd => monthEnd ??= new MonthEndRunner(this);
    private MonthEndRunner? monthEnd;

    /// <summary>Set by the main window: shows a note in the corner. The action runs when the note is clicked.</summary>
    public Action<string, string, Action?>? ShowNote { get; set; }

    /// <summary>Set by the main window: shows a mail being written in a window of its own. False when it stays in the Mail page (switched off, or no window to show it).</summary>
    public Func<ViewModels.ComposeViewModel, bool>? ShowComposer { get; set; }

    /// <summary>Set by the main window: closes the window a mail was being written in.</summary>
    public Action<ViewModels.ComposeViewModel>? HideComposer { get; set; }

    /// <summary>Set by the main window: brings the window a mail is being written in to the front. False when it has none.</summary>
    public Func<ViewModels.ComposeViewModel, bool>? BringComposerForward { get; set; }

    /// <summary>Set by the main window on Windows: shows one of Windows' own notifications. The action runs when it is clicked, after the window is brought forward.</summary>
    public Action<string, string, Action?>? ShowWindowsNote { get; set; }

    /// <summary>Set by the main window: whether it is in front and not minimised.</summary>
    public Func<bool>? IsInFront { get; set; }

    /// <summary>
    /// A note for something that happened while the person may be elsewhere: a reminder, new mail, a chat message,
    /// a site down, a payment. It shows in the corner as any note does, and as a Windows notification too when
    /// Webignite is behind other windows and that is switched on (Settings, Reminders).
    /// </summary>
    public void Notify(string title, string text, Action? onClick)
    {
        ShowNote?.Invoke(title, text, onClick);
        NotifyWindows(title, text, onClick);
    }

    /// <summary>A Windows notification only, when Ignis is behind other windows and they're switched on: for what shows in Ignis its own way.</summary>
    public void NotifyWindows(string title, string text, Action? onClick)
    {
        if (ShowWindowsNote is { } windows && IsInFront?.Invoke() != true && Settings.Reminders.Windows)
            windows(title, text, onClick);
    }

    /// <summary>After something is removed: a note that puts it back when clicked.</summary>
    /// <summary>
    /// Waves a mail off as needing no reply, from Needs you or the mail's right-click: it and older mail from that
    /// person stop waiting until they write again. Offers Undo, which also runs <paramref name="alsoUndo"/> when given
    /// (Needs a decision puts the mail back in its group). <see cref="RepliesChanged"/> tells Overview.
    /// </summary>
    public void NoReplyNeeded(Webignite.Core.Mail.MailSummary mail, Action? alsoUndo = null)
    {
        var before = Settings.NoReplyNeeded;
        Settings.NoReplyNeeded = Webignite.Core.Overview.MorningSummary.NoReply(before, mail, DateOnly.FromDateTime(DateTime.Today));
        RepliesChanged?.Invoke();
        OfferUndo($"No reply needed for {mail.From?.Display ?? "that mail"}", () =>
        {
            Settings.NoReplyNeeded = Webignite.Core.Overview.MorningSummary.ReplyNeeded(Settings.NoReplyNeeded, mail);
            RepliesChanged?.Invoke();
            alsoUndo?.Invoke();
        });
    }

    /// <summary>
    /// Dismisses a line from Needs you, whatever it is about: it stays away (a problem comes back after a week if
    /// it is still there). A quote's follow-up or an invoice's reminder takes its to-do with it. Offers Undo.
    /// </summary>
    public void DismissFromNeedsYou(Webignite.Core.Overview.SummaryLine line)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        Settings.NeedsYouDismissed = Webignite.Core.Overview.MorningSummary.Dismiss(Settings.NeedsYouDismissed, line, today);
        IReadOnlyList<Webignite.Core.Tasks.TaskItem> ticked = line.Chase is { } chase ? Documents.TickOffChasing(chase.Stored.Id, DateTimeOffset.Now) : [];
        RepliesChanged?.Invoke();
        OfferUndo("Dismissed from Needs you", () =>
        {
            Settings.NeedsYouDismissed = Webignite.Core.Overview.MorningSummary.PutBack(Settings.NeedsYouDismissed, line);
            Store.PutBackChasing(ticked);
            RepliesChanged?.Invoke();
        });
    }

    /// <summary>Something on Today's list was ticked off or dismissed: Overview and the widgets that show it look again.</summary>
    public void TodayChanged() => RepliesChanged?.Invoke();

    public event Action? RepliesChanged;

    /// <summary>The changes that can still be undone, for Ctrl+Z.</summary>
    public Webignite.Core.UndoJournal Undo { get; } = new();

    /// <summary>Offers to undo a change: a note to click, and Ctrl+Z (newest first). Either undoes it once.</summary>
    public void OfferUndo(string what, Action putBack)
    {
        var entry = Undo.Add(what, putBack);
        ShowNote?.Invoke(what, "Click here to undo.", () => Undo.Undo(entry));
    }

    /// <summary>
    /// Says something was added and where: a note that opens it when clicked, and Ctrl+Z (newest first) takes it
    /// back, as with <see cref="OfferUndo"/>.
    /// </summary>
    public void OfferOpen(string what, Action open, Action putBack)
    {
        Undo.Add(what, putBack);
        ShowNote?.Invoke(what, "Click to open it. Ctrl+Z takes it back.", open);
    }

    /// <summary>Ctrl+Z away from a box: undoes the newest change and says what it was. False when there was nothing.</summary>
    public bool UndoLast()
    {
        if (Undo.UndoLast() is not { } what)
            return false;
        ShowNote?.Invoke("Undone", what + ".", null);
        return true;
    }

    // Backups

    public const string BackupPasswordName = "Backup/password";

    /// <summary>The key that unlocks the database, needed inside each backup. Tests and screenshots pass their own.</summary>
    public Func<byte[]> VaultKeySource { get; init; } = () => VaultKey.Load(DataPaths.Root());

    public bool HasBackupPassword => Secrets.Read(BackupPasswordName) is { Length: > 0 };

    /// <summary>OneDrive when it's set up on this PC, so backups leave the machine; otherwise Documents.</summary>
    public static string DefaultBackupFolder()
    {
        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        var parent = oneDrive is { Length: > 0 } && Directory.Exists(oneDrive)
            ? oneDrive
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(parent, "Webignite backups");
    }

    public string BackupFolder => Settings.Backups.Folder is { Length: > 0 } folder ? folder : DefaultBackupFolder();

    private bool backingUp;

    /// <summary>
    /// Makes a backup when one is due (or now, when asked). Copies the database on this thread, then encrypts
    /// in the background. Returns the problem, or null when it worked or wasn't needed.
    /// </summary>
    public async Task<string?> BackUpAsync(bool now = false) => (await TryBackUpAsync(now)).Problem;

    /// <summary>What a backup attempt did: made one, or why not (already running, no password, not due).</summary>
    public sealed record BackupOutcome(bool Made, string? Problem = null, string? Skipped = null);

    /// <summary>Backs up, saying what happened, so "Backed up." is only shown when a backup was made.</summary>
    public async Task<BackupOutcome> TryBackUpAsync(bool now = false)
    {
        if (IsDemo)
            return new(false, Skipped: "Demo data isn't backed up.");
        if (backingUp)
            return new(false, Skipped: "A backup is already running. It finishes in a moment.");
        if (Secrets.Read(BackupPasswordName) is not { Length: > 0 } password)
            return new(false, Skipped: "Choose a backup password first.");
        var started = DateTimeOffset.Now;
        var settings = BackupRules.Believable(Settings.Backups, started);
        if (!now && !BackupRules.IsDue(settings, started))
            return new(false, Skipped: "No backup is due yet.");
        backingUp = true;
        using var working = Work.Start("Backing up");
        try
        {
            var key = VaultKeySource();
            var folder = BackupFolder;
            var version = typeof(AppServices).Assembly.GetName().Version?.ToString(3);
            // Copying the database takes seconds once it is big, so it is done off the screen's thread too.
            var file = await Task.Run(() => Backups.Seal(Backups.Snapshot(Store), key, password, folder, started, version,
                dataRoot: DataPaths.Root(), couldNotRead: (path, e) => AppLog.Write("A file was left out of the backup: " + Path.GetFileName(path), e),
                pc: Environment.MachineName, couldNotRemove: (path, e) => AppLog.Write("An old backup couldn't be deleted: " + Path.GetFileName(path), e)));
            Settings.Backups = Settings.Backups with { LastBackup = started, LastFile = file, LastProblem = null, LastProblemAt = null };
            return new(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                                      or System.Security.Cryptography.CryptographicException or PlatformNotSupportedException)
        {
            var problem = e is UnauthorizedAccessException ? "Ignis can't write to the backup folder." : e.Message;
            Settings.Backups = BackupRules.Believable(Settings.Backups, started) with { LastProblem = problem, LastProblemAt = DateTimeOffset.Now };
            return new(false, problem);
        }
        finally
        {
            backingUp = false;
        }
    }

    // Mail

    /// <summary>Mailbox passwords. Credential Manager on Windows, the Keychain on a Mac; memory only elsewhere (tests and screenshots).</summary>
    public ISecretStore Secrets { get; init; } = SecretStores.ForThisComputer();

    private MailService? mail;
    public MailService Mail => mail ??= new MailService(Store, Secrets);

    /// <summary>What the mail servers have that this PC doesn't: older mail with a client, answers and who was mailed (<see cref="Desktop.MailBeyond"/>).</summary>
    public MailBeyond MailBeyond => mailBeyond ??= new MailBeyond(this);
    private MailBeyond? mailBeyond;

    /// <summary>Waits on each inbox so new mail shows within seconds; the main window runs the check it asks for.</summary>
    public Webignite.Mail.MailWatch MailWatch => mailWatch ??= new Webignite.Mail.MailWatch(Secrets);
    private Webignite.Mail.MailWatch? mailWatch;

    /// <summary>Copies of mail between Send and gone, so none is lost when the app stops in between.</summary>
    public MailsOnTheirWay OnTheirWay => onTheirWay ??= new MailsOnTheirWay(this);
    private MailsOnTheirWay? onTheirWay;

    /// <summary>Files copied or cut in Files, waiting to be pasted, in any Files tab or window.</summary>
    public Files.FileClipboard FileClipboard { get; } = new();

    /// <summary>
    /// Reads the words in a picture (BGRA pixels, width, height) with Windows' own text reading. Gives null when
    /// Windows has no reader for the person's languages. Null itself where there is no such thing (not Windows).
    /// </summary>
    public Func<byte[], int, int, Task<string?>>? ReadPictureText { get; init; } = OperatingSystem.IsWindows() ? ReadWithWindows : null;

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static Task<string?> ReadWithWindows(byte[] pixels, int width, int height) => Webignite.Tools.WindowsOcr.ReadAsync(pixels, width, height);

    /// <summary>
    /// Set by the main window: takes a global shortcut's keys from Settings again, after they were changed.
    /// Returns why not when Windows won't hand them over, as another program has them.
    /// </summary>
    public Func<Webignite.Core.Tools.GlobalShortcut, string?>? ApplyShortcut { get; set; }

    /// <summary>Lets every shortcut that works from any program go while keys are being picked in Settings, and takes them again after.</summary>
    public Action<bool>? HoldShortcuts { get; set; }

    /// <summary>A colour picked from the screen or a picture goes to the top of the recent colours.</summary>
    public void RememberColour(string hex)
    {
        Settings.RecentColours = Webignite.Core.Tools.Colours.Remember(Settings.RecentColours, hex);
        ColoursChanged?.Invoke();
    }

    /// <summary>Raised when the recent colours change, for the Colours tool if it's open.</summary>
    public event Action? ColoursChanged;

    /// <summary>
    /// Raised when the person's own pages change (added, renamed, removed, widgets moved), with the page that
    /// changed them, so the sidebar and any other open copy catch up and the one that did it doesn't reload.
    /// </summary>
    public event Action<object?>? MyPagesChanged;

    public void ChangedMyPages(object? by) => MyPagesChanged?.Invoke(by);

    /// <summary>A screen recording is under way, so closing the app should stop it properly first.</summary>
    public bool Recording { get; set; }

    private Files.FileTagBook? fileTags;
    private Files.CopyQueue? copyQueue;

    /// <summary>Big copies and moves from Files, one at a time, shared by every Files tab and window.</summary>
    public Files.CopyQueue CopyQueue => copyQueue ??= new Files.CopyQueue(moves => Files.FolderOffers.Moved(this, moves), (from, to) => FileTags.Copied(from, to));

    /// <summary>Files or folders were renamed or moved in the app, with where from and where to. Said on the screen's thread.</summary>
    public event Action<IReadOnlyList<(string From, string To)>>? FilesMoved;

    internal void TellFilesMoved(IReadOnlyList<(string From, string To)> moves) => FilesMoved?.Invoke(moves);

    /// <summary>Tags on files and folders, read from the database the first time Files needs them.</summary>
    public Files.FileTagBook FileTags => fileTags ??= new Files.FileTagBook(Store, Settings);

    private TimerClock? timer;

    /// <summary>The time-tracking timer, shown in the sidebar and on Time.</summary>
    public TimerClock Timer => timer ??= new TimerClock(this);

    private AlarmClock? alarmClock;

    /// <summary>Alarms, the countdown and the stopwatch, which go on while the clock tool is closed.</summary>
    public AlarmClock AlarmClock => alarmClock ??= new AlarmClock(this);

    /// <summary>The launcher's list changed, so every launcher on screen shows it.</summary>
    public event Action? LauncherChanged;

    internal void TellLauncherChanged() => LauncherChanged?.Invoke();

    private MailCheck? mailCheck;

    /// <summary>The mail check that runs whether or not the Mail page is open.</summary>
    public MailCheck MailCheck => mailCheck ??= new MailCheck(this);

    /// <summary>A mail went to these people: they are remembered on this PC and suggested from the next address typed.</summary>
    public void RememberMailed(IReadOnlyList<Webignite.Core.Mail.MailPerson> people)
    {
        var own = Store.ListMailAccounts().Select(a => a.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Settings.MailedTo = Webignite.Core.Mail.AddressBook.Remember(Settings.MailedTo, people.Where(p => !own.Contains(p.Address)), DateTimeOffset.Now);
        addressBook = null;
    }

    private IReadOnlyList<Webignite.Core.Mail.Contact>? addressBook;
    private DateTime addressBookMade;

    /// <summary>
    /// Suggestions for To, Cc and Bcc. Built from Contacts, clients and cached mail, refreshed every ten minutes
    /// and as soon as Contacts change.
    /// </summary>
    public async Task<IReadOnlyList<Webignite.Core.Mail.Contact>> AddressBookAsync()
    {
        if (addressBook is { } book && DateTime.UtcNow - addressBookMade < TimeSpan.FromMinutes(10))
            return book;
        var accounts = Store.ListMailAccounts();
        var clients = Store.ListClients();
        var own = accounts.Select(a => a.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The newest mail of any kind. People written to are remembered as each mail goes (Settings.MailedTo), so
        // older sent mail isn't searched for: that read every message kept on this PC each time the book was made.
        var mail = await Task.Run(() => Store.FindMail(accounts.Select(a => a.Id), _ => true, 3000));
        addressBook = Webignite.Core.Mail.AddressBook.Build(clients, mail, own, DateTimeOffset.Now, Contacts.List(), Settings.MailedTo);
        addressBookMade = DateTime.UtcNow;
        return addressBook;
    }

    // Xero

    public ITokenStore TokenStore { get; init; } = OperatingSystem.IsWindows() ? new WindowsCredentialStore()
        : OperatingSystem.IsMacOS() ? new SecretTokenStore(SecretStores.ForThisComputer(), "Xero")
        : new MemoryTokenStore();

    /// <summary>What Xero is reached through. The app's own connection unless a test stands in for Xero.</summary>
    public HttpClient XeroHttp { get; init; } = Http;

    /// <summary>What a calendar link the person gave (a school's term dates) is read through. The app's own connection unless a test stands in.</summary>
    public HttpClient WebHttp { get; init; } = Http;

    public XeroSession? Xero =>
        xero ??= Settings.Xero.ClientId is { Length: > 0 } id ? new XeroSession(new XeroOptions { ClientId = id }, XeroHttp, TokenStore) : null;

    /// <summary>Where the Google app's secret is kept (Credential Manager on Windows), under the name typed with its id.</summary>
    public const string GoogleSecretName = "google-client-secret";

    /// <summary>Google Calendar for the diaries, once Webignite's Google app is typed in Settings; null in the demo or before.</summary>
    public GoogleCalendarSession? Google =>
        IsDemo ? null
        : google ??= Settings.Google.ClientId is { Length: > 0 } id && Secrets.Read(GoogleSecretName) is { Length: > 0 } secret
            ? new GoogleCalendarSession(id, secret, XeroHttp, new SecretTokenStore(Secrets, "google-sign-in")) : null;
    private GoogleCalendarSession? google;

    /// <summary>Lets go of the Google session, after its app details change or it is disconnected.</summary>
    public void ForgetGoogle()
    {
        google?.Dispose();
        google = null;
    }

    /// <summary>What Claude and ChatGPT prepared, to Confirm or Decline (<see cref="AssistantProposals"/>).</summary>
    public AssistantProposals Proposals => proposals ??= new AssistantProposals(this);
    private AssistantProposals? proposals;

    /// <summary>The drafts Claude and ChatGPT saved in Drafts (<see cref="Desktop.AssistantDrafts"/>).</summary>
    public AssistantDrafts AssistantDrafts => assistantDrafts ??= new AssistantDrafts(this);
    private AssistantDrafts? assistantDrafts;

    /// <summary>The diaries read from Google, and changes clicked written back (<see cref="GoogleDiaries"/>).</summary>
    public GoogleDiaries GoogleDiaries => googleDiaries ??= new GoogleDiaries(this);
    private GoogleDiaries? googleDiaries;

    /// <summary>Xero's accounting API for the connected organisation, or null when Xero isn't connected.</summary>
    public Webignite.Xero.XeroApi? XeroApi => XeroApiFor(null);

    /// <summary>A company set up in Settings, Companies, by its id; null for none or one not found.</summary>
    public Webignite.Core.People.Company? CompanyOf(string? id) => CompanyBilling.Of(Settings.Companies, id);

    /// <summary>The VAT number for a company's documents, or the one in Settings for a document with no company.</summary>
    public string? VatNumberFor(string? companyId) => CompanyBilling.VatNumber(Settings.Companies, companyId, Settings.Documents);

    /// <summary>
    /// A quote or invoice as Ignis prints it: the branding, client and VAT number that go with it, laid out by the
    /// design picked for its kind and company. <paramref name="onlineLink"/> is Xero's page to pay on, if it has one.
    /// </summary>
    public DocumentSheet SheetOf(StoredDocument stored, string? onlineLink = null)
    {
        var companyId = stored.Document.CompanyId;
        return DocumentSheets.Build(stored, Settings.BrandFor(companyId), Clients.Find(stored.Document.Customer.Name), VatNumberFor(companyId),
            Settings.DocumentDesigns.For(stored.Document.Kind, companyId), onlineLink);
    }

    /// <summary>
    /// The PDF to mail for a quote or invoice in Xero: Xero's own, or Ignis's while Settings, Quotes and invoices says
    /// to use the design made here. <paramref name="inXero"/> is the document as Xero has it now
    /// (<see cref="Webignite.Xero.XeroSending.Ready.InXero"/>), so the PDF never says something else than Xero does.
    /// </summary>
    public Task<byte[]> PdfForXero(StoredDocument inXero, byte[] xeros, string? onlineLink)
    {
        if (!Settings.DocumentDesigns.InsteadOfXero)
            return Task.FromResult(xeros);
        var sheet = SheetOf(inXero, onlineLink);
        return Task.Run(() => Webignite.Tools.DocumentPdfMaker.Make(sheet));
    }

    /// <summary>Whether Xero is used at all (Settings, Xero, Use Xero). Off, nothing reaches Xero and its parts are hidden.</summary>
    public bool UsesXero => Settings.UsesXero;

    /// <summary>
    /// Quotes and invoices are numbered, sent and paid in Ignis (<see cref="Webignite.Core.Documents.OwnInvoicing"/>):
    /// always without Xero, and with Xero once Make quotes and invoices in Ignis is ticked.
    /// </summary>
    public bool OwnBilling => !UsesXero || Settings.Documents.MakeInWebignite;

    /// <summary>
    /// Hands every quote and invoice still open in Xero to Ignis, as Xero is switched off
    /// (<see cref="Webignite.Core.Xero.XeroSwitch.TakeOver"/>). Each is changed as stored now, and it is safe to run
    /// again: one taken over already isn't open in Xero any more. Returns how many were taken over.
    /// </summary>
    public int TakeOverFromXero()
    {
        var now = DateTimeOffset.UtcNow;
        var taken = 0;
        foreach (var open in Documents.List().Where(Webignite.Core.Xero.XeroSwitch.CanTakeOver))
        {
            if (Documents.Change(open.Id, s => Webignite.Core.Xero.XeroSwitch.TakeOver(s, now)) is not null)
                taken++;
        }
        return taken;
    }

    /// <summary>
    /// Xero's API for a company's own organisation (<see cref="Webignite.Core.People.Company.XeroTenantId"/>), or the
    /// one connected in Settings when it has none. One sign-in reaches every organisation it was given. Null while
    /// Xero is switched off, so nothing is read from or written to it.
    /// </summary>
    public Webignite.Xero.XeroApi? XeroApiFor(string? companyId) =>
        !IsDemo && UsesXero && Xero is { HasSavedSignIn: true } session && (CompanyOf(companyId)?.XeroTenantId ?? Settings.Xero.TenantId) is { Length: > 0 } tenant
            ? new Webignite.Xero.XeroApi(session, XeroHttp, tenant) : null;

    /// <summary>Creates Xero drafts, saving each step to this PC as it goes.</summary>
    public Webignite.Xero.XeroDrafts? XeroDrafts => XeroDraftsFor(null);

    /// <summary>Creates Xero drafts in a company's own organisation.</summary>
    public Webignite.Xero.XeroDrafts? XeroDraftsFor(string? companyId) =>
        XeroApiFor(companyId) is { } api
            ? new Webignite.Xero.XeroDrafts(api, (stored, change) => Documents.Change(stored.Id, change) ?? Documents.Put(change(stored)),
                // Only Webignite's own count as already linked; one brought in from Xero is still a duplicate to warn about.
                () => Documents.List().Where(d => d.Document.Origin != DocumentOrigin.Xero).Select(d => d.Xero.Id).OfType<string>().ToHashSet())
            : null;

    /// <summary>Approves, fetches Xero's PDF and marks documents sent, for emailing from Webignite's own mailbox.</summary>
    public Webignite.Xero.XeroCorrections? XeroCorrections => XeroCorrectionsFor(null);
    public Webignite.Xero.XeroCorrections? XeroCorrectionsFor(string? companyId) =>
        XeroApiFor(companyId) is { } api ? new Webignite.Xero.XeroCorrections(api, (stored, change) => Documents.Change(stored.Id, change) ?? Documents.Put(change(stored))) : null;
    public Webignite.Xero.XeroSending? XeroSending => XeroSendingFor(null);
    public Webignite.Xero.XeroSending? XeroSendingFor(string? companyId) =>
        XeroApiFor(companyId) is { } api ? new Webignite.Xero.XeroSending(api, (stored, change) => Documents.Change(stored.Id, change) ?? Documents.Put(change(stored))) : null;

    /// <summary>The company's id when just one is set up, so what isn't asked about still belongs to it; null with none or several.</summary>
    public string? OnlyCompany => CompanyBilling.Only(Settings.Companies)?.Id;

    /// <summary>
    /// The name a company's mails and PDFs go out under: its Xero organisation's, else the connected one's. Without
    /// Xero, the company's own name, else the name on the mail brand.
    /// </summary>
    public string SenderName(string? companyId) =>
        CompanyOf(companyId) is { } company ? (UsesXero ? company.XeroTenantName : null) ?? company.Name
        : (UsesXero ? Settings.Xero.TenantName : null) ?? (Settings.MailBrand.CompanyName.Trim() is { Length: > 0 } own ? own : "Webignite");

    // The PC

    private DateOnly caughtUpOn;
    private DateTimeOffset nextCatchUp;

    /// <summary>
    /// Does what the calendar calls for since the app last looked: drafts retainer and renewal invoices that are due,
    /// adds monthly expenses and renewal reminders. All of it stays on this PC and is safe to run any number of
    /// times. Runs once a day: at start, then on the first page change or timer tick after midnight.
    /// </summary>
    public void CatchUp()
    {
        if (caughtUpOn != DateOnly.FromDateTime(DateTime.Today) && DateTimeOffset.Now >= nextCatchUp)
            CatchUpNow();
    }

    /// <summary>The same, straight away: after a retainer, renewal or monthly cost was added or changed.</summary>
    public void CatchUpNow()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var documents = Settings.Documents;
        // Each step on its own, so one that fails doesn't hold up the rest. The day counts as done once all of them
        // went through; until then it is tried again, a while later rather than on every page.
        var done = true;
        Step("Drafting retainer invoices", () => Store.DraftRetainerInvoices(documents, today));
        Step("Adding monthly expenses", () => Store.AddRecurringExpenses(today));
        Step("Looking at renewals", () => Store.RaiseRenewals(documents, today));
        Step("Looking at discounts for paying on time", () => LapseLateDiscounts(today));
        Step("Putting a client's projects together", () => Projects.MergeClientProjects(Clients.List()));
        // Without Xero, anything still open in it (from the other PC, or a sync that came late) is run here.
        if (!UsesXero)
            Step("Taking over from Xero", () => TakeOverFromXero());
        if (done)
            caughtUpOn = today;
        else
            nextCatchUp = DateTimeOffset.Now.AddMinutes(10);

        void Step(string what, Action run)
        {
            try
            {
                run();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                done = false;
                AppLog.Write(what, e);
            }
        }
    }

    // Invoices made here not paid in full by the due date and the days of grace: their discount lapses, so the full
    // price shows as owed in the lists, reminders and statements (ConditionalDiscount).
    private void LapseLateDiscounts(DateOnly today)
    {
        foreach (var invoice in Documents.List(Webignite.Core.Documents.DocumentKind.Invoice).Where(d => d.Own is not null))
        {
            if (!ReferenceEquals(Webignite.Core.Documents.ConditionalDiscount.Check(invoice, today), invoice))
                Documents.Change(invoice.Id, s => Webignite.Core.Documents.ConditionalDiscount.Check(s, today) is var checkedNow && !ReferenceEquals(checkedNow, s) ? checkedNow : null);
        }
    }

    /// <summary>
    /// Opens a link in the person's own default browser. Nothing is embedded in the app. Only web addresses and the few
    /// others in <see cref="Webignite.Core.Tools.WebLinks"/>: a link in a mail or from another PC could otherwise start a program.
    /// </summary>
    public static Task OpenInBrowser(Uri url)
    {
        if (!Webignite.Core.Tools.WebLinks.CanOpen(url))
            return Task.FromException(new InvalidOperationException("That link isn't a web address, so it wasn't opened."));
        Process.Start(new ProcessStartInfo(url.ToString()) { UseShellExecute = true });
        return Task.CompletedTask;
    }

    /// <summary>Opens a file with whatever Windows uses for it, e.g. a PDF reader.</summary>
    public static void OpenFile(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    /// <summary>The person's Downloads folder, where saved attachments go.</summary>
    public static string DownloadsFolder()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private ISpelling? spelling;
    private bool spellingTried;

    /// <summary>
    /// The spell checker for writing, made the first time it's asked for; null when spell check is off or the PC
    /// has no checker. The snapshot tool puts in its own.
    /// </summary>
    public ISpelling? Spelling
    {
        get
        {
            if (!Settings.SpellCheck.On)
                return null;
            if (spelling is null && !spellingTried)
            {
                spellingTried = true;
                try
                {
                    var wanted = Webignite.Core.Writing.Spelling.Wanted(Settings.SpellCheck);
                    spelling = OperatingSystem.IsWindows() ? new BackgroundSpelling(() => OperatingSystem.IsWindows() ? WindowsSpelling.Open(wanted) : null)
                        : OperatingSystem.IsMacOS() ? Webignite.Core.Mac.MacSpelling.Open(wanted) : null;
                }
                catch (Exception e) when (e is COMException or InvalidCastException or TypeLoadException)
                {
                    AppLog.Write("The spell checker couldn't be opened", e);
                }
            }
            return spelling;
        }
        set => spelling = value;
    }

    /// <summary>Spell check was switched on or off, or to another language: the next mail asks again.</summary>
    public void ResetSpelling()
    {
        (spelling as IDisposable)?.Dispose();
        spelling = null;
        spellingTried = false;
    }

    public void Dispose()
    {
        (spelling as IDisposable)?.Dispose();
        alarmClock?.Dispose();
        // Off the screen's thread: closing the connections continues on whatever thread it started on, so
        // waiting for it here, on that same thread, would only ever time out.
        if (mailWatch is { } watch)
            Task.Run(() => watch.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(3));
        if (mail is { } open)
            Task.Run(() => open.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(3));
        xero?.Dispose();
        chatGpt?.Dispose();
        disposed = true;
        lock (sendSoonLock)
        {
            sendSoon?.Cancel();
            sendSoon?.Dispose();
            sendSoon = null;
        }
        sync?.Dispose();
        account?.Dispose();
        Store.Dispose();
    }
}

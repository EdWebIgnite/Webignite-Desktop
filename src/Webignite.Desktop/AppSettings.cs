using Webignite.Core.Backups;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Layout;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Core.Web;
using Webignite.Core.Writing;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>Saved Xero connection details. None of this is secret; the refresh token lives in Credential Manager.</summary>
public sealed record XeroSettings
{
    public string? ClientId { get; init; }
    public string? TenantId { get; init; }
    public string? TenantName { get; init; }

    /// <summary>The Xero sales account documents are coded to, e.g. 200 Sales.</summary>
    public string? AccountCode { get; init; }
    public string? AccountName { get; init; }

    /// <summary>The branding theme quotes and invoices use (its look and payment services, e.g. Payfast); null for Xero's default.</summary>
    public string? BrandingThemeId { get; init; }
    public string? BrandingThemeName { get; init; }

    /// <summary>The expense account bills were last coded to, picked again next time.</summary>
    public string? BillAccountCode { get; init; }

    /// <summary>The bank account payments were last recorded into, picked again next time.</summary>
    public string? PaymentAccountId { get; init; }

    /// <summary>Signed in to an organisation. Another one has accounts, themes and codes of its own, so those picked for the last one go.</summary>
    public XeroSettings ConnectedTo(string tenantId, string tenantName) =>
        TenantId is null || TenantId == tenantId
            ? this with { TenantId = tenantId, TenantName = tenantName }
            : new XeroSettings { ClientId = ClientId, TenantId = tenantId, TenantName = tenantName };
}

/// <summary>Webignite's own Google app, for reading the diaries. The id isn't secret; the secret is in Credential Manager.</summary>
public sealed record GoogleSettings
{
    public string? ClientId { get; init; }

    /// <summary>The Google account signed in, to show in Settings.</summary>
    public string? Account { get; init; }
}

/// <summary>
/// Everything the person has set up, each read from and written to the settings table as it's used. A new
/// setting is one property here: a record in Core (or here, when it's only about the app) with defaults, read
/// under a name, written under the same name.
/// </summary>
public sealed class AppSettings(LocalStore store)
{
    /// <summary>The diaries looked after, the two time zones and the working window (<see cref="Webignite.Core.Calendar.DiarySettings"/>).</summary>
    public Webignite.Core.Calendar.DiarySettings Diaries
    {
        get => store.GetSetting<Webignite.Core.Calendar.DiarySettings>("diaries") ?? new Webignite.Core.Calendar.DiarySettings();
        set => store.SetSetting("diaries", value);
    }

    /// <summary>The companies the assistant works for (<see cref="Webignite.Core.People.CompanySettings"/>).</summary>
    public Webignite.Core.People.CompanySettings Companies
    {
        get => store.GetSetting<Webignite.Core.People.CompanySettings>("companies") ?? new Webignite.Core.People.CompanySettings();
        set => store.SetSetting("companies", value);
    }

    /// <summary>Webignite's Google app for the diaries (<see cref="GoogleSettings"/>). On this PC.</summary>
    public GoogleSettings Google
    {
        get => store.GetSetting<GoogleSettings>("google") ?? new GoogleSettings();
        set => store.SetSetting("google", value);
    }

    /// <summary>The cards and their budgets (<see cref="Webignite.Core.Finance.CardSettings"/>). Shared with the other PC.</summary>
    public Webignite.Core.Finance.CardSettings Cards
    {
        get => store.GetSetting<Webignite.Core.Finance.CardSettings>("cards") ?? new Webignite.Core.Finance.CardSettings();
        set => store.SetSetting("cards", value);
    }

    /// <summary>The shops named with their spellings (<see cref="Webignite.Core.Finance.Shops"/>). Shared with the other PC.</summary>
    public Webignite.Core.Finance.ShopSettings Shops
    {
        get => store.GetSetting<Webignite.Core.Finance.ShopSettings>(Webignite.Core.Finance.Shops.SettingName) ?? new Webignite.Core.Finance.ShopSettings();
        set => store.SetSetting(Webignite.Core.Finance.Shops.SettingName, value);
    }

    /// <summary>What was in each company's bank account before the first entry in the books, by company id. Shared with the other PC.</summary>
    public IReadOnlyDictionary<string, decimal> BookOpenings
    {
        get => store.GetSetting<Dictionary<string, decimal>>(Webignite.Core.Books.BookExport.OpeningSetting) ?? [];
        set => store.SetSetting(Webignite.Core.Books.BookExport.OpeningSetting, value);
    }

    /// <summary>The sorting groups the person added (Settings, Mail, Sorting groups). Shared with the other PC.</summary>
    public Webignite.Core.Mail.TriageSettings TriageGroups
    {
        get => store.GetSetting<Webignite.Core.Mail.TriageSettings>("triage-groups") ?? new Webignite.Core.Mail.TriageSettings();
        set => store.SetSetting("triage-groups", value);
    }

    /// <summary>What inbox triage has learned from the person's corrections (<see cref="Webignite.Core.Mail.TriageLearning"/>). Shared with the other PC.</summary>
    public Webignite.Core.Mail.TriageLearning TriageLearned
    {
        get => store.GetSetting<Webignite.Core.Mail.TriageLearning>("triage-learned") ?? new Webignite.Core.Mail.TriageLearning();
        set => store.SetSetting("triage-learned", value);
    }

    /// <summary>Sorting supplier invoices, statements and receipts as they arrive (<see cref="Webignite.Core.Mail.MoneySortSettings"/>). Shared with the other PC.</summary>
    public Webignite.Core.Mail.MoneySortSettings MoneySort
    {
        get => store.GetSetting<Webignite.Core.Mail.MoneySortSettings>("money-sort") ?? new Webignite.Core.Mail.MoneySortSettings();
        set => store.SetSetting("money-sort", value);
    }

    /// <summary>When the sweep runs and whether it keeps quiet outside the working day (<see cref="Webignite.Core.Alerts.SweepSettings"/>). On this PC.</summary>
    public Webignite.Core.Alerts.SweepSettings Sweep
    {
        get => store.GetSetting<Webignite.Core.Alerts.SweepSettings>("sweep-settings") ?? new Webignite.Core.Alerts.SweepSettings();
        set => store.SetSetting("sweep-settings", value);
    }

    /// <summary>The morning sweep's time, days and steps (<see cref="Webignite.Core.Alerts.MorningSweepSettings"/>). On this PC.</summary>
    public Webignite.Core.Alerts.MorningSweepSettings MorningSweep
    {
        get => store.GetSetting<Webignite.Core.Alerts.MorningSweepSettings>("morning-sweep-settings") ?? new Webignite.Core.Alerts.MorningSweepSettings();
        set => store.SetSetting("morning-sweep-settings", value);
    }

    /// <summary>Times offered by mail from Find a time, newest first, so the answer can be booked (<see cref="Webignite.Core.Calendar.FindTimeOffer"/>). On this PC.</summary>
    public IReadOnlyList<Webignite.Core.Calendar.FindTimeOffer> FindTimeOffers
    {
        get => store.GetSetting<List<Webignite.Core.Calendar.FindTimeOffer>>("find-time-offers") ?? [];
        set => store.SetSetting("find-time-offers", value.Take(Webignite.Core.Calendar.FindTimeOffer.Kept).ToList());
    }

    /// <summary>What today's morning sweep did and found (<see cref="MorningSweeper"/>), for My day, Overview and the connector. On this PC.</summary>
    public Webignite.Core.Alerts.MorningResult Morning
    {
        get => store.GetSetting<Webignite.Core.Alerts.MorningResult>("morning-sweep") ?? new Webignite.Core.Alerts.MorningResult();
        set => store.SetSetting("morning-sweep", value);
    }

    /// <summary>The day the morning sweep last ran, kept as yyyy-MM-dd so it never runs twice a day. On this PC.</summary>
    public DateOnly? MorningLastRun
    {
        get => Webignite.Core.Alerts.MorningSweepSchedule.ReadLast(store.GetSetting<string>("morning-sweep-last"));
        set => store.SetSetting("morning-sweep-last", value is { } day ? Webignite.Core.Alerts.MorningSweepSchedule.ShowLast(day) : "");
    }

    /// <summary>The Friday reconcile's day, time and steps (<see cref="Webignite.Core.Alerts.FridayReconcileSettings"/>). On this PC.</summary>
    public Webignite.Core.Alerts.FridayReconcileSettings FridayReconcile
    {
        get => store.GetSetting<Webignite.Core.Alerts.FridayReconcileSettings>("friday-reconcile-settings") ?? new Webignite.Core.Alerts.FridayReconcileSettings();
        set => store.SetSetting("friday-reconcile-settings", value);
    }

    /// <summary>What the latest Friday reconcile did and found (<see cref="FridayReconciler"/>), for My day, Overview and the connector. On this PC.</summary>
    public Webignite.Core.Alerts.FridayResult Friday
    {
        get => store.GetSetting<Webignite.Core.Alerts.FridayResult>("friday-reconcile") ?? new Webignite.Core.Alerts.FridayResult();
        set => store.SetSetting("friday-reconcile", value);
    }

    /// <summary>The day the Friday reconcile last ran, kept as yyyy-MM-dd so it never runs twice for one week. On this PC.</summary>
    public DateOnly? FridayLastRun
    {
        get => Webignite.Core.Alerts.FridayReconcile.ReadLast(store.GetSetting<string>("friday-reconcile-last"));
        set => store.SetSetting("friday-reconcile-last", value is { } day ? Webignite.Core.Alerts.FridayReconcile.ShowLast(day) : "");
    }

    /// <summary>The month-end's day, time and steps (<see cref="Webignite.Core.Alerts.MonthEndSettings"/>). On this PC.</summary>
    public Webignite.Core.Alerts.MonthEndSettings MonthEnd
    {
        get => store.GetSetting<Webignite.Core.Alerts.MonthEndSettings>("month-end-settings") ?? new Webignite.Core.Alerts.MonthEndSettings();
        set => store.SetSetting("month-end-settings", value);
    }

    /// <summary>What the latest month-end did and found (<see cref="MonthEndRunner"/>), for My day, Overview and the connector. On this PC.</summary>
    public Webignite.Core.Alerts.MonthEndResult MonthEndResult
    {
        get => store.GetSetting<Webignite.Core.Alerts.MonthEndResult>("month-end") ?? new Webignite.Core.Alerts.MonthEndResult();
        set => store.SetSetting("month-end", value);
    }

    /// <summary>The last month the month-end did, kept as yyyy-MM so it never runs twice for one month. On this PC.</summary>
    public DateOnly? MonthEndLast
    {
        get => Webignite.Core.Alerts.MonthEnd.ReadLast(store.GetSetting<string>("month-end-last"));
        set => store.SetSetting("month-end-last", value is { } month ? Webignite.Core.Alerts.MonthEnd.ShowLast(month) : "");
    }

    /// <summary>Card statements brought in on the Cards tab, kept as copies for the month-end packs (<see cref="Webignite.Core.Finance.CardStatementFile"/>). On this PC.</summary>
    public IReadOnlyList<Webignite.Core.Finance.CardStatementFile> CardStatements
    {
        get => store.GetSetting<List<Webignite.Core.Finance.CardStatementFile>>("card-statements") ?? [];
        set => store.SetSetting("card-statements", value.ToList());
    }

    /// <summary>Sent mail waited on: nudges asked for and mail no longer waited for (<see cref="Webignite.Core.Mail.WaitingSettings"/>). On this PC.</summary>
    public Webignite.Core.Mail.WaitingSettings Waiting
    {
        get => store.GetSetting<Webignite.Core.Mail.WaitingSettings>("reply-waiting") ?? new Webignite.Core.Mail.WaitingSettings();
        set => store.SetSetting("reply-waiting", value);
    }

    /// <summary>When people were last mailed, as the mail servers said (<see cref="Webignite.Core.Mail.MailAsks"/>). On this PC.</summary>
    public IReadOnlyList<Webignite.Core.Mail.TouchSeen> TouchSeen
    {
        get => store.GetSetting<List<Webignite.Core.Mail.TouchSeen>>("touch-seen") ?? [];
        set => store.SetSetting("touch-seen", value.ToList());
    }

    /// <summary>Invites answered from here (<see cref="Webignite.Core.Calendar.InviteAnswers"/>). On this PC.</summary>
    public IReadOnlyList<Webignite.Core.Calendar.InviteAnswered> InvitesAnswered
    {
        get => store.GetSetting<List<Webignite.Core.Calendar.InviteAnswered>>("invites-answered") ?? [];
        set => store.SetSetting("invites-answered", value.ToList());
    }

    /// <summary>Receipt matches turned down with Not this (<see cref="Webignite.Core.Finance.ReceiptMatchSettings"/>). On this PC.</summary>
    public Webignite.Core.Finance.ReceiptMatchSettings ReceiptMatches
    {
        get => store.GetSetting<Webignite.Core.Finance.ReceiptMatchSettings>("receipt-matches") ?? new Webignite.Core.Finance.ReceiptMatchSettings();
        set => store.SetSetting("receipt-matches", value);
    }

    /// <summary>What the last sweep found and which of it has been told (<see cref="SweepWatch"/>).</summary>
    public Webignite.Core.Alerts.SweepResult SweepFound
    {
        get => store.GetSetting<Webignite.Core.Alerts.SweepResult>("sweep") ?? new Webignite.Core.Alerts.SweepResult();
        set => store.SetSetting("sweep", value);
    }

    /// <summary>
    /// The company picked on Quotes, Invoices, Money and Bills: those pages show only its documents, and a new quote
    /// or invoice starts as its. Null shows every company. Kept on this PC.
    /// </summary>
    public string? BillingCompany
    {
        get => store.GetSetting<string>("billing-company") is { Length: > 0 } id ? id : null;
        set => store.SetSetting("billing-company", value ?? "");
    }

    /// <summary>
    /// The light look moved once from the plain one to Webignite's own (Nov 2026), so a PC that had the plain
    /// one saved by default gets the new look; picking Plain in Settings after that keeps it.
    /// </summary>
    /// <summary>Whether Overview offers Draft today's summary and Draft the weekly agenda. Off until wanted (Settings, Reminders and sweeps).</summary>
    public bool Briefs
    {
        get => store.GetSetting<bool?>("briefs") ?? false;
        set => store.SetSetting("briefs", value);
    }

    /// <summary>Whether the mail list shows a line of each mail under its subject. Off: sender and subject only, as Thunderbird.</summary>
    /// <summary>The cards on Overview and My day folded, hidden or sized by the person (on this PC).</summary>
    public Webignite.Core.Layout.CardLayout CardLayout
    {
        get => store.GetSetting<Webignite.Core.Layout.CardLayout>("card-layout") ?? new Webignite.Core.Layout.CardLayout();
        set => store.SetSetting("card-layout", value);
    }

    /// <summary>The Browser's bookmarks, and whether its tabs down the side are put away.</summary>
    public Webignite.Core.Web.BrowserSettings Browser
    {
        get => store.GetSetting<Webignite.Core.Web.BrowserSettings>("browser") ?? new Webignite.Core.Web.BrowserSettings();
        set => store.SetSetting("browser", value);
    }

    /// <summary>Mail's Categories list folded up to its heading.</summary>
    public bool MailCategoriesFolded
    {
        get => store.GetSetting<bool?>("mail-categories-folded") ?? false;
        set => store.SetSetting("mail-categories-folded", value);
    }

    public bool MailPreview
    {
        get => store.GetSetting<bool?>("mail-preview") ?? false;
        set => store.SetSetting("mail-preview", value);
    }

    /// <summary>
    /// The personal assistant tools, made for running someone else's admin (<see cref="Webignite.Core.Layout.PaSwitch"/>).
    /// Off unless switched on in Settings, Features; on this PC only.
    /// </summary>
    public bool PaTools
    {
        get => store.GetSetting<bool?>(Webignite.Core.Layout.PaSwitch.SettingName) ?? false;
        set
        {
            store.SetSetting(Webignite.Core.Layout.PaSwitch.SettingName, value);
            PaToolsChanged?.Invoke();
        }
    }

    /// <summary>The personal assistant tools were switched on or off; the menus follow at once.</summary>
    public event Action? PaToolsChanged;

    /// <summary>On a Mac: take new versions first, before they are given to everyone (Settings, Help and what's new). This Mac only.</summary>
    public bool EarlyMacVersions
    {
        get => store.GetSetting<bool?>("mac-early-versions") ?? false;
        set => store.SetSetting("mac-early-versions", value);
    }

    /// <summary>
    /// The features switched on and off for the whole workspace (Settings, Features). Shared, so a switch on one PC
    /// reaches the other with the next sync. Check one with <c>Features.Has(Feature.Time)</c>.
    /// </summary>
    public Webignite.Core.Layout.FeatureSettings Features
    {
        get => store.GetSetting<Webignite.Core.Layout.FeatureSettings>(Webignite.Core.Layout.FeatureCatalogue.SettingName) ?? new Webignite.Core.Layout.FeatureSettings();
        set
        {
            var was = Features;
            store.SetSetting(Webignite.Core.Layout.FeatureCatalogue.SettingName, value);
            if (!value.Equals(was))
                FeaturesChanged?.Invoke();
        }
    }

    /// <summary>A feature was switched on or off, here or on the other PC once its settings arrive; the menus and open pages follow at once.</summary>
    public event Action? FeaturesChanged;

    /// <summary>Tells everything showing a feature to look again, as when the other PC's switches arrive.</summary>
    public void SayFeaturesChanged() => FeaturesChanged?.Invoke();

    /// <summary>
    /// The menu's places came in Dec 2026 (side menu, tabs across the top, dock, or tabs and dock). A PC that had the
    /// sidebar keeps it as the side menu, and one that had the dock keeps the dock; asked once.
    /// </summary>
    public void MoveToMenuPlaces()
    {
        if (store.GetSetting<bool?>("menu-places-moved") == true)
            return;
        if (store.GetSetting<object>("appearance") is not null)
            Appearance = Appearance with { Places = Webignite.Core.Layout.MenuPlacesRules.Moved(Appearance.Menu, Appearance.Places) };
        store.SetSetting("menu-places-moved", true);
    }

    public void MoveToWebigniteLook()
    {
        if (store.GetSetting<bool?>("light-look-moved") == true)
            return;
        if (Appearance.LightPalette == LightPalette.Standard)
            Appearance = Appearance with { LightPalette = LightPalette.Webignite };
        store.SetSetting("light-look-moved", true);
    }

    /// <summary>
    /// The dark look moved once from Graphite to Webignite's own dark look, the brand colours on graphite (Nov 2026),
    /// so a PC that had Graphite saved by default gets the new look; picking Graphite in Settings after that keeps it.
    /// </summary>
    public void MoveToWebigniteDark()
    {
        if (store.GetSetting<bool?>("dark-look-moved") == true)
            return;
        if (Appearance.DarkPalette == DarkPalette.Graphite)
            Appearance = Appearance with { DarkPalette = DarkPalette.Webignite };
        store.SetSetting("dark-look-moved", true);
    }

    /// <summary>The What's new note last shown on this PC (<see cref="Webignite.Core.WhatsNew"/>), so each shows once.</summary>
    public string? WhatsNewSeen
    {
        get => store.GetSetting<string>("whats-new-seen");
        set => store.SetSetting("whats-new-seen", value);
    }

    public DocumentSettings Documents
    {
        get => store.GetSetting<DocumentSettings>("documents") ?? new DocumentSettings();
        set
        {
            var was = UsesXero;
            store.SetSetting("documents", value);
            if (UsesXero != was)
                XeroSwitched?.Invoke();
        }
    }

    /// <summary>
    /// Whether Xero is used (Settings, Xero, Use Xero; <see cref="Webignite.Core.Xero.XeroSwitch"/>): never chosen,
    /// on where a Xero app was set up and off on a new install. Off, nothing is read from or written to Xero.
    /// </summary>
    public bool UsesXero => Webignite.Core.Xero.XeroSwitch.IsOn(Documents.UseXero, Xero.ClientId is { Length: > 0 } || Xero.TenantId is { Length: > 0 });

    /// <summary>Raised when Xero is switched on or off, here or on the other PC once its settings arrive; Xero's parts show or hide at once.</summary>
    public event Action? XeroSwitched;

    /// <summary>Tells everything showing Xero's parts to look again, as when the other PC's settings arrive.</summary>
    public void SayXeroSwitched() => XeroSwitched?.Invoke();

    public TaskSettings Tasks
    {
        get => store.GetSetting<TaskSettings>("tasks") ?? new TaskSettings();
        set => store.SetSetting("tasks", value);
    }

    /// <summary>Whether the sidebar is tucked away and which of its groups are folded.</summary>
    public SidebarLayout? Sidebar
    {
        get => store.GetSetting<SidebarLayout>("sidebar");
        set => store.SetSetting("sidebar", value);
    }

    /// <summary>The folders Claude and ChatGPT may attach files from and save attachments into. Kept on this PC only.</summary>
    public AssistantFolders AssistantFolders
    {
        get => store.GetSetting<AssistantFolders>(AssistantFiles.SettingName) ?? new AssistantFolders();
        set => store.SetSetting(AssistantFiles.SettingName, value);
    }

    /// <summary>The file explorer: where client folders live, and how folders are shown.</summary>
    public Webignite.Core.Files.FileSettings Files
    {
        get => store.GetSetting<Webignite.Core.Files.FileSettings>("files") ?? new Webignite.Core.Files.FileSettings();
        set => store.SetSetting("files", value);
    }

    /// <summary>The screenshot shortcut and where screenshots are saved.</summary>
    public Webignite.Core.Notes.NoteSettings Notes
    {
        get => store.GetSetting<Webignite.Core.Notes.NoteSettings>("notes") ?? new Webignite.Core.Notes.NoteSettings();
        set => store.SetSetting("notes", value);
    }

    /// <summary>The palette being built in the Colours tool.</summary>
    public Webignite.Core.Tools.PaletteSettings Palette
    {
        get => store.GetSetting<Webignite.Core.Tools.PaletteSettings>("palette") ?? new Webignite.Core.Tools.PaletteSettings();
        set => store.SetSetting("palette", value);
    }

    /// <summary>Saved blocks of text to paste anywhere.</summary>
    public Webignite.Core.Tools.SnippetSettings Snippets
    {
        get => store.GetSetting<Webignite.Core.Tools.SnippetSettings>("snippets") ?? new Webignite.Core.Tools.SnippetSettings();
        set => store.SetSetting("snippets", value);
    }

    /// <summary>The folder tidy-up's rules and the folder it looks through.</summary>
    public Webignite.Core.Files.TidySettings Tidy
    {
        get => store.GetSetting<Webignite.Core.Files.TidySettings>("folder-tidy") ?? new Webignite.Core.Files.TidySettings();
        set => store.SetSetting("folder-tidy", value);
    }

    /// <summary>The programs, folders and websites on the launcher.</summary>
    public Webignite.Core.Tools.LauncherSettings Launcher
    {
        get => store.GetSetting<Webignite.Core.Tools.LauncherSettings>("launcher") ?? new Webignite.Core.Tools.LauncherSettings();
        set => store.SetSetting("launcher", value);
    }

    /// <summary>Alarms, a running countdown and the places whose time is shown.</summary>
    public Webignite.Core.Tools.ClockSettings Clock
    {
        get => store.GetSetting<Webignite.Core.Tools.ClockSettings>("clock") ?? new Webignite.Core.Tools.ClockSettings();
        set => store.SetSetting("clock", value);
    }

    /// <summary>The last exchange rates read, used until they are half a day old and without internet.</summary>
    public Webignite.Core.Tools.ExchangeRates ExchangeRates
    {
        get => store.GetSetting<Webignite.Core.Tools.ExchangeRates>("exchange-rates") ?? new Webignite.Core.Tools.ExchangeRates();
        set => store.SetSetting("exchange-rates", value);
    }

    public Webignite.Core.Tools.ScreenshotSettings Screenshots
    {
        get => store.GetSetting<Webignite.Core.Tools.ScreenshotSettings>("screenshots") ?? new Webignite.Core.Tools.ScreenshotSettings();
        set => store.SetSetting("screenshots", value);
    }

    /// <summary>The signature drawn once for signing PDFs, as a PNG with a see-through background. Kept encrypted with the rest.</summary>
    public byte[]? Signature
    {
        get => store.GetSetting<SignatureSetting>("signature")?.Png;
        set => store.SetSetting("signature", new SignatureSetting(value));
    }

    /// <summary>Files opened lately from Files, newest first, for Recents in its side list.</summary>
    /// <summary>Colours picked lately, newest first, as codes like #E8590C.</summary>
    public IReadOnlyList<string> RecentColours
    {
        get => store.GetSetting<List<string>>("recent-colours") ?? [];
        set => store.SetSetting("recent-colours", value.ToList());
    }

    /// <summary>Mark-up's pen colours picked lately, newest first (hex); the three starting pens until one is picked.</summary>
    public IReadOnlyList<string> MarkupColours
    {
        get => store.GetSetting<List<string>>("markup-colours") ?? [.. Webignite.Core.Tools.MarkColour.Starting];
        set => store.SetSetting("markup-colours", value.ToList());
    }

    /// <summary>Mark-up's colour wheel shows the soft (pastel) versions of its colours.</summary>
    public bool MarkupPastel
    {
        get => store.GetSetting<bool?>("markup-pastel") ?? false;
        set => store.SetSetting("markup-pastel", value);
    }

    public IReadOnlyList<string> FileRecents
    {
        get => store.GetSetting<List<string>>("file-recents") ?? [];
        set => store.SetSetting("file-recents", value.ToList());
    }

    /// <summary>The tags for files and folders in Files, with their colours. Which files carry them is in the file_tags table.</summary>
    public IReadOnlyList<Webignite.Core.Files.FileTag> FileTags
    {
        get => store.GetSetting<List<Webignite.Core.Files.FileTag>>("file-tags") ?? [.. Webignite.Core.Files.FileTags.Defaults];
        set => store.SetSetting("file-tags", value.ToList());
    }

    /// <summary>The tabs that were open and which was showing.</summary>
    public Webignite.Core.Layout.TabSettings Tabs
    {
        get => store.GetSetting<Webignite.Core.Layout.TabSettings>("tabs") ?? new Webignite.Core.Layout.TabSettings();
        set => store.SetSetting("tabs", value);
    }

    /// <summary>Window size, position and last page, saved when the app closes.</summary>
    public WindowPlacement? Window
    {
        get => store.GetSetting<WindowPlacement>("window");
        set => store.SetSetting("window", value);
    }

    /// <summary>The mail categories you made, with their colours. The mail itself carries them as keywords on the server.</summary>
    /// <summary>The projects Mail's folder list shows (picked by hand) and whether the list is folded.</summary>
    public MailProjectSettings MailProjects
    {
        get => store.GetSetting<MailProjectSettings>("mail-projects") ?? new MailProjectSettings();
        set => store.SetSetting("mail-projects", value);
    }

    /// <summary>Bank statement lines already brought in, and what was learnt from corrections (on this PC).</summary>
    public Webignite.Core.Finance.BankSettings Bank
    {
        get => store.GetSetting<Webignite.Core.Finance.BankSettings>("bank") ?? new Webignite.Core.Finance.BankSettings();
        set => store.SetSetting("bank", value);
    }

    /// <summary>The colours the person added to the shared list offered everywhere a colour is picked (<see cref="Webignite.Core.Layout.ColourLibrary"/>). Shared with the other PC.</summary>
    public Webignite.Core.Layout.ColourLibrarySettings ColourLibrary
    {
        get => store.GetSetting<Webignite.Core.Layout.ColourLibrarySettings>(Webignite.Core.Layout.ColourLibrary.SettingName) ?? new Webignite.Core.Layout.ColourLibrarySettings();
        set
        {
            store.SetSetting(Webignite.Core.Layout.ColourLibrary.SettingName, value);
            ColoursChanged?.Invoke();
        }
    }

    /// <summary>The colours of the top bar's areas, entry kinds and task labels, and what calendar chips are coloured by (<see cref="Webignite.Core.Layout.ColourCoding"/>). Shared with the other PC.</summary>
    public Webignite.Core.Layout.ColourCodingSettings ColourCoding
    {
        get => store.GetSetting<Webignite.Core.Layout.ColourCodingSettings>(Webignite.Core.Layout.ColourCoding.SettingName) ?? new Webignite.Core.Layout.ColourCodingSettings();
        set
        {
            store.SetSetting(Webignite.Core.Layout.ColourCoding.SettingName, value);
            ColoursChanged?.Invoke();
        }
    }

    /// <summary>Raised when the colour list or a colour-coding choice changes here, so the top bar takes an area's new colour at once.</summary>
    public event Action? ColoursChanged;

    public IReadOnlyList<MailCategory> MailCategories
    {
        get => store.GetSetting<List<MailCategory>>(Webignite.Core.Mail.MailCategories.SettingName) ?? [];
        set => store.SetSetting(Webignite.Core.Mail.MailCategories.SettingName, value.ToList());
    }

    /// <summary>Standard packages and items, for filling in quotes and invoices with one click.</summary>
    public IReadOnlyList<PriceEntry> PriceList
    {
        get => store.GetSetting<List<PriceEntry>>("price-list") ?? [];
        set => store.SetSetting("price-list", value.ToList());
    }

    /// <summary>When each customer last had a statement, so it's offered once a month.</summary>
    /// <summary>People whose mail needs no reply, up to the mail waved off (see <c>MorningSummary.NoReply</c>).</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> NoReplyNeeded
    {
        get => store.GetSetting<Dictionary<string, DateTimeOffset>>("no-reply-needed") ?? [];
        set => store.SetSetting("no-reply-needed", new Dictionary<string, DateTimeOffset>(value));
    }

    public IReadOnlyDictionary<string, DateOnly> StatementsSent
    {
        get => store.GetSetting<Dictionary<string, DateOnly>>("statements-sent") ?? [];
        set => store.SetSetting("statements-sent", new Dictionary<string, DateOnly>(value));
    }

    /// <summary>The invoice and quote email wording, pasted from Xero.</summary>
    public EmailTemplates EmailTemplates
    {
        get => store.GetSetting<EmailTemplates>("email-templates") ?? new EmailTemplates();
        set => store.SetSetting("email-templates", value);
    }

    /// <summary>The wording of the mails a project sends its client, the same for the whole workspace.</summary>
    public Webignite.Core.Projects.ProjectMails ProjectMails
    {
        get => store.GetSetting<Webignite.Core.Projects.ProjectMails>(Webignite.Core.Projects.ProjectMails.SettingName) ?? new Webignite.Core.Projects.ProjectMails();
        set => store.SetSetting(Webignite.Core.Projects.ProjectMails.SettingName, value);
    }

    /// <summary>How the income projection works out what is expected and what came in.</summary>
    public IncomePlan IncomePlan
    {
        get => store.GetSetting<IncomePlan>("income-plan") ?? new IncomePlan();
        set => store.SetSetting("income-plan", value);
    }

    public XeroSettings Xero
    {
        get => store.GetSetting<XeroSettings>("xero") ?? new XeroSettings();
        set
        {
            var clientChanged = value.ClientId != Xero.ClientId;
            store.SetSetting("xero", value);
            if (clientChanged)
                XeroClientChanged?.Invoke();
        }
    }

    /// <summary>Raised when the Xero Client ID changes, so the sign-in session is started afresh.</summary>
    public event Action? XeroClientChanged;

    public BackupSettings Backups
    {
        get => store.GetSetting<BackupSettings>("backups") ?? new BackupSettings();
        set => store.SetSetting("backups", value);
    }

    /// <summary>Earlier speed tests per domain, for "up from 38" and client reports.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<SpeedRun>> SpeedHistory
    {
        get => store.GetSetting<Dictionary<string, List<SpeedRun>>>("speed-history")?
            .ToDictionary(h => h.Key, h => (IReadOnlyList<SpeedRun>)h.Value) ?? [];
        set => store.SetSetting("speed-history", value.ToDictionary(h => h.Key, h => h.Value.ToList()));
    }

    /// <summary>
    /// The colours the person gave to cards around the app, by the name each card is known under
    /// (<see cref="Controls.TileColours"/>). Widgets on their own pages keep theirs with the page.
    /// </summary>
    public IReadOnlyDictionary<string, Webignite.Core.Layout.TileLook> TileLooks
    {
        get => store.GetSetting<Dictionary<string, Webignite.Core.Layout.TileLook>>("tile-looks") ?? [];
        set => store.SetSetting("tile-looks", value.ToDictionary(l => l.Key, l => l.Value));
    }

    /// <summary>How the person is reminded of tasks and events with a time, and whether notes also show as Windows notifications.</summary>
    public Webignite.Core.Calendar.ReminderSettings Reminders
    {
        get => store.GetSetting<Webignite.Core.Calendar.ReminderSettings>("reminders") ?? new Webignite.Core.Calendar.ReminderSettings();
        set => store.SetSetting("reminders", value);
    }

    /// <summary>Where clients were dragged to on the Studio map, by client id; a client not in it sits where the layout puts it.</summary>
    public IReadOnlyDictionary<string, Webignite.Core.Studio.MapPlace> StudioPlaces
    {
        get => store.GetSetting<Dictionary<string, Webignite.Core.Studio.MapPlace>>("studio-places") ?? [];
        set => store.SetSetting("studio-places", value.ToDictionary(p => p.Key, p => p.Value));
    }

    /// <summary>Clients left off the Studio pages: contacts that came in from the books but aren't clients, such as a payment provider.</summary>
    public IReadOnlyList<string> StudioHidden
    {
        get => store.GetSetting<List<string>>("studio-hidden") ?? [];
        set => store.SetSetting("studio-hidden", value.ToList());
    }

    /// <summary>The person's own Google key for PageSpeed tests (free from Google); empty to test without one.</summary>
    public string SpeedKey
    {
        get => store.GetSetting<string>("speed-key") ?? "";
        set => store.SetSetting("speed-key", value.Trim());
    }

    /// <summary>Which websites are watched for being down or an expiring certificate, and what was found.</summary>
    public UptimeSettings Uptime
    {
        get => store.GetSetting<UptimeSettings>("uptime") ?? new UptimeSettings();
        set => store.SetSetting("uptime", value);
    }

    /// <summary>Light or dark, which dark look, and how much the app moves.</summary>
    public AppearanceSettings Appearance
    {
        // A PC that had the Menu button, which is no longer offered, gets the dock.
        get => store.GetSetting<AppearanceSettings>("appearance") is { } saved
            ? saved with { Menu = Webignite.Core.Layout.MenuKinds.Offered(saved.Menu) } : new AppearanceSettings();
        set
        {
            store.SetSetting("appearance", value);
            AppearanceChanged?.Invoke(value);
        }
    }

    /// <summary>The main window listens, so a change in Settings shows straight away.</summary>
    public event Action<AppearanceSettings>? AppearanceChanged;

    /// <summary>The column widths dragged in a table's heading, by table (<see cref="Webignite.Core.Layout.TableColumns.Save"/>). On this PC.</summary>
    public string? TableWidths(string table) =>
        store.GetSetting<Dictionary<string, string>>("tables")?.GetValueOrDefault(table);

    public void SetTableWidths(string table, string widths)
    {
        var all = store.GetSetting<Dictionary<string, string>>("tables") ?? [];
        all[table] = widths;
        store.SetSetting("tables", all);
    }

    /// <summary>How the panes of a page are arranged, by page, for pages that have panes.</summary>
    public PanelLayout? PanelLayout(string page) =>
        store.GetSetting<Dictionary<string, PanelLayout>>("panels")?.GetValueOrDefault(page);

    public SectionLayout? SectionLayout(string page) =>
        store.GetSetting<Dictionary<string, SectionLayout>>("sections")?.GetValueOrDefault(page);

    public void SetSectionLayout(string page, SectionLayout layout)
    {
        var all = store.GetSetting<Dictionary<string, SectionLayout>>("sections") ?? [];
        all[page] = layout;
        store.SetSetting("sections", all);
    }

    public void SetPanelLayout(string page, PanelLayout layout)
    {
        var all = store.GetSetting<Dictionary<string, PanelLayout>>("panels") ?? [];
        all[page] = layout;
        store.SetSetting("panels", all);
    }

    /// <summary>People mail was sent to from this PC, the newest first, so they are suggested when an address is typed.</summary>
    public IReadOnlyList<Webignite.Core.Mail.Mailed> MailedTo
    {
        get => store.GetSetting<List<Webignite.Core.Mail.Mailed>>("mail-sent-to") ?? [];
        set => store.SetSetting("mail-sent-to", value.ToList());
    }

    /// <summary>Money that may come in, typed by hand on Money's Expected tab. This PC's own: not one of the shared settings, so it never syncs.</summary>
    public IReadOnlyList<Webignite.Core.Finance.ExpectedIncome> ExpectedIncome
    {
        get => store.GetSetting<List<Webignite.Core.Finance.ExpectedIncome>>("expected-income") ?? [];
        set => store.SetSetting("expected-income", value.ToList());
    }

    /// <summary>Lines dismissed from Needs you, by what each is about, with the day it was dismissed. This PC's own.</summary>
    public IReadOnlyDictionary<string, DateOnly> NeedsYouDismissed
    {
        get => store.GetSetting<Dictionary<string, DateOnly>>("needs-you-dismissed") ?? [];
        set => store.SetSetting("needs-you-dismissed", value.ToDictionary(d => d.Key, d => d.Value));
    }

    /// <summary>Things on Today's list hidden for the day they were on: "2026-11-17|Event|id". This PC's own.</summary>
    public IReadOnlyList<string> TodayDismissed
    {
        get => store.GetSetting<List<string>>("today-dismissed") ?? [];
        set => store.SetSetting("today-dismissed", value.ToList());
    }

    /// <summary>The notes the app showed, kept under the bell until dismissed. This PC's own.</summary>
    public IReadOnlyList<Webignite.Core.Overview.KeptNote> NoteHistory
    {
        get => store.GetSetting<List<Webignite.Core.Overview.KeptNote>>("note-history") ?? [];
        set => store.SetSetting("note-history", value.ToList());
    }

    /// <summary>A mail being written opens in a window of its own; off keeps it inside the Mail page. On until switched off. This PC's own.</summary>
    public bool ComposeInWindow
    {
        get => store.GetSetting<bool?>("mail-compose-window") ?? true;
        set => store.SetSetting<bool?>("mail-compose-window", value);
    }

    /// <summary>Where and how big a mail's own window was last left on this PC (<see cref="Webignite.Core.Layout.WindowFit"/>).</summary>
    public Webignite.Core.Layout.ComposePlace? ComposePlace
    {
        get => store.GetSetting<Webignite.Core.Layout.ComposePlace>(Webignite.Core.Layout.WindowFit.SettingName);
        set => store.SetSetting(Webignite.Core.Layout.WindowFit.SettingName, value);
    }

    /// <summary>The demo walkthrough shows its keys (Space, the arrows, Esc) faintly in a corner; off for a clean recording.</summary>
    public bool TourShowsKeys
    {
        get => store.GetSetting<bool?>("tour-shows-keys") ?? true;
        set => store.SetSetting<bool?>("tour-shows-keys", value);
    }

    /// <summary>Mail set to send later, waiting as drafts.</summary>
    public SendLaterSettings SendLater
    {
        get => store.GetSetting<SendLaterSettings>("mail-send-later") ?? new SendLaterSettings();
        set => store.SetSetting("mail-send-later", value);
    }

    /// <summary>Text written often, put into a mail from the editor.</summary>
    public IReadOnlyList<SavedReply> SavedReplies
    {
        get => store.GetSetting<List<SavedReply>>("mail-saved-replies") ?? [];
        set => store.SetSetting("mail-saved-replies", value.ToList());
    }

    /// <summary>You and your partner, for projects: who made and changed what.</summary>
    public TeamSettings Team
    {
        get => store.GetSetting<TeamSettings>("team") ?? new TeamSettings();
        set => store.SetSetting("team", value);
    }

    /// <summary>Projects kept to start others from.</summary>
    /// <summary>The person's own pages and the widgets on each, in the order the sidebar lists them.</summary>
    public IReadOnlyList<MyPage> MyPages
    {
        get => store.GetSetting<List<MyPage>>("my-pages") ?? [];
        set => store.SetSetting("my-pages", value.ToList());
    }

    /// <summary>The widgets the person put on Overview, under its own parts; null until they add one.</summary>
    public MyPage? OverviewBoard
    {
        get => store.GetSetting<MyPage>("overview-board");
        set => store.SetSetting("overview-board", value ?? OverviewParts.EmptyBoard());
    }

    /// <summary>Which of Overview's own parts show.</summary>
    public OverviewParts OverviewParts
    {
        get => store.GetSetting<OverviewParts>("overview-parts") ?? new OverviewParts();
        set => store.SetSetting("overview-parts", value);
    }

    /// <summary>How quote and invoice mails look: logo, footer details, banking details and terms. Shared with the other PC.</summary>
    public MailBrand MailBrand
    {
        get => store.GetSetting<MailBrand>("mail-brand") ?? new MailBrand();
        set => store.SetSetting("mail-brand", value);
    }

    /// <summary>Each company's own branding for its quotes and invoices (logo, footer, bank details), by company id. Shared with the other PC.</summary>
    public IReadOnlyDictionary<string, MailBrand> CompanyBrands
    {
        get => store.GetSetting<Dictionary<string, MailBrand>>("company-brands") ?? [];
        set => store.SetSetting("company-brands", value.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
    }

    /// <summary>A company's own branding; the shared one until it has its own.</summary>
    public MailBrand BrandFor(string? companyId) =>
        companyId is { Length: > 0 } id && CompanyBrands.TryGetValue(id, out var own) ? own : MailBrand;

    /// <summary>How quotes and invoices are laid out, per kind and company. Shared with the other PC.</summary>
    public DocumentDesigns DocumentDesigns
    {
        get => store.GetSetting<DocumentDesigns>("document-designs") ?? new DocumentDesigns();
        set => store.SetSetting("document-designs", value);
    }

    /// <summary>The letterheads and the person's own letters to start from. Shared with the other PC.</summary>
    public Webignite.Core.Letters.LetterSettings Letters
    {
        get => store.GetSetting<Webignite.Core.Letters.LetterSettings>(Webignite.Core.Letters.LetterSettings.SettingName) ?? new Webignite.Core.Letters.LetterSettings();
        set => store.SetSetting(Webignite.Core.Letters.LetterSettings.SettingName, value);
    }

    /// <summary>Designs being worked on and not saved yet, by <see cref="DocumentDesigns.Key"/>: on this PC only, and nothing is drawn with them.</summary>
    public IReadOnlyDictionary<string, DocumentDesign> DesignDrafts
    {
        get => store.GetSetting<Dictionary<string, DocumentDesign>>("document-design-drafts") ?? [];
        set => store.SetSetting("document-design-drafts", value.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
    }

    /// <summary>Saves a company's own branding; no company saves the shared one.</summary>
    public void SetBrandFor(string? companyId, MailBrand brand)
    {
        if (companyId is not { Length: > 0 } id)
        {
            MailBrand = brand;
            return;
        }
        var all = CompanyBrands.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        all[id] = brand;
        CompanyBrands = all;
    }

    /// <summary>Takes a company's own branding off: it uses the shared one again.</summary>
    public void RemoveBrandOf(string companyId) =>
        CompanyBrands = CompanyBrands.Where(p => p.Key != companyId).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    /// <summary>
    /// The folder picked for each company on this PC, by company id: never shared, as a folder on one PC means nothing
    /// on another. Empty text is one emptied here, whatever another PC had.
    /// </summary>
    public IReadOnlyDictionary<string, string> CompanyFolders
    {
        get => store.GetSetting<Dictionary<string, string>>("company-folders") ?? [];
        set => store.SetSetting("company-folders", value.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
    }

    /// <summary>
    /// A company's own folder on this PC, or none. One kept with the company, as earlier versions shared it, counts only
    /// where it is there.
    /// </summary>
    public string? FolderOf(Webignite.Core.People.Company company)
    {
        if (CompanyFolders.TryGetValue(company.Id, out var here))
            return here.Length > 0 ? here : null;
        return company.Folder is { Length: > 0 } shared && Directory.Exists(shared) ? shared : null;
    }

    /// <summary>Where this PC is in the setup guide; null when it was never started here.</summary>
    public Webignite.Core.Accounts.SetupProgress? SetupGuide
    {
        get => store.GetSetting<Webignite.Core.Accounts.SetupProgress>("setup-guide");
        set => store.SetSetting("setup-guide", value);
    }

    public IReadOnlyList<ProjectTemplate> ProjectTemplates
    {
        get => store.GetSetting<List<ProjectTemplate>>("project-templates") ?? [];
        set => store.SetSetting("project-templates", value.ToList());
    }

    /// <summary>How Calendar and Planner were sized by dragging.</summary>
    public CalendarSizes CalendarSizes
    {
        get => store.GetSetting<CalendarSizes>("calendar-sizes") ?? new CalendarSizes();
        set => store.SetSetting("calendar-sizes", value);
    }

    /// <summary>How Planner's Home was left: which projects its Projects card shows.</summary>
    /// <summary>ChatGPT's tunnel on this PC: its id and whether it runs. The key is in Windows Credential Manager.</summary>
    public ChatGptTunnelSettings ChatGptTunnel
    {
        get => store.GetSetting<ChatGptTunnelSettings>("chatgpt-tunnel") ?? new ChatGptTunnelSettings();
        set => store.SetSetting("chatgpt-tunnel", value);
    }

    /// <summary>
    /// The mailboxes whose folders are dropped down in Mail's folder list, by id; the rest show only their name
    /// (<c>MailboxFolding</c>). The old <c>mail-folded</c> setting is no longer read: every mailbox starts folded.
    /// </summary>
    public IReadOnlyList<string> OpenedMailboxes
    {
        get => store.GetSetting<List<string>>("mail-opened") ?? [];
        set => store.SetSetting("mail-opened", value.ToList());
    }

    /// <summary>The mailboxes whose own folders are dropped down under their Folders row in Mail's folder list, by id.</summary>
    public IReadOnlyList<string> OpenedMailboxFolders
    {
        get => store.GetSetting<List<string>>("mail-folders-opened") ?? [];
        set => store.SetSetting("mail-folders-opened", value.ToList());
    }

    /// <summary>
    /// The person's folders whose folders inside are dropped down in Mail's folder list, by mailbox and path
    /// (<c>MailboxFolding.FolderKey</c>); the rest start folded.
    /// </summary>
    public IReadOnlyList<string> OpenedMailFolders
    {
        get => store.GetSetting<List<string>>("mail-subfolders-opened") ?? [];
        set => store.SetSetting("mail-subfolders-opened", value.ToList());
    }

    /// <summary>The order the mailboxes were dragged into in Mail's folder list, by id (<c>MailboxOrder</c>).</summary>
    public IReadOnlyList<string> MailboxOrder
    {
        get => store.GetSetting<List<string>>("mail-order") ?? [];
        set => store.SetSetting("mail-order", value.ToList());
    }

    public HomeSettings Home
    {
        get => store.GetSetting<HomeSettings>("planner-home") ?? new HomeSettings();
        set => store.SetSetting("planner-home", value);
    }

    /// <summary>Each project's own list or board, sort, grouping and folded headings, by project id.</summary>
    public IReadOnlyDictionary<string, ProjectLayout> ProjectLayouts
    {
        get => store.GetSetting<Dictionary<string, ProjectLayout>>("project-layouts") ?? [];
        set => store.SetSetting("project-layouts", value.ToDictionary(p => p.Key, p => p.Value));
    }

    /// <summary>How All projects on the Projects page was left on this PC: its sort, filters and grouping.</summary>
    public Webignite.Core.Projects.GlanceSettings ProjectGlanceView
    {
        get => store.GetSetting<Webignite.Core.Projects.GlanceSettings>(Webignite.Core.Projects.ProjectGlance.SettingName) ?? new Webignite.Core.Projects.GlanceSettings();
        set => store.SetSetting(Webignite.Core.Projects.ProjectGlance.SettingName, value);
    }

    /// <summary>List or board on the Projects page, for a project not yet shown either way.</summary>
    public ProjectViewSettings ProjectView
    {
        get => store.GetSetting<ProjectViewSettings>("project-view") ?? new ProjectViewSettings();
        set => store.SetSetting("project-view", value);
    }

    /// <summary>Spell check while writing a mail.</summary>
    public SpellCheckSettings SpellCheck
    {
        get => store.GetSetting<SpellCheckSettings>("spell-check") ?? new SpellCheckSettings();
        set => store.SetSetting("spell-check", value);
    }

    /// <summary>Whole mails kept to start others from, put in from the editor's Templates menu.</summary>
    public IReadOnlyList<MailTemplate> MailTemplates
    {
        get => store.GetSetting<List<MailTemplate>>("mail-templates") ?? [];
        set => store.SetSetting("mail-templates", value.ToList());
    }

    /// <summary>Snoozed mail waiting in the Snoozed folder, and mail that came back from snooze lately.</summary>
    public SnoozeSettings Snooze
    {
        get => store.GetSetting<SnoozeSettings>("mail-snooze") ?? new SnoozeSettings();
        set => store.SetSetting("mail-snooze", value);
    }

    /// <summary>Mail rules and how far through each inbox they have looked.</summary>
    /// <summary>Changes the mail rules from what is stored now: assistants change them too, from a program of their own.</summary>
    public void ChangeMailRules(Func<MailRuleSettings, MailRuleSettings> change) =>
        store.ChangeSetting<MailRuleSettings>(MailRuleSettings.SettingName, now => change(now ?? new MailRuleSettings()));

    public MailRuleSettings MailRules
    {
        get => store.GetSetting<MailRuleSettings>(MailRuleSettings.SettingName) ?? new MailRuleSettings();
        set => store.SetSetting(MailRuleSettings.SettingName, value);
    }

    /// <summary>How the message list looks: which lists show one row per mail rather than conversations.</summary>
    public MailViewSettings MailView
    {
        get => store.GetSetting<MailViewSettings>("mail-view") ?? new MailViewSettings();
        set => store.SetSetting("mail-view", value);
    }

    /// <summary>How often mail is checked in the background, and what was already announced.</summary>
    public MailCheckSettings MailCheck
    {
        get => store.GetSetting<MailCheckSettings>("mail-check") ?? new MailCheckSettings();
        set => store.SetSetting("mail-check", value);
    }
}

/// <summary>The saved signature, as stored.</summary>
public sealed record SignatureSetting(byte[]? Png);

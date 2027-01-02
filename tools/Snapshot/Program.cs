using System.Security.Cryptography;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Layout;
using Webignite.Core.Documents;
using Webignite.Data;
using Webignite.Desktop;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;
using Webignite.Xero.Auth;
using Webignite.Core;
using Webignite.Core.Accounts;

// Usage: dotnet run --project tools/Snapshot -- <output folder> [mac]
// With "mac" the app is drawn as a Mac shows it (docs/mac.md). The checks press Ctrl and look for Windows' tools and
// words, so there those that don't hold are listed but don't fail the run; a screen that can't be drawn still does.
// Uses a throwaway database with sample documents, never the real one.
var output = args.Length > 0 ? args[0] : "screenshots";
Here.IsMac = args.Contains("mac");
Directory.CreateDirectory(output);
var data = Directory.CreateTempSubdirectory("webignite-snapshot-").FullName;
var snapshotKey = RandomNumberGenerator.GetBytes(32);
var store = new LocalStore(Path.Combine(data, "snapshot.db"), new Vault(snapshotKey));
// The DNS tool never reaches the network here: what it shows is handed to it below.
var noDns = new Webignite.Services.DnsClient(
    (_, _, _) => Task.FromException<byte[]>(new HttpRequestException("Couldn't look that up. Check the internet connection.")),
    (_, _, _) => Task.FromException<byte[]>(new System.Net.Sockets.SocketException()));
// Nor does the site crawler: its client answers every address with "no such server".
var noWeb = new Webignite.Services.SiteCrawler(new HttpClient(new NoWeb()));
// WebView2 is Windows only, so the web tools get a stand-in browser here, or none at all to see what they say then.
var browserThere = false;
StandInBrowser? standInBrowser = null;
StandInReader? standInReader = null;
var services = new AppServices(store)
{
    TokenStore = new MemoryTokenStore(), VaultKeySource = () => snapshotKey, Dns = noDns, Crawler = noWeb,
    NewBrowser = () => browserThere ? standInBrowser = new StandInBrowser() : null,
    NewPageReader = () => browserThere ? standInReader = new StandInReader() : null,
};
services.Settings.Backups = new Webignite.Core.Backups.BackupSettings { Folder = Path.Combine(data, "OneDrive", "Webignite backups") };
// Client folders as on Eddie's PC (C:\Projects), with a few files in them, for Files and the client pages.
var projects = Path.Combine(data, "Projects");
services.Settings.Files = new Webignite.Core.Files.FileSettings { ClientRoot = projects };
// Mail is written inside the Mail page for these pictures; its own window is tried once, further down.
services.Settings.ComposeInWindow = false;
App.Services = services;
// Xero is used in these pictures, as it is on Eddie's PCs; it is switched off near the end to see what changes.
services.Settings.Documents = services.Settings.Documents with { UseXero = true };

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

Sample("Kendal Coffee Roasters", DocumentKind.Invoice, ("Website hosting, November", 1, 450m), ("Content updates (hours)", 3.5m, 650m));
Sample("Fairfield Physio", DocumentKind.Invoice, ("Monthly SEO", 1, 2800m));
store.Save(store.List(DocumentKind.Invoice)[0] with { Status = DocumentStatus.InXero, Xero = store.List(DocumentKind.Invoice)[0].Xero with { Number = "INV-0107" } });
Sample("Fairfield Physio", DocumentKind.Invoice, ("Monthly SEO, September", 1, 2800m));
Sample("Bramley Builders", DocumentKind.Invoice, ("Website deposit", 1, 7250m));
{
    var invoices = store.List(DocumentKind.Invoice).Where(d => d.Status == DocumentStatus.Draft).ToList();
    var fairfield = invoices.First(d => d.Document.Lines[0].Description.Contains("September"));
    store.Save(fairfield with {
        Status = DocumentStatus.InXero,
        Document = fairfield.Document with { DueOrExpiryDate = DateOnly.FromDateTime(DateTime.Today).AddDays(-9) },
        Xero = fairfield.Xero with
        {
            Number = "INV-0103",
            Id = "x103",
            Status = "AUTHORISED",
            AmountDue = 1300m,
            AmountPaid = 1500m,
            Checked = DateTimeOffset.Now,
        },
        Delivery = fairfield.Delivery with
        {
            Emailed = DateTimeOffset.Now.AddDays(-39),
            EmailedTo = "Lucy Dawson",
        },
});
    var bramleyInvoice = invoices.First(d => d.Document.Customer.Name == "Bramley Builders");
    store.Save(bramleyInvoice with {
        Status = DocumentStatus.InXero,
        Settled = new SettledState { On = DateTimeOffset.Now, As = Settlement.Paid },
        Xero = bramleyInvoice.Xero with
        {
            Number = "INV-0105",
            Id = "x105",
            Status = "PAID",
            AmountDue = 0m,
            AmountPaid = 7250m,
            Checked = DateTimeOffset.Now,
            PaidOn = DateOnly.FromDateTime(DateTime.Today),
        },
});
}
Sample("Bramley Builders", DocumentKind.Quote, ("New website, 6 pages", 1, 14500m), ("Logo refresh", 1, 3200m));

services.Settings.PriceList = PriceList.Save(PriceList.Save(PriceList.Save([], "Website, 6 pages",
    [new Line { Description = "Design and build, 6 pages", Quantity = 1, UnitPrice = 12500m }, new Line { Description = "Hosting, first year", Quantity = 1, UnitPrice = 2000m }]),
    "Monthly SEO", [new Line { Description = "Monthly SEO", Quantity = 1, UnitPrice = 2800m }]),
    "Hosting, yearly", [new Line { Description = "Website hosting, 12 months", Quantity = 1, UnitPrice = 2400m }]);
// Pages change at once here: the script doesn't wait for fades to finish.
// A new install opens with the dock, and there is no sidebar any more. This run starts as a PC that had saved the
// sidebar, which now reads as the dock; the memory check (tools/Measure) starts the app as a new install does.
var startsWithDock = new AppearanceSettings().Menu == Webignite.Core.Layout.MenuKind.Dock;
services.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off, Menu = Webignite.Core.Layout.MenuKind.Sidebar, Places = Webignite.Core.Layout.MenuPlaces.Both };
// WEBIGNITE_SNAPSHOT_STYLE=Airy draws every screen in that style, to go through a style page by page. Left unset,
// as in CI, the screens are Classic.
if (Enum.TryParse<LookStyle>(Environment.GetEnvironmentVariable("WEBIGNITE_SNAPSHOT_STYLE"), out var wholeRunStyle))
    services.Settings.Appearance = services.Settings.Appearance with { Style = wholeRunStyle };
var vm = new MainViewModel(services);
var window = new MainWindow { DataContext = vm, Width = 1280, Height = 860 };
window.Show();

void Open(Page page) => vm.GoTo(page);

// Calendar on its week (the Week page was folded into Calendar), and back on its month.
PlannerViewModel WeekPage()
{
    Open(Page.Calendar);
    var calendar = (CalendarViewModel)vm[Page.Calendar].Main.Page;
    calendar.IsWeek = true;
    Dispatcher.UIThread.RunJobs();
    return calendar.Week!;
}
void MonthAgain() => ((CalendarViewModel)vm[Page.Calendar].Main.Page).IsWeek = false;

// Checks along the way. Each failure is listed, and the run ends with an error so CI shows it.
var failures = new List<string>();
void Check(string what, bool ok)
{
    Console.WriteLine((ok ? "OK    " : "FAIL  ") + what);
    if (!ok)
        failures.Add(what);
}

// Methods of their own, so the tools assembly is only read when they run, as in the app.
static int PdfPageCount(string path) => Webignite.Tools.PdfText.Pages(File.ReadAllBytes(path));

static string PdfReadText(string path) => Webignite.Tools.PdfText.Read(File.ReadAllBytes(path));

// A method of its own, so the tools assembly is only read when this runs, as in the app.
static void ShrinkPhotos(string photos, ToolsViewModel tools)
{
    long before = 0, after = 0;
    foreach (var photo in Directory.GetFiles(photos).Order())
    {
        var shrunk = Webignite.Tools.ImageShrinker.Shrink(photo, new Webignite.Core.Tools.ImageJob());
        if (shrunk.Problem is not null)
            throw new InvalidOperationException(shrunk.Problem);
        Console.WriteLine($"Shrunk {Path.GetFileName(photo)} to {shrunk.Output} {shrunk.Width}x{shrunk.Height}");
        before += shrunk.Before;
        after += shrunk.After;
        tools.Images.ImageResults.Add(new ImageResultRow(shrunk));
        tools.Images.ImageFolder = Path.GetDirectoryName(shrunk.Output);
    }
    tools.Images.ImageMessage = $"2 images saved in the web folder: {Webignite.Core.Tools.ImageRules.Saving(before, after)}.";
}

// Light by design: opening the app builds Overview and nothing else, and reads no heavy tool from disk.
Dispatcher.UIThread.RunJobs();
Check("Opening the app builds Overview and no other page", vm.Open.Where(h => h.IsBuilt).Select(h => h.Key).SequenceEqual([Page.Overview]));
{
    string[] heavy = ["Webignite.Tools", "QRCoder", "HtmlRenderer", "Avalonia.HtmlRenderer"];
    var loaded = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name ?? "").Where(heavy.Contains).ToList();
    Check("Opening the app loads no heavy tool" + (loaded.Count > 0 ? " (loaded: " + string.Join(", ", loaded) + ")" : ""), loaded.Count == 0);
}

// A QR code as a picture. Kept in its own method so the QR library loads only when a shot needs it,
// not when this program starts (the check above counts what opening the app loads).
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
static Avalonia.Media.Imaging.Bitmap QrPicture(string text)
{
    using var png = new MemoryStream(Webignite.Tools.QrCodes.Png(text, 6));
    return new Avalonia.Media.Imaging.Bitmap(png);
}

// Waits for work that finishes off the screen's thread, keeping the screen's own jobs running meanwhile.
void Wait(Task task, string what)
{
    var until = DateTime.UtcNow.AddSeconds(10);
    while (!task.IsCompleted && DateTime.UtcNow < until)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }
    Dispatcher.UIThread.RunJobs();
    Check(what, task.IsCompletedSuccessfully);
}

// Runs the screen's jobs until something is true, or ten seconds pass. Says whether it came true.
bool Until(Func<bool> done)
{
    var until = DateTime.UtcNow.AddSeconds(10);
    while (!done() && DateTime.UtcNow < until)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(15);
    }
    Dispatcher.UIThread.RunJobs();
    return done();
}

void Save(string name)
{
    Dispatcher.UIThread.RunJobs();
    using var frame = window.CaptureRenderedFrame();
    using var file = File.Create(Path.Combine(output, name + ".png"));
    frame?.Save(file, new PngBitmapEncoderOptions());
    Console.WriteLine("Saved " + name);
}
// The personal assistant tools are off in a new install, so Lists isn't in Planner's list; this run switches them
// on to draw their screens too.
Check("The personal assistant tools start switched off, Lists off the menus",
    !services.Settings.PaTools && !vm.Sidebar.PlannerItems.OfType<Module>().Any(m => m.Key is Page.Lists));
services.Settings.PaTools = true;

// The corners and room that the cards and list rows on screen have, each kind once: what a style changes. Only
// what can be seen (a hidden part takes its styles when it is next shown), and not how many or which, as a list
// draws fewer rows while they are taller and may be left scrolled elsewhere.
List<string> Shapes() => [.. AllShapes().Distinct().Order()];

List<string> AllShapes() =>
[
    .. window.GetVisualDescendants().OfType<Avalonia.Controls.Border>().Where(b => b.Classes.Contains("card") && b.IsEffectivelyVisible).Select(b => $"{b.CornerRadius} {b.Padding}"),
    .. window.GetVisualDescendants().OfType<Avalonia.Controls.ListBoxItem>().Where(i => i.IsEffectivelyVisible).Select(i => $"{i.Padding} {i.Margin} {i.CornerRadius}"),
];

// The same screen in the Airy style, to compare them. Classic is the screenshot under the plain name.
void SaveLooks(string name)
{
    var was = services.Settings.Appearance;
    Dispatcher.UIThread.RunJobs();
    var shapesBefore = Shapes();
    services.Settings.Appearance = was with { Style = LookStyle.Airy };
    Dispatcher.UIThread.RunJobs();
    Save($"look-airy-{name}");
    services.Settings.Appearance = was;
    Dispatcher.UIThread.RunJobs();
    // Drawn once more, so rows the list let go of while they were taller are back before anything is checked.
    window.CaptureRenderedFrame()?.Dispose();
    Dispatcher.UIThread.RunJobs();
    Check($"After trying the other styles on {name}, Classic is back with nothing of them switched on",
        was.Style != LookStyle.Classic || was.Sidebar != SidebarTone.Dark
        || Looks.Style == LookStyle.Classic && !window.Classes.Any(c => c.StartsWith("look-", StringComparison.Ordinal))
            && !Application.Current!.Resources.ContainsKey("Nav")
            && !Application.Current.Resources.ContainsKey("Text12"));
    // Parts that were on screen while another style was on must have their own shape again, not only new ones.
    Check($"After trying the other styles on {name}, no card or list row on screen has a shape it didn't have before",
        was.Style != LookStyle.Classic || Shapes().All(shapesBefore.Contains));
}

Save("overview-start");
// Overview on the top bar: the first tab, before Mail, lit while it is open, with no ribbon under it. On the side
// menu and the dock it is the first entry, above the groups.
{
    Open(Page.Overview);
    Dispatcher.UIThread.RunJobs();
    Check("Overview is the first tab across the top, lit while it is open, and no area's tab is",
        vm.TopTabs[0] == vm.OverviewTab && vm.OverviewTab.IsOn && !vm.AreaTabs.Any(t => t.IsOn));
    Check("Overview has no ribbon under the tabs", !vm.DrawerPart.HasRibbon);
    Check("On the menus Overview is first, above the groups",
        vm.Sidebar.OnMenus().FirstOrDefault() is Module { Key: Page.Overview, Group: null });
    var placesWere = services.Settings.Appearance;
    foreach (var (places, name) in new[] { (MenuPlaces.Both, "tabs-dock"), (MenuPlaces.Top, "tabs"), (MenuPlaces.Dock, "dock"), (MenuPlaces.Side, "side") })
    {
        services.Settings.Appearance = placesWere with { Places = places };
        Dispatcher.UIThread.RunJobs();
        if (places == MenuPlaces.Dock)
            Check("On the dock Overview is first", vm.MenuPart.Dock.FirstOrDefault()?.PageKey == "Overview");
        Save($"overview-top-{name}");
    }
    services.Settings.Appearance = placesWere;
    Dispatcher.UIThread.RunJobs();
    // Planner's ribbon goes without Overview now: it starts at My day.
    Open(Page.Calendar);
    Dispatcher.UIThread.RunJobs();
    Check("Planner's ribbon has no Overview", vm.DrawerPart.RibbonItems.FirstOrDefault()?.Page == Page.Home);
    Save("overview-top-planner-ribbon");
    Open(Page.Overview);
    Dispatcher.UIThread.RunJobs();
    SaveLooks("overview-top");
    services.Settings.Appearance = placesWere with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite };
    Dispatcher.UIThread.RunJobs();
    Save("overview-top-dark");
    services.Settings.Appearance = placesWere;
    Dispatcher.UIThread.RunJobs();
}

// The app in five areas: tabs across the top (Mail, Business, Planner, Computer, Tools), a page of tiles for
// Business, Computer and Tools, and the sidebar as the shortlist of what is pinned.
{
    Check("The menus start as a shortlist: the few everyday pages, no small tools",
        !vm.Sidebar.OnMenus().OfType<ToolLink>().Any()
        && vm.Sidebar.OnMenus().OfType<Module>().Where(m => !m.InPlanner).Select(m => m.Key).Order().SequenceEqual(
            new[] { Page.Overview, Page.Mail, Page.Billing, Page.Files, Page.Notes, Page.Settings }.Order()));
    Check("Five area tabs across the top after Overview's, Overview's lit while it is open",
        vm.AreaTabs.Select(t => t.Title).SequenceEqual(["Mail", "Planner", "Business", "Computer", "Tools"]) && vm.OverviewTab.IsOn && !vm.AreaTabs.Any(t => t.IsOn));
    Check("The areas' own pages are opened by the tabs only: never on the menus, nor among what can be put there",
        !vm.Sidebar.OnMenus().OfType<Module>().Any(m => m.IsArea) && !vm.Sidebar.CanTakeOff(vm[Page.Business]) && !vm.Sidebar.IsOnMenus("Tools"));
    Save("areas-start");
    vm.AreaTabs[2].PickCommand.Execute(null);
    var business = (AreaViewModel)vm[Page.Business].Main.Page;
    Dispatcher.UIThread.RunJobs();
    Check("Business lists its pages under Clients, the ones on the menu shown as pinned, and Contacts is with Mail instead",
        business.Groups.Select(g => g.Heading).SequenceEqual(["Clients"])
        && business.Groups[0].Tiles.Single(t => t.Title == "Clients and billing").IsPinned && business.Groups[0].Tiles.All(t => t.Title != "Contacts")
        && ToolCatalogue.AreaOf(Page.Contacts, inPlanner: false) == AppArea.Mail);
    Save("area-business");
    // Clients and billing is one entry: clients, quotes, invoices, money and what recurs are tabs across the top of it.
    {
        var billing = vm.Modules.Single(m => m.Key == Page.Billing);
        business.Groups[0].Tiles.Single(t => t.Title == "Clients and billing").OpenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("Clients and billing opens on Clients, with Clients, Quotes, Invoices, Money and Recurring as tabs above it and its menu entry lit",
            vm.Selected.Key == Page.Clients && vm.ShowBillingTabs && vm.BillingTabs.Select(t => t.Module.Title).SequenceEqual(["Clients", "Quotes", "Invoices", "Money", "Recurring"])
            && vm.BillingTabs.Single(t => t.IsOn).Module.Key == Page.Clients && ReferenceEquals(vm.SelectedNav, billing) && vm.AreaTabs[2].IsOn);
        Check("The five pages aren't on the menus themselves, and the entry has no page of its own",
            !vm.Sidebar.OnMenus().OfType<Module>().Any(m => m.Under is not null) && !billing.Main.IsBuilt);
        Save("billing-clients");
        vm.BillingTabs[2].PickCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Save("billing-invoices");
        vm.BillingTabs[1].PickCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("A tab opens its page", vm.Selected.Key == Page.Quotes && vm.BillingTabs.Single(t => t.IsOn).Module.Key == Page.Quotes && ReferenceEquals(vm.SelectedNav, billing));
        Save("billing-quotes");
        vm.BillingTabs[3].PickCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Save("billing-money");
        vm.BillingTabs[4].PickCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Save("billing-recurring");
        // Overview, not Contacts: opening Contacts this early would make its people before the sample clients exist.
        Open(Page.Overview);
        Check("Away from Clients and billing its tabs are gone", !vm.ShowBillingTabs);
        vm.SelectedNav = billing;
        Check("Clients and billing comes back to the tab used last", vm.Selected.Key == Page.Retainers);
        vm.BillingTabs[2].PickCommand.Execute(null);
        Open(Page.Overview);
    }
    vm.AreaTabs[1].PickCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("The Planner tab opens Planner's Home with Planner's own menu, and stays lit on its pages",
        vm.Selected.Key == Page.Home && vm.AreaTabs[1].IsOn && vm.AreaTabs.Count(t => t.IsOn) == 1);
    Save("area-planner");
    vm.AreaTabs[3].PickCommand.Execute(null);
    var computer = (AreaViewModel)vm[Page.Computer].Main.Page;
    Dispatcher.UIThread.RunJobs();
    Check("Computer is lit and lists files, notes and the small tools", vm.AreaTabs[3].IsOn && computer.Groups.Count == 2
        && computer.Groups[1].Tiles.Any(t => t.Title == "Calculator"));
    var calculatorTile = computer.Groups[1].Tiles.First(t => t.Title == "Calculator");
    calculatorTile.PinCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("A pinned tool is on the menu, and the page says how many are pinned",
        calculatorTile.IsPinned && vm.Sidebar.OnMenus().OfType<ToolLink>().Single().Kind == ToolKind.Calculator
        && computer.Summary == "3 of these are pinned to the menu.");
    Save("area-computer");
    vm.AreaTabs[4].PickCommand.Execute(null);
    var toolsArea = (AreaViewModel)vm[Page.Tools].Main.Page;
    Dispatcher.UIThread.RunJobs();
    Check("Tools lists the web page tools and the pictures and brand tools", toolsArea.Groups.Select(g => g.Heading).SequenceEqual(["Web pages", "Pictures and brand"]));
    Save("area-tools");
    toolsArea.Find = "pdf";
    Dispatcher.UIThread.RunJobs();
    Check("Typing finds pages and tools in any area by name or by what they do",
        toolsArea.Groups.Single().Tiles.Select(t => t.Title).SequenceEqual(["PDF tools", "Letters", "Page to PDF or picture"]));
    Save("area-find");
    toolsArea.Find = "";
    vm.AreaTabs[0].PickCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("The Mail tab opens Mail", vm.Selected.Key == Page.Mail && vm.AreaTabs[0].IsOn);
    // Back as it was for the rest of the run, which finds everything on the menus.
    foreach (var entry in ToolCatalogue.All)
        vm.Sidebar.ShowOnMenus(entry.MenuKey, true);
    Dispatcher.UIThread.RunJobs();
    Open(Page.Overview);
}

vm.ToggleShortcutsCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("F1 lists the shortcuts under headings, with a box to search them",
    vm.ShortcutsPart.Groups.Count > 5 && window.GetVisualDescendants().OfType<Webignite.Desktop.Views.ShortcutListView>().Any(v => v.IsEffectivelyVisible));
Save("shortcuts");
vm.ShortcutsPart.Search = "recycle";
Dispatcher.UIThread.RunJobs();
Check("Typing in the box narrows the shortcuts", vm.ShortcutsPart.Groups.Count == 1 && vm.ShortcutsPart.Groups[0].Items.Count == 1);
Save("shortcuts-search");
vm.HideShortcutsCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("Closed, the shortcut list is let go", vm.ShortcutsPart.Groups.Count == 0
    && !window.GetVisualDescendants().OfType<Webignite.Desktop.Views.ShortcutListView>().Any());

// Working states: a background job in the sidebar and the payments check on Overview.
using (services.Work.Start("Checking mail"))
{
    vm.Overview.CheckingPayments = true;
    Save("working");
    vm.Overview.CheckingPayments = false;
}

// Empty pages, before the sample data for them exists.
Open(Page.Retainers);
Save("empty-retainers");
Open(Page.Renewals);
Check("Domains and hosting is gone: its old link opens the Planner's Renewals, empty to begin with", vm.Selected.Key == Page.Renewals && vm.Current.Page is RenewalsViewModel { IsEmpty: true, HasDue: false }
    && vm.Modules.All(m => m.Title != "Domains and hosting"));
Save("empty-renewals");

Open(Page.Invoices);
Check("Invoices open on three figures: owed, overdue and paid this month",
    vm.Invoices.Tiles.Count == 3 && vm.Invoices.Tiles[0].Label == "Owed to you" && vm.Invoices.Tiles[1].Problem);
Save("invoices");
{
    // Old ones from a CSV: what would come in is shown first, a number already here is left out, then they come in.
    var csvPath = Path.Combine(Path.GetTempPath(), "webignite-old-invoices.csv");
    var here = store.List(DocumentKind.Invoice).Select(OwnInvoicing.NumberOf).OfType<string>().FirstOrDefault() ?? "INV-0001";
    File.WriteAllText(csvPath, $"Type,Number,Client,Date,Total,Status\nInvoice,{here},Kendal Coffee Roasters,2025-03-01,900,Paid\n"
        + "Invoice,OLD-0050,G3,2025-03-01,1700,Paid\nInvoice,OLD-0051,G3,2025-04-01,1700,Sent\nQuote,OLD-Q-0901,Modics,2025-02-01,4500,Accepted\n,,G3,,10,\n");
    var before = store.List().Count;
    vm.Invoices.LookAtFile(csvPath);
    Dispatcher.UIThread.RunJobs();
    Check("A CSV of old quotes and invoices is shown first, with what's here already and rows that couldn't be read",
        vm.Invoices.HasImport && vm.Invoices.CanBringIn && store.List().Count == before
        && vm.Invoices.ImportNotes.Any(n => n.Contains("already here", StringComparison.Ordinal)) && vm.Invoices.ImportNotes.Any(n => n.Contains("no number", StringComparison.Ordinal)));
    Save("invoices-import");
    vm.Invoices.BringInCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var broughtIn = store.List().Where(d => d.Document.Origin == DocumentOrigin.Import).ToList();
    Check("Bring them in adds the three new ones as they were, paid or still owed", broughtIn.Count == 3 && !vm.Invoices.HasImport
        && broughtIn.Single(d => OwnInvoicing.NumberOf(d) == "OLD-0051") is var owed && Receivables.Outstanding(owed) == 1700m);
    Save("invoices-imported");
    foreach (var old in broughtIn)
        store.DeleteDocument(old.Id);
    File.Delete(csvPath);
    vm.Invoices.Refresh();
}
vm.Invoices.Tiles[1].PickCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("Clicking a figure shows the rows behind it, and again shows all",
    vm.Invoices.Show == Webignite.Core.Documents.DocumentShow.Overdue && vm.Invoices.Rows.Count == 1 && vm.Invoices.Tiles[1].IsOn);
Save("invoices-overdue-tile");
vm.Invoices.Tiles[1].PickCommand.Execute(null);
Check("Clicking it again shows all", vm.Invoices.Show == Webignite.Core.Documents.DocumentShow.All);
Wait(vm.Invoices.BringInFromXeroCommand.ExecuteAsync(null), "Bringing quotes and invoices in from Xero by hand");
Check("Bringing invoices in without Xero says to connect it", vm.Invoices.XeroMessage == "Connect Xero in Settings first.");
Save("invoices-bring-in-from-xero");
vm.Invoices.XeroMessage = "";
vm.Invoices.Search = "kendal";
vm.Invoices.Show = DocumentShow.NotInXero;
Save("invoices-filtered");
vm.Invoices.Search = "nothing like this";
Save("invoices-no-match");
vm.Invoices.ClearFiltersCommand.Execute(null);

// Keys on the list: Down twice from the search box, then Enter opens the row and Esc goes back.
{
    Dispatcher.UIThread.RunJobs();
    var searchBox = window.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().First(t => t.IsEffectivelyVisible);
    searchBox.Focus();
    window.KeyPress(Avalonia.Input.Key.Down, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.ArrowDown, null);
    window.KeyPress(Avalonia.Input.Key.Down, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.ArrowDown, null);
    Save("invoices-keys");
    window.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
    Dispatcher.UIThread.RunJobs();
    Check("Enter opened a row", !vm.Invoices.IsListing);
    window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
    Dispatcher.UIThread.RunJobs();
    Check("Esc went back", vm.Invoices.IsListing);
}
Open(Page.Quotes);
Save("quotes");
vm.Quotes.OpenDocument(store.List(DocumentKind.Quote)[0]);
Save("quote-editor");
vm.Quotes.Editor!.MakeInvoiceCommand.Execute(null);
Save("invoice-from-quote");
vm.Invoices.Editor = null;
vm.Quotes.Editor = null;
store.DeleteDocument(store.List(DocumentKind.Invoice).First(d => d.Document.Customer.Name == "Bramley Builders").Id);
Open(Page.Invoices);

vm.Invoices.NewCommand.Execute(null);
var invoice = vm.Invoices.Editor!;
invoice.CustomerName = "Kendal Coffee Roasters";
invoice.Reference = "Website November";
invoice.Lines[0].Description = "Website hosting, November";
invoice.Lines[0].Price = "450";
invoice.AddLineCommand.Execute(null);
invoice.Lines[1].Description = "Content updates (hours)";
invoice.Lines[1].Quantity = "3,5";
invoice.Lines[1].Price = "R650";
invoice.Notes = "Please pay by EFT to FNB, account 62xxxxxxx. Thank you!";
invoice.FieldRows.Single(f => f.Name == "Project").Value = "Coffee shop website";
invoice.SaveCommand.Execute(null);
Check("A quote or invoice has Project to fill in, kept on the document and printed for the client",
    invoice.HasFields && Webignite.Core.Documents.DocumentFields.Value(invoice.Build(), "Project") == "Coffee shop website"
    && Webignite.Core.Documents.DocumentFields.XeroReference(invoice.Build()) == "Website November · Project: Coffee shop website");
Save("invoice-editor");
SaveLooks("invoice-editor");
// Items for Xero's Item column, a number of our own and a discount on the whole invoice.
invoice.Lines[0].Item = "Hosting";
invoice.Lines[1].Item = "Content updates";
invoice.NumberText = "WEB-2026-014";
invoice.DiscountText = "10%";
Dispatcher.UIThread.RunJobs();
Check("Items, a number and a 10% discount go on the document, and the total takes the discount off",
    invoice.Build() is { Number: "WEB-2026-014", DocumentDiscountPercent: 10m } built && built.Lines[0].Product == "Hosting"
    && invoice.HasDiscount && invoice.DiscountLabel == "Discount (10%)" && built.Total == Money.Cents((450m + 3.5m * 650m) * 0.9m));
invoice.DiscountText = "lots";
Dispatcher.UIThread.RunJobs();
Check("A discount that makes no sense says so", invoice.Problems.Any(p => p.Contains("10%", StringComparison.Ordinal)));
invoice.DiscountText = "R 200";
Dispatcher.UIThread.RunJobs();
Save("invoice-items-discount");
invoice.Lines[0].Item = invoice.Lines[1].Item = invoice.NumberText = invoice.DiscountText = "";
invoice.SaveCommand.Execute(null);

// Made final with no signal: it waits for its number, locked, and says where it will go once there's signal.
{
    var plain = store.List(DocumentKind.Invoice).First(d => d.Document.Reference == "Website November");
    var waiting = store.Save(Webignite.Core.Documents.WaitingForSignal.Start(plain, Environment.MachineName, email: true, to: "Thandi Mokoena <accounts@kendalcoffee.co.za>", DateTimeOffset.Now)!);
    var waitingEditor = new DocumentEditorViewModel(waiting, services, () => vm.Invoices.Editor = null);
    vm.Invoices.Editor = waitingEditor;
    Save("invoice-waiting-for-signal");
    Check("An invoice waiting for signal is locked and says it goes by itself once there's signal",
        waitingEditor.IsWaiting && !waitingEditor.CanType && !waitingEditor.ShowIssue && waitingEditor.WaitingLine.Contains("emailed to Thandi Mokoena", StringComparison.Ordinal));
    waitingEditor.StopWaitingCommand.Execute(null);
    Check("Stop waiting makes it a draft again", !waitingEditor.IsWaiting && waitingEditor.CanType);
    vm.Invoices.Editor = invoice;
}

// The Xero part of the editor: a customer Xero doesn't know, a broken write, and a checked draft.
invoice.ContactQuestion = "Kendal Coffee Roasters isn't in Xero yet. Add them as a new contact, or search in case they are there under another name.";
invoice.OfferNewContact = true;
Save("invoice-xero-contact");
var kendal = store.List(DocumentKind.Invoice).First(d => d.Document.Reference == "Website November");
var uncertain = store.Save(kendal with {
    Xero = kendal.Xero with
    {
        State = Webignite.Core.Xero.XeroWriteState.Uncertain,
        ContactId = "k1",
        Problems = ["The connection to Xero broke during the write. Use Check Xero."],
    },
});
vm.Invoices.Editor = new DocumentEditorViewModel(uncertain, services, () => vm.Invoices.Editor = null);
Save("invoice-xero-uncertain");
var verified = store.Save(uncertain with {
    Status = DocumentStatus.InXero,
    Xero = uncertain.Xero with
    {
        State = Webignite.Core.Xero.XeroWriteState.Verified,
        Id = "3f2a",
        Number = "INV-0111",
        Problems = [],
    },
});
vm.Invoices.Editor = new DocumentEditorViewModel(verified, services, () => vm.Invoices.Editor = null);
Save("invoice-in-xero");
vm.Invoices.Editor.StartEmailCommand.Execute(null);
Save("invoice-approve");
vm.Invoices.Editor = null;
{
    // A draft already in Xero, changed here and then updated in Xero.
    var editor = new DocumentEditorViewModel(verified, services, () => vm.Invoices.Editor = null);
    vm.Invoices.Editor = editor;
    Check("A draft Webignite put in Xero can be changed", editor.CanChangeDraft && !editor.IsEditable);
    editor.ChangeDraftCommand.Execute(null);
    Check("Change this draft unlocks it and offers Update draft in Xero", editor.IsEditable && editor.IsChangingInXero && !editor.ShowCreate);
    Save("invoice-changing-in-xero");
    vm.Invoices.Editor = null;
    store.Save(store.Get(verified.Id)! with { Xero = verified.Xero });
}
{
    // A sent quote: the client's answer, and the invoice made from it linked both ways. Both go again after.
    var sentQuote = store.Save(DocumentCopies.Copy(verified, DocumentKind.Quote, services.Settings.Documents, DateOnly.FromDateTime(DateTime.Today)) with
    {
        Status = DocumentStatus.InXero,
        Xero = new() { Id = "q77", Number = "QU-0077", State = Webignite.Core.Xero.XeroWriteState.Verified, Status = "SENT", ContactId = "k1" },
        Delivery = new() { Emailed = DateTimeOffset.UtcNow.AddDays(-3), EmailedTo = "Thandi Mokoena" },
    });
    var fromQuote = store.Save(DocumentCopies.Copy(sentQuote, DocumentKind.Invoice, services.Settings.Documents, DateOnly.FromDateTime(DateTime.Today)));
    var quoteEditor = new DocumentEditorViewModel(sentQuote, services, () => vm.Invoices.Editor = null);
    vm.Invoices.Editor = quoteEditor;
    Check("A sent quote offers Client accepted and declined", quoteEditor.CanDecideQuote);
    Check("The quote links to the invoice made from it", quoteEditor.Links.Count == 1 && quoteEditor.Links[0].Text == "Draft invoice made from it");
    Save("quote-sent-answer");
    var invoiceEditor = new DocumentEditorViewModel(fromQuote, services, () => vm.Invoices.Editor = null);
    vm.Invoices.Editor = invoiceEditor;
    Check("The invoice links back to its quote", invoiceEditor.Links.Count == 1 && invoiceEditor.Links[0].Text == "Made from quote QU-0077");
    Save("invoice-from-quote-link");
    vm.Invoices.Editor = null;
    store.DeleteDocument(fromQuote.Id);
    store.DeleteDocument(sentQuote.Id);
}
{
    // An approved invoice put right: a credit note drafted in Xero, or voiding it, each asked first.
    var approved = store.Save(store.Get(verified.Id)! with
    {
        Xero = verified.Xero with { Status = "AUTHORISED" },
        Delivery = new() { Approved = DateTimeOffset.UtcNow.AddDays(-2), Emailed = DateTimeOffset.UtcNow.AddDays(-2), EmailedTo = "Thandi Mokoena" },
        CreditNotes = [new CreditNoteLink { Id = "cn1", Number = "CN-0004", Amount = 450m, Reason = "Hosting cancelled", Drafted = DateTimeOffset.UtcNow.AddDays(-1) }],
        Attachments = [new XeroAttachment { Name = "Timesheet October.pdf", Bytes = 48_211, Online = true, Added = DateTimeOffset.UtcNow.AddDays(-2) }],
    });
    var fixer = new DocumentEditorViewModel(approved, services, () => vm.Invoices.Editor = null);
    vm.Invoices.Editor = fixer;
    Check("An approved invoice offers a credit note and voiding", fixer.CanCredit && fixer.CanVoid && fixer.VoidLabel == "Void in Xero");
    Check("A file can be attached in Xero, and the ones attached are listed", fixer.CanAttach && fixer.AttachmentsText.Count == 1);
    Save("invoice-attachments");
    fixer.StartCreditCommand.Execute(null);
    fixer.CreditAmountText = "500";
    fixer.CreditReason = "Two hours not used in November";
    Save("invoice-credit-note");
    fixer.CancelCreditCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var voidButton = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Name == "VoidButton");
    voidButton?.Flyout?.ShowAt(voidButton);
    Dispatcher.UIThread.RunJobs();
    Check("Voiding asks first, in a flyout on the button, with an explicit yes", voidButton?.Flyout is ConfirmFlyout { YesButton.Content: "Yes, void it in Xero" });
    Save("invoice-void-confirm");
    voidButton?.Flyout?.Hide();
    Dispatcher.UIThread.RunJobs();
    Check("Closing the question without the yes voids nothing", store.Get(approved.Id)!.Settled is null);
    Check("An approved invoice with money owed offers Record a payment", fixer.CanRecordPayment);
    Wait(fixer.StartPaymentCommand.ExecuteAsync(null), "Opening Record a payment");
    fixer.BankAccounts.Add(new Webignite.Core.Xero.XeroBankAccount("b1", "FNB Business Cheque"));
    fixer.PaymentAccount = fixer.BankAccounts[0];
    fixer.PaymentAmountText = "1500.00";
    Save("invoice-record-payment");
    vm.Invoices.Editor = null;
    store.Save(store.Get(verified.Id)! with { Xero = verified.Xero, Delivery = verified.Delivery, CreditNotes = [], Attachments = [] });
}

Open(Page.Settings);
Save("settings");

// Run synchronously here: the headless dispatcher isn't pumped while this script waits.
services.Secrets.Write(AppServices.BackupPasswordName, "a long sample password");
var backupAt = DateTimeOffset.Now.AddMinutes(-20);
var backupFile = Backups.Seal(Backups.Snapshot(store), snapshotKey, "a long sample password", services.BackupFolder, backupAt, "0.2.2", 1000);
services.Settings.Backups = services.Settings.Backups with { LastBackup = backupAt, LastFile = backupFile };
var settingsPage = (SettingsViewModel)vm.Current.Page;
settingsPage.Refresh();
settingsPage.Open("backups");
Save("settings-backups");
// A backup unlocked, waiting for the restart, with the way out.
settingsPage.RestoreReady = true;
Save("settings-backups-restore");
settingsPage.RestoreReady = false;
settingsPage.Open("shortcuts");
Dispatcher.UIThread.RunJobs();
Check("Settings has the shortcuts in a section of their own", settingsPage.ShowShortcuts && settingsPage.Shortcuts.Groups.Count > 5);
Save("settings-shortcuts");
{
    // Settings, Features: a switch per feature, shared by the workspace. Time is the first.
    settingsPage.Open("features");
    Dispatcher.UIThread.RunJobs();
    var timeRow = settingsPage.Features.Rows.Single(r => r.Title == "Time");
    Check("Settings, Features lists Time, switched on after an update", settingsPage.ShowFeatures && timeRow.IsOn);
    Save("settings-features");
    SaveLooks("settings-features");
    var lookWas = services.Settings.Appearance;
    services.Settings.Appearance = lookWas with { Theme = Theme.Dark };
    Dispatcher.UIThread.RunJobs();
    Save("dark-settings-features");
    services.Settings.Appearance = lookWas;
    timeRow.IsOn = false;
    Dispatcher.UIThread.RunJobs();
    Save("settings-features-time-off");
    var timePage = vm[Page.Time];
    foreach (var places in Enum.GetValues<MenuPlaces>())
    {
        services.Settings.Appearance = lookWas with { Places = places };
        Dispatcher.UIThread.RunJobs();
        Check($"With Time switched off and the menu as {places}, Time is off the menus and the ribbon",
            !vm.Sidebar.OnMenus().Contains(timePage) && vm.DrawerPart.For(AppArea.Planner).All(i => i.Title != "Time"));
    }
    services.Settings.Appearance = lookWas;
    timeRow.IsOn = true;
    Dispatcher.UIThread.RunJobs();
    Check("Time switched on again is back on the menus", !vm.Sidebar.Hides(timePage));
}
settingsPage.Open("documents");
settingsPage.NewFieldName = "PO number";
settingsPage.AddFieldCommand.Execute(null);
settingsPage.DocumentFieldRows.Single(f => f.Name == "PO number").Print = false;
Dispatcher.UIThread.RunJobs();
Check("Fields of your own on quotes and invoices: Project to begin with, more added, each printed or for us only",
    services.Settings.Documents.Fields.Select(f => (f.Name, f.Print)).SequenceEqual([("Project", true), ("PO number", false)]));
Save("settings-documents");
settingsPage.DocumentFieldRows.Single(f => f.Name == "PO number").RemoveCommand.Execute(null);
// VAT from a date: a wrong number is refused, a right one saved, and new documents from that day carry VAT.
settingsPage.VatRegistered = true;
settingsPage.VatFrom = new DateTime(2026, 11, 1);
settingsPage.VatNumber = "5123";
settingsPage.SaveVatCommand.Execute(null);
Check("A VAT number that isn't SARS's shape is refused", settingsPage.VatProblem && services.Settings.Documents.Vat.From is null);
settingsPage.VatNumber = "4123456789";
settingsPage.SaveVatCommand.Execute(null);
Check("VAT registration is saved with its date", !settingsPage.VatProblem && services.Settings.Documents.Vat.From == new DateOnly(2026, 11, 1)
    && DocumentDefaults.Complete(new Document { Kind = DocumentKind.Invoice, Origin = DocumentOrigin.New, Customer = new Customer { Name = "Acme" }, Date = new DateOnly(2026, 11, 2),
        Lines = [new Line { Description = "Hosting", Quantity = 1, UnitPrice = 100m }] }, services.Settings.Documents, new DateOnly(2026, 11, 2)).Total == 115m);
window.Height = 2400;
Dispatcher.UIThread.RunJobs();
Save("settings-documents-vat");
window.Height = 860;
settingsPage.VatRegistered = false;
settingsPage.SaveVatCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
settingsPage.Open("emails");
Save("settings-emails");
// How quote and invoice mails look: the details for the branded layout, below the wording.
settingsPage.MailBrand.BrandCompany = "Webignite (Pty) Ltd";
settingsPage.MailBrand.BrandPhone = "021 555 0100";
settingsPage.MailBrand.BrandEmail = "accounts@webignite.co.za";
settingsPage.MailBrand.BrandWebsite = "www.webignite.co.za";
settingsPage.MailBrand.BrandAddress = "1 Sample Street, Cape Town, 8001";
settingsPage.MailBrand.BrandBank = "Sample Bank\nCheque account\nAccount number: 0000000000";
settingsPage.MailBrand.BrandTerms = "https://webignite.co.za/terms/";
settingsPage.MailBrand.SaveBrandCommand.Execute(null);
Check("The mail layout's details are kept and shared", services.Settings.MailBrand.CompanyName == "Webignite (Pty) Ltd"
    && Webignite.Core.Sync.SharedSettings.IsShared("mail-brand") && !settingsPage.MailBrand.BrandProblem);
window.Height = 2900;
Dispatcher.UIThread.RunJobs();
Save("settings-mail-brand");
window.Height = 860;
Dispatcher.UIThread.RunJobs();
settingsPage.Open("mail");
Check("Settings, Mail shows the spelling choices", settingsPage.Spelling.SpellCheckOn && settingsPage.Spelling.SpellLanguages.Count > 0 && settingsPage.Spelling.SpellNote.Length > 0);
Save("settings-mail");
// When money mail arrives: each kind's folder and colour, and the senders learned from mail moved by hand.
services.Settings.MoneySort = new Webignite.Core.Mail.MoneySortSettings
{
    Lessons =
    [
        new("billing@xneelo.co.za", Webignite.Core.Mail.MoneyMail.Shape("Tax Invoice 88213 - November 2026"), "invoice"),
        new("billing@xneelo.co.za", Webignite.Core.Mail.MoneyMail.Shape("Your domain webignite.co.za renews on 14 January"), Webignite.Core.Mail.MoneyMail.None),
        new("noreply@fnb.co.za", Webignite.Core.Mail.MoneyMail.Shape("Your FNB Business Account statement for 2026-11"), "statement"),
    ],
};
settingsPage.MoneySort.Refresh();
window.Height = 1250;
Dispatcher.UIThread.RunJobs();
if (window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().FirstOrDefault(t => t.Text == "When money mail arrives") is { } moneyTitle)
    Avalonia.Controls.ControlExtensions.BringIntoView(moneyTitle);
Dispatcher.UIThread.RunJobs();
Check("Settings, Mail offers a folder and colour for supplier invoices, statements and receipts, and lists what was learned",
    settingsPage.MoneySort.Kinds.Count == 3 && settingsPage.MoneySort.Kinds.All(k => k.Colour?.Name == "Invoices and payments") && settingsPage.MoneySort.Learned.Count == 3);
Save("settings-mail-money-sort");
window.Height = 860;
services.Settings.MoneySort = new Webignite.Core.Mail.MoneySortSettings();
Dispatcher.UIThread.RunJobs();
settingsPage.Open("organisation");
settingsPage.Account.PartnerName = "Jaco";
settingsPage.Account.SaveTeamCommand.Execute(null);
Check("Settings, Your organisation names you and your partner", services.Team().Partner!.Name == "Jaco" && services.Team().Me!.Name == "Me" && !settingsPage.Account.TeamProblem);
settingsPage.Account.PartnerName = "me";
settingsPage.Account.SaveTeamCommand.Execute(null);
Check("Your partner can't have your name", settingsPage.Account.TeamProblem && services.Team().Partner!.Name == "Jaco");
settingsPage.Account.PartnerName = "Jaco";
settingsPage.Account.SaveTeamCommand.Execute(null);
Save("settings-organisation-names");
// ChatGPT, step by step: a tunnel and a key from OpenAI, then Connect ChatGPT runs OpenAI's tunnel in the background.
settingsPage.Open("assistants");
settingsPage.ChatGpt.ChatGptTunnelId = "tunnel_ABC";
Wait(settingsPage.ChatGpt.ConnectChatGptCommand.ExecuteAsync(null), "Connecting ChatGPT with a wrong tunnel id");
Check("A wrong tunnel id is explained before anything is downloaded", settingsPage.ChatGpt.ChatGptProblem && settingsPage.ChatGpt.ChatGptStatus.Contains("tunnel_", StringComparison.Ordinal)
    && !settingsPage.ChatGpt.ChatGptConnected);
settingsPage.ChatGpt.ChatGptTunnelId = "tunnel_0123456789abcdef0123456789abcdef";
settingsPage.ChatGpt.ChatGptStatus = "Not connected yet.";
settingsPage.ChatGpt.ChatGptProblem = false;
Dispatcher.UIThread.RunJobs();
Check("The ChatGPT desktop app's way shows the connector's full path to copy", settingsPage.ChatGpt.ConnectorPath.Contains("Webignite.Connector", StringComparison.Ordinal)
    && settingsPage.ChatGpt.CopyConnectorPathCommand is not null);
window.Height = 1500;
Dispatcher.UIThread.RunJobs();
Save("settings-chatgpt");
var workDocs = Directory.CreateDirectory(Path.Combine(data, "Documents", "Webignite")).FullName;
settingsPage.AssistantFolders.Add(workDocs);
settingsPage.AssistantFolders.Add(Path.GetPathRoot(workDocs)!);
Check("A folder for assistants is added, and a whole drive is turned away", settingsPage.AssistantFolders.Rows.Count == 1
    && settingsPage.AssistantFolders.Message.Contains("whole drive", StringComparison.Ordinal)
    && settingsPage.AssistantFolders.ClientFolderNote.Contains(Directory.Exists(projects) ? projects : "Once client folders", StringComparison.Ordinal));
// What they changed, in runs: ChatGPT's mailbox sort together with Put back all, then Claude's earlier note on its own.
{
    var now = DateTimeOffset.UtcNow;
    var log = services.Store;
    Webignite.Data.AssistantLog.Add(log, now.AddHours(-3), "Claude", "projects", "p1", "Changed the description of Fairfield Physio website", field: "project-description", before: "Old words");
    Webignite.Data.AssistantLog.Add(log, now.AddMinutes(-14), "ChatGPT", "mail", "work", "Made the mail folder Finance in eddie@webignite.co.za",
        field: Webignite.Core.Mail.AssistantMailMoves.FolderMadeField, before: "INBOX.Finance");
    Webignite.Data.AssistantLog.Add(log, now.AddMinutes(-12), "ChatGPT", "mail", "work", "Moved 24 messages to Finance in eddie@webignite.co.za", field: "mail-moved", before: "[]");
    Webignite.Data.AssistantLog.Add(log, now.AddMinutes(-11), "ChatGPT", "mail", "work", "Removed the empty mail folder Banking Emails from eddie@webignite.co.za",
        field: Webignite.Core.Mail.AssistantMailMoves.FolderRemovedField, before: "INBOX.Banking Emails");
    settingsPage.AssistantChanges.LoadAssistantChanges();
    Dispatcher.UIThread.RunJobs();
    var runs = settingsPage.AssistantChanges.AssistantChanges;
    Check("What assistants changed shows in runs, newest first, a run of several with Put back all",
        runs.Count == 2 && runs[0].Rows.Count == 3 && runs[0].CanPutBackAll && runs[0].Heading.StartsWith("ChatGPT, ", StringComparison.Ordinal)
        && runs[1].Rows.Count == 1 && !runs[1].CanPutBackAll);
}
window.Height = 2300;
Dispatcher.UIThread.RunJobs();
Save("settings-assistant-folders");
window.Height = 860;
Dispatcher.UIThread.RunJobs();
settingsPage.Open("account");
// Joining needs nothing but the invite: our own sync server is filled in, shown as a line with Change.
settingsPage.Account.ShowAccountFormCommand.Execute("join");
Dispatcher.UIThread.RunJobs();
Check("Our own sync server is filled in and its box is folded away", settingsPage.Account.SyncServer == SyncAddress.Ours && !settingsPage.Account.ShowSyncServerBox);
Save("settings-account-join");
settingsPage.Account.ChangeSyncServerCommand.Execute(null);
Check("Change opens the sync server's box", settingsPage.Account.ShowSyncServerBox);
settingsPage.Account.ShowAccountFormCommand.Execute("new");
settingsPage.Account.SyncServer = "http://sync.webignite.co.za";
Wait(settingsPage.Account.CreateAccountCommand.ExecuteAsync(null), "Creating an account against a plain-http server");
Check("The sync server must be https", settingsPage.Account.SyncProblem && settingsPage.Account.SyncMessage.Contains("https://", StringComparison.Ordinal));
settingsPage.Account.SyncServer = "https://sync.webignite.co.za";
settingsPage.Account.AccountEmail = "eddie@webignite.co.za";
settingsPage.Account.NewWorkspaceName = "Webignite";
Dispatcher.UIThread.RunJobs();
Save("settings-account");
settingsPage.Account.ShowAccountFormCommand.Execute("recover");
Dispatcher.UIThread.RunJobs();
Check("Forgot your password asks for the recovery key and a new password twice", settingsPage.Account.IsRecoverForm && settingsPage.Account.NeedsNewPassword);
Save("settings-account-recover");
settingsPage.Account.ShowAccountFormCommand.Execute("sign-in");
// Signed in needs a running sync server, which the snapshot doesn't have: the screen is shown as it would be.
void SetShown(string property, object value) =>
    typeof(SettingsAccountViewModel).GetProperty(property)!.SetValue(settingsPage.Account, value);
SetShown(nameof(SettingsAccountViewModel.IsSignedIn), true);
SetShown(nameof(SettingsAccountViewModel.HasWorkspaceKey), true);
SetShown(nameof(SettingsAccountViewModel.IsWorkspaceOwner), true);
SetShown(nameof(SettingsAccountViewModel.SignedInAs), "Signed in as eddie@webignite.co.za, in the workspace Webignite.");
SetShown(nameof(SettingsAccountViewModel.LastSyncedText), $"Last synced {new DateTime(2026, 11, 8, 14, 32, 0):g}.");
Dispatcher.UIThread.RunJobs();
Check("Signed in shows Sync now and when it last synced", settingsPage.Account.SyncNowCommand is not null && settingsPage.Account.LastSyncedText.StartsWith("Last synced", StringComparison.Ordinal));
Save("settings-account-signed-in");
// Your organisation: who's in the workspace with their names, emails, roles and status; the owner can take a partner out, after a yes.
settingsPage.Open("organisation");
SetShown(nameof(SettingsAccountViewModel.OrganisationText), "Webignite: 2 people");
settingsPage.Account.Members.Clear();
settingsPage.Account.Members.Add(new MemberRowViewModel("Eddie", "eddie@webignite.co.za", "Owner", true, Webignite.Core.Chat.PresenceState.Available, false, settingsPage.Account));
settingsPage.Account.Members.Add(new MemberRowViewModel("Jaco", "jaco@webignite.co.za", "Member", false, Webignite.Core.Chat.PresenceState.Away, true, settingsPage.Account));
Dispatcher.UIThread.RunJobs();
Check("Your organisation lists everyone with their initials, email, role and status", settingsPage.ShowOrganisation && settingsPage.Account.Members.Count == 2
    && settingsPage.Account.Members[1].ShownText == "Away" && settingsPage.Account.Members[0].IsMe);
Save("settings-organisation");
settingsPage.Account.Members[1].RemoveCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("Taking a partner out asks first", settingsPage.Account.ConfirmingRemove && settingsPage.Account.RemoveQuestion.Contains("jaco@webignite.co.za", StringComparison.Ordinal));
Save("settings-organisation-take-out");
settingsPage.Account.KeepMemberCommand.Execute(null);
// Under it, for the owner only: what the sync server keeps, and clearing old files after a yes.
var space = settingsPage.Account.Space;
void SetSpace(string property, object value) => typeof(SettingsServerSpaceViewModel).GetProperty(property)!.SetValue(space, value);
var shownSpace = new Webignite.Core.Sync.ServerSpace([new("chatpart", 220, 184L * 1024 * 1024), new("attachpart", 60, 96L * 1024 * 1024),
    new("chat", 4200, 6L * 1024 * 1024), new("document", 640, 9L * 1024 * 1024), new("task", 900, 4L * 1024 * 1024)], 302L * 1024 * 1024, 41L * 1024 * 1024);
SetSpace(nameof(SettingsServerSpaceViewModel.Summary), Webignite.Core.Sync.ServerSpaceRules.Summary(shownSpace));
SetSpace(nameof(SettingsServerSpaceViewModel.Lines), string.Join(Environment.NewLine, Webignite.Core.Sync.ServerSpaceRules.Lines(shownSpace)));
SetSpace(nameof(SettingsServerSpaceViewModel.FilesToClear), 34);
SetSpace(nameof(SettingsServerSpaceViewModel.Preview), Webignite.Core.Sync.FileClearingRules.Preview(34, 126L * 1024 * 1024));
space.ClearCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("The owner sees the space on the sync server, and clearing old files asks first", settingsPage.ShowServerSpace && space.Confirming);
window.Height = 1320; // tall enough for the card under Your organisation
Dispatcher.UIThread.RunJobs();
Save("settings-organisation-server-space");
window.Height = 860;
space.KeepFilesCommand.Execute(null);
settingsPage.Account.Members.Clear();
// A new password, or other PCs signed out.
settingsPage.Open("account");
settingsPage.Account.StartChangeAccountPasswordCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("Change password asks for the current one and the new one twice", settingsPage.Account.ChangingAccountPassword);
Save("settings-account-people-and-password");
settingsPage.Account.CancelChangeAccountPasswordCommand.Execute(null);
// Put Ignis on a phone: the QR code and its 8 letters that sign the phone in without the password.
var phoneSignIn = Webignite.Core.Phone.PhoneSignIn.Make(
    new("https://sync.webignite.co.za", "eddie@webignite.co.za", "a-one-time-code-for-the-picture", new byte[32]), new DateTimeOffset(2026, 11, 8, 14, 42, 0, TimeSpan.Zero));
SetShown(nameof(SettingsAccountViewModel.PhoneQr), QrPicture(phoneSignIn.Payload));
SetShown(nameof(SettingsAccountViewModel.PhoneCode), "K7QM-2XPA");
SetShown(nameof(SettingsAccountViewModel.PhoneCodeNote), "Works once, until 14:42.");
window.Height = 1400;
Dispatcher.UIThread.RunJobs();
Check("Put Ignis on a phone shows the QR code and its 8 letters", settingsPage.Account.HasPhoneCode && settingsPage.Account.PhoneCode.Length == 9);
Save("settings-account-phone");
window.Height = 860;
settingsPage.Account.HidePhoneCodeCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
// The invite: one message with the install link, the code and the steps, to copy or send by mail.
SetShown(nameof(SettingsAccountViewModel.InviteText), "K7QM-2XRT-9WDF-HB4N-PZ6C");
SetShown(nameof(SettingsAccountViewModel.InviteMessage), Webignite.Core.Accounts.InvitePackage.Message("K7QM-2XRT-9WDF-HB4N-PZ6C",
    new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.Zero), "Eddie", System.Globalization.CultureInfo.GetCultureInfo("en-ZA")));
window.Height = 1500;
Dispatcher.UIThread.RunJobs();
Check("An invite shows the whole message with the install link and the code, to copy or mail",
    settingsPage.Account.HasInvite && settingsPage.Account.InviteMessage.Contains(Webignite.Core.Accounts.InvitePackage.InstallLink, StringComparison.Ordinal)
    && settingsPage.Account.CopyInviteCommand is not null && settingsPage.Account.MailInviteCommand is not null);
Save("settings-account-invite");
window.Height = 860;
SetShown(nameof(SettingsAccountViewModel.InviteText), "");
SetShown(nameof(SettingsAccountViewModel.InviteMessage), "");
Dispatcher.UIThread.RunJobs();
SetShown(nameof(SettingsAccountViewModel.IsSignedIn), false);
// The tunnel's id and the server's address were typed above and never saved: closing says so, and then they go again.
Check("Closing says what is typed in Settings and not saved", settingsPage.Unsaved() is { } typedThere
    && typedThere.Contains("the ChatGPT tunnel", StringComparison.Ordinal) && typedThere.Contains("the sync server's address", StringComparison.Ordinal));
settingsPage.ChatGpt.ChatGptTunnelId = "";
settingsPage.ChatGpt.ChatGptKey = "";
settingsPage.Account.SyncServer = SyncAddress.Ours;
Check("With nothing typed there is nothing to say", settingsPage.Unsaved() is null);
// The welcome screen: off while testing, so the app opens straight in; on, it asks to sign in when nobody has.
Check("While testing, the app opens without asking to sign in", !vm.WelcomePart.ShowingWelcome);
MainWelcomePart.AskToSignInAtStart = true;
vm.WelcomePart.Welcome();
Dispatcher.UIThread.RunJobs();
Check("Switched on, the welcome screen shows when nobody is signed in", vm.WelcomePart.ShowingWelcome);
Save("welcome");
vm.WelcomePart.WelcomeCreateCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("Create an account carries on in Settings, Account and sync, on the new account form, with the guide above",
    !vm.WelcomePart.ShowingWelcome && vm.Selected.Key == Page.Settings && settingsPage.Account.IsNewAccountForm && vm.WelcomePart.ShowingGuide);
vm.WelcomePart.EndGuideCommand.Execute(null);
// The setup guide: joining, Xero and ChatGPT on the real Settings page, then a look round the main pages.
vm.WelcomePart.WelcomeJoinCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("Join with an invite code starts the guide on the join form; the step waits for signing in",
    vm.WelcomePart.ShowingGuide && vm.WelcomePart.GuideStep.Key == "join" && vm.Selected.Key == Page.Settings && settingsPage.Account.IsJoinForm
    && !vm.WelcomePart.GuideStepDone && vm.WelcomePart.GuideNextLabel == "Skip for now" && !vm.WelcomePart.GuideCanGoBack);
Save("setup-guide-join");
vm.WelcomePart.GuideNextCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("Then Xero, on its own Settings section", vm.WelcomePart.GuideStep.Key == "xero" && settingsPage.ShowXero && vm.WelcomePart.GuideCanGoBack);
Save("setup-guide-xero");
vm.WelcomePart.GuideNextCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("Then ChatGPT", vm.WelcomePart.GuideStep.Key == "chatgpt" && settingsPage.ShowAssistants);
Save("setup-guide-chatgpt");
vm.WelcomePart.GuideNextCommand.Execute(null);
vm.WelcomePart.GuideNextCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("The look round shows the real pages: Quotes", vm.WelcomePart.GuideStep.Key == "quotes" && vm.Selected.Key == Page.Quotes && vm.WelcomePart.GuideNextLabel == "Next");
Save("setup-guide-approvals");
while (vm.WelcomePart.GuideStep.Key != "done")
    vm.WelcomePart.GuideNextCommand.Execute(null);
Check("The last step finishes", vm.WelcomePart.GuideNextLabel == "Finish");
vm.WelcomePart.GuideNextCommand.Execute(null);
Check("Finished, the guide goes and doesn't come back on its own", !vm.WelcomePart.ShowingGuide && services.Settings.SetupGuide is { Finished: true });
vm.WelcomePart.Welcome();
Check("Opening again while signed out asks to sign in, but doesn't start the guide by itself", !vm.WelcomePart.ShowingGuide && vm.WelcomePart.ShowingWelcome);
vm.WelcomePart.WelcomeNotNowCommand.Execute(null);
vm.Selected = vm[Page.Settings];
settingsPage.Account.ShowAccountFormCommand.Execute("sign-in");
MainWelcomePart.AskToSignInAtStart = false;
settingsPage.Open("xero");

var today = DateOnly.FromDateTime(DateTime.Today);
store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "t1", Title = "Send Bramley the sitemap for sign-off", Due = today, Created = DateTimeOffset.UtcNow });
store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "t2", Title = "Renew webignite.co.za SSL certificate", Due = today.AddDays(3), Created = DateTimeOffset.UtcNow });
store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "t0", Title = "Send Kendal the logo files", Due = today.AddDays(-2), Created = DateTimeOffset.UtcNow });
store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "t3", Title = "Update portfolio with Fairfield Physio site", Created = DateTimeOffset.UtcNow });
store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "t4", Title = "Back up client sites", Due = today.AddDays(-1), Done = true, DoneAt = DateTimeOffset.UtcNow, Created = DateTimeOffset.UtcNow });
var overdue = store.List(DocumentKind.Invoice).First(d => d.Xero.Number is not null);
store.Save(overdue with { Document = overdue.Document with { Date = today.AddDays(-21), DueOrExpiryDate = today.AddDays(-14) } });
var quote = store.List(DocumentKind.Quote)[0];
store.Save(quote with { Status = DocumentStatus.InXero, Xero = quote.Xero with { Number = "QU-0031", Status = "SENT" } });
Open(Page.Overview);

store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "e1", Title = "Kick-off with Bramley Builders", Date = today, Start = new TimeOnly(10, 0), Location = "Teams" });
store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "e2", Title = "Fairfield Physio photo shoot", Date = today.AddDays(2), Start = new TimeOnly(14, 30) });
store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "e3", Title = "Public holiday", Date = today.AddDays(-5) });
store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "t5", Title = "Write blog post on site speed", Created = DateTimeOffset.UtcNow });
Open(Page.Calendar);
Save("calendar");
Check("Calendar opens on its month, with no week built yet", vm.Current.Page is CalendarViewModel { IsWeek: false, Week: null });
{
    var weekShown = WeekPage();
    Check("Calendar's Week shows the seven days in the same page", weekShown.Days.Count == 7 && vm.Selected.Key == Page.Calendar
        && ((CalendarViewModel)vm.Current.Page).Title == weekShown.WeekTitle && services.Settings.CalendarSizes.Week);
    Check("A tab or layout saved on the old Week page opens Calendar", vm[Page.Planner].Key == Page.Calendar);
}
Save("planner");
MonthAgain();
// The diary: today and its neighbour open like a book, written from the calendar, the to-dos and the money dates.
{
    store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "e-teams", Title = "Kendal Coffee monthly catch-up", Date = today, Start = new TimeOnly(14, 0), End = new TimeOnly(14, 45),
        Location = "Microsoft Teams", JoinLink = "https://teams.microsoft.com/l/meetup-join/19%3ameeting_demo/0" });
    store.SaveDiaryNote(today, "Ask Peter about the new product photos.\nBank: check the Fairfield payment came through.");
    Open(Page.Calendar);
    var diaryCalendar = (CalendarViewModel)vm.Current.Page;
    diaryCalendar.ShowDiary(today);
    var diary = diaryCalendar.Diary!;
    Dispatcher.UIThread.RunJobs();
    var page = diary.Left.Date == today ? diary.Left : diary.Right;
    Check("The diary opens at today, a day to a page, with tomorrow or yesterday beside it",
        diary.Right.Date == diary.Left.Date.AddDays(1) && page.IsToday && page.Lines.Count >= 12);
    Check("An event sits on its hour, and a meeting from a mail has its Join link",
        page.Lines.Single(l => l.Hour.Hour == 10).Entries.Any(e => e.Title.StartsWith("Kick-off", StringComparison.Ordinal)) && page.Lines.Single(l => l.Hour.Hour == 14).Entries.Single().CanJoin);
    Check("To-dos due that day are on the page to tick off, and its notes are there", page.Untimed.Any(e => e.CanTick) && page.Notes.StartsWith("Ask Peter", StringComparison.Ordinal));
    var line = page.Lines.Single(l => l.Hour.Hour == 16);
    line.NewText = "16:30 Phone the printers";
    line.AddCommand.Execute(null);
    page = diary.Left.Date == today ? diary.Left : diary.Right;
    Check("Writing on an hour's line puts it in the calendar at the time said",
        store.ListEvents(today, today).Any(e => e is { Title: "Phone the printers" } && e.Start == new TimeOnly(16, 30)) && page.Lines.Single(l => l.Hour.Hour == 16).Entries.Count == 1);
    page.NewTodo = "Renew the SSL on bramleybuilders.co.uk";
    page.AddTodoCommand.Execute(null);
    page = diary.Left.Date == today ? diary.Left : diary.Right;
    var added = page.Untimed.Single(e => e.Title.StartsWith("Renew the SSL", StringComparison.Ordinal));
    Check("A to-do written on the page is a to-do for that day", store.ListTasks().Any(t => t.Title.StartsWith("Renew the SSL", StringComparison.Ordinal) && t.Due == today && !t.Done));
    added.IsDone = true;
    Check("Ticking it on the page ticks it off for good", store.ListTasks().Single(t => t.Title.StartsWith("Renew the SSL", StringComparison.Ordinal)).Done);
    Dispatcher.UIThread.RunJobs();
    Save("diary");
    var was = diary.Left.Date;
    diary.NextPagesCommand.Execute(null);
    Check("Turning the page moves on two days", diary.Left.Date == was.AddDays(2));
    // With full motion the page turns: caught here halfway, then checked to have settled with nothing left over.
    {
        var diaryView = window.GetVisualDescendants().OfType<DiaryView>().First();
        var hadMotion = window.Classes.Contains("motion-full");
        window.Classes.Set("motion-full", true);
        var from = diary.Left.Date;
        var turn = diaryView.Turn(-1, holdAt: 0.36);
        Dispatcher.UIThread.RunJobs();
        Check("The pages change as the turn starts, so what is under the turning page is already the new one", diary.Left.Date == from.AddDays(-2) && !turn.IsCompleted);
        Save("diary-turning");
        diaryView.LetGo();
        Wait(turn, "The held page settled");
        var landing = diaryView.Turn(1, holdAt: 0.7);
        Dispatcher.UIThread.RunJobs();
        Save("diary-turning-landing");
        diaryView.LetGo();
        Wait(landing, "The landing page settled");
        turn = diaryView.Turn(-1);
        Wait(turn, "The page finished turning");
        Check("After the turn nothing of it is left on the pages",
            diaryView.GetVisualDescendants().OfType<Avalonia.Controls.Image>().All(i => !i.IsVisible && i.Source is null)
            && diaryView.GetVisualDescendants().OfType<Avalonia.Controls.Border>().Where(b => b.Classes.Contains("diarypage")).All(b => b.RenderTransform is null && b.Opacity == 1)
            && diaryView.GetVisualDescendants().OfType<Avalonia.Controls.Border>().Where(b => b.Name is "ShadeLeft" or "ShadeRight").All(b => !b.IsVisible && b.Background is null));
        window.Classes.Set("motion-full", false);
        Wait(diaryView.Turn(1), "Without motion the pages simply change");
        Check("With motion off the page changes at once", diary.Left.Date == from);
        window.Classes.Set("motion-full", hadMotion);
    }
    diary.GoToTodayCommand.Execute(null);
    foreach (var e in store.ListEvents(today, today).Where(e => e.Title == "Phone the printers" || e.Id == "e-teams"))
        store.DeleteEvent(e.Id);
    foreach (var t in store.ListTasks().Where(t => t.Title.StartsWith("Renew the SSL", StringComparison.Ordinal)))
        store.DeleteTask(t.Id);
    store.SaveDiaryNote(today, "");
}
store.SaveClient(new Webignite.Core.Clients.Client
{
    Id = "c1", Name = "Bramley Builders", ContactPerson = "Peter Walsh", Email = "peter@bramleybuilders.co.uk",
    Phone = "082 555 0142", Website = "bramleybuilders.co.uk", Notes = "Prefers WhatsApp. Site on our xneelo server.",
});
store.SaveClient(new Webignite.Core.Clients.Client { Id = "c2", Name = "Fairfield Physio", Email = "admin@fairfieldphysio.co.uk" });
store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "t6", Title = "Get photos of finished projects", Customer = "Bramley Builders", Due = today.AddDays(4), Created = DateTimeOffset.UtcNow });
store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "e4", Title = "Sitemap review", Date = today.AddDays(1), Start = new TimeOnly(9, 0), Customer = "Bramley Builders" });
var bramley = store.ListClients().First(c => c.Name == "Bramley Builders");
bramley = Webignite.Core.Clients.Onboarding.Start(bramley, today.AddDays(-12));
foreach (var item in new[] { "Deposit paid", "Logo (SVG or large PNG)", "Brand colours and fonts", "Sitemap signed off" })
    bramley = Webignite.Core.Clients.Onboarding.Tick(bramley, item, true, today.AddDays(-9));
var brief = Path.Combine(data, "Bramley website brief.pdf");
File.WriteAllText(brief, "brief");
bramley = Webignite.Core.Clients.ClientRecords.AddFiles(bramley, [brief, Path.Combine(data, "Old contract.docx")], today.AddDays(-12));
bramley = Webignite.Core.Clients.ClientRecords.AddNote(bramley, "Kick-off with Peter. Six pages to start, online booking for site visits in phase two. Budget agreed at R 17 700.", today.AddDays(-12));
bramley = Webignite.Core.Clients.ClientRecords.AddNote(bramley, "Peter sent the logo on WhatsApp. Asked for the photos again.", today.AddDays(-1));
bramley = bramley with { HourlyRate = 650m, Projects = [new() { Id = "p1", Name = "New website" }, new() { Id = "p2", Name = "Logo refresh", Finished = true, HourlyRate = 800m }] };
store.SaveClient(bramley);

// Time: a few days of entries, for a client, a project and nobody, then a running timer.
void Time(DateOnly date, int minutes, string note, string? client = null, string? project = null) =>
    store.SaveTime(new Webignite.Core.Time.TimeEntry { Id = Webignite.Core.Time.TimeEntry.NewId(), Date = date, Minutes = minutes, Note = note,
        ClientId = client, ProjectId = project, Created = DateTimeOffset.Now.AddMinutes(-minutes) });
var weekStart = Dates.WeekStart(today);
Time(today, 95, "Homepage layout", "c1", "p1");
Time(today, 30, "Bookkeeping");
Time(today.AddDays(-1) < weekStart ? today : today.AddDays(-1), 140, "Services pages", "c1", "p1");
Time(today.AddDays(-1) < weekStart ? today : today.AddDays(-1), 45, "Booking page fix on phones", "c2");
Time(today.AddDays(-2) < weekStart ? today : today.AddDays(-2), 60, "Logo options", "c1", "p2");
Time(today.AddDays(-2) < weekStart ? today : today.AddDays(-2), 40, "Learning: Avalonia animations");
vm.Time.Refresh();
Open(Page.Time);
Save("time");
// A draft invoice from Bramley's time this month, then take it away so later shots are unchanged.
{
    var before = store.List(DocumentKind.Invoice).Select(d => d.Id).ToHashSet();
    vm.Time.InvoiceClient = vm.Time.InvoiceClients.First(c => c.Label == "Bramley Builders");
    vm.Time.InvoiceMonth = vm.Time.InvoiceMonths[0];
    vm.Time.DraftInvoiceCommand.Execute(null);
    Save("invoice-from-time");
    vm.Invoices.Editor?.BackCommand.Execute(null);
    foreach (var made in store.List(DocumentKind.Invoice).Where(d => !before.Contains(d.Id)))
        store.DeleteDocument(made.Id);
    Open(Page.Time);
    vm.Time.Refresh();
}
vm.Time.ClientChoice = vm.Time.ClientChoices.First(c => c.Label == "Bramley Builders");
vm.Time.Note = "Contact form";
vm.Time.StartCommand.Execute(null);
var started = store.RunningTimer! with { Started = DateTimeOffset.Now.AddMinutes(-23).AddSeconds(-14) };
services.Timer.Start(started);
Save("time-running");
Open(Page.Overview);
Check("A timer left running still shows in the bar across the top, with Time let go", vm.ReleaseIdle(TimeSpan.Zero) > 0 && !vm[Page.Time].Main.IsBuilt && vm.Timer.IsRunning);
Open(Page.Time);
services.Timer.Stop();
vm.Time.Note = "";
// Opens a folding row on the client page on screen, for a screenshot of what's in it.
void OpenSection(string key)
{
    if (vm.Clients.Detail is { } shown && !shown.Sections.IsOpen(key))
        shown.Sections.Toggle(key);
}
Open(Page.Clients);
Check("Clients is on the Accounts tab on the menus", vm[Page.Billing].Group is NavGroup { Key: "accounts" });
Save("clients");
{
    // Minimising a pane: the handle on the divider, the strip it leaves, and the button on the list.
    void Click(Avalonia.Controls.Button? button)
    {
        button?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        button?.Command?.Execute(button.CommandParameter);
        Dispatcher.UIThread.RunJobs();
    }
    Avalonia.Controls.Button? Find(string kind) => window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Classes.Contains(kind) && b.IsEffectivelyVisible);
    var clientsPage = vm.Clients;
    clientsPage.OpenCommand.Execute(clientsPage.Rows.First());
    Dispatcher.UIThread.RunJobs();
    var handle = Find("panehandle");
    handle?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    Check("The handle on the divider minimises the client list", handle is not null && !clientsPage.Panels["list"].IsShown);
    Check("A minimised pane is listed as hidden and leaves a strip on the page", clientsPage.Panels.Hidden.Select(p => p.Title).SequenceEqual(["Client list"])
        && Find("panerail") is not null);
    Save("clients-list-minimised");
    Click(Find("panerail"));
    Check("The strip brings it back, and it is no longer listed as hidden", clientsPage.Panels["list"].IsShown && clientsPage.Panels.Hidden.Count == 0);
    var minimise = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>()
        .FirstOrDefault(b => ReferenceEquals(b.Command, clientsPage.Panels["list"].MinimiseCommand));
    Click(minimise);
    Check("The minimise button on the list works too", minimise is not null && !clientsPage.Panels["list"].IsShown);
    var strip = Find("panerail");
    strip?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    Check("The strip brings it back", clientsPage.Panels["list"].IsShown);
    clientsPage.Detail?.BackCommand.Execute(null);
}
Wait(vm.Clients.BringInFromXeroCommand.ExecuteAsync(null), "Bringing clients in from Xero by hand");
Check("Bringing clients in without Xero says to connect it", vm.Clients.XeroMessage == "Connect Xero in Settings first.");
vm.Clients.XeroMessage = "";
vm.Clients.OpenCommand.Execute(vm.Clients.Rows[0]);
Check("A saved client's details show as a short list to read, not a form",
    !vm.Clients.Detail!.EditingDetails && vm.Clients.Detail.Facts.Any(f => f.Label == "Phone") && vm.Clients.Detail.HasShownNotes);
Save("client");
Check("A client's page opens on their money: what they owe, what they paid and were invoiced this tax year",
    vm.Clients.Detail!.ShowMoney && vm.Clients.Detail.OwesText == Webignite.Core.Documents.Money.Show(0) && vm.Clients.Detail.PaidThisYearText == Webignite.Core.Documents.Money.Show(7250m)
    && vm.Clients.Detail.TaxYearText.StartsWith("Since 1 ", StringComparison.Ordinal));
SaveLooks("client");
{
    var shown = vm.Clients.Detail!;
    shown.EditDetailsCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Edit opens the details form", shown.EditingDetails);
    Save("client-edit");
    shown.Phone = "000";
    shown.CancelEditCommand.Execute(null);
    Check("Cancel puts the details back and closes the form", !shown.EditingDetails && shown.Phone == "082 555 0142");
}
{
    // Claude suggests a new email and phone: nothing changes until Eddie accepts, one change or all of them.
    var shown = vm.Clients.Detail!;
    var name = vm.Clients.Rows[0].Client.Name;
    var connector = new Webignite.Services.AssistantBusiness(services.Store);
    var before = services.Clients.Find(name)!;
    connector.UpdateClient(name, email: "accounts@bramleybuilders.co.uk", phone: "082 555 0199");
    shown.Refresh();
    Dispatcher.UIThread.RunJobs();
    Check("Client details Claude suggests wait on the page and change nothing yet",
        shown.HasSuggestions && shown.SuggestedChanges.Count == 2 && services.Clients.Find(name)!.Email == before.Email && shown.Email == before.Email);
    Save("client-suggested");
    shown.SuggestedChanges.First(c => c.Label == "Phone").TurnDownCommand.Execute(null);
    Check("Turning one down leaves the rest", shown.SuggestedChanges.Count == 1 && services.Clients.Find(name)!.Phone == before.Phone);
    shown.AcceptAllCommand.Execute(null);
    Check("Accepting makes the change", !shown.HasSuggestions && services.Clients.Find(name)!.Email == "accounts@bramleybuilders.co.uk"
        && shown.Facts.Any(f => f.Value == "accounts@bramleybuilders.co.uk"));
    services.Clients.Change(before.Id, c => c with { Email = before.Email });
    shown.Refresh();
}
{
    // The client page: Details, and everything else as rows that fold open, in an order that's remembered.
    var detail = vm.Clients.Detail!;
    Dispatcher.UIThread.RunJobs();
    var rows = window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.FoldSection>().ToList();
    Check("A client's page has its details and ten rows that fold, with At a glance, To-do and Quotes open at first",
        rows.Count == 10 && rows.Where(r => r.IsOpen).Select(r => r.Key).SequenceEqual(["glance", "todo", "documents"]) && rows.All(r => !string.IsNullOrEmpty(r.Summary)));
    var mailRow = rows.First(r => r.Key == "mail");
    var header = mailRow.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.Name == "PART_Header");
    header.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    Check("Clicking a row's header opens it", mailRow.IsOpen && detail.Sections.IsOpen("mail"));
    header.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    detail.Sections.MoveTo("logins", 0);
    Dispatcher.UIThread.RunJobs();
    var list = window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.FoldList>().First();
    Check("A row moved to the top shows there", list.Children.OfType<Webignite.Desktop.Controls.FoldSection>().First().Key == "logins");
    vm.Clients.OpenCommand.Execute(vm.Clients.Rows[1]);
    Dispatcher.UIThread.RunJobs();
    Check("The order and what's open are the same for the next client", vm.Clients.Detail!.Sections.Layout.Order[0] == "logins"
        && !vm.Clients.Detail.Sections.IsOpen("mail"));
    vm.Clients.Detail.Sections.MoveTo("logins", 9);
    vm.Clients.OpenCommand.Execute(vm.Clients.Rows[0]);
    Dispatcher.UIThread.RunJobs();
}
window.Height = 1250;
Save("client-tall");
window.Height = 860;
vm.Clients.Detail!.BackCommand.Execute(null);
// Pages that can be open more than once: a second Clients beside the first, each with its own client open.
{
    var first = vm.Clients;
    var second = vm.OpenAnother(Page.Clients);
    Dispatcher.UIThread.RunJobs();
    var copy = (ClientsViewModel)second.Page;
    copy.OpenCommand.Execute(copy.Rows[1]);
    first.OpenCommand.Execute(first.Rows[0]);
    Check("A second Clients opens beside the first, each with its own client",
        !ReferenceEquals(first, copy) && vm.Current == second && first.Detail is { } a && copy.Detail is { } b && a.Title != b.Title);
    Open(Page.Overview);
    Open(Page.Clients);
    Check("The menu goes back to the copy used last", vm.Current == second && vm.Clients == copy);
    Check("Going to another page leaves a copy with a client open as it was", copy.Detail is not null);
    // That a closed copy is freed is checked by tools/Measure, which runs in Release where that can be seen.
    Check("Closing the extra copy, a client open or not, goes back to the first", vm.Close(second) && vm.Current == vm[Page.Clients].Main && !vm.Open.Contains(second));
    Check("The menu's own copy is never closed", !vm.Close(vm[Page.Clients].Main));
    first.Detail!.BackCommand.Execute(null);
}
// Tabs: Ctrl+click (or a middle click) opens a page or a client in a tab of its own.
{
    Open(Page.Overview);
    vm.OpenInNewTab(vm[Page.Mail]);
    services.Go.ClientInNewTab(bramley);
    vm.OpenInNewTab(vm[Page.Invoices]);
    Dispatcher.UIThread.RunJobs();
    Check("Pages and a client open in tabs of their own, and the strip shows",
        vm.ShowTabs && vm.Tabs.Select(t => t.Key).SequenceEqual([Page.Overview, Page.Mail, Page.Clients, Page.Invoices]));
    Check("A client's tab is called by its name", vm.Tabs[2].Title == "Bramley Builders");
    Save("tabs");
    window.KeyPress(Avalonia.Input.Key.Tab, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.Tab, null);
    Dispatcher.UIThread.RunJobs();
    Check("Ctrl+Tab goes round to the first tab", vm.Current == vm.Tabs[0]);
    vm.Current = vm.Tabs[3];
    Open(Page.Retainers);
    Check("The menu changes what the tab on screen shows", vm.Tabs.Count == 4 && vm.Tabs[3].Key == Page.Retainers && vm.Current == vm.Tabs[3]);
    Open(Page.Mail);
    Check("The menu goes to a tab already showing that page", vm.Current == vm.Tabs[1] && vm.Tabs[3].Key == Page.Retainers);
    var saved = vm.TabState();
    vm.RestoreTabs(new Webignite.Core.Layout.TabSettings());
    Check("With nothing saved the app opens on one Overview tab", vm.Tabs.Count == 1 && vm.Current.Key == Page.Overview && !vm.ShowTabs);
    vm.RestoreTabs(saved);
    Check("Tabs come back as they were, on the same tab", vm.Tabs.Select(t => t.Key).SequenceEqual([Page.Overview, Page.Mail, Page.Clients, Page.Retainers]) && vm.Current == vm.Tabs[1]);
    vm.Current = vm.Tabs[3];
    window.KeyPress(Avalonia.Input.Key.W, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.W, null);
    Dispatcher.UIThread.RunJobs();
    Check("Ctrl+W closes the tab and the one before it shows", vm.Tabs.Count == 3 && vm.Current == vm.Tabs[2]);
    vm.OpenInNewTab(vm[Page.Clients]);
    services.Go.ClientInNewTab(bramley);
    var open = vm.Tabs.Last(t => t.Key == Page.Clients);
    Check("A tab with a client only open to look at closes", vm.CloseTab(open) && !vm.Tabs.Contains(open));
    vm.CloseOtherTabsCommand.Execute(vm.Tabs[0]);
    // A client copy put out of the tabs by the restore above still has Bramley open: put it away too.
    foreach (var host in vm.Open.Where(h => h.IsBuilt && h.Page is ClientsViewModel { Detail: not null }).ToList())
        ((ClientsViewModel)host.Page).Detail!.BackCommand.Execute(null);
    Check("Closing the other tabs leaves one, and the strip goes", vm.Tabs.Count == 1 && !vm.ShowTabs && vm.Current.Key == Page.Overview);
}
// Pop-out windows: a tab taken into a window of its own, put back, and closed with work open.
{
    Open(Page.Overview);
    services.Go.ClientInNewTab(bramley);
    var clientTab = vm.Current;
    vm.PopOutTabCommand.Execute(clientTab);
    Dispatcher.UIThread.RunJobs();
    var popped = window.PopOutWindows.SingleOrDefault();
    Check("A tab opens in a window of its own and leaves the strip",
        popped?.Host == clientTab && !vm.Tabs.Contains(clientTab) && vm.PoppedOut.Contains(clientTab) && vm.Current.Key == Page.Overview);
    if (popped is not null)
    {
        popped.Width = 1100;
        popped.Height = 760;
        Dispatcher.UIThread.RunJobs();
        using var frame = popped.CaptureRenderedFrame();
        frame?.Save(Path.Combine(output, "pop-out.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Console.WriteLine("Saved pop-out");
    }
    OwnInvoicePdf();
    // In a function of its own, so the PDF drawing is only loaded when this runs and not as the program starts.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void OwnInvoicePdf()
    {
        // Webignite's own invoice PDF: a company addressed attention the person, enough lines to run onto a second page.
        var sample = new Webignite.Core.Documents.StoredDocument
        {
            Id = "sample",
            Xero = new Webignite.Core.Documents.XeroLink { Number = "INV-0112", AmountPaid = 1000 },
            Document = new Webignite.Core.Documents.Document
            {
                Kind = Webignite.Core.Documents.DocumentKind.Invoice,
                Origin = Webignite.Core.Documents.DocumentOrigin.New,
                Customer = new Webignite.Core.Documents.Customer { Name = "Francois Booysens" },
                Date = new DateOnly(2026, 11, 18),
                DueOrExpiryDate = new DateOnly(2026, 11, 25),
                Reference = "November care",
                Lines =
                [
                    new() { Product = "Website care plan", Description = "Updates, backups and security checks for g3.co.za, with a monthly report of what was done and what needs attention next.", Quantity = 1, UnitPrice = 1850 },
                    new() { Description = "Extra changes: new team page and gallery", Quantity = 3.5m, UnitPrice = 650, DiscountPercent = 10 },
                    new() { Description = "Work done in November 2026" },
                    .. Enumerable.Range(1, 28).Select(n => new Webignite.Core.Documents.Line { Description = $"Product photo retouch, batch {n}", Quantity = 4, UnitPrice = 85 }),
                ],
                DocumentDiscountPercent = 5,
                Notes = "Thank you for the quick sign-off on the proofs.",
                Fields = [new Webignite.Core.Documents.DocumentField("Project", "Paarl Wine Route website")],
            },
        };
        sample = sample with { Document = Webignite.Core.Documents.DocumentDefaults.Complete(sample.Document, new Webignite.Core.Documents.DocumentSettings(), new DateOnly(2026, 11, 18)) };
        var sampleBrand = new Webignite.Core.Documents.MailBrand
        {
            CompanyName = "Webignite (Pty) Ltd", Address = "1 Sample Street\nCape Town, 8001", Phone = "021 555 0100", Email = "accounts@webignite.co.za",
            Website = "www.webignite.co.za", BankDetails = "FNB Business Account\nAccount number 62 000 000 000\nBranch code 250655\nUse the invoice number as reference",
            TermsLink = "https://www.webignite.co.za/terms", PayFastMerchantId = "10012345",
        };
        var sampleSheet = Webignite.Core.Documents.DocumentSheets.Build(sample, sampleBrand,
            new Webignite.Core.Clients.Client { Id = "g3", Name = "Francois Booysens", Company = "G3", Address = "12 Main Road\nPaarl, 7646" });
        Check("The project prints among the invoice's details", sampleSheet.Facts.Any(f => f.Label == "Project" && f.Value == "Paarl Wine Route website"));
        Check("With a discount on it, the invoice says the discount holds only if paid by the due date",
            sampleSheet.Terms?.StartsWith(Webignite.Core.Documents.DiscountTerms.Invoice, StringComparison.Ordinal) == true);
        var samplePdf = Webignite.Tools.DocumentPdfMaker.Make(sampleSheet);
        var (samplePages, samplePageCount) = Webignite.Tools.PdfPages.Render(samplePdf, 1190, 3);
        Check("Webignite's own invoice PDF runs onto further pages when the lines need it", samplePageCount >= 2 && samplePages.Count == Math.Min(samplePageCount, 3));
        for (var n = 0; n < samplePages.Count; n++)
        {
            samplePages[n].Save(Path.Combine(output, $"own-invoice-pdf-{n + 1}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            samplePages[n].Dispose();
        }
        Console.WriteLine("Saved own-invoice-pdf");

        // A discount that holds only if paid by the due date: the PDF says what's owed after it, and once it has lapsed
        // (three days' grace gone), that it was withdrawn.
        var dueOn = new DateOnly(2027, 1, 15);
        var discounted = Webignite.Core.Documents.OwnInvoicing.Issue(sample with
        {
            Id = "conditional", Own = null, Status = Webignite.Core.Documents.DocumentStatus.Draft, Xero = new(),
            Document = Webignite.Core.Documents.DocumentDefaults.Complete(sample.Document with
            {
                Number = "INV-0130", Date = new DateOnly(2027, 1, 1), DueOrExpiryDate = dueOn, DocumentDiscountPercent = 10, Notes = null, Fields = [],
                Reference = "Website build", Subtotal = null, TaxTotal = null, Total = null,
                Lines = [new() { Product = "Website build", Description = "Design and build of the new site, as quoted on QU-0044.", Quantity = 1, UnitPrice = 10000 }],
            }, new Webignite.Core.Documents.DocumentSettings(), new DateOnly(2027, 1, 1)),
        }, [], DateTimeOffset.Now)!;
        void Pdf(Webignite.Core.Documents.StoredDocument which, string name)
        {
            var (pages, _) = Webignite.Tools.PdfPages.Render(Webignite.Tools.DocumentPdfMaker.Make(Webignite.Core.Documents.DocumentSheets.Build(which, sampleBrand, null)), 1190, 1);
            pages[0].Save(Path.Combine(output, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            pages[0].Dispose();
            Console.WriteLine("Saved " + name);
        }
        Check("While the discount holds, the invoice says what's owed if paid after the due date",
            Webignite.Core.Documents.ConditionalDiscount.IfLate(discounted) is { Owed: 10000m });
        Pdf(discounted, "own-invoice-discount-holds");
        var lapsedInvoice = Webignite.Core.Documents.ConditionalDiscount.Check(discounted, dueOn.AddDays(4));
        Check("Unpaid three days after the due date, the discount lapses and the full price is owed",
            Webignite.Core.Documents.OwnInvoicing.Due(lapsedInvoice) == 10000m);
        Pdf(lapsedInvoice, "own-invoice-discount-lapsed");

        // A deposit on the quote, then the final invoice for the full price less the deposit.
        var depositQuote = Webignite.Core.Documents.OwnInvoicing.Issue(discounted with
        {
            Id = "deposit-quote", Own = null, Status = Webignite.Core.Documents.DocumentStatus.Draft,
            Document = discounted.Document with { Kind = Webignite.Core.Documents.DocumentKind.Quote, Number = "QU-0044" },
        }, [], DateTimeOffset.Now)!;
        var depositInvoice = Webignite.Core.Documents.OwnInvoicing.Issue(
            Webignite.Core.Documents.Deposits.Make(depositQuote, 50m, new Webignite.Core.Documents.DocumentSettings(), new DateOnly(2026, 12, 1)) with
            { Document = Webignite.Core.Documents.Deposits.Make(depositQuote, 50m, new Webignite.Core.Documents.DocumentSettings(), new DateOnly(2026, 12, 1)).Document with { Number = "INV-0121" } },
            [depositQuote], DateTimeOffset.Now)!;
        var finalInvoice = Webignite.Core.Documents.Deposits.Take(discounted with { Id = "final", FromQuote = depositQuote.Id }, depositQuote, [depositQuote, depositInvoice]);
        Check("The deposit is half the discounted price, and the final invoice takes it off what's owed",
            depositInvoice.Document.Total == 4500m && Webignite.Core.Documents.OwnInvoicing.Due(finalInvoice) == 4500m
            && Webignite.Core.Documents.ConditionalDiscount.IfLate(finalInvoice) is { Owed: 5500m });
        Pdf(depositInvoice, "own-invoice-deposit");
        Pdf(finalInvoice, "own-invoice-final-less-deposit");
    }
    Open(Page.Clients);
    Check("The menu opens Clients in the main window and leaves the popped-out one be",
        vm.Current.Key == Page.Clients && vm.Current != clientTab && vm.PoppedOut.Contains(clientTab));
    vm.DockBack(clientTab);
    Dispatcher.UIThread.RunJobs();
    Check("Put back, it is a tab again and its window is gone", vm.Tabs.Contains(clientTab) && vm.Current == clientTab && window.PopOutWindows.Count == 0);
    vm.PopOut(clientTab);
    Dispatcher.UIThread.RunJobs();
    window.PopOutWindows.Single().Close();
    Dispatcher.UIThread.RunJobs();
    Check("Closing a popped-out window with a client open closes it", !vm.Tabs.Contains(clientTab) && !vm.PoppedOut.Contains(clientTab));
    var state = vm.TabState(h => new Webignite.Core.Layout.PopOutPlacement(h.Key.ToString(), 1, 2, 3, 4));
    vm.OpenInNewTab(vm[Page.Clients]);
    clientTab = vm.Current;
    ((ClientsViewModel)clientTab.Page).Detail?.BackCommand.Execute(null);
    vm.PopOut(clientTab);
    Dispatcher.UIThread.RunJobs();
    var saved = vm.TabState(h => new Webignite.Core.Layout.PopOutPlacement(h.Key.ToString(), 100, 80, 900, 700));
    Check("A popped-out window is saved with where it is", saved.PoppedOut.SingleOrDefault() is { Page: "Clients", X: 100, Width: 900 } && state.PoppedOut.Count == 0);
    window.PopOutWindows.Single().Close();
    Dispatcher.UIThread.RunJobs();
    Check("Closing a popped-out window with nothing open closes it", !vm.PoppedOut.Contains(clientTab) && !vm.Tabs.Contains(clientTab) && window.PopOutWindows.Count == 0);
    vm.CloseOtherTabsCommand.Execute(vm.Tabs[0]);
}
// A narrow window: the top row makes room a step at a time (words off the buttons, then the tabs, then Search and
// Chat into the ... menu) and nothing is ever drawn over anything else, down to the smallest the window goes.
{
    Open(Page.Mail);
    var areas = window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.AreaBar>().First(a => a.Name == "Areas");
    var host = window.GetVisualDescendants().OfType<Avalonia.Controls.ContentControl>().First(c => c.Name == "MenuBarHost");
    foreach (var wide in new[] { 1200, 1000, 860, 680 })
    {
        window.Width = wide;
        Dispatcher.UIThread.RunJobs();
        Save($"narrow-{wide}");
        var left = areas.Bounds.X + areas.DesiredSize.Width;
        Check($"At {wide} px the tabs and the buttons on the top row don't overlap", left <= host.Bounds.X + 0.5 && host.Bounds.Right <= ((Avalonia.Visual)host.Parent!).Bounds.Width + 0.5);
    }
    Check("At the smallest width the tabs are icons", areas.Compact);
    window.Width = 1280;
    Dispatcher.UIThread.RunJobs();
    Check("Wide again, the tabs have their names back", !areas.Compact);
}
// Side by side: a client beside the invoices, in the same window.
{
    Open(Page.Invoices);
    services.Go.ClientInNewTab(bramley);
    var clientTab = vm.Current;
    vm.ShowOnRightCommand.Execute(clientTab);
    Dispatcher.UIThread.RunJobs();
    Check("A tab shown on the right leaves the strip and the main side keeps its page",
        vm.IsSplit && vm.Beside == clientTab && !vm.Tabs.Contains(clientTab) && vm.Current.Key == Page.Invoices);
    // Side by side is for a wide screen: drawn at the width of a desktop monitor.
    window.Width = 1900;
    Save("side-by-side");
    window.Width = 1280;
    Open(Page.Clients);
    Check("The menu opens Clients on the main side and leaves the one beside be", vm.Current.Key == Page.Clients && vm.Current != clientTab && vm.Beside == clientTab);
    vm.SwapSidesCommand.Execute(null);
    var saved = vm.TabState();
    Check("Swapped to the left and saved that way", vm.BesideOnLeft && saved.Beside == "Clients" && saved.BesideOnLeft);
    vm.CloseBesideCommand.Execute(null);
    Check("Closing the side with a client open closes it", !vm.IsSplit && !vm.Tabs.Contains(clientTab));
    vm.RestoreTabs(saved);
    Dispatcher.UIThread.RunJobs();
    Check("The split comes back as it was", vm.IsSplit && vm.Beside?.Key == Page.Clients && vm.BesideOnLeft);
    vm.PutBesideBackCommand.Execute(null);
    Check("Back to a tab: the window is whole again", !vm.IsSplit && vm.Tabs.Any(t => t.Key == Page.Clients && t != vm.Current));
    vm.CloseOtherTabsCommand.Execute(vm.Tabs[0]);

    // Each side has its own header: close either side, or send either into a window of its own.
    Open(Page.Invoices);
    vm.OpenInNewTab(vm[Page.Renewals]);
    var renewals = vm.Current;
    vm.ShowOnRightCommand.Execute(renewals);
    Dispatcher.UIThread.RunJobs();
    window.Width = 1900;
    Save("side-by-side-headers");
    window.Width = 1280;
    vm.CloseMainSideCommand.Execute(null);
    Check("Closing the main side leaves the page beside in the whole window", !vm.IsSplit && vm.Current == renewals && vm.Tabs.All(t => t.Key != Page.Invoices));
    vm.OpenInNewTab(vm[Page.Quotes]);
    vm.ShowOnRightCommand.Execute(vm.Current);
    var quotes = vm.Beside!;
    vm.PopOutBesideCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("The page beside goes into a window of its own", !vm.IsSplit && vm.PoppedOut.Contains(quotes) && window.PopOutWindows.Count == 1);
    window.PopOutWindows.Single().Close();
    Dispatcher.UIThread.RunJobs();
    vm.OpenInNewTab(vm[Page.Money]);
    vm.ShowOnLeftCommand.Execute(vm.Current);
    var main = vm.Current;
    vm.PopOutMainSideCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("The main side goes into a window of its own and the page beside takes the window",
        !vm.IsSplit && vm.PoppedOut.Contains(main) && vm.Current.Key == Page.Money);
    window.PopOutWindows.Single().Close();
    Dispatcher.UIThread.RunJobs();
    vm.CloseOtherTabsCommand.Execute(vm.Tabs[0]);
}
var month = Dates.MonthStart(today);
void Entry(Webignite.Core.Finance.EntryKind kind, DateOnly date, decimal amount, string party, string? category = null, string? note = null) =>
    store.SaveEntry(new Webignite.Core.Finance.MoneyEntry { Id = Webignite.Core.Finance.MoneyEntry.NewId(), Kind = kind, Date = date, Amount = amount, Party = party, Category = category, Note = note });
var received = Webignite.Core.Finance.EntryKind.Received;
var expense = Webignite.Core.Finance.EntryKind.Expense;
for (var i = 1; i <= 11; i++)
{
    var m = month.AddMonths(-i);
    Entry(received, m.AddDays(4), 2800m, "Fairfield Physio", note: "Monthly SEO");
    Entry(received, m.AddDays(9), 450m + i * 35, "Kendal Coffee Roasters");
    if (i % 3 == 0) Entry(received, m.AddDays(14), 8000m + i * 400, "Bramley Builders", note: "Website deposit");
    if (i % 4 == 1) Entry(received, m.AddDays(19), 3500m, "Kalahari Kitchens");
    Entry(expense, m.AddDays(11), 400m + i * 20, "Takealot", "Equipment");
    if (i % 5 == 0) Entry(expense, m.AddDays(16), 6200m, "Freelance designer", "Contractors");
}
Entry(received, month.AddDays(2), 2800m, "Fairfield Physio", note: "INV-0104");
Entry(received, month.AddDays(5), 7250m, "Bramley Builders", note: "Deposit, QU-0031");
Entry(expense, month.AddDays(6), 349.99m, "Takealot", "Equipment", "USB-C hub");
store.SaveRecurring(new Webignite.Core.Finance.RecurringExpense { Id = "r1", Name = "xneelo dedicated server", Amount = 1899m, DayOfMonth = 1, Category = "Hosting and servers", Starts = month.AddMonths(-11) });
store.SaveRecurring(new Webignite.Core.Finance.RecurringExpense { Id = "r2", Name = "Adobe Creative Cloud", Amount = 1150m, DayOfMonth = 15, Category = "Software and subscriptions", Starts = month.AddMonths(-11) });
store.SaveRecurring(new Webignite.Core.Finance.RecurringExpense { Id = "r3", Name = "Fibre", Amount = 899m, DayOfMonth = 31, Category = "Internet and phone", Starts = month.AddMonths(-11) });
// Bills to pay, as read from Xero.
store.SetSetting("xero-bills", new Webignite.Core.Finance.BillsState
{
    Read = DateTimeOffset.UtcNow,
    Open =
    [
        new() { Id = "b1", Number = "INV-7781", Supplier = "xneelo", Status = "AUTHORISED", Total = 1899m, AmountDue = 1899m, Due = today.AddDays(-3) },
        new() { Id = "b2", Number = "ADB-20931", Supplier = "Adobe", Status = "AUTHORISED", Total = 1150m, AmountDue = 1150m, Due = today.AddDays(5) },
        new() { Id = "b3", Reference = "Banner print", Supplier = "Printing.co.za", Status = "DRAFT", Total = 640m, AmountDue = 640m, Due = today.AddDays(14) },
    ],
});
Open(Page.Money);
(window.GetVisualDescendants().OfType<MoneyView>().FirstOrDefault()?.DataContext as MoneyViewModel)?.Refresh();
Dispatcher.UIThread.RunJobs();
Save("money");
// The whole month at once: the bills, money received, expenses, monthly expenses and how the months compare.
window.Height = 2300;
Save("money-tall");
window.Height = 860;
Check("Money shows the bills to pay from Xero", window.GetVisualDescendants().OfType<MoneyView>().FirstOrDefault()?.DataContext is MoneyViewModel billsPage && billsPage.BillRows.Count == 3 && billsPage.BillRows[0].IsOverdue);
{
    // A supplier's PDF read into the bill boxes, to check before it goes to Xero as a draft.
    var billPage = window.GetVisualDescendants().OfType<MoneyView>().First().DataContext as MoneyViewModel;
    var billFile = Path.Combine(data, "xneelo November.pdf");
    File.WriteAllBytes(billFile, SamplePdf("xneelo (Pty) Ltd", "Tax Invoice", "Invoice Number: INV-7781", "Invoice Date: 01/11/2026",
        "Due Date: 08/11/2026", "Dedicated server, November   1 899.00", "Amount Due   R 1 899.00"));
    Wait(billPage!.StartBillAsync(billFile), "Reading a supplier's PDF bill");
    Check("A supplier's PDF is read into the bill boxes", billPage.BillSupplier == "xneelo (Pty) Ltd" && billPage.BillNumber == "INV-7781"
        && billPage.BillTotal.StartsWith("1899", StringComparison.Ordinal) && billPage.BillDue == new DateTime(2026, 11, 8));
    billPage.ExpenseAccounts.Add(new Webignite.Core.Xero.XeroSalesAccount("441", "Hosting and servers"));
    billPage.BillAccount = billPage.ExpenseAccounts[0];
    Save("money-bill-from-pdf");
    billPage.CancelBillCommand.Execute(null);
}
{
    // A receipt kept with an expense: picked as it's added, then opened from its row; ones without say so.
    var receiptPage = (MoneyViewModel)window.GetVisualDescendants().OfType<MoneyView>().First().DataContext!;
    var slip = Path.Combine(data, "Builders slip.jpg");
    File.WriteAllBytes(slip, [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);
    receiptPage.PickReceipt = () => Task.FromResult<string?>(slip);
    receiptPage.PickOutReceiptCommand.Execute(null);
    receiptPage.OutAmount = "612.40";
    receiptPage.OutTo = "Builders Warehouse";
    receiptPage.OutCategory = "Office";
    Dispatcher.UIThread.RunJobs();
    Check("A picked receipt shows by name before the expense is added", receiptPage.HasOutReceipt && receiptPage.OutReceiptName == "Builders slip.jpg");
    receiptPage.AddExpenseCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var withSlip = receiptPage.ExpenseRows.FirstOrDefault(r => r.Party == "Builders Warehouse");
    var kept = store.ListEntries(month, month.AddMonths(1).AddDays(-1)).FirstOrDefault(e => e.Party == "Builders Warehouse");
    Check("An expense keeps a copy of its receipt, and its row opens it", withSlip is { HasReceipt: true, NeedsReceipt: false } && !receiptPage.HasOutReceipt
        && kept is not null && services.Receipts.PathOf(kept) is { } keptPath && File.Exists(keptPath) && keptPath != slip);
    Check("Expenses with no receipt are counted and offer Add receipt",
        receiptPage.MissingReceipts == "1 expense has no receipt yet." && receiptPage.ExpenseRows.Any(r => r.NeedsReceipt));
    window.Height = 1250;
    Dispatcher.UIThread.RunJobs();
    if (window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().FirstOrDefault(t => t.Text == "Expenses" && t.Classes.Contains("h2")) is { } expensesTitle)
        Avalonia.Controls.ControlExtensions.BringIntoView(expensesTitle);
    Dispatcher.UIThread.RunJobs();
    Save("money-receipts");
    window.Height = 860;
    if (kept is not null)
        store.DeleteEntry(kept.Id);
    receiptPage.PickReceipt = null;
    receiptPage.Refresh();
}
{
    // A bank statement brought in: each new line with what it most likely is, ticked when sure.
    var bankPage = (MoneyViewModel)window.GetVisualDescendants().OfType<MoneyView>().First().DataContext!;
    var statementFile = Path.Combine(data, "62000000000.csv");
    var d = month;
    string Fnb(DateOnly day) => day.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
    File.WriteAllText(statementFile, string.Join("\n",
        "2,Name,WEBIGNITE (PTY) LTD",
        "3,Account,62000000000,Gold Business Account",
        "5,Number,Date,Description1,Description2,Description3,Amount,Balance,Accrued Charges",
        $"5,1,{Fnb(d.AddDays(6))},POS Purchase,Takealot,,-349.99,18034.56,0.00",
        $"5,2,{Fnb(d.AddDays(9))},Debit Order,Adobe Systems,88231,-1150.00,16884.56,0.00",
        $"5,3,{Fnb(d.AddDays(14))},FNB App Payment From,Lucy Dawson,,1500.00,18384.56,0.00",
        $"5,4,{Fnb(d.AddDays(20))},#Monthly Account Fee,,,-125.00,18259.56,0.00"));
    Wait(bankPage.StartBankAsync(statementFile), "Reading a bank statement");
    Check("A statement's new lines show with what each most likely is",
        bankPage.ShowingBank && bankPage.BankLines.Count == 4
        && bankPage.BankLines.Single(l => l.Description.Contains("Takealot", StringComparison.Ordinal)).Match.Kind == Webignite.Core.Finance.BankMatchKind.AlreadyEntered
        && bankPage.BankLines.Single(l => l.Description.Contains("Fee", StringComparison.Ordinal)).Category == "Bank fees");
    window.Height = 1250;
    Dispatcher.UIThread.RunJobs();
    Save("money-bank");
    window.Height = 860;
    bankPage.CancelBankCommand.Execute(null);
    Check("Cancel adds nothing and remembers nothing", !bankPage.ShowingBank && services.Settings.Bank.Seen.Count == 0);
}

Webignite.Core.Documents.Line Priced(string description, decimal price) => new() { Description = description, Quantity = 1, UnitPrice = price };
var seo = store.SaveRetainer(new Webignite.Core.Retainers.Retainer
{
    Id = "ret1", ClientName = "Fairfield Physio", Title = "Monthly SEO", DayOfMonth = 1, Starts = month.AddMonths(1),
    Lines = [Priced("SEO and Google Business updates, [Month]", 2800m), Priced("Website hosting, [Month]", 450m)],
});
store.SaveRetainer(new Webignite.Core.Retainers.Retainer
{
    Id = "ret2", ClientName = "Kendal Coffee Roasters", Title = "Hosting", DayOfMonth = 25, Starts = month.AddMonths(1),
    Lines = [Priced("Website hosting and backups, [Month]", 450m)],
});
store.SaveRetainer(new Webignite.Core.Retainers.Retainer
{
    Id = "ret3", ClientName = "Kalahari Kitchens", Title = "Social media", DayOfMonth = 31, Starts = month, Paused = true,
    Lines = [Priced("Social media posts, [Month]", 3500m)],
});
Open(Page.Retainers);
Save("retainers");
var retainersPage = (RetainersViewModel)vm.Current.Page;
{
    // One moved to another day this once, one with its draft still waiting, and what Send now asks.
    var usual = month.AddMonths(1);
    retainersPage.Rows.Single(r => r.Client == "Fairfield Physio").NextDay = usual.AddDays(4).ToDateTime(TimeOnly.MinValue);
    Check("A recurring invoice's next day moves without changing its day of the month", store.GetRetainer("ret1") is { DayOfMonth: 1, Moved.Count: 1 });
    Save("retainers-moved");
    var sendNow = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.IsEffectivelyVisible && b.Content is "Send now");
    sendNow.Flyout!.ShowAt(sendNow);
    Dispatcher.UIThread.RunJobs();
    Save("retainers-send-now");
    sendNow.Flyout.Hide();
    services.Undo.UndoLast();
    retainersPage.Refresh();
}
retainersPage.Edit(seo);
Save("retainer-editor");
retainersPage.Editor!.CancelCommand.Execute(null);
{
    // Xero's repeating invoices, each able to become a retainer, made paused so nobody is billed twice.
    Webignite.Core.Retainers.XeroRepeatingInvoice Repeating(string id, string client, string reference, decimal amount, string unit = "MONTHLY") => new()
    {
        Id = id, ContactName = client, Reference = reference, Total = amount, Unit = unit, Status = "AUTHORISED", NextDate = today.AddDays(22),
        Lines = [Priced(reference, amount)],
    };
    retainersPage.ShowRepeating([Repeating("x1", "Bramley Builders", "Website care plan", 1250m), Repeating("x2", "Fairfield Physio", "Weekly social post", 600m, "WEEKLY")]);
    Check("Only monthly repeating invoices can become retainers", retainersPage.Repeating[0].CanMake && !retainersPage.Repeating[1].CanMake);
    Save("retainers-from-xero");
    retainersPage.Repeating[0].MakeCommand.Execute(null);
    var fromXero = store.ListRetainers().Single(r => r.FromXeroRepeating == "x1");
    Check("A repeating invoice becomes a paused retainer and says to stop Xero's", fromXero.Paused && retainersPage.Message.Contains("Stop the repeating invoice in Xero", StringComparison.Ordinal)
        && !retainersPage.Repeating[0].CanMake);
    Save("retainers-from-xero-made");
    store.DeleteRetainer(fromXero.Id);
    retainersPage.HideXeroRepeatingCommand.Execute(null);
    retainersPage.Message = "";
    retainersPage.Refresh();
}

Webignite.Core.Renewals.Renewal Renewal(string id, string name, Webignite.Core.Renewals.RenewalKind kind, string? client, string provider, DateOnly on, decimal? cost, decimal? price) =>
    store.SaveRenewal(new Webignite.Core.Renewals.Renewal { Id = id, Name = name, Kind = kind, ClientName = client, Provider = provider, RenewsOn = on, Cost = cost, Price = price });
var domain = Webignite.Core.Renewals.RenewalKind.Domain;
Renewal("n1", "karoocoffee.co.za", domain, "Karoo Coffee Roasters", "domains.co.za", today.AddDays(12), 99m, 250m);
Renewal("n2", "bosveldbuilders.co.za", domain, "Bosveld Builders", "domains.co.za", today.AddDays(-2), 99m, 250m);
Renewal("n3", "webignite.co.za", domain, null, "xneelo", today.AddDays(140), 99m, null);
Renewal("n4", "Fynbos Physio hosting", Webignite.Core.Renewals.RenewalKind.Hosting, "Fynbos Physio", "xneelo", today.AddDays(75), null, 1800m);
Renewal("n5", "fynbosphysio.co.za", domain, "Fynbos Physio", "domains.co.za", today.AddDays(200), 99m, 250m);
Open(Page.Renewals);
Save("domains");

// Income projection, once retainers and renewals exist, in each chart style and with typed-in amounts.
Open(Page.Money);
var moneyPage = (MoneyViewModel)vm.Current.Page;
moneyPage.Refresh();
window.Height = 1180;
Save("income-default"); // Lines until a style is picked
moneyPage.ShowChartCommand.Execute(Webignite.Core.Finance.ChartStyle.Bars);
Save("income-bars");
moneyPage.ShowChartCommand.Execute(Webignite.Core.Finance.ChartStyle.Filled);
Save("income-filled");
// The whole Money page at once, wide and tall, to see that nothing runs under anything else.
{
    var (wide, tall) = (window.Width, window.Height);
    window.Width = 1700;
    window.Height = 2100;
    Dispatcher.UIThread.RunJobs();
    Save("money-whole");
    window.Width = wide;
    window.Height = tall;
    Dispatcher.UIThread.RunJobs();
}
moneyPage.ShowChartCommand.Execute(Webignite.Core.Finance.ChartStyle.Lines);
Save("income-lines");
moneyPage.UseManualCommand.Execute(null);
foreach (var row in moneyPage.IncomeRows.Take(10))
    row.ManualText = "16000";
Save("income-manual");
moneyPage.UseAutoCommand.Execute(null);
moneyPage.ShowChartCommand.Execute(Webignite.Core.Finance.ChartStyle.Bars);
window.Height = 860;

// A short window scrolled down Invoices: the column titles stay at the top with a shadow under them.
Open(Page.Invoices);
window.MinHeight = 0;
window.Height = 400;
Dispatcher.UIThread.RunJobs();
var pageScroller = window.GetVisualDescendants().OfType<Avalonia.Controls.TransitioningContentControl>()
    .First(c => c.Name == "ScrollingHost").FindAncestorOfType<Avalonia.Controls.ScrollViewer>()!;
pageScroller.Offset = new Vector(0, 260);
Save("invoices-scrolled");
pageScroller.Offset = default;
window.Height = 860;

// Dark mode: each dark look on Overview, Money and Settings, then back to light.
foreach (var look in new[] { DarkPalette.Graphite, DarkPalette.Midnight, DarkPalette.Warm, DarkPalette.Dusk, DarkPalette.Webignite, DarkPalette.WebigniteSoft })
{
    services.Settings.Appearance = services.Settings.Appearance with { Theme = Theme.Dark, DarkPalette = look };
    var name = look.ToString().ToLowerInvariant();
    Open(Page.Overview);
    Save($"dark-{name}-overview");
    Open(Page.Money);
    Save($"dark-{name}-money");
    Open(Page.Invoices);
    Save($"dark-{name}-invoices");
}
Open(Page.Settings);
Save("dark-settings");
services.Settings.Appearance = services.Settings.Appearance with { Theme = Theme.Light };
Open(Page.Settings);
settingsPage.Open("look");
Save("settings-looks");
settingsPage.Open("xero");
window.Height = 860;
Open(Page.Money);
{
    var moneyReports = (MoneyViewModel)vm.Current.Page;
    Check("Money opens on its month, with no reports built yet", moneyReports is { IsReports: false, Reports: null });
    moneyReports.ShowReportsCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Reports is a tab inside Money, and gone from the menu", moneyReports.Reports is { } inside && inside.Months.Count > 0
        && vm.Modules.All(m => m.Title != "Reports") && vm[Page.Reports].Key == Page.Money);
    Save("reports");
    window.Height = 1300;
    Save("reports-tall");
    window.Height = 860;
    // Books: profit and loss, balance sheet and trial balance, for one company at a time.
    moneyReports.ShowBooksCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var books = moneyReports.Books!;
    if (books.NeedsCompany)
    {
        moneyReports.Companies.Picked = moneyReports.Companies.Choices.First(c => c.Value is not null);
        Dispatcher.UIThread.RunJobs();
        books.Refresh();
    }
    Check("Books is a tab on Money: the reports fill in and nothing is out of balance",
        moneyReports is { IsBooks: true, IsReports: false } && books.ShowsBooks && books.Profit.Count > 0 && books.Balances.Count > 0 && books.Problems.Length == 0);
    var bankBefore = books.Balances.First(r => r.Name == "Business bank account").Amount;
    books.Opening = "5000";
    books.SaveOpeningCommand.Execute(null);
    Check("What was in the bank at the start is in the balance sheet, and the books still balance",
        books.Balances.First(r => r.Name == "Business bank account").Amount != bankBefore && books.Problems.Length == 0);
    window.Height = 1300;
    Save("money-books");
    window.Height = 860;
    moneyReports.Companies.Picked = moneyReports.Companies.Choices[0];
    // Expected: money that may come in, typed by hand, with how sure each line is. On this PC only.
    moneyReports.ShowExpectedCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var hoped = moneyReports.Expected!;
    Check("Expected is a third tab on Money, empty to start", moneyReports is { IsExpected: true, IsReports: false, IsMonth: false } && hoped.NoMonths);
    void Hope(string who, string what, string amount, int monthsAhead, string percent)
    {
        hoped.Who = who;
        hoped.What = what;
        hoped.Amount = amount;
        hoped.Month = hoped.MonthChoices[monthsAhead];
        hoped.Percent = percent;
        hoped.AddCommand.Execute(null);
    }
    Hope("", "", "5000", 0, "50");
    Check("A line needs who or what", hoped.Message.Length > 0 && hoped.NoMonths);
    Hope("Kendal Coffee Roasters", "Online shop", "28000", 1, "75");
    Hope("Bramley Builders", "Second phase of the site", "14500", 1, "50");
    Hope("A referral from Peter", "Logo and stationery", "9000", 2, "25");
    Hope("Fairfield Physio", "Hosting for the year", "1800", 0, "100");
    Check("Each month adds up what is likely and what is possible", hoped.Months.Count == 3 && hoped.Likely == Webignite.Core.Documents.Money.Show(32300m) && hoped.Possible == Webignite.Core.Documents.Money.Show(53300m)
        && hoped.Months[1].Rows.Count == 2 && hoped.Months[1].Rows[0].Sure == "Likely, 75%");
    hoped.Months[0].Rows[0].MarkCameInCommand.Execute(null);
    Check("Ticking a line off moves it to Ticked off and out of the totals", hoped.Months.Count == 2 && hoped.Settled.Count == 1 && hoped.Settled[0].CameIn
        && hoped.Possible == Webignite.Core.Documents.Money.Show(51500m) && hoped.CameIn == Webignite.Core.Documents.Money.Show(1800m));
    hoped.Months[1].Rows[0].ChangeCommand.Execute(null);
    Check("Change loads a line back into the form", hoped.IsChanging && hoped.Amount == "9000" && hoped.PercentLabel == "Long shot");
    hoped.CancelChangeCommand.Execute(null);
    Check("The list is this PC's own, not a shared setting", services.Settings.ExpectedIncome.Count == 4 && !Webignite.Core.Sync.SharedSettings.IsShared("expected-income"));
    window.Height = 1000;
    Save("money-expected");
    window.Height = 860;
    moneyReports.ShowMonthCommand.Execute(null);
    Check("Back on Month, the other tabs are put away", moneyReports is { IsMonth: true, Expected: null, Reports: null });
}

// Mail: the first-time setup, then two mailboxes with a few messages kept on this PC. No network is used.
Open(Page.Mail);
vm.Mail.Setup.Address = "eddie@webignite.co.za";
vm.Mail.Setup.DisplayName = "Eddie, Webignite";
vm.Mail.Setup.ShowServers = true;
Save("mail-setup");
// A known mail service: its own servers go in, and the page says which password it wants and where to make one.
vm.Mail.Setup.Address = "thandi@icloud.com";
vm.Mail.Setup.DisplayName = "Thandi, Karoo Coffee";
Check("An iCloud address picks Apple and fills in its servers", vm.Mail.Setup.Provider.Label == "iCloud Mail (Apple)"
    && (vm.Mail.Setup.ImapHost, vm.Mail.Setup.SmtpHost, vm.Mail.Setup.SmtpPort) == ("imap.mail.me.com", "smtp.mail.me.com", "587"));
Check("Apple's mailbox asks for an app password and links to where one is made", vm.Mail.Setup.PasswordLabel == "App password"
    && vm.Mail.Setup.ProviderHelp.StartsWith("Apple wants an app-specific password", StringComparison.Ordinal) && vm.Mail.Setup.HasProviderLink);
Save("mail-setup-apple");
// Microsoft's mail takes only its own sign-in. Until Ignis is registered with Microsoft the page says it can't be added.
vm.Mail.Setup.MicrosoftReady = false;
vm.Mail.Setup.Provider = vm.Mail.Setup.Providers.First(p => p.Provider?.Id == "outlook");
Check("Microsoft's mail says plainly that it can't be added yet", vm.Mail.Setup.ProviderHelp.Contains("its own sign-in window", StringComparison.Ordinal)
    && vm.Mail.Setup.ImapHost == "outlook.office365.com" && vm.Mail.Setup.AsksPassword && vm.Mail.Setup.SaveLabel == "Save");
// Once it is, there is no password box and the button opens Microsoft's page.
vm.Mail.Setup.MicrosoftReady = true;
vm.Mail.Setup.Address = "thandi@outlook.com";
Check("With Microsoft's sign-in there is no password box, and the button signs in on Microsoft's page", !vm.Mail.Setup.AsksPassword
    && vm.Mail.Setup.SaveLabel == "Sign in with Microsoft" && vm.Mail.Setup.ProviderHelp.StartsWith("Microsoft takes no password", StringComparison.Ordinal));
Save("mail-setup-microsoft");
vm.Mail.Setup.MicrosoftReady = Webignite.Core.Mail.MicrosoftMail.Ready;
SeedMail();
// Putting a mailbox on the phone: its QR code and the 8-letter code that unlocks it, which goes nowhere but the screen.
{
    var work = store.ListMailAccounts().First(a => a.Id == "m1");
    vm.Mail.EditMailbox(work);
    vm.Mail.Setup.ShowPhoneCodeCommand.Execute(null);
    Check("Without a saved password, Put on a phone says to save it first", !vm.Mail.Setup.HasPhoneCode && vm.Mail.Setup.MessageIsProblem);
    services.Secrets.Write(Webignite.Mail.MailService.SecretName(work), "snapshot-password");
    vm.Mail.Setup.ShowPhoneCodeCommand.Execute(null);
    Check("Put on a phone shows a QR code and an 8-letter code", vm.Mail.Setup.HasPhoneCode
        && System.Text.RegularExpressions.Regex.IsMatch(vm.Mail.Setup.PhoneCode, "^[A-Z2-9]{4}-[A-Z2-9]{4}$"));
    window.Height = 1200;
    Save("mail-setup-phone");
    window.Height = 860;
    vm.Mail.Setup.HidePhoneCodeCommand.Execute(null);
    Check("Done takes the code away", !vm.Mail.Setup.HasPhoneCode && vm.Mail.Setup.PhoneQr is null);
    services.Secrets.Delete(Webignite.Mail.MailService.SecretName(work));
}
vm.Mail.Setup.CancelCommand.Execute(null);
vm.Mail.Reload();
vm.Mail.Status = "";
vm.Mail.StatusIsProblem = false;
var opened = vm.Mail.Messages.First(m => m.Summary.Uid == 41);
Wait(vm.Mail.Select(opened), "The mail opened");
Save("mail");
// The words on a page can be picked with the mouse: the subject of the open mail, by dragging over it.
{
    var subject = window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().First(t => t.IsEffectivelyVisible && t.Classes.Contains("readersubject"));
    var from = subject.TranslatePoint(new Point(1, 8), window)!.Value;
    var to = from + new Point(subject.TextLayout.WidthIncludingTrailingWhitespace, 0);
    window.MouseMove(from);
    window.MouseDown(from, Avalonia.Input.MouseButton.Left);
    for (var step = 1; step <= 4; step++)
        window.MouseMove(from + (to - from) * (step / 4.0), Avalonia.Input.RawInputModifiers.LeftMouseButton);
    window.MouseUp(to, Avalonia.Input.MouseButton.Left);
    Check("Dragging over a mail's subject picks its words", TextPick.Picked == opened.Summary.Subject);
    Save("mail-subject-picked");
    // Three clicks by a hand that moves a little pick all of the subject, and in the mail its paragraph.
    void ClickThree(Point at)
    {
        for (var i = 0; i < 3; i++)
        {
            var place = at + new Point(i * 4, i % 2 * 3);
            window.MouseMove(place);
            window.MouseDown(place, Avalonia.Input.MouseButton.Left);
            window.MouseMove(place + new Point(1, 1), Avalonia.Input.RawInputModifiers.LeftMouseButton);
            window.MouseUp(place + new Point(1, 1), Avalonia.Input.MouseButton.Left);
        }
        Dispatcher.UIThread.RunJobs();
    }
    ClickThree(from + new Point(10, 0));
    Check("Three clicks pick a mail's whole subject", TextPick.Picked == opened.Summary.Subject);
    var words = OpenMail.Click(window, ClickThree);
    Check($"Three clicks in a mail pick a paragraph: {words}", words.Contains(' ', StringComparison.Ordinal));
    Save("mail-paragraph-picked");
    OpenMail.Clear(window);
    TextPick.Clear();
    window.MouseMove(new Point(-10, -10));
    Dispatcher.UIThread.RunJobs();
}
// A narrow window, snapped beside another on a laptop: Mail's folders fold to their strip by themselves so the
// reader keeps room to read, the page is never wider than the window, and they come back when it widens.
{
    window.Width = 680;
    Dispatcher.UIThread.RunJobs();
    Save("narrow-mail");
    var grid = window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.PanelGrid>().First(g => g.IsEffectivelyVisible);
    var folders = grid.Children.First(c => Webignite.Desktop.Controls.PanelGrid.GetPane(c) == "folders");
    var reader = grid.Children.First(c => Webignite.Desktop.Controls.PanelGrid.GetPane(c) == "reader");
    Check("At 680 px Mail's folders fold away and the page fits the window", !folders.IsVisible && grid.Bounds.Width <= 680.5);
    Check("The reader keeps room to read in a narrow window", reader.Bounds.Width >= 300);
    Open(Page.Money);
    Save("narrow-money");
    services.Settings.Appearance = services.Settings.Appearance with { Places = MenuPlaces.Side };
    Dispatcher.UIThread.RunJobs();
    Check("With the side menu, a narrow window shows it as icons", vm.Sidebar.IsIcons && !vm.Sidebar.IsFull);
    window.Width = 1280;
    Dispatcher.UIThread.RunJobs();
    Check("Wide again, the side menu has its names", vm.Sidebar.IsFull);
    services.Settings.Appearance = services.Settings.Appearance with { Places = MenuPlaces.Both };
    Open(Page.Mail);
    Dispatcher.UIThread.RunJobs();
    Check("Wide again, Mail's folders come back", folders.IsVisible);
}
SaveLooks("mail");
{
    // A hidden pane leaves a strip with its name; a click on it, or Ctrl+Shift+1, brings it back.
    vm.TogglePaneCommand.Execute("1");
    Dispatcher.UIThread.RunJobs();
    var rail = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Classes.Contains("panerail"));
    Check("Ctrl+Shift+1 hides Mail's folders and leaves a strip to bring them back", !vm.Mail.Panels["folders"].IsShown && rail is not null);
    Save("mail-folders-hidden");
    rail?.Command?.Execute(null);
    rail?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    Check("Clicking the strip brings the folders back", vm.Mail.Panels["folders"].IsShown);
    vm.TogglePaneCommand.Execute("2");
    Dispatcher.UIThread.RunJobs();
    Check("Ctrl+Shift+2 hides the mail list too, and the open mail gets the room", !vm.Mail.Panels["messages"].IsShown && vm.Mail.Panels["reader"].IsShown);
    Save("mail-list-hidden");
    vm.TogglePaneCommand.Execute("3");
    vm.TogglePaneCommand.Execute("1");
    Check("One pane always stays, whichever are hidden", vm.Mail.Panels["folders"].IsShown && !vm.Mail.Panels["reader"].IsShown);
    vm.Mail.Panels.ResetCommand.Execute(null);
    Check("Put the panes back shows all three again", vm.Mail.Panels["messages"].IsShown && vm.Mail.Panels["reader"].IsShown && vm.Mail.Panels["folders"].IsShown);
}
{
    // A long line in the conversation must not widen the page past the window and push the list off screen.
    var mailView = window.GetVisualDescendants().OfType<MailView>().First();
    Check("A conversation's long lines keep the mail page inside the window", vm.Mail.Reader?.HasThread == true && mailView.Bounds.Width <= window.Bounds.Width);
    var reader = vm.Mail.Reader!;
    Check("A conversation shows as arrows and where this mail sits, on the details line, with nothing under the mail",
        reader.HasThread && reader.ThreadPosition.EndsWith($"of {reader.Thread.Count}", StringComparison.Ordinal) && (reader.CanGoOlder || reader.CanGoNewer));
    var menu = vm.Mail.MessageMenu().Select(i => i.Header).ToList();
    Check("A mail's right-click menu has the new choices", menu.Contains("Open in a new window") && menu.Contains("Make a task…")
        && menu.Contains("Save as a file…") && menu.Any(h => h.StartsWith("Write to", StringComparison.Ordinal)) && menu.Contains("Select all"));
    Check("The files are a button beside Reply saying how many", !reader.HasAttachments || reader.FilesText.EndsWith(reader.Attachments.Count == 1 ? "file" : "files", StringComparison.Ordinal));
    reader.ToggleRecipientsCommand.Execute(null);
    Save("mail-folded-details");
    reader.ToggleRecipientsCommand.Execute(null);
}
// The same mail in a dark look: it stays on white paper so it can be read.
services.Settings.Appearance = services.Settings.Appearance with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite };
Save("dark-mail");
// Asana's dark look, as Eddie uses it: calm rows, and a mailbox folded up to its name, as every mailbox starts.
services.Settings.Appearance = services.Settings.Appearance with { Theme = Theme.Dark, DarkPalette = DarkPalette.Asana };
{
    var foldedBox = vm.Mail.Mailboxes.First(m => m.HasTitle && m.OwnFolders.Count > 0);
    var noneMade = vm.Mail.Mailboxes.FirstOrDefault(m => m.HasTitle && m.OwnFolders.Count == 0);
    Check("A mailbox with no folders made has no Folders row", noneMade is null || !noneMade.ShowsOwnRow);
    if (!foldedBox.IsFolded)
        foldedBox.ToggleFoldCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("A mailbox starts folded: only its name shows, and a folder open now other than the Inbox",
        foldedBox.IsFolded && foldedBox.Inbox is { IsHidden: true }
        && foldedBox.Folders.Where(f => !f.IsHidden).All(f => f.IsCurrent && f.Role != Webignite.Core.Mail.FolderRole.Inbox)
        && !services.Settings.OpenedMailboxes.Contains(foldedBox.Account!.Id));
    Save("dark-mail-asana");
    foldedBox.ToggleFoldCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Its arrow drops the mailbox's own folders down, Inbox too, and that's kept, while the ones made fold away under Folders",
        !foldedBox.IsFolded && foldedBox.MainFolders.All(f => !f.IsHidden) && foldedBox.IsOwnFolded && foldedBox.ShowsOwnRow
        && foldedBox.OwnFolders.All(f => f.IsHidden || f.IsCurrent) && services.Settings.OpenedMailboxes.Contains(foldedBox.Account!.Id));
    Save("dark-mail-asana-open");
    foldedBox.ToggleOwnFoldCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var parent = foldedBox.OwnFolders.FirstOrDefault(f => f.HasInside);
    Check("Folders drops the folders made down too, and that's kept, a folder with folders inside starting folded",
        !foldedBox.IsOwnFolded && foldedBox.ShowsNewFolder && services.Settings.OpenedMailboxFolders.Contains(foldedBox.Account!.Id)
        && foldedBox.OwnFolders.All(f => f.IsHidden == (parent is not null && parent.Inside.Contains(f) && !f.IsCurrent))
        && parent is null or { ShowsFolded: true });
    if (parent is not null)
    {
        parent.Inside[0].Unread = 2;
        Check("A folded folder adds the unread mail inside it to its own", parent.UnreadText == (parent.Unread + 2).ToString(System.Globalization.CultureInfo.CurrentCulture));
    }
    Save("dark-mail-asana-folders");
    if (parent is not null)
    {
        parent.ToggleFolderFoldCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("Its arrow drops the folders inside down, and that's kept",
            parent.IsFolderOpen && parent.Inside.All(f => !f.IsHidden) && parent.UnreadText == (parent.Unread == 0 ? "" : parent.Unread.ToString(System.Globalization.CultureInfo.CurrentCulture))
            && services.Settings.OpenedMailFolders.Contains(Webignite.Core.Mail.MailboxFolding.FolderKey(foldedBox.Account!.Id, parent.Path)));
        Save("dark-mail-asana-subfolders");
        parent.ToggleFolderFoldCommand.Execute(null);
        parent.Inside[0].Unread = 0;
        Check("Folded again, the folders inside are out of sight and that's kept",
            parent.ShowsFolded && parent.Inside.All(f => f.IsHidden || f.IsCurrent) && services.Settings.OpenedMailFolders.Count == 0);
    }
    foldedBox.ToggleOwnFoldCommand.Execute(null);
    foldedBox.ToggleFoldCommand.Execute(null);
    Check("Folded again, that's kept too", foldedBox.IsFolded && services.Settings.OpenedMailboxes.Count == 0);
}
services.Settings.Appearance = services.Settings.Appearance with { Theme = Theme.Light };

// Mailboxes are dragged into order by their names: a line shows where the dragged one will go, and the order stays.
{
    var boxes = vm.Mail.Mailboxes.Where(m => m.HasTitle).ToList();
    if (boxes.Count > 1)
    {
        boxes[0].DropAbove = true;
        Dispatcher.UIThread.RunJobs();
        Save("mail-mailbox-drop");
        boxes[0].DropAbove = false;
        vm.Mail.MoveMailbox(boxes[1].Account!.Id, boxes[0].Account!.Id, after: false);
        var order = vm.Mail.Mailboxes.Where(m => m.HasTitle).Select(m => m.Account!.Id).ToList();
        Check("A mailbox dropped above another goes on top and the order is kept",
            order[0] == boxes[1].Account!.Id && services.Settings.MailboxOrder.SequenceEqual(order) && vm.Mail.Mailboxes[0].Account is null);
        vm.Mail.MoveMailbox(boxes[0].Account!.Id, boxes[1].Account!.Id, after: false);
        services.Settings.MailboxOrder = [];
    }
}

// The PDF attachment shown in the reading pane. The drawing runs off the screen's thread, so wait for it here.
{
    Wait(vm.Mail.Reader!.Attachments.First(a => a.Name == "booking-report.pdf").PreviewCommand.ExecuteAsync(null), "The PDF preview finished");
    Check("The PDF preview drew its page", vm.Mail.Reader.Preview?.Pages.Count > 0);
    Save("mail-preview-pdf");
    vm.Mail.Reader.Preview?.CloseCommand.Execute(null);
}

// Only one client's mail.
vm.Mail.ClientFilter = vm.Mail.ClientChoices.First(c => c.Label == "Fairfield Physio");
Save("mail-client-filter");
vm.Mail.ClientFilter = vm.Mail.ClientChoices[0];
// Reading a mail takes it off Mail's count in the sidebar at once, not at the next mail check.
var unreadMail = vm.Mail.Messages.FirstOrDefault(m => !m.Summary.Seen && m.Summary.Folder == "INBOX");
if (unreadMail is not null)
    Wait(vm.Mail.Select(unreadMail), "An unread mail opened");
Dispatcher.UIThread.RunJobs();
var inboxesUnread = vm.Mail.Mailboxes.SelectMany(m => m.Folders).Where(f => f.Kind == FolderKind.Folder && f.Role == Webignite.Core.Mail.FolderRole.Inbox).Sum(f => f.Unread);
Check("Mail on the menu counts the same as the inboxes as soon as a mail is read", unreadMail is not null && vm[Page.Mail].Badge == inboxesUnread);
Wait(vm.Mail.Select(vm.Mail.Messages.First(m => m.Summary.Uid == 41)), "The booking mail opened");

// Snooze until a picked day: the small form above the list.
Wait(vm.Mail.SnoozePart.SnoozeMenu().Last().Run!(), "The snooze form opened");
Save("mail-snooze-pick");
vm.Mail.SnoozePart.CancelSnoozePickCommand.Execute(null);

// Mail rules: two rules, then the page with the form.
{
    var work = services.Store.ListMailAccounts().First(a => a.Address.StartsWith("eddie", StringComparison.Ordinal));
    services.Settings.MailRules = new Webignite.Core.Mail.MailRuleSettings
    {
        Rules =
        [
            new() { Id = "r1", AccountId = work.Id, Match = Webignite.Core.Mail.RuleMatch.Domain, Text = "kendalcoffee.co.uk", MoveTo = "INBOX.Clients.Kendal", Category = "clients" },
            new() { Id = "r2", Match = Webignite.Core.Mail.RuleMatch.Subject, Text = "Proof of payment", Category = "accounts", MarkImportant = true },
        ],
    };
    vm.Mail.RulesPart.ManageRulesCommand.Execute(null);
    vm.Mail.RulesPart.RulesPage.Text = "fnb.co.za";
    Save("mail-rules");
    vm.Mail.RulesPart.RulesPage.RunNowCommand.Execute(null);
    Save("mail-rules-run");
    Check("Run now says what the rules would change and waits for a yes",
        vm.Mail.RulesPart.RulesPage.AskingToRun && vm.Mail.RulesPart.RulesPage.PlanText.Contains("would change", StringComparison.Ordinal));
    vm.Mail.RulesPart.RulesPage.DontRunCommand.Execute(null);
    vm.Mail.RulesPart.RulesPage.CloseCommand.Execute(null);
    services.Settings.MailRules = new Webignite.Core.Mail.MailRuleSettings();
}
vm.Mail.Reader!.ReplyCommand.Execute(null);
Check("A reply has the earlier message under it, folded away and not loaded until it's asked for",
    vm.Mail.Composer is { HasQuote: true, ShowQuote: false, ShownQuoteHtml.Length: 0 });
// The reply's opening comes from a saved reply, with Lucy's name filled in.
services.Settings.SavedReplies =
[
    new Webignite.Core.Mail.SavedReply("sr1", "Looking into it", "Hi {name},\n\nThanks for letting me know. I'm looking at it now and will come back to you before lunch."),
    new Webignite.Core.Mail.SavedReply("sr2", "Payment received", "Hi {name},\n\nThank you, the payment from {client} came through."),
];
{
    Dispatcher.UIThread.RunJobs();
    var editor = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Webignite.Desktop.Controls.RichTextEditor>().First();
    editor.StartTyping();
    editor.InsertDocument(vm.Mail.Composer!.Writing(services.Settings.SavedReplies[0]));
    Dispatcher.UIThread.RunJobs();
    Check("A saved reply goes in above the signature, with the name filled in",
        vm.Mail.Composer.Body.StartsWith("Hi Lucy,", StringComparison.Ordinal) && vm.Mail.Composer.Document.HasSignature);
}
vm.Mail.Composer.ShowQuote = true;
Save("mail-reply");
vm.Mail.Composer.StartSaveReply("Thanks for letting me know.");
vm.Mail.Composer.ReplyName = "Thanks for letting me know";
Save("mail-save-reply");
vm.Mail.Composer.CancelSaveReplyCommand.Execute(null);
// Send: the mail waits ten seconds with Undo. The headless clock doesn't tick, so it waits until Undo here.
vm.Mail.Composer.SendCommand.Execute(null);
Save("mail-undo-send");
vm.Mail.SendingPart.UndoSendCommand.Execute(null);
vm.Mail.Composer.DiscardCommand.Execute(null);
vm.Mail.Open(vm.Mail.Mailboxes[0].Folders[0]);
vm.Mail.Status = "";
Save("mail-all-inboxes");
vm.Mail.Search = "booking";
Check("Searching offers the mail server too, and only while something is searched for", vm.Mail.CanSearchServer);
Save("mail-search");
vm.Mail.Search = "";
Check("With nothing searched for, the mail server isn't offered", !vm.Mail.CanSearchServer);
{
    // A repeating invite, and the mail that cancels it.
    var day = DateTime.Today.AddDays(7).ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
    async Task Invite(uint uid, string method, string more)
    {
        var account = store.ListMailAccounts()[0];
        var invite = new MimeKit.MimeMessage { Subject = "Weekly catch-up", MessageId = $"catch-up-{uid}@fairfield.example", Date = DateTimeOffset.Now };
        invite.From.Add(new MimeKit.MailboxAddress("Lucy Dawson", "lucy@fairfieldphysio.co.uk"));
        invite.Body = new MimeKit.MultipartAlternative
        {
            new MimeKit.TextPart("plain") { Text = "A short call each week." },
            new MimeKit.TextPart("calendar") { Text = $"BEGIN:VCALENDAR\r\nMETHOD:{method}\r\nBEGIN:VEVENT\r\nUID:catch-up\r\nSUMMARY:Weekly catch-up\r\nDTSTART:{day}T090000\r\nDTEND:{day}T093000\r\n{more}END:VEVENT\r\nEND:VCALENDAR\r\n" },
        };
        store.SaveMailBody(account.Id, "INBOX", uid, Webignite.Mail.MailComposer.ToBytes(invite));
        var summary = new Webignite.Core.Mail.MailSummary
        {
            AccountId = account.Id, Folder = "INBOX", Uid = uid, MessageId = invite.MessageId, Date = invite.Date, Subject = invite.Subject, Seen = true,
            From = new("Lucy Dawson", "lucy@fairfieldphysio.co.uk"), To = [new(null, account.Address)],
        };
        store.SaveMailSummaries([summary]);
        vm.Mail.Open(vm.Mail.Mailboxes[0].Folders[0]);
        await vm.Mail.Select(vm.Mail.Messages.First(m => m.Summary.Uid == uid));
        for (var i = 0; i < 100 && vm.Mail.Reader is { IsLoading: true }; i++)
            await Task.Delay(20);
    }
    await Invite(9901, "REQUEST", "RRULE:FREQ=WEEKLY;COUNT=6\r\n");
    Check("A repeating invite offers every date", vm.Mail.Reader is { MeetingRepeats: true });
    Save("mail-invite-repeats");
    vm.Mail.Reader!.AddMeetingCommand.Execute(null);
    await Invite(9902, "CANCEL", "");
    Check("The mail that cancels it offers to take it out", vm.Mail.Reader is { CanTakeOutMeeting: true });
    Save("mail-invite-cancelled");
    vm.Mail.Reader!.TakeOutMeetingCommand.Execute(null);
    store.DeleteMailMessages(store.ListMailAccounts()[0].Id, "INBOX", [9901, 9902]);
    vm.Mail.Open(vm.Mail.Mailboxes[0].Folders[0]);
}
// Organising: a category across both mailboxes, several messages picked, a quick filter, the editors.
vm.Mail.Open(vm.Mail.Categories.First(c => c.Keyword == "clients"));
Save("mail-category");
{
    var named = vm.Mail.Mailboxes.First(m => m.HasTitle);
    named.OpenInboxCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("A click on a mailbox's name opens its Inbox, and the name lights up with the Inbox's unread count",
        vm.Mail.CurrentFolder == named.Inbox && named.IsInboxCurrent && named.Inbox!.IsHidden && named.InboxUnreadText == named.Inbox.UnreadText);
    Save("mail-mailbox-inbox");
}
vm.Mail.Open(vm.Mail.Mailboxes[0].Folders[0]);
foreach (var i in new[] { 3, 4, 5 })
    vm.Mail.Selection.Select(i);
Save("mail-many-picked");
vm.Mail.Selection.Clear();
vm.Mail.Filter = Webignite.Core.Mail.MailFilter.Unread;
Save("mail-filter-unread");
vm.Mail.Filter = Webignite.Core.Mail.MailFilter.All;
vm.Mail.EditorsPart.StartNewCategory([]);
vm.Mail.EditorsPart.CategoryEditor!.Name = "Later";
vm.Mail.EditorsPart.CategoryEditor.PickOwnCommand.Execute("#7048E8");
Check("A category can have a colour of its own from the colour picker, and then none of the offered ones is ringed",
    vm.Mail.EditorsPart.CategoryEditor.Colour == "#7048E8" && !vm.Mail.EditorsPart.CategoryEditor.Colours.Any(c => c.IsChosen));
Save("mail-new-category");
vm.Mail.Mailboxes[1].NewFolderCommand.Execute(null);
vm.Mail.EditorsPart.FolderEditor!.Name = "Banking";
Save("mail-new-folder");
vm.Mail.EditorsPart.FolderEditor.CancelCommand.Execute(null);
vm.Mail.Open(vm.Mail.Mailboxes[0].Folders[0]);
vm.Mail.Panels.Show("folders", false);
vm.Mail.Panels.Resized("messages", 460);
Wait(vm.Mail.Select(vm.Mail.Messages.First(m => m.Summary.Uid == 41)), "The booking mail opened");
Save("mail-panels-no-folders");
vm.Mail.Panels.Move("reader", -1);
Save("mail-panels-reader-left");
vm.Mail.Panels.ResetCommand.Execute(null);
// A Teams invite in a mail: a bar on the mail offers to add it to the calendar, with a Join link.
{
    var invite = new MimeKit.MimeMessage { Subject = "Website kick-off", MessageId = "kickoff@bramleybuilders.co.uk" };
    invite.From.Add(new MimeKit.MailboxAddress("Peter Walsh", "peter@bramleybuilders.co.uk"));
    invite.To.Add(new MimeKit.MailboxAddress(null, "eddie@webignite.co.za"));
    var meetingDay = today.AddDays(4);
    var ics = "BEGIN:VCALENDAR\r\nMETHOD:REQUEST\r\nBEGIN:VEVENT\r\nUID:kickoff\r\nORGANIZER;CN=Peter Walsh:mailto:peter@bramleybuilders.co.uk\r\nSUMMARY:Website kick-off\r\n"
        + $"DTSTART:{meetingDay:yyyyMMdd}T100000\r\nDTEND:{meetingDay:yyyyMMdd}T104500\r\nLOCATION:Microsoft Teams Meeting\r\n"
        + "X-MICROSOFT-SKYPETEAMSMEETINGURL:https://teams.microsoft.com/l/meetup-join/19%3ameeting_kickoff/0\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
    var forms = new MimeKit.MultipartAlternative
    {
        new MimeKit.TextPart("html") { Text = "<p>Hi Eddie,</p><p>Let's kick the new website off on Teams. Sipho from our side will join too.</p><p>Peter</p>" },
        new MimeKit.TextPart("calendar") { Text = ics },
    };
    invite.Body = forms;
    using var raw = new MemoryStream();
    invite.WriteTo(raw);
    store.SaveMailSummaries([new Webignite.Core.Mail.MailSummary
    {
        AccountId = "m1", Folder = "INBOX.Clients", Uid = 70, Date = DateTimeOffset.Now.AddHours(-3), MessageId = "kickoff@bramleybuilders.co.uk",
        From = new("Peter Walsh", "peter@bramleybuilders.co.uk"), To = [new(null, "eddie@webignite.co.za")], Subject = "Website kick-off",
        Preview = "Hi Eddie, let's kick the new website off on Teams.", Seen = true,
    }]);
    store.SaveMailBody("m1", "INBOX.Clients", 70, raw.ToArray());
    vm.Mail.Open(vm.Mail.Mailboxes.SelectMany(m => m.Folders).First(f => f.IsRealFolder && f.Mailbox.Id == "m1" && f.Path == "INBOX.Clients"));
    Dispatcher.UIThread.RunJobs();
    Wait(vm.Mail.Select(vm.Mail.Messages.First(m => m.Summary.Uid == 70)), "The invite opened");
    var reader = vm.Mail.Reader!;
    Check("A mail with a meeting invite offers to add it, with what the invite says filled in",
        reader.HasMeeting && reader.MeetingCanBeAdded && reader.MeetingTitle == "Website kick-off" && reader.MeetingTime == "10:00"
        && reader.MeetingDay == meetingDay.ToDateTime(TimeOnly.MinValue) && reader.CanJoinMeeting
        && reader.MeetingLinkTyped.StartsWith("https://teams.microsoft.com/l/meetup-join/", StringComparison.Ordinal) && !reader.CanOfferMeeting);
    Check("Someone's invite can be answered", reader.CanAnswerMeeting && reader.MeetingAnswerText.Contains("Peter Walsh", StringComparison.Ordinal));
    Save("mail-meeting");
    reader.AcceptMeetingCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Accept opens the answer to the organiser, and nothing is in the calendar before it is sent",
        vm.Mail.Composer is { } answer && answer.To.Contains("peter@bramleybuilders.co.uk", StringComparison.Ordinal) && answer.Subject == "Accepted: Website kick-off"
        && !store.ListEvents(meetingDay, meetingDay).Any(e => e.Title == "Website kick-off"));
    Save("mail-meeting-answer");
    vm.Mail.Composer!.DiscardCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Wait(vm.Mail.Select(vm.Mail.Messages.First(m => m.Summary.Uid == 70)), "The invite opened after its answer was discarded");
    reader = vm.Mail.Reader!;
    reader.AddMeetingCommand.Execute(null);
    var kept = store.ListEvents(meetingDay, meetingDay).SingleOrDefault(e => e.Title == "Website kick-off");
    Check("Add to calendar writes it in once, with its Join link, its end and the client",
        kept is { JoinLink: not null, Customer: "Bramley Builders" } && kept.Start == new TimeOnly(10, 0) && kept.End == new TimeOnly(10, 45) && reader.MeetingAdded && !reader.MeetingCanBeAdded);
    Wait(vm.Mail.Select(vm.Mail.Messages.First(m => m.Summary.Uid == 70)), "The invite opened again");
    Check("Opened again, the mail says it is in the calendar already", vm.Mail.Reader!.MeetingAdded && vm.Mail.Reader.MeetingLead.StartsWith("In your calendar", StringComparison.Ordinal));
    Save("mail-meeting-added");
    vm.Mail.Reader.ShowMeetingInDiaryCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Show in the diary opens the diary at the meeting's day",
        vm.Selected.Key == Page.Calendar && vm.Current.Page is CalendarViewModel { IsDiary: true, Diary: { } at } && (at.Left.Date == meetingDay || at.Right.Date == meetingDay));
    if (kept is not null)
        store.DeleteEvent(kept.Id);
    Open(Page.Mail);
}
// Mail as Outlook, Gmail and a newsletter write it, each drawn in the reading pane.
foreach (var (name, html) in MailSamples.All)
{
    var sample = new MimeKit.MimeMessage { Subject = "Sample: " + name };
    sample.From.Add(new MimeKit.MailboxAddress("Peter Walsh", "peter@bramleybuilders.co.uk"));
    sample.Body = new MimeKit.TextPart("html") { Text = html };
    using var raw = new MemoryStream();
    sample.WriteTo(raw);
    store.SaveMailBody("m1", "INBOX.Clients", 70, raw.ToArray());
    Wait(vm.Mail.Select(vm.Mail.Messages.First(m => m.Summary.Uid == 70)), "A sample mail opened");
    vm.Mail.Reader!.ShowImagesCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Save("mail-html-" + name);
}
vm.Mail.Open(vm.Mail.Mailboxes[0].Folders[0]);
Open(Page.Clients);
vm.Clients.OpenCommand.Execute(vm.Clients.Rows.First(r => r.Client.Name == "Fairfield Physio"));
OpenSection("mail");
Dispatcher.UIThread.RunJobs();
Save("client-mail");

// Files: the client folders first, the three views, and each change it makes put back with Undo.
{
    foreach (var folder in new[] { "Bramley Builders", "Fairfield", "Lucy Designs" })
        Directory.CreateDirectory(Path.Combine(projects, folder));
    var site = Path.Combine(projects, "Bramley Builders");
    Directory.CreateDirectory(Path.Combine(site, "Photos"));
    Directory.CreateDirectory(Path.Combine(site, "Logo"));
    File.WriteAllBytes(Path.Combine(site, "Bramley website brief.pdf"), SamplePdf("Bramley Builders", "Website brief"));
    File.WriteAllBytes(Path.Combine(site, "Quote QU-0042.pdf"), SamplePdf("Quote QU-0042", "R 17 700.00"));
    File.WriteAllText(Path.Combine(site, "Sitemap.docx"), "sitemap");
    File.WriteAllText(Path.Combine(site, "Copy for the home page.txt"), "Building the Bramley since 1998.");
    var logoPng = Path.Combine(RepoRoot(), "src", "Webignite.Desktop", "Assets", "webignite-logo.png");
    foreach (var picture in new[] { "Site visit 1.png", "Site visit 2.png", "Finished house.png" })
        File.Copy(logoPng, Path.Combine(site, picture));
    File.SetLastWriteTime(Path.Combine(site, "Sitemap.docx"), DateTime.Now.AddDays(-20));

    Open(Page.Files);
    var files = vm.Files;
    Check("Files starts in the client folders", files.Folder == projects);
    Check("Client folders are listed by client in the side list", files.Places[0].Places.Any(p => p.Name == "Bramley Builders" && p.Path == site));
    files.GoTo(site);
    Check("Folders come first, then files by name", files.Items.OfType<FileRowViewModel>().Select(r => r.Name).Take(3).SequenceEqual(["Logo", "Photos", "Bramley website brief.pdf"]));
    files.ShowAsCommand.Execute(Webignite.Core.Files.FileView.Details);
    Save("files-details");
    // Two folders side by side: a second whole explorer opens beside the first, on the same folder, and goes again.
    files.ToggleDualPaneCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    files.OtherPane?.GoTo(projects);
    Dispatcher.UIThread.RunJobs();
    Check("Two folders side by side: a second pane with its own folder, no places list and no third pane", files is { IsDualPane: true, OtherPane: { IsSecondPane: true, CanSplit: false } other }
        && other.Folder == projects && files.Folder == site && services.Settings.Files.DualPane
        && window.GetVisualDescendants().OfType<FilesView>().Count() == 2);
    Save("files-two-panes");
    files.ToggleDualPaneCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("And closes again", !files.IsDualPane && !services.Settings.Files.DualPane && window.GetVisualDescendants().OfType<FilesView>().Count() == 1);
    {
        // The right-click menus: on a picture, on a folder, and on empty space.
        var filesView = window.GetVisualDescendants().OfType<FilesView>().First();
        IEnumerable<string> Headers(IEnumerable<Avalonia.Controls.Control> items) =>
            items.OfType<Avalonia.Controls.MenuItem>().Select(i => i.Header as string ?? "");
        files.Selected = [files.Items.OfType<FileRowViewModel>().First(r => r.Name == "Site visit 1.png")];
        var onPicture = Headers(filesView.MenuItems(files)).ToList();
        files.Selected = [files.Items.OfType<FileRowViewModel>().First(r => r.Name == "Logo")];
        var onFolder = Headers(filesView.MenuItems(files)).ToList();
        files.Selected = [];
        var onSpace = Headers(filesView.MenuItems(files)).ToList();
        Check("A picture's right-click has Mark-up, Mail it, Link to a client and Copy as path",
            onPicture.Contains("Draw on it in Mark-up") && onPicture.Contains("Mail it") && onPicture.Contains("Link to a client") && onPicture.Contains("Copy as path"));
        Check("A folder's right-click opens it in a new window", onFolder.Contains("Open in a new window"));
        Check("Right-click on empty space has View, Refresh and Favourites",
            onSpace.Contains("View") && onSpace.Contains("Refresh") && onSpace.Any(h => h.Contains("Favourites", StringComparison.Ordinal)));
    }
    {
        // Tabs along the top, as File Explorer has them: a middle click on a folder opens it in a tab behind, each tab
        // keeps its own place and Back, and closing one goes back to the other.
        Check("Files has one tab to start, named after its folder", files.FolderTabs.Count == 1 && files.FolderTabs[0].Title == "Bramley Builders" && !files.CanCloseFolderTab);
        files.OpenInNewTab(Path.Combine(site, "Photos"));
        Check("A middle click on a folder opens it in a tab behind, leaving this one on screen",
            files.FolderTabs.Count == 2 && files.FolderTabs[1].Title == "Photos" && files.FolderTabs[0].IsCurrent && files.Folder == site);
        files.NewFolderTabCommand.Execute(null);
        Check("A new tab opens just right of the one on screen, where Files starts", files.FolderTabs.Count == 3 && files.FolderTabs[1].IsCurrent && files.Folder == projects);
        files.FolderTabs[2].ShowCommand.Execute(null);
        Check("Picking a tab shows its folder", files.Folder == Path.Combine(site, "Photos") && !files.BackCommand.CanExecute(null));
        Save("files-tabs");
        files.FolderTabs[2].CloseCommand.Execute(null);
        files.FolderTabs[1].CloseCommand.Execute(null);
        Check("Closing the tabs goes back to the first, as it was", files.FolderTabs.Count == 1 && files.Folder == site);
    }
    files.GroupByCommand.Execute(Webignite.Core.Files.FileGrouping.Kind);
    Save("files-grouped");
    files.GroupByCommand.Execute(Webignite.Core.Files.FileGrouping.None);
    files.ShowAsCommand.Execute(Webignite.Core.Files.FileView.List);
    Save("files-list");
    files.ShowAsCommand.Execute(Webignite.Core.Files.FileView.Thumbnails);
    var until = DateTime.UtcNow.AddSeconds(5);
    while (files.Items.OfType<FileRowViewModel>().Any(r => r.IsPicture && !r.HasThumbnail) && DateTime.UtcNow < until)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }
    Check("Pictures show as thumbnails", files.Items.OfType<FileRowViewModel>().Where(r => r.IsPicture).All(r => r.HasThumbnail));
    Save("files-thumbnails");
    files.ShowAsCommand.Execute(Webignite.Core.Files.FileView.Details);

    FileRowViewModel Row(string name) => files.Items.OfType<FileRowViewModel>().First(r => r.Name == name);
    files.NewFolderCommand.Execute(null);
    var made = files.Items.OfType<FileRowViewModel>().FirstOrDefault(r => r.IsRenaming);
    Check("A new folder is made and ready to name", made?.Name == "New folder" && Directory.Exists(Path.Combine(site, "New folder")));
    made!.RenameText = "Invoices";
    Save("files-renaming");
    Check("Renaming keeps the new name", files.FinishRename(made) && Directory.Exists(Path.Combine(site, "Invoices")));
    made = Row("Invoices");
    made.IsRenaming = true;
    made.RenameText = "Bad:name";
    Check("A name Windows can't take is refused, with why", !files.FinishRename(made) && made.RenameProblem.Length > 0);
    FilesViewModel.CancelRename(made);
    files.UndoCommand.Execute(null);
    Check("Undo puts the old name back", Directory.Exists(Path.Combine(site, "New folder")) && !Directory.Exists(Path.Combine(site, "Invoices")));
    files.UndoCommand.Execute(null);
    Check("Undo takes the new folder away again", !Directory.Exists(Path.Combine(site, "New folder")));

    files.Selected = [Row("Quote QU-0042.pdf")];
    files.CopyCommand.Execute(null);
    files.GoTo(Path.Combine(projects, "Fairfield"));
    files.Paste();
    Check("Copy and paste puts a copy in the other folder", File.Exists(Path.Combine(projects, "Fairfield", "Quote QU-0042.pdf")) && File.Exists(Path.Combine(site, "Quote QU-0042.pdf")));
    files.Paste();
    Check("Pasting again doesn't overwrite: the copy gets (2)", File.Exists(Path.Combine(projects, "Fairfield", "Quote QU-0042 (2).pdf")));
    files.UndoCommand.Execute(null);
    files.UndoCommand.Execute(null);
    Check("Undo takes both copies away", !Directory.EnumerateFiles(Path.Combine(projects, "Fairfield")).Any());

    files.BackCommand.Execute(null);
    Check("Back returns to the folder before", files.Folder == site);
    files.Selected = [Row("Copy for the home page.txt")];
    files.CutCommand.Execute(null);
    Check("Cut files show faded until pasted", Row("Copy for the home page.txt").IsCut);
    files.GoTo(Path.Combine(site, "Photos"));
    files.Paste();
    Check("Cut and paste moves it", File.Exists(Path.Combine(site, "Photos", "Copy for the home page.txt")) && !File.Exists(Path.Combine(site, "Copy for the home page.txt")));
    files.UndoCommand.Execute(null);
    Check("Undo moves it back", File.Exists(Path.Combine(site, "Copy for the home page.txt")));

    files.UpCommand.Execute(null);
    files.Selected = [Row("Sitemap.docx")];
    files.DeleteCommand.Execute(null);
    Check("Delete sends it away", !File.Exists(Path.Combine(site, "Sitemap.docx")));

    files.Open(Row("Quote QU-0042.pdf"));
    Wait(Task.Run(async () =>
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (files.Preview is { IsLoading: true } && DateTime.UtcNow < until)
            await Task.Delay(20);
    }), "The PDF opens in the preview");
    Check("A PDF opens in the preview, page by page", files.Preview is { Pages.Count: > 0 });
    Save("files-preview");
    files.ClosePreviewCommand.Execute(null);

    // Tags: put on from the right-click menu, shown as dots and in the Tags column, kept through a rename and a
    // move, with a spot in the side list that gathers every tagged file from all the client folders.
    files.Selected = [Row("Bramley website brief.pdf"), Row("Logo")];
    var final = files.AllTags.First(t => t.Id == "final");
    var needsOk = files.AllTags.First(t => t.Id == "needs-ok");
    files.ToggleTagCommand.Execute(final);
    files.Selected = [Row("Quote QU-0042.pdf")];
    files.ToggleTagCommand.Execute(needsOk);
    files.ToggleTagCommand.Execute(final);
    Check("Tagged files show their tags", Row("Bramley website brief.pdf").TagText == "Final" && Row("Logo").HasTags
        && Row("Quote QU-0042.pdf").TagText == "Final, Needs client OK");
    Save("files-tags");

    // The look of the Files app (files-community/Files), in light and in the dark looks: the tabs on a band, the
    // toolbar and the files each on a rounded card over a soft tint, the side list on the tint with folding headings.
    // The details view (where a new install starts) and the thumbnails view, each with something picked.
    {
        var appearance = services.Settings.Appearance;
        void LookDetails(string name)
        {
            files.ShowAsCommand.Execute(Webignite.Core.Files.FileView.Details);
            files.Reveal(Path.Combine(site, "Quote QU-0042.pdf"));
            Save(name);
        }
        void LookGrid(string name)
        {
            files.ShowAsCommand.Execute(Webignite.Core.Files.FileView.Thumbnails);
            files.Reveal(Path.Combine(site, "Photos"));
            Until(() => files.Items.OfType<FileRowViewModel>().Where(r => r.IsPicture).All(r => r.HasThumbnail));
            Save(name);
        }
        Check("Files starts in the details view", new Webignite.Core.Files.FileSettings().View == Webignite.Core.Files.FileView.Details);
        LookDetails("files-look-light-details");
        Check("The toolbar knows something is picked, so Cut, Copy, Rename and Delete can be used", files.HasPick);
        Check("Each kind of file has its own icon and colour, a folder filled yellow",
            Row("Quote QU-0042.pdf").ToneBrush == "FileIconPdf" && Row("Logo").FillBrush == "FolderIcon" && Row("Site visit 1.png").Icon == "Picture");
        Check("Off Windows the rows keep their line icons, as Windows' own icons are fetched only on Windows",
            OperatingSystem.IsWindows() || files.Items.OfType<FileRowViewModel>().All(r => !r.HasShellIcon));
        Check("The folder you're in is picked in the side list",
            files.Places.SelectMany(g => g.Places).Any(p => p.IsCurrent) && files.Places.SelectMany(g => g.Places).Where(p => p.IsCurrent).All(p => p.Path == site));
        LookGrid("files-look-light-grid");
        foreach (var (look, name) in new[] { (DarkPalette.Webignite, "dark"), (DarkPalette.Midnight, "midnight"), (DarkPalette.Dusk, "dusk") })
        {
            services.Settings.Appearance = appearance with { Theme = Theme.Dark, DarkPalette = look };
            LookDetails($"files-look-{name}-details");
            if (look == DarkPalette.Webignite)
                LookGrid("files-look-dark-grid");
        }
        foreach (var (light, name) in new[] { (LightPalette.Standard, "plain"), (LightPalette.Asana, "asana") })
        {
            services.Settings.Appearance = appearance with { Theme = Theme.Light, LightPalette = light };
            LookDetails($"files-look-{name}-details");
        }
        services.Settings.Appearance = appearance;
        LookDetails("files-look-light-details");
        SaveLooks("files-look");
        var tagsHeading = files.Places.First(g => g.Title == "Tags");
        tagsHeading.ToggleCommand.Execute(null);
        bool keptFolded;
        using (var again = new FilesViewModel(services, site))
            keptFolded = !again.Places.First(g => g.Title == "Tags").IsOpen;
        Check("A heading in the side list folds, and is kept folded for next time",
            !tagsHeading.IsOpen && services.Settings.Files.FoldedPlaces.Contains("Tags") && keptFolded);
        Save("files-look-folded");
        tagsHeading.ToggleCommand.Execute(null);
        Check("And opens again", tagsHeading.IsOpen && services.Settings.Files.FoldedPlaces.Count == 0);
        files.IsSearchOpen = true;
        Save("files-look-search");
        files.IsSearchOpen = false;
        files.Selected = [];
        files.PickChanged();
        Check("With nothing picked, what needs a pick is greyed", !files.HasPick && !files.CanShowProperties);
    }
    files.Selected = [Row("Quote QU-0042.pdf")];
    files.ToggleTagCommand.Execute(final);
    Check("Picking a tag again takes it off", Row("Quote QU-0042.pdf").TagText == "Needs client OK");
    files.ToggleTagCommand.Execute(final);

    var briefRow = Row("Bramley website brief.pdf");
    files.StartRename(briefRow);
    briefRow.RenameText = "Website brief v2.pdf";
    files.FinishRename(briefRow);
    Check("A tag stays on a renamed file", Row("Website brief v2.pdf").TagText == "Final");
    files.Selected = [Row("Website brief v2.pdf")];
    files.CutCommand.Execute(null);
    files.GoTo(Path.Combine(projects, "Fairfield"));
    files.Paste();
    Check("A tag goes with a file moved to another folder", Row("Website brief v2.pdf").TagText == "Final");
    files.UndoCommand.Execute(null);
    files.GoTo(site);
    Check("And comes back with it on Undo", Row("Website brief v2.pdf").TagText == "Final");

    files.Selected = [Row("Site visit 1.png")];
    files.ToggleTagCommand.Execute(needsOk);
    files.GroupByCommand.Execute(Webignite.Core.Files.FileGrouping.Tag);
    Check("Grouping by tag follows the tag list, untagged last",
        files.Items.OfType<FileHeaderRow>().Select(h => h.Heading).SequenceEqual(["Final", "Needs client OK", Webignite.Core.Files.FileLists.NoTag]));
    Save("files-by-tag");
    files.GroupByCommand.Execute(Webignite.Core.Files.FileGrouping.None);
    files.FilterByCommand.Execute(final);
    Check("The Tags button shows only files with that tag", files.Items.OfType<FileRowViewModel>().Select(r => r.Name).SequenceEqual(["Logo", "Quote QU-0042.pdf", "Website brief v2.pdf"]));
    files.FilterByCommand.Execute(null);

    File.WriteAllText(Path.Combine(projects, "Lucy Designs", "Final logo.svg"), "<svg/>");
    files.GoTo(Path.Combine(projects, "Lucy Designs"));
    files.Selected = [Row("Final logo.svg")];
    files.ToggleTagCommand.Execute(final);
    Check("Each tag has a spot in the side list", files.Places.Any(g => g.Title == "Tags" && g.Places.Any(p => p.Name == "Final" && p.HasColour)));
    files.Places.First(g => g.Title == "Tags").Places.First(p => p.Name == "Final").GoCommand.Execute(null);
    Check("A tag's spot gathers its files from every client folder", files.IsTagView
        && files.Items.OfType<FileRowViewModel>().Select(r => r.Name).Order().SequenceEqual(["Final logo.svg", "Logo", "Quote QU-0042.pdf", "Website brief v2.pdf"]));
    Save("files-tag-view");
    files.ShowInItsFolder(Row("Final logo.svg"));
    Check("Show in its folder opens the folder with the file picked", files.Folder == Path.Combine(projects, "Lucy Designs") && files.Selected.Single().Name == "Final logo.svg");
    files.BackCommand.Execute(null);
    Check("Back returns to the tag's files", files.IsTagView);
    files.GoTo(site);

    // Settings: tags renamed and recoloured keep their files; a removed tag comes off them.
    Open(Page.Settings);
    var tagSettings = (SettingsViewModel)vm[Page.Settings].Main.Page;
    tagSettings.Open("files");
    tagSettings.FileTags.FileTagRows.First(r => r.Tag.Id == "needs-ok").Colours.First(c => c.Colour == "pink").PickCommand.Execute(null);
    tagSettings.FileTags.NewFileTag = "Logo files";
    tagSettings.FileTags.AddFileTagCommand.Execute(null);
    Check("A tag can be added and recoloured in Settings", services.FileTags.Tags.Any(t => t.Name == "Logo files")
        && services.FileTags.Tags.First(t => t.Id == "needs-ok").Colour == "pink");
    tagSettings.FileTags.FileTagRows.First(r => r.Tag.Name == "Logo files").PickOwnColourCommand.Execute("#2A9D8F");
    Check("A tag can have a colour of its own from the colour picker", services.FileTags.Tags.First(t => t.Name == "Logo files").Colour == "#2A9D8F");
    Save("settings-file-tags");
    {
        var tagButtons = window.GetVisualDescendants().OfType<ColourButton>().Where(b => b.IsEffectivelyVisible).ToList();
        Check("Each tag in Settings has a colour button beside its colours, ringed only on the tag with a colour of its own",
            tagButtons.Count == tagSettings.FileTags.FileTagRows.Count && tagButtons.Count(b => b.Classes.Contains("chosen")) == 1 && !tagButtons.Any(b => b.ShowAlpha));
        var own = tagButtons.Single(b => b.Classes.Contains("chosen"));
        // The tags are low on the page: scrolled to, so they and the picker show.
        Avalonia.Controls.ControlExtensions.BringIntoView(own.FindAncestorOfType<Avalonia.Controls.ItemsControl>()!);
        Dispatcher.UIThread.RunJobs();
        Save("settings-file-tags-colour-button");
        Check("A tag's colour button starts from its colour", own.Colour == Avalonia.Media.Color.FromRgb(0x2A, 0x9D, 0x8F));
        SaveBeside(own, own.Picture(), "settings-file-tags-colour-picker");
        var offered = own.Choices();
        Check("A colour button opens on the picker, with only the person's own colours as a small row under it", offered is ColourChoices { ShowsPicker: true } list
            && list.Dots.Count == (App.Services?.Settings.ColourLibrary.Mine.Count ?? 0));
        SaveBeside(own, offered, "colour-button-choices");
        var otherButton = new ColourButton { Code = "#0B6E4F", ShowAlpha = false };
        Check("Any colour opens on the picker, ready to save to your colours", otherButton.Choices() is ColourChoices { ShowsPicker: true });
        SaveBeside(own, otherButton.Choices(), "colour-button-choices-other");
    }
    Open(Page.Files);
    Check("Files shows a tag's new colour straight away", Row("Quote QU-0042.pdf").Tags.Any(t => t.Colour == "pink"));
    tagSettings.FileTags.FileTagRows.First(r => r.Tag.Id == "invoice-sent").RemoveCommand.Execute(null);
    Check("A removed tag leaves the side list", !files.Places.First(g => g.Title == "Tags").Places.Any(p => p.Name == "Invoice sent"));

    // Finder extras: search as you type (and inside files), the details pane, Quick Look, column view,
    // Favourites and Recents, and quick actions on pictures, PDFs and zips.
    using (var docx = new System.IO.Compression.ZipArchive(File.Create(Path.Combine(site, "Logo", "Sitemap.docx")), System.IO.Compression.ZipArchiveMode.Create))
    using (var xml = new StreamWriter(docx.CreateEntry("word/document.xml").Open()))
        xml.Write("<w:document><w:body><w:p><w:r><w:t>Home, About, Projects, and online booking for site visits.</w:t></w:r></w:p></w:body></w:document>");
    files.GoTo(site);
    files.SearchText = "visit";
    files.StartSearch(); // as Enter does; the pause after typing needs a clock the headless screen doesn't run
    Check("Search finds names as you type, in the folders below too",
        Until(() => !files.StatusText.Contains("Searching", StringComparison.Ordinal) && files.Items.OfType<FileRowViewModel>().Count() == 2)
        && files.Items.OfType<FileRowViewModel>().Select(r => r.Name).Order().SequenceEqual(["Site visit 1.png", "Site visit 2.png"]));
    Save("files-search");
    files.SearchText = "online booking";
    files.SearchInside = true;
    files.StartSearch();
    Check("Words inside files finds a Word document by what it says",
        Until(() => files.Items.OfType<FileRowViewModel>().Any(r => r.Name == "Sitemap.docx" && r.Snippet?.Contains("online booking", StringComparison.Ordinal) == true)));
    files.SearchText = "17 700";
    files.StartSearch();
    Check("And a PDF by its words", Until(() => files.Items.OfType<FileRowViewModel>().Any(r => r.Name == "Quote QU-0042.pdf" && r.Snippet is not null)));
    Save("files-search-inside");
    files.ClearSearchCommand.Execute(null);
    files.SearchInside = false;
    Check("Clearing the search shows the folder again", !files.IsSearching && files.Items.OfType<FileRowViewModel>().Any(r => r.Name == "Logo"));

    files.ShowDetails = true;
    files.Selected = [Row("Quote QU-0042.pdf")];
    files.PickChanged();
    Check("The details pane shows a PDF's pages", Until(() => files.Details is { IsLoading: false, Measure: "1 page", HasPictures: true }));
    Save("files-details-pane");
    files.Selected = [Row("Site visit 1.png")];
    files.PickChanged();
    Check("And a picture's size", Until(() => files.Details is { IsLoading: false } d && d.Measure.Contains('×')));

    files.Selected = [Row("Copy for the home page.txt")];
    files.PickChanged();
    files.ToggleQuickLook();
    Check("Quick Look shows a text file's words", Until(() => files.QuickLook is { IsLoading: false, HasText: true }));
    Save("files-quick-look");
    files.Selected = [Row("Quote QU-0042.pdf")];
    files.PickChanged();
    Check("Moving the pick moves Quick Look with it", Until(() => files.QuickLook is { Name: "Quote QU-0042.pdf", IsLoading: false, HasPictures: true }));
    files.ToggleQuickLook();
    Check("Space again closes it", files.QuickLook is null);
    files.ShowDetails = false;

    files.ShowAsCommand.Execute(Webignite.Core.Files.FileView.Columns);
    files.GoTo(Path.Combine(site, "Logo"));
    Check("Column view shows each folder on the way in a column", files.Columns.Select(c => Path.GetFileName(c.Folder)).SequenceEqual(["Projects", "Bramley Builders"])
        && files.Columns[1].Rows.Single(r => r.IsOnPath).Name == "Logo");
    Save("files-columns");
    files.UpAndPick();
    Check("Left goes back a column with the folder picked", files.Folder == site && files.Selected.Single().Name == "Logo");
    files.ShowAsCommand.Execute(Webignite.Core.Files.FileView.Details);

    files.AddFavourite(Path.Combine(site, "Photos"));
    Check("A folder can be added to Favourites", files.Places.First(g => g.Title == "Favourites").Places.Any(p => p.Name == "Photos" && p.IsFavourite));
    files.Open(Row("Quote QU-0042.pdf"));
    files.ClosePreviewCommand.Execute(null);
    files.Places.First(g => g.Title == "Favourites").Places.First(p => p.Name == "Recent files").GoCommand.Execute(null);
    Check("Recents lists files opened from here", files.ShowingRecents && files.Items.OfType<FileRowViewModel>().First().Name == "Quote QU-0042.pdf");
    Save("files-recents");
    files.RemoveFavourite(Path.Combine(site, "Photos"));
    files.GoTo(site);

    var visit = Path.Combine(site, "Site visit 1.png");
    (int W, int H) Size(string picture)
    {
        using var bitmap = new Bitmap(picture);
        return (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
    }
    var wide = Size(visit);
    files.Selected = [Row("Site visit 1.png")];
    Wait(files.RotateRightCommand.ExecuteAsync(null), "Turning a picture");
    Check("Turn right stands a wide picture on its end", Size(visit) == (wide.H, wide.W));
    files.UndoCommand.Execute(null);
    Check("Undo turns it back", Size(visit) == wide);
    files.Selected = [Row("Quote QU-0042.pdf"), Row("Site visit 2.png")];
    Wait(files.CombineCommand.ExecuteAsync(null), "Putting files into one PDF");
    var combined = Path.Combine(site, "Combined.pdf");
    Check("Put into one PDF makes one PDF with a page for each, ready to name" + (files.MessageIsProblem ? " (" + files.Message + ")" : ""),
        File.Exists(combined) && PdfPageCount(combined) == 2 && files.Items.OfType<FileRowViewModel>().Any(r => r.Name == "Combined.pdf" && r.IsRenaming));
    if (files.Items.OfType<FileRowViewModel>().FirstOrDefault(r => r.Name == "Combined.pdf") is { } combinedRow)
        FilesViewModel.CancelRename(combinedRow);
    files.UndoCommand.Execute(null);
    Check("Undo takes the new PDF away", !File.Exists(combined));
    files.Selected = [Row("Logo"), Row("Quote QU-0042.pdf")];
    Wait(files.ZipCommand.ExecuteAsync(null), "Zipping");
    var zipped = Path.Combine(site, "Bramley Builders.zip");
    using (var zip = System.IO.Compression.ZipFile.OpenRead(zipped))
        Check("Zip puts folders and files in one zip", zip.Entries.Any(z => z.FullName == "Logo/Sitemap.docx") && zip.Entries.Any(z => z.FullName == "Quote QU-0042.pdf"));
    files.UndoCommand.Execute(null);

    // Power tools: Show by kind and date, Space (folder sizes), renaming many at once, and the copy queue.
    files.GoTo(site);
    File.SetLastWriteTime(Path.Combine(site, "Finished house.png"), DateTime.Now.AddYears(-2));
    files.Refresh();
    files.ShowOnlyCommand.Execute(Webignite.Core.Files.KindFilter.Pictures);
    Check("Show, Pictures keeps only the pictures", files.Items.OfType<FileRowViewModel>().All(r => r.IsPicture) && files.Items.OfType<FileRowViewModel>().Count() == 3);
    files.ShowFromCommand.Execute(Webignite.Core.Files.DateFilter.OlderThanAYear);
    Check("And older than a year keeps the old one", files.Items.OfType<FileRowViewModel>().Select(r => r.Name).SequenceEqual(["Finished house.png"])
        && files.FilterLabel == "Pictures, older than a year");
    Save("files-show-filter");
    files.ShowEverythingCommand.Execute(null);

    File.WriteAllBytes(Path.Combine(site, "Photos", "Drone shot.jpg"), new byte[3_000_000]);
    File.WriteAllBytes(Path.Combine(site, "Logo", "logo-print.pdf"), new byte[400_000]);
    files.ToggleSpaceCommand.Execute(null);
    Check("Space adds up the folders and puts the biggest first",
        Until(() => files.StatusText.Contains("in all", StringComparison.Ordinal))
        && files.Items.OfType<FileRowViewModel>().First().Name == "Photos" && files.Items.OfType<FileRowViewModel>().First().SizeText == "2.9 MB".Replace('.', System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator[0]));
    Save("files-space");
    files.ToggleSpaceCommand.Execute(null);

    files.Selected = [Row("Site visit 1.png"), Row("Site visit 2.png"), Row("Finished house.png")];
    files.StartBulkRename();
    var bulk = files.BulkRename!;
    bulk.Find = "Site visit 1";
    bulk.Replace = "Site visit 2";
    Check("Bulk rename won't give two files one name", !bulk.CanApply && bulk.Problem.Length > 0);
    bulk.Find = "";
    bulk.Numbered = true;
    bulk.NumberedName = "Bramley";
    Check("Name and number them shows each new name first", bulk.Changes.Select(c => c.To).SequenceEqual(["Bramley 01.png", "Bramley 02.png", "Bramley 03.png"]) && bulk.CanApply);
    Save("files-bulk-rename");
    bulk.ApplyCommand.Execute(null);
    Check("Renaming many at once renames them all, tags and all", files.BulkRename is null
        && File.Exists(Path.Combine(site, "Bramley 01.png")) && !File.Exists(Path.Combine(site, "Site visit 1.png")) && Row("Bramley 01.png").TagText == "Needs client OK");
    files.UndoCommand.Execute(null);
    Check("Undo puts every name back", File.Exists(Path.Combine(site, "Site visit 1.png")) && File.Exists(Path.Combine(site, "Finished house.png")) && Row("Site visit 1.png").HasTags);

    var fairfieldFolder = Path.Combine(projects, "Fairfield");
    files.Bring([Path.Combine(site, "Photos")], move: false, into: fairfieldFolder);
    Check("A folder goes to the copy queue and arrives", files.CopyJobs.Count > 0 && Until(() => files.CopyJobs.Count == 0)
        && File.Exists(Path.Combine(fairfieldFolder, "Photos", "Drone shot.jpg")));
    files.UndoCommand.Execute(null);
    Check("Undo takes the queued copy away again", !Directory.Exists(Path.Combine(fairfieldFolder, "Photos")));

    // A folder moved onto another disk: /dev/shm is a disk of its own on Linux, like a second drive.
    if (Directory.Exists("/dev/shm"))
    {
        var elsewhere = Path.Combine("/dev/shm", "webignite-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(elsewhere, "Drafts"));
        File.WriteAllText(Path.Combine(elsewhere, "Drafts", "brief.txt"), "Two pages, warm colours");
        var landed = Path.Combine(data, "From another disk");
        Webignite.Desktop.Files.FileOps.MoveOne(elsewhere, landed);
        Check("A folder moves onto another disk with what's in it", !Directory.Exists(elsewhere)
            && File.ReadAllText(Path.Combine(landed, "Drafts", "brief.txt")) == "Two pages, warm colours");
    }
    var big = Path.Combine(site, "Walkthrough.mp4");
    File.WriteAllBytes(big, new byte[120_000_000]);
    files.Bring([big], move: false, into: fairfieldFolder);
    var job = files.CopyJobs.Last();
    job.PauseCommand.Execute(null);
    Thread.Sleep(300);
    Dispatcher.UIThread.RunJobs();
    Check("A big copy can be paused part way", job.IsPaused && job.BytesDone < job.BytesTotal);
    Save("files-copy-queue");
    job.ResumeCommand.Execute(null);
    Check("And carries on to the end", Until(() => !files.CopyJobs.Contains(job)) && new FileInfo(Path.Combine(fairfieldFolder, "Walkthrough.mp4")).Length == 120_000_000);
    File.Delete(Path.Combine(fairfieldFolder, "Walkthrough.mp4"));
    files.Bring([big], move: false, into: fairfieldFolder);
    job = files.CopyJobs.Last();
    job.PauseCommand.Execute(null);
    job.StopCommand.Execute(null);
    Check("Stop ends it and drops the half-copied file", Until(() => job.State == Webignite.Desktop.Files.CopyState.Stopped) && !File.Exists(Path.Combine(fairfieldFolder, "Walkthrough.mp4")));
    job.DismissCommand.Execute(null);
    File.Delete(big);

    // PDF tools: two PDFs together, a page turned and moved, pages taken out, filled in and signed, saved,
    // a smaller copy and the pages as pictures. PDFium does the work, on Linux as on Windows.
    var quotePdf = Path.Combine(site, "Quote QU-0042.pdf");
    var briefPdf = Path.Combine(site, "Website brief v2.pdf");
    services.Go.Pdf([quotePdf, briefPdf]);
    var pdf = vm.Pdf;
    Check("PDF tools opens both files' pages together", Until(() => pdf.Pages.Count == 2 && pdf.Pages.All(p => p.Thumbnail is not null)) && pdf.Changed);
    pdf.Picked = [pdf.Pages[1]];
    pdf.TurnRightCommand.Execute(null);
    pdf.MovePicked(0);
    Check("A page can be turned and moved to the front", pdf.Pages[0].Words == "Website brief v2.pdf" && pdf.Pages[0].Angle == 90 && pdf.Pages[0].Number == 1);
    Save("pdf-pages");
    pdf.RangeText = "2";
    Wait(pdf.TakeOutCommand.ExecuteAsync(null), "Taking a page out into a new PDF");
    Check("A page can be taken out into a PDF of its own", File.Exists(Path.Combine(site, "Quote QU-0042 (page 2).pdf")));
    pdf.RangeText = "";

    pdf.Picked = [pdf.Pages[1]];
    Wait(pdf.FillInCommand.ExecuteAsync(null), "Opening a page to fill in");
    var fill = pdf.Filling!;
    var typed = fill.PlaceAt(0.12, 0.3)!;
    typed.Text = "Approved by Peter Walsh";
    fill.UseCommand.Execute(Webignite.Desktop.ViewModels.FillTool.Date);
    fill.PlaceAt(0.12, 0.34);
    var pad = new Avalonia.Controls.Canvas { Width = 520, Height = 180 };
    var line = new Avalonia.Controls.Shapes.Polyline { Stroke = Avalonia.Media.Brushes.Navy, StrokeThickness = 2.5 };
    foreach (var (x, y) in new[] { (40, 120), (80, 40), (120, 130), (160, 50), (200, 120), (260, 90), (320, 100) })
        line.Points.Add(new Point(x, y));
    pad.Children.Add(line);
    fill.KeepSignature(PdfView.SignaturePng(pad));
    fill.PlaceAt(0.3, 0.42);
    Check("Text, the date and a signature go on the page", fill.Stamps.Count == 3 && fill.Stamps.Any(s => s.IsSignature) && services.Settings.Signature is { Length: > 0 });
    Save("pdf-fill");
    fill.DoneCommand.Execute(null);
    var signed = Path.Combine(data, "signed.pdf");
    Wait(pdf.SaveAs(signed), "Saving the signed PDF");
    var signedText = PdfReadText(signed);
    Check("The saved PDF has its pages and the words typed on", PdfPageCount(signed) == 2 && signedText.Contains("Approved by Peter Walsh", StringComparison.Ordinal)
        && signedText.Contains(DateTime.Today.ToString("yyyy", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
    Wait(pdf.SavePicturesCommand.ExecuteAsync(null), "Saving the pages as pictures");
    Check("The pages can be saved as pictures, beside the PDF saved last", Directory.GetFiles(Path.Combine(data, "signed pages"), "*.png").Length == 2);
    Wait(pdf.MakeSmallerCommand.ExecuteAsync(null), "Making a smaller copy");
    Check("Make smaller says what it did", pdf.Message.Length > 0 && !pdf.MessageIsProblem);
    Open(Page.Files);

    services.Go.Folder(Path.Combine(site, "Logo"), newTab: true);
    Check("A folder opens in a Files tab of its own", vm.Open.Count(h => h.Key == Page.Files) == 2 && vm.Files.Folder == Path.Combine(site, "Logo"));
    vm.Close(vm.Current);

    // The client's page finds their folder by name, and asks about one that only looks like it.
    Open(Page.Clients);
    vm.Clients.OpenCommand.Execute(vm.Clients.Rows.First(r => r.Client.Name == "Bramley Builders"));
    Check("A client's folder is found by name", vm.Clients.Detail is { FolderPath: var bramleyFolder, FolderIsGuess: false } && bramleyFolder == site);
    vm.Clients.OpenCommand.Execute(vm.Clients.Rows.First(r => r.Client.Name == "Fairfield Physio"));
    Check("A folder that only looks like the client's is asked about", vm.Clients.Detail is { FolderIsGuess: true } fairfield && fairfield.FolderPath.EndsWith("Fairfield", StringComparison.Ordinal));
    OpenSection("files");
    Dispatcher.UIThread.RunJobs();
    Save("client-folder");
    vm.Clients.Detail!.ConfirmFolderCommand.Execute(null);
    Check("Saying yes keeps it on the client", store.ListClients().First(c => c.Name == "Fairfield Physio").Folder?.EndsWith("Fairfield", StringComparison.Ordinal) == true
        && !vm.Clients.Detail.FolderIsGuess);

    // The app's own Open and Save box, in place of Windows' boxes: the explorer, showing only what fits.
    var openPick = new FilePickerViewModel(services, PickKind.Files, "Open PDFs or pictures", ["*.pdf"], many: true, kindName: "PDFs", start: site);
    var pickWindow = new FilePickerWindow { DataContext = openPick };
    pickWindow.Show();
    Dispatcher.UIThread.RunJobs();
    var pickRows = openPick.Files.Items.OfType<FileRowViewModel>().ToList();
    Check("The Open box shows folders and only the files that fit", pickRows.Count > 0 && pickRows.All(r => r.IsFolder || r.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)));
    using (var pickFrame = pickWindow.CaptureRenderedFrame())
    using (var pickFile = File.Create(Path.Combine(output, "picker-open.png")))
        pickFrame?.Save(pickFile, new PngBitmapEncoderOptions());
    openPick.Files.Open(pickRows.First(r => !r.IsFolder));
    Check("Double-clicking a file picks it", openPick.Done.Task.IsCompletedSuccessfully && openPick.Done.Task.Result is [var picked] && picked.EndsWith(".pdf", StringComparison.Ordinal));
    var savePick = new FilePickerViewModel(services, PickKind.Save, "Save the PDF", ["*.pdf"], kindName: "PDF", suggestedName: "Quote QU-0042", start: site);
    savePick.ChooseCommand.Execute(null);
    Check("Saving over a file asks first", !savePick.Done.Task.IsCompleted && savePick.Message.Contains("already", StringComparison.Ordinal));
    savePick.ChooseCommand.Execute(null);
    Check("Saving again replaces it, with the ending added", savePick.Done.Task.Result is [var savedTo] && savedTo == Path.Combine(site, "Quote QU-0042.pdf"));
    savePick.Dispose();
    Check("The next pick starts where the last one was", services.Settings.Files.LastPicked == site);

    // "Show in folder" opens the app's Files, with the file picked.
    services.Go.ShowFile(Path.Combine(site, "Quote QU-0042.pdf"));
    Check("Show in folder opens Files with the file picked", vm.Current.Key == Page.Files && vm.Files.Selected is [{ Name: "Quote QU-0042.pdf" }]);
}

// An invoice email as Approve and email prepares it, from accounts@ with the signature picture.
var logo = File.ReadAllBytes(Path.Combine(RepoRoot(), "src", "Webignite.Desktop", "Assets", "webignite-logo.png"));
var invoiceBox = store.SaveMailAccount(store.ListMailAccounts().Single(a => a.SendsInvoices) with
{
    Signature = "Webignite Accounts\naccounts@webignite.co.za", SignatureImage = logo, SignatureImageType = "image/png",
});
var pdfPath = Path.Combine(data, "Invoice INV-0111.pdf");
File.WriteAllBytes(pdfPath, new byte[48_000]);
var filled = DocumentEmail.Fill(new EmailTemplates().Invoice, new DocumentEmailValues
{
    Kind = DocumentKind.Invoice, ContactName = "Kendal Coffee Roasters", FirstName = "Thandi", Number = "INV-0111", Total = 2725m, AmountDue = 2725m,
    DueOrExpiryDate = DateOnly.FromDateTime(DateTime.Today.AddDays(7)), OnlineLink = "https://in.xero.com/7Hx2kQ", TradingName = "Webignite",
});
services.Go.ComposeMail(new Webignite.Core.Mail.OutgoingMail
{
    AccountId = invoiceBox.Id,
    To = [new("Thandi Mokoena", "accounts@kendalcoffee.co.uk")],
    Subject = filled.Subject,
    Body = filled.Body,
    Attachments = [new Webignite.Core.Mail.OutgoingAttachment("Invoice INV-0111.pdf", 48_000, FilePath: pdfPath)],
}, null, null);
Save("invoice-email");
Check("The signature is in the mail once, picture and all",
    vm.Mail.Composer!.Document.Blocks.Count(b => b.IsSignature && b is Webignite.Core.Writing.PictureBlock) == 1
    && vm.Mail.Composer.Body.Split("Webignite Accounts").Length == 2);
// Address suggestions: type in To and check the list fills in.
{
    var toAddress = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<AddressBox>().First(b => b.Name == "ToBox");
    Check("An address in To shows as a chip, as in Gmail", toAddress.Chips.Count == 1 && toAddress.Box.Text == "");
    var toBox = toAddress.Box;
    toBox.Focus();
    Dispatcher.UIThread.RunJobs();
    toBox.Text = "pet";
    var until = DateTime.UtcNow.AddSeconds(5);
    while (!vm.Mail.Composer!.HasSuggestions && DateTime.UtcNow < until)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }
    Check("Typing in To suggests addresses", vm.Mail.Composer!.HasSuggestions);
    vm.Mail.Composer.AcceptSuggestion();
    Dispatcher.UIThread.RunJobs();
    Check("Picking a suggestion fills it in, as a chip of its own", vm.Mail.Composer.To.Contains("peter", StringComparison.OrdinalIgnoreCase)
        && toAddress.Chips.Count == 2 && toAddress.Box.Text == "");
    toBox.Text = "leon@trimax.co.za, jaco@webignite";
    Dispatcher.UIThread.RunJobs();
    Check("A comma makes what was typed a chip", toAddress.Chips.Count == 3 && toAddress.Box.Text == "jaco@webignite");
    toBox.Text = "";
    toBox.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Back });
    Dispatcher.UIThread.RunJobs();
    Check("Backspace in an empty box takes the last chip back to change it", toAddress.Chips.Count == 2 && toAddress.Box.Text == "leon@trimax.co.za");
    toBox.Text = "leon@trimax";
    toBox.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
    Dispatcher.UIThread.RunJobs();
    Save("compose-chips");
    Check("Enter makes a chip, and one that isn't a full address is marked", toAddress.Chips.Count == 3
        && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(toAddress).OfType<Avalonia.Controls.Border>().Count(b => b.Classes.Contains("addresschip") && b.Classes.Contains("bad")) == 1);

    // A mail the line dropped on: It did go stands beside Send.
    var mayHaveGone = typeof(ComposeViewModel).GetProperty(nameof(ComposeViewModel.MayHaveGone))!;
    mayHaveGone.SetValue(vm.Mail.Composer, true);
    Save("compose-may-have-gone");
    mayHaveGone.SetValue(vm.Mail.Composer, false);

    // Send later, and every menu made as it opens, fills itself first, so it opens whole and not as a thin line.
    var later = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.Button>()
        .First(b => Avalonia.Controls.ToolTip.GetTip(b) as string == "Send at a time you pick");
    var laterMenu = (FreshMenu)later.Flyout!;
    laterMenu.ShowAt(later);
    Dispatcher.UIThread.RunJobs();
    Save("compose-send-later");
    Check("Send later fills its menu before it opens, so it opens whole", laterMenu.IsOpen && laterMenu.Items.Count >= 3);
    laterMenu.Hide();
    var nothing = new FreshMenu();
    nothing.ShowAt(later);
    Check("A menu with nothing in it doesn't open as an empty line", !nothing.IsOpen);
}
// A reply an assistant drafted (a draft from elsewhere, plain text) gets the signature right after the writing.
{
    var drafted = new Webignite.Core.Mail.OutgoingMail
    {
        AccountId = invoiceBox.Id,
        To = [new(null, "accounts@kendalcoffee.co.uk")],
        Cc = [new(null, "leon@trimax.co.za"), new(null, "jaco@webignite.co.za")],
        Subject = "Re: WEBSITE FEEDBACK",
        Body = "Hi Derek,\n\nEk volg net graag op oor die veranderinge.\n\nBaie dankie!",
        DraftUid = 77,
    };
    vm.Mail.Composer!.DiscardCommand.Execute(null);
    services.Go.ComposeMail(drafted, null, null);
    Dispatcher.UIThread.RunJobs();
    var body = vm.Mail.Composer!.Body;
    var until2 = DateTime.UtcNow.AddSeconds(5);
    while (vm.Mail.Composer!.KnownNames is null && DateTime.UtcNow < until2)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }
    Check("A chip for someone known from mail or Contacts shows just their name", vm.Mail.Composer.KnownNames?.Count > 0
        && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<AddressBox>().First(b => b.Name == "ToBox")
            .GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Any(t => !t.Text!.Contains('@') && t.Text.Length > 0));
    Check("A drafted reply gets the signature right after the writing", body.Contains("Baie dankie!\n\nWebignite Accounts", StringComparison.Ordinal)
        && body.Split("Webignite Accounts").Length == 2);
    Check("A mail opens with any earlier message folded away and not loaded until it's asked for",
        !vm.Mail.Composer.ShowQuote && vm.Mail.Composer.ShownQuoteHtml.Length == 0);
    vm.Mail.Composer.ToggleQuoteCommand.Execute(null);
    Check("Show the earlier message loads it", vm.Mail.Composer.ShownQuoteHtml == vm.Mail.Composer.QuoteHtml);
    vm.Mail.Composer.ToggleQuoteCommand.Execute(null);
    Save("compose-reply-signature");
}
// Formatting: a mail using the format bar's styles, typed straight onto the paper.
{
    var writing = Webignite.Core.Writing.RichText.Starting(
        "Hi Thandi,\n\nHere's what I still need **before Friday**:\n- your logo\n- three photos of the shop\n- the *new* opening hours\n\nThe draft site is up at [this link](https://kendal.webignite.co.za).",
        Webignite.Core.Writing.RichText.Signature(invoiceBox.Signature, invoiceBox.SignatureImage, invoiceBox.SignatureImageType));
    var hi = (Webignite.Core.Writing.TextBlock)writing.Blocks[0];
    hi.Style = Webignite.Core.Writing.BlockStyle.Heading2;
    var friday = (Webignite.Core.Writing.TextBlock)writing.Blocks[2];
    friday.Format(25, 38, f => f with { Colour = "#c0392b", Highlight = "#fff3a0" });
    var table = Webignite.Core.Writing.TableBlock.Empty(2, 2);
    table.Rows[0][0].Insert(0, "Hosting", default);
    table.Rows[0][1].Insert(0, "R 450 a month", default);
    table.Rows[1][0].Insert(0, "Domain", default);
    table.Rows[1][1].Insert(0, "R 150 a year", new(Bold: true));
    writing.Blocks.Insert(7, table);
    writing.Blocks.Insert(8, new Webignite.Core.Writing.TextBlock("Pricing as agreed on the call.") { Style = Webignite.Core.Writing.BlockStyle.Quote });
    vm.Mail.Composer!.Document = writing;
}
Save("mail-format");
// Typing goes into the editor, at the caret.
{
    Dispatcher.UIThread.RunJobs();
    var editor = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Webignite.Desktop.Controls.RichTextEditor>().First();
    editor.StartTyping();
    Dispatcher.UIThread.RunJobs();
    window.KeyTextInput("Morning! ");
    Dispatcher.UIThread.RunJobs();
    Check("Typing goes into the mail editor", vm.Mail.Composer!.Body.StartsWith("Morning! Hi Thandi", StringComparison.Ordinal) && vm.Mail.Composer.HasChanges);
    window.KeyPress(Avalonia.Input.Key.Z, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.Z, null);
    Dispatcher.UIThread.RunJobs();
    Check("Ctrl+Z takes the typing back", vm.Mail.Composer.Body.StartsWith("Hi Thandi", StringComparison.Ordinal));
}
// Another mailbox swaps the signature where it stands.
{
    var other = vm.Mail.Composer!.Accounts.FirstOrDefault(a => a.Id != invoiceBox.Id);
    if (other is not null)
    {
        vm.Mail.Composer.From = other;
        Dispatcher.UIThread.RunJobs();
        Check("Changing From swaps the signature", !vm.Mail.Composer.Body.Contains("Webignite Accounts", StringComparison.Ordinal)
            && !vm.Mail.Composer.Document.Blocks.Any(b => b is Webignite.Core.Writing.PictureBlock));
        vm.Mail.Composer.From = vm.Mail.Composer.Accounts.First(a => a.Id == invoiceBox.Id);
        Dispatcher.UIThread.RunJobs();
    }
}
vm.Mail.Composer!.DiscardCommand.Execute(null);
vm.Mail.ManageMailboxesCommand.Execute(null);
vm.Mail.Setup.Edit(invoiceBox);
Save("mail-signature-picture");
vm.Mail.Setup.CancelCommand.Execute(null);
vm.Clients.Detail!.BackCommand.Execute(null);
// To approve: a quote Claude prepared, alongside the Xero drafts from earlier.
var assistant = new Webignite.Data.AssistantDocuments(store);
assistant.Draft("quote", "Fairfield Physio", [new("Booking page rebuild", 1, 6500m), new("Mobile testing and fixes (hours)", 4, 650m)],
    DocumentSource.Claude, reference: "Booking page");
assistant.Draft("invoice", "Bramley Builders", [new("Deposit: new website, 50%", 1, 7250m)], DocumentSource.ChatGpt, reference: "Website deposit");
// An assistant adjusts what it prepared in place, and Eddie can delete what never reached Xero.
{
    var prepared = assistant.List("quote", "Fairfield").First(d => d.CanChange);
    var countBefore = store.List(null).Count;
    assistant.Change(prepared.Id, DocumentSource.Claude,
        [new("Booking page rebuild", 1, 6900m), new("Mobile testing and fixes (hours)", 4, 650m)], notes: "Half up front, the rest on going live.");
    Check("An assistant changes a quote not yet in Xero in place: no second one, new total, marked as changed",
        store.List(null).Count == countBefore && store.Get(prepared.Id) is { Document.Total: 9500m, ChangedByAssistant: not null } changedQuote
        && Webignite.Core.Documents.Approvals.Why(changedQuote)!.Reason.StartsWith("Claude changed this quote", StringComparison.Ordinal));
    Open(Page.Quotes);
    vm.Quotes.Refresh();
    var localRow = vm.Quotes.Rows.First(r => r.Stored.Id == prepared.Id);
    Check("A quote that never reached Xero can be deleted from the list, one in Xero can't", localRow.CanDelete && vm.Quotes.Rows.Where(r => r.InXero).All(r => !r.CanDelete));
    Action? putBack = null;
    var noteWas = services.ShowNote;
    services.ShowNote = (_, _, act) => putBack = act;
    vm.Quotes.OpenCommand.Execute(localRow);
    Check("The editor offers Delete for it", vm.Quotes.Editor is { CanDelete: true });
    Save("quote-delete");
    vm.Quotes.Editor!.DeleteCommand.Execute(null);
    Check("Delete closes the editor and takes it off the list, without saving it back", vm.Quotes.Editor is null && store.Get(prepared.Id) is null
        && vm.Quotes.Rows.All(r => r.Stored.Id != prepared.Id) && putBack is not null);
    putBack!();
    Check("Undo puts it back", store.Get(prepared.Id) is not null && vm.Quotes.Rows.Any(r => r.Stored.Id == prepared.Id));
    services.ShowNote = noteWas;
}
Open(Page.Approvals);
vm.Overview.Refresh();
Check("To approve is a card on Overview, with its counts on Quotes and Invoices", vm.Selected.Key == Page.Overview && vm.Modules.All(m => m.Title != "To approve")
    && vm.Approvals.HasRows && vm[Page.Quotes].Badge + vm[Page.Invoices].Badge == vm.Approvals.Rows.Count && vm[Page.Quotes].Badge > 0
    && vm.Overview.Summary.All(l => l.Action != "Review"));
Save("to-approve");
{
    var waitingRow = vm.Approvals.Rows[1];
    waitingRow.OpenCommand.Execute(null);
    var where = waitingRow.IsQuote ? vm.Quotes : vm.Invoices;
    Check("Open shows it in Quotes or Invoices, in the usual editor", vm.Selected.Key == (waitingRow.IsQuote ? Page.Quotes : Page.Invoices) && where.Editor is not null);
    Save("to-approve-open");
    where.Editor!.BackCommand.Execute(null);
    Open(Page.Overview);
}
// A draft in Xero can be taken off the list by hand (one deleted in Xero, say), after a yes; Undo puts it back.
{
    // Overview was opened just before: its rows may not be laid out yet on a slow machine, and its refresh builds To
    // approve's rows afresh, so a row picked before then is no longer the one on screen. The row is picked each turn
    // from what is shown.
    var inXero = vm.Approvals.Rows.First(r => r.CanRemove);
    Avalonia.Controls.Button? takeOff = null;
    for (var turn = 0; turn < 20 && takeOff is null; turn++)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        var buttons = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().ToList();
        foreach (var row in vm.Approvals.Rows.Where(r => r.CanRemove))
            if (buttons.FirstOrDefault(b => ConfirmFlyout.GetCommand(b) == row.RemoveCommand) is { } shown)
            {
                (inXero, takeOff) = (row, shown);
                break;
            }
    }
    var countBefore = vm.Approvals.Rows.Count;
    takeOff?.Flyout?.ShowAt(takeOff);
    var asks = takeOff?.Flyout is ConfirmFlyout { YesButton: not null };
    Dispatcher.UIThread.RunJobs();
    Check("Remove on To approve asks first, in a flyout on the button", asks);
    Save("to-approve-remove");
    takeOff?.Flyout?.Hide();
    inXero.RemoveCommand.Execute(null);
    Check("Take it off takes it off To approve, and leaves it in its list", vm.Approvals.Rows.Count == countBefore - 1
        && store.Get(inXero.Item.Stored.Id) is { OffApprovals: not null });
    store.Update(inXero.Item.Stored.Id, d => d with { OffApprovals = null });
    vm.Approvals.Refresh();
    Check("Put back, it's on To approve again", vm.Approvals.Rows.Count == countBefore);
}

Open(Page.Overview);
Check("A test build hides Check for updates and says nothing about the update server", !vm.Updates.CanUpdate && vm.Updates.CheckNote.Length == 0);
Save("overview");
SaveLooks("overview");
// Overview is the person's to arrange: its own parts can be taken off, and widgets of their own put under them.
{
    var overview = (OverviewViewModel)vm.Current.Page;
    Check("Overview starts with all its own parts and no widgets, so it builds nothing extra",
        overview.ShowFigures && overview.ShowToday && overview.NoBoard && services.Settings.OverviewBoard is null);
    overview.ToggleFiguresCommand.Execute(null);
    overview.AddWidgetsCommand.Execute(null);
    overview.Board!.AddWidget(WidgetKind.Timer);
    overview.Board.AddWidget(WidgetKind.Note);
    overview.Board.AddWidget(WidgetKind.MyTasks);
    overview.Board.IsEditing = false;
    var (wasWide, wasTall) = (window.Width, window.Height);
    window.Height = 1300;
    Dispatcher.UIThread.RunJobs();
    Check("A part taken off is gone, and widgets added sit under what is left and are saved on their own, not as one of My pages",
        !overview.ShowFigures && overview.HasBoard && overview.Board.Widgets.Count == 3 && overview.Board.IsHome
        && services.Settings.OverviewBoard is { Widgets.Count: 3 } && !services.Settings.OverviewParts.Figures
        && services.Settings.MyPages.All(p => p.Id != OverviewParts.BoardId));
    Save("overview-own-widgets");
    // Back to how it came, for the screens that follow.
    foreach (var widget in overview.Board.Widgets.ToList())
        overview.Board.RemoveWidget(widget);
    overview.ToggleFiguresCommand.Execute(null);
    window.Height = wasTall;
    Dispatcher.UIThread.RunJobs();
    Check("The figures put back show again", overview.ShowFigures && services.Settings.OverviewBoard is { Widgets.Count: 0 });
}
// Not every mail needs a reply: the × waves one off, and Undo brings it back.
{
    var overview = (OverviewViewModel)vm[Page.Overview].Main.Page;
    // Every line showing, so a line further down doesn't move up into view and keep the count the same.
    if (overview.MoreSummaryText.StartsWith("Show ", StringComparison.Ordinal) && overview.MoreSummaryText != "Show fewer")
        overview.ToggleSummaryCommand.Execute(null);
    var waiting = overview.Summary.Where(l => l.CanWaveOff).ToList();
    if (waiting.Count > 0)
    {
        var first = waiting[0];
        first.NoReplyNeededCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("A mail waved off as needing no reply leaves Needs you", overview.Summary.Count(l => l.CanWaveOff) == waiting.Count - 1
            && overview.Summary.All(l => l.Text != first.Text));
        services.Settings.NoReplyNeeded = new Dictionary<string, DateTimeOffset>();
        overview.Refresh();
        Check("Undoing it brings it back", overview.Summary.Count(l => l.CanWaveOff) == waiting.Count);
    }
    if (overview.MoreSummaryText == "Show fewer")
        overview.ToggleSummaryCommand.Execute(null);
}

// Tools: each opens in a small window of its own from the ribbon or the menu. The calculator, then its answer on an invoice.
// A pop-up drawn beside what opens it, over a picture of the main window: these pictures can't draw pop-ups. It goes
// under the part that opens it, or to its left where there isn't room underneath.
void SaveBeside(Avalonia.Controls.Control anchor, Avalonia.Controls.Control popUp, string name)
{
    Dispatcher.UIThread.RunJobs();
    using var under = window.CaptureRenderedFrame();
    var card = new Avalonia.Controls.Border
    {
        Classes = { "card" }, Padding = new Thickness(12), Child = popUp,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
    };
    var beside = new Avalonia.Controls.Window
    {
        Width = window.Width, Height = window.Height,
        Content = new Avalonia.Controls.Grid
        {
            Children =
            {
                new Avalonia.Controls.Image { Source = under, Stretch = Avalonia.Media.Stretch.None, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top },
                card,
            },
        },
    };
    beside.Show();
    Dispatcher.UIThread.RunJobs();
    // Placed once it has been laid out, when its size is known.
    var at = anchor.TranslatePoint(default, window)!.Value;
    var size = card.DesiredSize;
    var below = at.Y + anchor.Bounds.Height + 4;
    card.Margin = below + size.Height <= window.Height
        ? new Thickness(Math.Max(0, Math.Min(at.X, window.Width - size.Width - 8)), below, 0, 0)
        : new Thickness(Math.Max(0, at.X - size.Width - 8), Math.Max(0, Math.Min(at.Y - 120, window.Height - size.Height - 8)), 0, 0);
    SaveWindow(beside, name);
    card.Child = null;
    beside.Content = null;
    beside.Close();
}

void SaveWindow(Avalonia.Controls.Window shown, string name)
{
    for (var i = 0; i < 5; i++)
        Dispatcher.UIThread.RunJobs();
    using var frame = shown.CaptureRenderedFrame();
    using var file = File.Create(Path.Combine(output, name + ".png"));
    frame?.Save(file, new PngBitmapEncoderOptions());
    Console.WriteLine("Saved " + name);
}
Check("A new install opens with the dock as its menu", startsWithDock);
// A tab across the top: one click shows its ribbon of quick tools and leaves the page; a double click opens the area.
{
    Open(Page.Overview);
    Dispatcher.UIThread.RunJobs();
    var computer = vm.AreaTabs.Single(t => t.Area == AppArea.Computer);
    computer.Peek();
    Dispatcher.UIThread.RunJobs();
    Check("One click on a tab shows its ribbon and leaves the page on screen",
        vm.Selected.Key == Page.Overview && vm.DrawerPart.RibbonArea == AppArea.Computer && computer.IsOn && vm.DrawerPart.RibbonItems.Any(i => i.Title == "Files"));
    Save("tab-peek-computer");
    computer.PickCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("A double click opens the area's page", vm.Selected.Key == Page.Computer);
    Open(Page.Overview);
    Dispatcher.UIThread.RunJobs();
}
// A double click on the ribbon's empty space folds it away; on the strip left behind, it comes back. A double click
// on a page in the ribbon only opens the page. (Overview has no ribbon, so on a Planner page.)
{
    Open(Page.Calendar);
    Dispatcher.UIThread.RunJobs();
    var ribbon = window.GetVisualDescendants().OfType<Avalonia.Controls.Border>().First(b => b.Classes.Contains("ribbon"));
    void DoubleClick(Point at)
    {
        for (var i = 0; i < 2; i++)
        {
            window.MouseDown(at, Avalonia.Input.MouseButton.Left);
            window.MouseUp(at, Avalonia.Input.MouseButton.Left);
        }
        Dispatcher.UIThread.RunJobs();
    }
    var items = window.GetVisualDescendants().OfType<Avalonia.Controls.ItemsControl>().First(c => c.Name == "Ribbon");
    // Open: just past the last page in it. Folded: the middle of the strip.
    Point Empty() => vm.DrawerPart.ShowsRibbon
        ? items.TranslatePoint(new Point(items.Bounds.Width + 30, items.Bounds.Height / 2), window)!.Value
        : ribbon.TranslatePoint(new Point(ribbon.Bounds.Width / 2, ribbon.Bounds.Height / 2), window)!.Value;
    var item = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.Classes.Contains("ribbonitem"));
    DoubleClick(item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value);
    Check("A double click on a page in the ribbon leaves the ribbon open", vm.DrawerPart.ShowsRibbon);
    Open(Page.Calendar);
    Dispatcher.UIThread.RunJobs();
    DoubleClick(Empty());
    Check("A double click on the ribbon's empty space folds it away", !vm.DrawerPart.ShowsRibbon && services.Settings.Appearance.RibbonFolded);
    Save("ribbon-folded-by-double-click");
    DoubleClick(Empty());
    Check("And a double click on the strip left brings it back", vm.DrawerPart.ShowsRibbon && !services.Settings.Appearance.RibbonFolded);
    window.MouseMove(new Point(-10, -10)); // the pointer off the window again, so nothing later starts out hovered
    Dispatcher.UIThread.RunJobs();
}
// The side menu, picked in Settings (Look and feel, Menu): the list down the left in place of the tabs and the dock.
{
    var placesBefore = services.Settings.Appearance.Places;
    services.Settings.Appearance = services.Settings.Appearance with { Places = MenuPlaces.Side };
    Open(Page.Overview);
    Dispatcher.UIThread.RunJobs();
    Check("The side menu takes the place of the tabs across the top and the dock",
        vm.MenuPart.IsSidebarMenu && !vm.MenuPart.HasTopTabs && !vm.MenuPart.IsDockMenu && vm.Sidebar.IsFull && vm.Sidebar.Items.Count > 0);
    Save("menu-side");
    Open(Page.Projects);
    Dispatcher.UIThread.RunJobs();
    Check("A Planner page brings up Planner's own list in the side menu", vm.Sidebar.IsPlanner && vm.Sidebar.PlannerItems.Count > 0);
    Save("menu-side-planner");
    var sidePlan = vm.Sidebar.PlannerShown.OfType<NavHeading>().First(h => h.Title == "PLAN");
    sidePlan.ToggleFoldCommand.Execute(null);
    Check("Plan folds in Planner's list", sidePlan.IsFolded && !vm.Sidebar.PlannerShown.Contains(vm[Page.Calendar]));
    sidePlan.ToggleFoldCommand.Execute(null);
    vm.Sidebar.BackCommand.Execute(null);
    Check("The arrow goes back to the main list and leaves the page on screen", !vm.Sidebar.IsPlanner && vm.Selected.Key == Page.Projects);
    Open(Page.Overview);
    foreach (var key in new[] { "mail", "computer" })
        vm.Sidebar.Items.OfType<NavGroup>().First(g => g.Key == key).ToggleFoldCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Save("menu-side-folded");
    foreach (var group in vm.Sidebar.Items.OfType<NavGroup>().Where(g => g.IsFolded).ToList())
        group.ToggleFoldCommand.Execute(null);
    vm.MenuPart.ToggleMenuCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Save("menu-side-everything");
    vm.MenuPart.CloseMenuCommand.Execute(null);
    vm.Sidebar.ToggleCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("The side menu folds to icons", vm.Sidebar.IsIcons && vm.Sidebar.IconPages.Count > 0);
    Save("menu-side-icons");
    vm.Sidebar.ToggleCommand.Execute(null);
    Check("Then tucks away to a thin strip", vm.Sidebar.IsHidden);
    vm.Sidebar.ToggleCommand.Execute(null);
    Check("And comes back with its names", vm.Sidebar.IsFull);
    // The dock alone, full, in the smallest window, and the whole menu over it with what the tabs would hold.
    var sideLook = services.Settings.Appearance;
    services.Settings.Appearance = sideLook with { Places = MenuPlaces.Dock, Dock = ["Overview", "Mail", "Contacts", "Home", "Billing", "Studio", "Files", "Notes", "Pdf", "Markup", "MyPages", "Settings"] };
    window.Width = 680;
    Dispatcher.UIThread.RunJobs();
    Check("A full dock fits the smallest window", window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Where(b => b.Classes.Contains("dockitem") && b.IsEffectivelyVisible)
        .All(b => b.TranslatePoint(default, window) is { } at && at.X >= 0 && at.X + b.Bounds.Width <= 680));
    Save("menu-dock-full-narrow");
    window.Width = 1000;
    Dispatcher.UIThread.RunJobs();
    Save("menu-dock-full");
    vm.MenuPart.ToggleMenuCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Save("menu-dock-alone-everything");
    vm.MenuPart.CloseMenuCommand.Execute(null);
    window.Width = 1280;
    services.Settings.Appearance = sideLook;
    Dispatcher.UIThread.RunJobs();
    services.Settings.Appearance = services.Settings.Appearance with { Places = placesBefore };
    Dispatcher.UIThread.RunJobs();
}
Check("Tools pinned to the menu sit under the Computer and Tools tabs, as on the ribbon, beside Files and Notes",
    vm.Sidebar.Items.OfType<ToolLink>().Select(t => t.Group?.Key).SequenceEqual(["computer", "computer", "computer", "computer", "computer", "computer", "computer", "computer", "computer", "computer", "computer", "computer", "computer", "tools", "tools", "tools", "tools", "tools", "tools", "tools", "tools", "tools", "tools"])
    && vm[Page.Files].Group?.Key == "computer" && vm[Page.Notes].Group?.Key == "computer");
vm.SelectedNav = vm.Sidebar.Items.OfType<ToolLink>().First(t => t.Kind == ToolKind.Calculator);
var calculatorWindow = window.ShowTool(ToolKind.Calculator, services);
Check("Clicking a tool opens its window and leaves the page as it was", vm.Selected.Key == Page.Overview && calculatorWindow.IsVisible);
var calc = calculatorWindow.Tools;
calc.Calculator.Sum = "3.5 x 650";
calc.Calculator.WorkOutCommand.Execute(null);
calc.Calculator.Sum = "14 500 + 3 200";
calc.Calculator.WorkOutCommand.Execute(null);
calc.Calculator.Sum = "2400 - 10%";
calc.Calculator.LineDescription = "Hosting, 12 months, returning client";
SaveWindow(calculatorWindow, "tools-calculator");
// The other small tools: the money calculators, the converter, the clock and the launcher.
{
    var sums = window.ShowTool(ToolKind.MoneySums, services);
    sums.Tools.MoneySums.VatAmount = "1000";
    Check("The money calculators add VAT as it is typed", sums.Tools.MoneySums.Lines is [_, _, { Main: true, Value: var withVat }] && withVat == Webignite.Core.Documents.Money.Show(1150));
    SaveWindow(sums, "tools-money-sums");
    sums.Close();
    var converterWindow = window.ShowTool(ToolKind.Converter, services);
    Check("The converter starts on sizes and asks nothing of the internet", converterWindow.Tools.Converter is { IsMoney: false, Answer.Length: > 0 });
    SaveWindow(converterWindow, "tools-converter");
    converterWindow.Close();
    var clockWindow = window.ShowTool(ToolKind.Clock, services);
    clockWindow.Tools.Clock.NewTime = "07:30";
    clockWindow.Tools.Clock.NewLabel = "Stand-up";
    clockWindow.Tools.Clock.AddAlarmCommand.Execute(null);
    Check("An alarm set in the clock is listed", clockWindow.Tools.Clock.AlarmRows.Count == 1);
    SaveWindow(clockWindow, "tools-clock");
    clockWindow.Tools.Clock.AlarmRows[0].RemoveCommand.Execute(null);
    clockWindow.Close();
    var launcherWindow = window.ShowTool(ToolKind.Launcher, services);
    launcherWindow.Tools.Launcher.NewSite = "fnb.co.za";
    launcherWindow.Tools.Launcher.AddSiteCommand.Execute(null);
    Check("A website goes on the launcher under its name", launcherWindow.Tools.Launcher.Items.Single() is { Name: "fnb.co.za", IsWebsite: true });
    SaveWindow(launcherWindow, "tools-launcher");
    launcherWindow.Close();
}
var qrWindow = window.ShowTool(ToolKind.Qr, services);
qrWindow.Tools.Qr.QrInput = "kendalcoffee.co.uk/menu";
SaveWindow(qrWindow, "tools-qr");
qrWindow.Close();
var helpersWindow = window.ShowTool(ToolKind.WebHelpers, services);
var helpers = helpersWindow.Tools;
Check("Web helpers opens on filler text, three paragraphs starting the usual way",
    helpers.WebHelpers.IsLorem && helpers.WebHelpers.LoremText.StartsWith("Lorem ipsum dolor sit amet", StringComparison.Ordinal) && helpers.WebHelpers.LoremText.Split("\n\n").Length == 3);
SaveWindow(helpersWindow, "tools-web-lorem");
helpers.WebHelpers.ShowHelperCommand.Execute(WebHelper.Placeholder);
Check("A placeholder picture is drawn at the size asked for",
    helpers.WebHelpers.PlaceholderLabel == "1200 × 630" && helpers.WebHelpers.PlaceholderPng() is { Length: > 100 } placeholderPng
    && new Avalonia.Media.Imaging.Bitmap(new MemoryStream(placeholderPng)).PixelSize == new Avalonia.PixelSize(1200, 630));
SaveWindow(helpersWindow, "tools-web-placeholder");
helpers.WebHelpers.ShowHelperCommand.Execute(WebHelper.Units);
Check("px and rem answers as it's typed", helpers.WebHelpers.UnitSum == "24px = 1.5rem");
SaveWindow(helpersWindow, "tools-web-units");
helpers.WebHelpers.ShowHelperCommand.Execute(WebHelper.Minify);
helpers.WebHelpers.MinifyInput = "/* The header */\n.site-header {\n    color: #333;\n    margin: 0 auto;\n}\n\n.site-header a:hover {\n    text-decoration: underline;\n}\n";
Check("Minify makes a stylesheet smaller", helpers.WebHelpers.MinifyOutput == ".site-header{color:#333;margin:0 auto}.site-header a:hover{text-decoration:underline}");
SaveWindow(helpersWindow, "tools-web-minify");
helpers.WebHelpers.ShowHelperCommand.Execute(WebHelper.Json);
helpers.WebHelpers.JsonInput = "{\"name\":\"Karoo Coffee\",\"open\":true,\"tags\":[\"coffee\",\"bakery\"]}";
Check("JSON is laid out", helpers.WebHelpers.JsonOutput.StartsWith("{\n  \"name\": \"Karoo Coffee\"", StringComparison.Ordinal) && !helpers.WebHelpers.HasJsonProblem);
SaveWindow(helpersWindow, "tools-web-json");
helpers.WebHelpers.JsonInput = "{\"name\": oops}";
Check("Broken JSON says so and shows nothing to copy", helpers.WebHelpers.HasJsonProblem && !helpers.WebHelpers.HasJsonOutput);
helpers.WebHelpers.ShowHelperCommand.Execute(WebHelper.Cases);
helpers.WebHelpers.CaseInput = "Karoo Coffee: Our Menu & Prices";
Check("A heading becomes a slug", helpers.WebHelpers.Cases.First().Text == "karoo-coffee-our-menu-prices" && helpers.WebHelpers.Cases.Count == 9);
SaveWindow(helpersWindow, "tools-web-cases");
helpers.WebHelpers.ShowHelperCommand.Execute(WebHelper.Utm);
helpers.WebHelpers.UtmAddress = "karoocoffee.co.za/specials";
Check("A campaign link asks for its source", helpers.WebHelpers.HasUtmProblem && !helpers.WebHelpers.HasUtmLink);
helpers.WebHelpers.UtmSource = "newsletter";
helpers.WebHelpers.UtmMedium = "email";
helpers.WebHelpers.UtmCampaign = "spring-sale";
Check("A campaign link is built as it's typed",
    helpers.WebHelpers.UtmLink == "https://karoocoffee.co.za/specials?utm_source=newsletter&utm_medium=email&utm_campaign=spring-sale");
SaveWindow(helpersWindow, "tools-web-utm");
helpersWindow.Close();
var dnsWindow = window.ShowTool(ToolKind.Dns, services);
var dns = dnsWindow.Tools;
dns.Dns.LookUpDnsCommand.Execute(null);
Check("A lookup with nothing typed asks for a domain", dns.Dns.DnsProblem && dns.Dns.DnsNote.StartsWith("Type a domain", StringComparison.Ordinal));
dns.Dns.DnsName = "karoocoffee.co.za";
dns.Dns.DnsTypeChoice = Webignite.Core.Web.DnsType.MX;
Wait(dns.Dns.LookUpDnsCommand.ExecuteAsync(null), "The lookup finished");
Check("With no internet a lookup says so and the tool carries on", dns.Dns.DnsProblem && dns.Dns.DnsNote.StartsWith("Couldn't look that up", StringComparison.Ordinal) && !dns.Dns.DnsBusy);
dns.Dns.ShowDnsAnswer("karoocoffee.co.za", new Webignite.Core.Web.DnsAnswer(
    [new("karoocoffee.co.za", Webignite.Core.Web.DnsType.MX, 7200, "10 mail.karoocoffee.co.za"), new("karoocoffee.co.za", Webignite.Core.Web.DnsType.MX, 7200, "20 mail2.karoocoffee.co.za")], 0, false));
Check("A lookup lists its records with how long each is kept", dns.Dns.DnsRows.Count == 2 && dns.Dns.DnsRows[0].Kept == "kept 2 hours" && dns.Dns.DnsNote.Length == 0);
SaveWindow(dnsWindow, "tools-dns-lookup");
dns.Dns.ShowDnsAnswer("nothere.karoocoffee.co.za", new Webignite.Core.Web.DnsAnswer([], 3, false));
Check("A name that doesn't exist says so", dns.Dns.DnsProblem && !dns.Dns.HasDnsRows && dns.Dns.DnsNote.Contains("doesn't exist", StringComparison.Ordinal));
dns.Dns.ShowDnsPartCommand.Execute(DnsPart.Spread);
dns.Dns.DnsName = "www.karoocoffee.co.za";
dns.Dns.DnsTypeChoice = Webignite.Core.Web.DnsType.A;
dns.Dns.ShowSpread(
[
    new("ns1.host-h.net", true, ["41.203.18.99"]),
    new("ns2.dns-h.com", true, ["41.203.18.99"]),
    new("Cloudflare (1.1.1.1)", false, ["41.203.18.99"]),
    new("Google (8.8.8.8)", false, ["41.203.18.10"]),
    new("Quad9 (9.9.9.9)", false, ["41.203.18.99"]),
    new("OpenDNS", false, ["41.203.18.10"]),
    new("AdGuard", false, [], "No answer."),
], 3600);
Check("The spread check says who is behind and how long it can take",
    dns.Dns.SpreadVerdict.StartsWith("Still spreading: 2 of 4 resolvers", StringComparison.Ordinal) && dns.Dns.SpreadVerdict.Contains("1 hour", StringComparison.Ordinal)
    && dns.Dns.SpreadRows.Count(r => r.Behind) == 2 && dns.Dns.SpreadRows.Count(r => r.State == "Up to date") == 2);
SaveWindow(dnsWindow, "tools-dns-spread");
dns.Dns.ShowDnsPartCommand.Execute(DnsPart.Mail);
dns.Dns.MailDomain = "karoocoffee.co.za";
dns.Dns.ShowMailNow(Webignite.Core.Web.MailRecords.Now(["v=spf1 include:spf.host-h.net ~all"], [], hasMail: true));
dns.Dns.SpfSenders.First(s => s.Name == "xneelo").IsOn = true;
dns.Dns.SpfSenders.First(s => s.Name == "Mailchimp").IsOn = true;
dns.Dns.SpfWebServer = true;
dns.Dns.DmarcReports = "dmarc@karoocoffee.co.za";
dns.Dns.DkimSelector = "default";
Check("The SPF record follows the ticks", dns.Dns.SpfRecord.Value == "v=spf1 mx a include:spf.host-h.net include:servers.mcsv.net ~all");
Check("The DMARC record starts by watching, with where reports go", dns.Dns.DmarcRecord.Value == "v=DMARC1; p=none; rua=mailto:dmarc@karoocoffee.co.za");
Check("What the domain has now is shown, with what's missing marked", dns.Dns.MailNow.Count == 2 && dns.Dns.MailNow[1].Problem && dns.Dns.DkimHost == "default._domainkey");
SaveWindow(dnsWindow, "tools-dns-mail");
dnsWindow.Close();
// Page to PDF or picture, first on a PC with no browser to draw with, then with the stand-in.
var noBrowserWindow = window.ShowTool(ToolKind.PageCapture, services);
Check("Without a browser the page tool says why and offers nothing to save",
    noBrowserWindow.Tools.PageCapture.CaptureWithout.Contains("WebView2", StringComparison.Ordinal) && !noBrowserWindow.Tools.PageCapture.HasCaptureView
    && !noBrowserWindow.Tools.PageCapture.SavePagePdfCommand.CanExecute(null));
SaveWindow(noBrowserWindow, "tools-page-capture-none");
noBrowserWindow.Close();
browserThere = true;
var captureWindow = window.ShowTool(ToolKind.PageCapture, services);
var capture = captureWindow.Tools;
Check("The browser starts when the page tool's window opens, and not before", Until(() => standInBrowser is { Started: true } && capture.PageCapture.HasCaptureView));
Check("Nothing can be saved before a page is open", !capture.PageCapture.SavePagePdfCommand.CanExecute(null) && !capture.PageCapture.SavePagePicturesCommand.CanExecute(null));
capture.PageCapture.CaptureAddress = "kendal coffee";
capture.PageCapture.OpenCapturePageCommand.Execute(null);
Check("Something that isn't an address is said to be so", capture.PageCapture.CaptureProblem && capture.PageCapture.CaptureNote.StartsWith("That isn't a web address", StringComparison.Ordinal));
capture.PageCapture.CaptureAddress = "nothere.kendalcoffee.co.uk";
capture.PageCapture.OpenCapturePageCommand.Execute(null);
Check("A page that doesn't open says why and can't be saved",
    capture.PageCapture.CaptureProblem && capture.PageCapture.CaptureNote.StartsWith("There is no site at that address", StringComparison.Ordinal) && !capture.PageCapture.CaptureReady);
capture.PageCapture.CaptureAddress = "kendalcoffee.co.uk/menu";
capture.PageCapture.OpenCapturePageCommand.Execute(null);
Check("An open page shows its title and full address, and can be saved",
    capture.PageCapture.CaptureNote == "Menu | Kendal Coffee" && capture.PageCapture.CaptureAddress == "https://kendalcoffee.co.uk/menu" && !capture.PageCapture.CaptureProblem
    && capture.PageCapture.SavePagePdfCommand.CanExecute(null) && capture.PageCapture.SavePagePicturesCommand.CanExecute(null));
SaveWindow(captureWindow, "tools-page-capture");
{
    var saved = Path.Combine(data, "page-capture");
    Directory.CreateDirectory(saved);
    Wait(capture.PageCapture.SavePagePicturesToAsync(saved), "The pictures were taken");
    Check("A picture is saved for each ticked screen, named after the page",
        File.Exists(Path.Combine(saved, "kendalcoffee-co-uk-menu-phone-390.png")) && File.Exists(Path.Combine(saved, "kendalcoffee-co-uk-menu-desktop-1920.png"))
        && Directory.GetFiles(saved).Length == 2 && capture.PageCapture.CaptureNote == "2 pictures saved." && capture.PageCapture.HasCaptured && capture.PageCapture.CaptureReady);
    Check("Each picture was taken at its own width, the whole page, and the browser put back after",
        standInBrowser!.Calls.Count(c => c == "Page.captureScreenshot") == 2 && standInBrowser.Calls[^1] == "Emulation.clearDeviceMetricsOverride"
        && standInBrowser.Asked.Any(a => a.Contains("\"width\":390", StringComparison.Ordinal) && a.Contains("\"height\":2400", StringComparison.Ordinal)));
    Wait(capture.PageCapture.SavePagePicturesToAsync(saved), "The pictures were taken again");
    Check("Saving again keeps the first pictures", Directory.GetFiles(saved).Length == 4 && File.Exists(Path.Combine(saved, "kendalcoffee-co-uk-menu-phone-390 (2).png")));
    capture.PageCapture.PdfSideways = true;
    Wait(capture.PageCapture.SavePagePdfToAsync(Path.Combine(saved, "menu.pdf")), "The PDF was made");
    Check("The page is saved as a PDF with the paper chosen",
        File.Exists(Path.Combine(saved, "menu.pdf")) && capture.PageCapture.CaptureNote == "Saved as menu.pdf." && standInBrowser.Pdf is { Paper: Webignite.Core.Web.PaperSize.A4, Sideways: true, Backgrounds: true });
    SaveWindow(captureWindow, "tools-page-capture-saved");
    standInBrowser.FailNext = true;
    Wait(capture.PageCapture.SavePagePdfToAsync(Path.Combine(saved, "again.pdf")), "The PDF was tried");
    Check("When the browser can't, the tool says so and carries on", capture.PageCapture.CaptureProblem && capture.PageCapture.CaptureNote.StartsWith("That didn't work", StringComparison.Ordinal) && capture.PageCapture.CaptureReady);
}
// The same page shown as a phone, a tablet too big for the window, a typed size, and back.
{
    var saved = Path.Combine(data, "page-capture-devices");
    Directory.CreateDirectory(saved);
    standInBrowser!.Calls.Clear();
    capture.PageCapture.CaptureDevice = capture.PageCapture.CaptureDevices.First(d => d.Label == "iPhone 14");
    Check("Shown as an iPhone the page is its size, says it is one, is touched, and is fetched again",
        Until(() => standInBrowser.Calls.Contains("Page.reload")) && capture.PageCapture.DeviceSize.StartsWith("390 × 844", StringComparison.Ordinal)
        && standInBrowser.Asked.Any(a => a.Contains("iPhone", StringComparison.Ordinal)) && standInBrowser.Calls.Contains("Emulation.setTouchEmulationEnabled"));
    Check("The iPhone's screen is drawn in the middle at its own width", capture.PageCapture.IsDeviceOn && capture.PageCapture.PaneWidth <= 390 && capture.PageCapture.PaneWidth / capture.PageCapture.PaneHeight is > 0.45 and < 0.47);
    SaveWindow(captureWindow, "tools-page-capture-phone");
    Wait(capture.PageCapture.SavePagePicturesToAsync(saved), "The phone picture was taken");
    Check("A picture taken as a device is of that device, laid out as a phone, and named after it",
        File.Exists(Path.Combine(saved, "kendalcoffee-co-uk-menu-iphone-14-390.png")) && Directory.GetFiles(saved).Length == 1
        && standInBrowser.Asked.Any(a => a.Contains("\"width\":390", StringComparison.Ordinal) && a.Contains("\"mobile\":true", StringComparison.Ordinal) && a.Contains("\"deviceScaleFactor\":1", StringComparison.Ordinal)));
    Check("After the picture the browser is put back to showing the iPhone",
        Until(() => standInBrowser.Calls.LastIndexOf("Emulation.setEmitTouchEventsForMouse") > standInBrowser.Calls.LastIndexOf("Page.captureScreenshot")));
    standInBrowser.Calls.Clear();
    capture.PageCapture.CaptureSideways = true;
    Check("Turned sideways it is wider than tall, without fetching the page again",
        Until(() => standInBrowser.Calls.Contains("Emulation.setDeviceMetricsOverride")) && capture.PageCapture.PaneWidth > capture.PageCapture.PaneHeight && !standInBrowser.Calls.Contains("Page.reload"));
    capture.PageCapture.CaptureSideways = false;
    capture.PageCapture.CaptureDevice = capture.PageCapture.CaptureDevices.First(d => d.Label == "iPad Pro 13 inch");
    Check("A screen taller than the window is shrunk to fit and says by how much",
        capture.PageCapture.PaneHeight < 1366 && capture.PageCapture.DeviceSize.StartsWith("1024 × 1366, shown at ", StringComparison.Ordinal));
    SaveWindow(captureWindow, "tools-page-capture-tablet");
    capture.PageCapture.CaptureDevice = capture.PageCapture.CaptureDevices[^1];
    capture.PageCapture.CustomWidth = "wide";
    Check("A typed size that isn't a number is asked for again, and the page fills the window meanwhile",
        capture.PageCapture.IsCustomDevice && !capture.PageCapture.IsDeviceOn && double.IsNaN(capture.PageCapture.PaneWidth) && capture.PageCapture.DeviceSize.StartsWith("Type a width and height", StringComparison.Ordinal));
    capture.PageCapture.CustomWidth = "500";
    capture.PageCapture.CustomHeight = "400";
    Check("A typed size is used as it is", capture.PageCapture.IsDeviceOn && capture.PageCapture.PaneWidth == 500 && capture.PageCapture.PaneHeight == 400 && capture.PageCapture.DeviceSize == "500 × 400");
    standInBrowser.Calls.Clear();
    capture.PageCapture.CaptureDevice = capture.PageCapture.CaptureDevices[0];
    Check("Back to Fit the window the browser is itself again",
        Until(() => standInBrowser.Calls.Contains("Emulation.clearDeviceMetricsOverride") && standInBrowser.Calls.Contains("Page.reload")) && !capture.PageCapture.IsDeviceOn && double.IsNaN(capture.PageCapture.PaneWidth));
}
captureWindow.Close();
Check("Closing the page tool's window shuts its browser down", standInBrowser!.Disposed && !capture.PageCapture.HasCaptureView);
// The Browser: tabs down the side, the web tools at the end of the address bar, and the device viewer.
{
    var browserWindow = window.ShowTool(ToolKind.Browser, services);
    var browser = browserWindow.Tools.Browser;
    Check("The Browser opens with one tab, whose browser starts when its window opens",
        browser.Tabs.Count == 1 && browser.Current.IsCurrent && browser.Current.Title == "New tab" && Until(() => standInBrowser is { Started: true, Disposed: false } && browser.Page.HasCaptureView));
    var firstEngine = standInBrowser!;
    browser.Page.CaptureAddress = "kendalcoffee.co.uk/menu";
    browser.Page.BrowseCommand.Execute(null);
    Check("An address typed in the Browser opens, and the tab takes the page's name",
        browser.Page.CaptureAddress == "https://kendalcoffee.co.uk/menu" && browser.Page.CaptureNote == "Menu | Kendal Coffee" && browser.Current.Title == "Menu | Kendal Coffee");
    SaveWindow(browserWindow, "tools-browser");
    // The star keeps the page in the bookmarks under the address bar; the button left of Back puts the tabs away.
    services.Settings.Browser = services.Settings.Browser.Keep("Karoo Coffee Roasters", "https://karoocoffee.co.za/").Keep("Bramley Builders", "https://bramleybuilders.co.za/");
    browser.ToggleBookmarkCommand.Execute(null);
    browser.ToggleTabsCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("The star keeps the page in the bookmarks, named by its title, and the tabs can be put away",
        browser.IsBookmarked && browser.Bookmarks.Select(b => b.Title).SequenceEqual(["Karoo Coffee Roasters", "Bramley Builders", "Menu | Kendal Coffee"]) && browser.TabsHidden
        && services.Settings.Browser.TabsHidden);
    SaveWindow(browserWindow, "tools-browser-bookmarks");
    browser.ToggleTabsCommand.Execute(null);
    services.Settings.Browser = new Webignite.Core.Web.BrowserSettings();
    browser.NewTabCommand.Execute(null);
    Check("A new tab is a page of its own with its own browser, and the first stays alive behind it",
        browser.Tabs.Count == 2 && browser.Current == browser.Tabs[1] && !browser.Tabs[0].IsCurrent
        && Until(() => !ReferenceEquals(standInBrowser, firstEngine) && standInBrowser is { Started: true }) && !firstEngine.Disposed);
    var secondEngine = standInBrowser!;
    browser.Page.CaptureAddress = "kendal coffee menu";
    browser.Page.BrowseCommand.Execute(null);
    Check("Words typed in the Browser are searched for", browser.Page.CaptureAddress.StartsWith("https://www.google.com/search?q=kendal%20coffee%20menu", StringComparison.Ordinal) && !browser.Page.CaptureProblem);
    browser.SelectCommand.Execute(browser.Tabs[0]);
    Check("Clicking a tab shows its page again, as it was left", browser.Page.CaptureAddress == "https://kendalcoffee.co.uk/menu" && browser.Tabs[0].IsCurrent && !browser.Tabs[1].IsCurrent);
    firstEngine.Calls.Clear();
    browser.ToggleDevicesCommand.Execute(null);
    Check("The viewer's icon opens the device panel and shows the page as a phone straight away",
        browser.ShowsDevices && Until(() => firstEngine.Calls.Contains("Emulation.setDeviceMetricsOverride")) && browser.Page.IsPhoneFrame && browser.DeviceName == "iPhone 14"
        && browser.Page.DeviceSize.StartsWith("390 × 844", StringComparison.Ordinal) && browser.DeviceGroups.SelectMany(g => g.Tiles).Single(t => t.IsOn).Name == "iPhone 14");
    Check("The devices are listed by kind", browser.DeviceGroups.Select(g => g.Name).SequenceEqual(["Phones", "Tablets", "Computers"]) && browser.DeviceGroups.All(g => g.Tiles.Count > 0));
    SaveWindow(browserWindow, "tools-browser-phone");
    browser.RotateCommand.Execute(null);
    Check("Rotate turns the device on its side", browser.Page.CaptureSideways && browser.Page.PaneWidth > browser.Page.PaneHeight);
    browser.RotateCommand.Execute(null);
    browser.DeviceGroups[1].Tiles.First(t => t.Name == "iPad Air").PickCommand.Execute(null);
    Check("Picking a tablet shows the page in a tablet", browser.Page.IsTabletFrame && browser.Page.HasFrameBars && browser.DeviceName == "iPad Air");
    SaveWindow(browserWindow, "tools-browser-tablet");
    browser.DeviceGroups[2].Tiles.First(t => t.Name == "Laptop").PickCommand.Execute(null);
    Check("A computer has a screen with no status or home bar", browser.Page.IsComputerFrame && !browser.Page.HasFrameBars);
    SaveWindow(browserWindow, "tools-browser-laptop");
    Check("The other tab kept filling its window: a device belongs to the tab it was picked on", !browser.Tabs[1].Page.IsDeviceOn);
    browser.LeaveDevicesCommand.Execute(null);
    Check("No device fills the window again and puts the panel away", !browser.Page.IsDeviceOn && double.IsNaN(browser.Page.PaneWidth) && !browser.ShowsDevices && browser.DeviceName.Length == 0);
    firstEngine.Calls.Clear();
    Wait(browser.Page.BackCommand.ExecuteAsync(null), "Back was asked for");
    Wait(browser.Page.ReloadCommand.ExecuteAsync(null), "Reload was asked for");
    Check("Back asks the browser where it has been, and reload loads the page again", firstEngine.Calls.Contains("Page.getNavigationHistory") && firstEngine.Calls.Contains("Page.reload"));
    Check("The page's tools are ready once a page is open", browser.Page.SavePagePdfCommand.CanExecute(null) && browser.Page.MarkUpPageCommand.CanExecute(null));
    browser.CloseTabCommand.Execute(browser.Tabs[1]);
    Dispatcher.UIThread.RunJobs();
    Check("Closing a tab shuts that tab's browser down and leaves the other", browser.Tabs.Count == 1 && secondEngine.Disposed && !firstEngine.Disposed);
    browserWindow.Close();
    Check("Closing the Browser's window shuts every tab's browser down", firstEngine.Disposed && !browser.Page.HasCaptureView);
}
// Text snippets: none yet, one saved, found by its code and copied with today's date filled in.
var snippetWindow = window.ShowTool(ToolKind.Snippets, services);
var snippets = snippetWindow.Tools;
Check("With no snippets yet the window says what they are for", snippets.Snippets.NoSnippets && snippets.Snippets.SnippetRows.Count == 0);
snippets.Snippets.NewSnippetCommand.Execute(null);
snippets.Snippets.SaveSnippetCommand.Execute(null);
Check("A snippet without a name isn't saved", snippets.Snippets.SnippetProblem && snippets.Snippets.IsEditingSnippet);
snippets.Snippets.SnippetName = "Banking details";
snippets.Snippets.SnippetCode = "bank";
snippets.Snippets.SnippetText = "Webignite (Pty) Ltd\nFNB cheque account 62000000000\nBranch 250655\nReference: your invoice number";
SaveWindow(snippetWindow, "tools-snippets-new");
snippets.Snippets.SaveSnippetCommand.Execute(null);
snippets.Snippets.NewSnippetCommand.Execute(null);
snippets.Snippets.SnippetName = "Thanks for the payment";
snippets.Snippets.SnippetText = "Hi\n\nThanks, your payment came through on {date}.\n\nRegards\nEddie";
snippets.Snippets.SaveSnippetCommand.Execute(null);
snippets.Snippets.NewSnippetCommand.Execute(null);
snippets.Snippets.SnippetName = "Hosting renewal";
snippets.Snippets.SnippetCode = "bank";
snippets.Snippets.SnippetText = "Your hosting renews next month.";
snippets.Snippets.SaveSnippetCommand.Execute(null);
Check("Two snippets can't share a code", snippets.Snippets.SnippetProblem && snippets.Snippets.SnippetMessage.Contains("already", StringComparison.Ordinal));
snippets.Snippets.SnippetCode = "host";
snippets.Snippets.SaveSnippetCommand.Execute(null);
Check("Saved snippets are listed and kept in settings", snippets.Snippets.SnippetRows.Count == 3 && services.Settings.Snippets.Items.Count == 3 && !snippets.Snippets.IsEditingSnippet);
SaveWindow(snippetWindow, "tools-snippets");
snippets.Snippets.SnippetSearch = "bank";
Check("Typing a code finds its snippet first", snippets.Snippets.SnippetRows.Count == 1 && snippets.Snippets.SnippetRows[0].Name == "Banking details");
snippets.Snippets.SnippetSearch = "thanks";
string? sent = null;
snippets.Snippets.SendSnippet = text => { sent = text; return Task.FromResult("Copied. Paste it where you need it."); };
Wait(snippets.Snippets.UseFirstSnippetCommand.ExecuteAsync(null), "The snippet was used");
Check("Enter uses the best match, with today's date filled in",
    sent is not null && sent.Contains(DateTime.Now.ToString("d MMMM yyyy"), StringComparison.Ordinal) && !sent.Contains("{date}", StringComparison.Ordinal) && snippets.Snippets.SnippetMessage.StartsWith("Copied", StringComparison.Ordinal));
snippets.Snippets.SnippetSearch = "";
snippets.Snippets.SnippetRows[2].ChangeCommand.Execute(null);
snippets.Snippets.RemoveSnippetCommand.Execute(null);
Check("A snippet can be removed", snippets.Snippets.SnippetRows.Count == 2 && services.Settings.Snippets.Items.Count == 2);
snippetWindow.Close();
// Compare: two versions of a stylesheet side by side, then two folders, then one file out of them.
{
    var compareRoot = Path.Combine(data, "compare");
    Directory.CreateDirectory(Path.Combine(compareRoot, "live", "css"));
    Directory.CreateDirectory(Path.Combine(compareRoot, "staging", "css"));
    var css = string.Join("\n", Enumerable.Range(1, 40).Select(i => i == 12 ? "h1 { color: #3d2b1f; font-size: 2.4rem; }" : i == 30 ? ".button { padding: 12px 24px; }" : $".row-{i} {{ margin: {i}px; }}"));
    File.WriteAllText(Path.Combine(compareRoot, "live", "css", "site.css"), css);
    File.WriteAllText(Path.Combine(compareRoot, "staging", "css", "site.css"),
        css.Replace("font-size: 2.4rem", "font-size: 3rem", StringComparison.Ordinal).Replace(".button { padding: 12px 24px; }", ".button { padding: 14px 28px; }\n.button:hover { opacity: .9; }", StringComparison.Ordinal));
    File.WriteAllText(Path.Combine(compareRoot, "live", "index.html"), "<h1>Kendal Coffee</h1>");
    File.WriteAllText(Path.Combine(compareRoot, "staging", "index.html"), "<h1>Kendal Coffee</h1>");
    File.WriteAllText(Path.Combine(compareRoot, "live", "old-menu.html"), "<h1>Menu</h1>");
    File.WriteAllText(Path.Combine(compareRoot, "staging", "specials.html"), "<h1>Specials</h1>");
    var compareWindow = window.ShowTool(ToolKind.Compare, services);
    var compare = compareWindow.Tools;
    Check("Compare waits for both sides", !compare.Compare.RunCompareCommand.CanExecute(null));
    compare.Compare.StartCompare(Path.Combine(compareRoot, "live", "css", "site.css"), Path.Combine(compareRoot, "staging", "css", "site.css"));
    Check("Two files are shown side by side with what differs counted",
        Until(() => !compare.Compare.CompareBusy && compare.Compare.HasCompareRows) && compare.Compare.CompareSummary == "3 lines differ: 2 changed, 1 only on the right." && compare.Compare.CompareRows.Count == 41);
    SaveWindow(compareWindow, "tools-compare-files");
    compare.Compare.CompareOnlyChanges = true;
    Check("Only what differs folds the matching lines away", compare.Compare.CompareRows.Count < 41 && compare.Compare.CompareRows.Any(r => r.IsSkipped));
    SaveWindow(compareWindow, "tools-compare-changes");
    compare.Compare.CompareOnlyChanges = false;
    compare.Compare.StartCompare(Path.Combine(compareRoot, "live"), Path.Combine(compareRoot, "staging"));
    Check("Two folders are compared file by file, what differs first",
        Until(() => !compare.Compare.CompareBusy && compare.Compare.HasCompareFolderRows) && compare.Compare.CompareSummary == "3 of 4 files differ: 1 different, 1 only on the left, 1 only on the right."
        && compare.Compare.CompareFolderRows.Count == 4 && !compare.Compare.CompareFolderRows[0].Words.StartsWith("The same", StringComparison.Ordinal) && !compare.Compare.HasCompareRows);
    SaveWindow(compareWindow, "tools-compare-folders");
    compare.Compare.CompareFolderRows.First(r => r.CanCompare).CompareCommand.Execute(null);
    Check("A file that differs opens side by side, with a way back to the folders",
        Until(() => !compare.Compare.CompareBusy && compare.Compare.HasCompareRows) && compare.Compare.CanGoBackToFolders && !compare.Compare.HasCompareFolderRows);
    compare.Compare.BackToFoldersCommand.Execute(null);
    Check("Back shows the folders again", Until(() => !compare.Compare.CompareBusy && compare.Compare.HasCompareFolderRows) && !compare.Compare.CanGoBackToFolders);
    compare.Compare.StartCompare(Path.Combine(compareRoot, "live"), Path.Combine(compareRoot, "staging", "index.html"));
    Check("A file against a folder is turned down in plain words", compare.Compare.CompareProblem && compare.Compare.CompareSummary.StartsWith("One is a file", StringComparison.Ordinal));
    compareWindow.Close();

    // Duplicate files: copies found by what is in them, ticked, and sent to the bin with one of each kept.
    var copies = Path.Combine(data, "copies");
    Directory.CreateDirectory(Path.Combine(copies, "Copy of logos"));
    Directory.CreateDirectory(Path.Combine(copies, "old"));
    File.WriteAllText(Path.Combine(copies, "logo.svg"), new string('L', 4000));
    File.WriteAllText(Path.Combine(copies, "Copy of logos", "logo.svg"), new string('L', 4000));
    File.WriteAllText(Path.Combine(copies, "old", "logo final.svg"), new string('L', 4000));
    File.WriteAllText(Path.Combine(copies, "brief.txt"), "The brief");
    File.WriteAllText(Path.Combine(copies, "old", "brief (1).txt"), "The brief");
    File.WriteAllText(Path.Combine(copies, "notes.txt"), "Only one of these");
    var duplicatesWindow = window.ShowTool(ToolKind.Duplicates, services);
    var duplicates = duplicatesWindow.Tools;
    duplicates.Duplicates.StartDuplicates(copies);
    Check("Copies are found by what is in them, the set that frees the most first",
        Until(() => !duplicates.Duplicates.DuplicatesBusy && duplicates.Duplicates.HasDuplicateSets) && duplicates.Duplicates.DuplicateSets.Count == 2 && duplicates.Duplicates.DuplicateSets[0].Files.Count == 3
        && duplicates.Duplicates.DuplicateSummary.StartsWith("3 files are copies of others, in 2 sets.", StringComparison.Ordinal) && !duplicates.Duplicates.RecycleDuplicatesCommand.CanExecute(null));
    duplicates.Duplicates.TickExtraCopiesCommand.Execute(null);
    Check("Tick the extra copies leaves the one nearest the top of the folder", duplicates.Duplicates.DuplicatesTicked == 3
        && duplicates.Duplicates.DuplicateSets[0].Files.Single(f => !f.IsTicked).Path == Path.Combine(copies, "logo.svg") && duplicates.Duplicates.RecycleDuplicatesText == "Move 3 files to the Recycle Bin");
    SaveWindow(duplicatesWindow, "tools-duplicates");
    foreach (var file in duplicates.Duplicates.DuplicateSets[1].Files)
        file.IsTicked = true;
    Wait(duplicates.Duplicates.RecycleDuplicatesCommand.ExecuteAsync(null), "The copies were moved to the bin");
    Check("The ticked copies go, and one of each stays even when every copy was ticked",
        File.Exists(Path.Combine(copies, "logo.svg")) && !File.Exists(Path.Combine(copies, "Copy of logos", "logo.svg")) && !File.Exists(Path.Combine(copies, "old", "logo final.svg"))
        && new[] { Path.Combine(copies, "brief.txt"), Path.Combine(copies, "old", "brief (1).txt") }.Count(File.Exists) == 1 && File.Exists(Path.Combine(copies, "notes.txt"))
        && !duplicates.Duplicates.HasDuplicateSets && duplicates.Duplicates.DuplicateSummary.StartsWith("3 files are in the Recycle Bin; one copy of each was kept.", StringComparison.Ordinal));
    duplicatesWindow.Close();

    // Folder tidy-up: what a rule says, ticked and shown with its folder; nothing moved yet.
    var loose = Path.Combine(data, "loose");
    Directory.CreateDirectory(Path.Combine(loose, "Bank"));
    foreach (var name in new[] { "Statement 2026-11.pdf", "holiday.jpg" })
    {
        File.WriteAllText(Path.Combine(loose, name), name);
        File.SetLastWriteTime(Path.Combine(loose, name), DateTime.Now.AddDays(-2));
    }
    services.Settings.Tidy = new Webignite.Core.Files.TidySettings { Rules = [new Webignite.Core.Files.TidyRule { Id = "1", Words = "statement", Folder = Path.Combine(loose, "Bank") }] };
    var tidyWindow = window.ShowTool(ToolKind.Tidy, services);
    var tidy = tidyWindow.Tools.Tidy;
    tidy.StartTidy(loose);
    Check("Folder tidy-up ticks what it knows and moves nothing by itself", Until(() => !tidy.IsBusy && tidy.Files.Count == 2)
        && tidy.Files[0] is { Name: "Statement 2026-11.pdf", IsTicked: true } && tidy.Files[1] is { HasPlace: false, IsTicked: false }
        && tidy.MoveText == "Move 1 file" && File.Exists(Path.Combine(loose, "Statement 2026-11.pdf")));
    SaveWindow(tidyWindow, "tools-tidy");
    tidyWindow.Close();
    services.Settings.Tidy = new Webignite.Core.Files.TidySettings();
}
{
    var clientFor = services.Clients.List()[0];
    services.Go.Letter(clientFor.Id);
    var lettersWindow = window.ShowTool(ToolKind.Letters, services);
    var letters = lettersWindow.Tools.Letters;
    letters.Subject = "Our new prices";
    Check("Write a letter on a client starts one with their name on it, and shows its page",
        Until(() => letters.Pages.Count == 1) && letters.To.StartsWith(clientFor.Called, StringComparison.Ordinal));
    SaveWindow(lettersWindow, "tools-letters");
    letters.DeleteCommand.Execute(null);
    lettersWindow.Close();
}
var screenTextWindow = window.ShowTool(ToolKind.ScreenText, services);
Check("Text from the screen names its shortcut and shows nothing until something is read",
    !screenTextWindow.Tools.ScreenText.HasScreenText && screenTextWindow.Tools.ScreenText.ScreenTextHint.StartsWith("Ctrl+Alt+X", StringComparison.Ordinal));
screenTextWindow.Tools.ScreenText.ScreenTextRead = "Kendal Coffee Roasters" + Environment.NewLine + "Small-batch coffee from the Kendal" + Environment.NewLine + "Shop now";
Check("What was read is shown to check and copy from", screenTextWindow.Tools.ScreenText.HasScreenText);
SaveWindow(screenTextWindow, "tools-screen-text");
screenTextWindow.Close();
var rulerWindow = window.ShowTool(ToolKind.Ruler, services);
rulerWindow.Tools.Ruler.AddMeasurement("480 × 270 px (320 × 180 at 100%)");
rulerWindow.Tools.Ruler.AddMeasurement("24 × 1080 px");
Check("The ruler's window lists what was measured, newest first, and names its shortcut",
    rulerWindow.Tools.Ruler.Measurements[0] == "24 × 1080 px" && rulerWindow.Tools.Ruler.HasMeasurements && rulerWindow.Tools.Ruler.RulerHint.StartsWith("Ctrl+Alt+M", StringComparison.Ordinal));
SaveWindow(rulerWindow, "tools-ruler");
rulerWindow.Close();
var passwordWindow = window.ShowTool(ToolKind.Passwords, services);
Check("The password generator makes a word password by default, of five words, like RedVelvetLanternQuietRiver47$",
    passwordWindow.Tools.Passwords.UseWords && System.Text.RegularExpressions.Regex.IsMatch(passwordWindow.Tools.Passwords.Password, "^([A-Z][a-z]+){5}[0-9]{2}[!@#$%&*?]$"));
SaveWindow(passwordWindow, "tools-passwords");
passwordWindow.Tools.Passwords.UseWords = false;
Dispatcher.UIThread.RunJobs();
Check("Random characters is still there", passwordWindow.Tools.Passwords.Password.Length == 20);
SaveWindow(passwordWindow, "tools-passwords-random");
passwordWindow.Close();
services.RememberColour("#1C1D21");
services.RememberColour("#2F9E44");
var colourWindow = window.ShowTool(ToolKind.Colours, services);
Check("The Colours tool shows the recent colours", colourWindow.Tools.Colours.RecentColours.Select(c => c.Hex).Take(2).SequenceEqual(["#2F9E44", "#1C1D21"]));
SaveWindow(colourWindow, "tools-colours");
{
    var colours = colourWindow.Tools;
    colours.Colours.ColourInput = "#E8590C";
    Check("A colour shows its print code, its ten steps from light to dark, and what goes with it",
        colours.Colours.ColourCmyk == "cmyk(0%, 62%, 95%, 9%)" && colours.Colours.Shades.Count == 10 && colours.Colours.Shades[5].Hex == "#E8590C" && colours.Colours.Shades[5].Tip == "500 #E8590C" && colours.Colours.GoesWith.Count == 5);
    SaveWindow(colourWindow, "tools-colours-scale");
    colours.Colours.ClearPaletteCommand.Execute(null);
    colours.Colours.AddToPaletteCommand.Execute(null);
    colours.Colours.AddToPaletteCommand.Execute(null);
    Check("The colour showing is added to the palette once", services.Settings.Palette.Swatches.Count == 1 && colours.Colours.ColourMessage.Contains("already", StringComparison.Ordinal));
    // A logo as an SVG, and one as a picture: the colours written in the first, the most used in the second.
    var logos = Path.Combine(data, "logos");
    Directory.CreateDirectory(logos);
    File.WriteAllText(Path.Combine(logos, "kendal.svg"), """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><rect width="64" height="64" fill="#3D2B1F"/><circle cx="32" cy="32" r="20" fill="#E8590C"/><path d="M20 32h24" stroke="#F8F5F0" stroke-width="4"/></svg>""");
    using (var drawn = new SkiaSharp.SKBitmap(120, 80))
    {
        using (var canvas = new SkiaSharp.SKCanvas(drawn))
        {
            canvas.Clear(new SkiaSharp.SKColor(0x1B, 0x6C, 0xA8));
            using var paint = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0xF2, 0xC1, 0x4E) };
            canvas.DrawRect(0, 0, 40, 80, paint);
        }
        using var png = drawn.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(logos, "sign.png"), png.ToArray());
    }
    colours.Colours.ShowColourPartCommand.Execute(ColourPart.Palette);
    colours.Colours.AddToPalette(ColoursToolViewModel.PictureColours(Path.Combine(logos, "kendal.svg")), "kendal.svg");
    Check("An SVG logo gives the colours written in it, less the one already there",
        colours.Colours.PaletteRows.Select(r => r.Hex).SequenceEqual(["#E8590C", "#3D2B1F", "#F8F5F0"]) && colours.Colours.PaletteMessage.StartsWith("2 colours added from kendal.svg", StringComparison.Ordinal));
    colours.Colours.AddToPalette(ColoursToolViewModel.PictureColours(Path.Combine(logos, "sign.png")), "sign.png");
    Check("A picture gives its main colours, the most used first", colours.Colours.PaletteRows.Count == 5 && colours.Colours.PaletteRows[3].Hex == "#1B6CA8" && colours.Colours.PaletteRows[4].Hex == "#F2C14E");
    colours.Colours.PaletteRows[0].Name = "Primary";
    colours.Colours.PaletteRows[1].Name = "Ink";
    colours.Colours.PaletteRows[2].Name = "Paper";
    Check("Names are kept as they are typed", services.Settings.Palette.Swatches.Select(s => s.Name).Take(3).SequenceEqual(["Primary", "Ink", "Paper"]));
    Check("The palette is written out as CSS variables",
        Webignite.Core.Tools.ColourPalettes.CssVariables(services.Settings.Palette.Swatches).StartsWith(":root {\n  --primary: #E8590C;\n  --ink: #3D2B1F;\n  --paper: #F8F5F0;\n  --colour-4: #1B6CA8;", StringComparison.Ordinal));
    SaveWindow(colourWindow, "tools-colours-palette");
    colours.Colours.PaletteRows[4].RemoveCommand.Execute(null);
    Check("A colour can be taken out", colours.Colours.PaletteRows.Count == 4 && services.Settings.Palette.Swatches.Count == 4);
    colours.Colours.ShowColourPartCommand.Execute(ColourPart.Contrast);
    colours.Colours.ContrastText = "#FFFFFF";
    colours.Colours.ContrastBack = "#E8590C";
    Check("White on the brand orange passes for headings and fails for body text",
        colours.Colours.ContrastRatio.StartsWith("3.", StringComparison.Ordinal) && colours.Colours.ContrastRatio.EndsWith(" to 1", StringComparison.Ordinal) && colours.Colours.ContrastVerdicts.Select(v => v.Passes).SequenceEqual([false, true, true, false]));
    SaveWindow(colourWindow, "tools-colours-contrast");
    colours.Colours.ContrastBack = "orange-ish";
    Check("Something that isn't a colour is asked for again", !colours.Colours.HasContrast && colours.Colours.ContrastVerdicts.Count == 0 && colours.Colours.ContrastRatio.StartsWith("Type two colours", StringComparison.Ordinal));
    colours.Colours.ShowColourPartCommand.Execute(ColourPart.Colour);
}
colourWindow.Close();
// The quote and invoice design tool: as it opens, a block picked, the table picked, and a design with a coloured band.
{
    var designWindow = window.ShowTool(ToolKind.Design, services);
    var design = designWindow.Tools.Design;
    SaveWindow(designWindow, "tools-design");
    Check("The design tool opens on invoices as they look now", design.IsInvoice && design.IsPage && !design.HasChanges && design.Pages.Count == 1);
    design.Pick("facts");
    SaveWindow(designWindow, "tools-design-block");
    design.Pick("lines");
    design.Columns.First(c => c.Kind == DesignColumnKind.Item).IsShown = true;
    SaveWindow(designWindow, "tools-design-lines");
    design.StartFromCommand.Execute(design.Presets.First(p => p.Name == "Banner"));
    design.Move("bank", DesignSpot.OwnColumn(0, 1));
    SaveWindow(designWindow, "tools-design-banner");
    Check("A change waits for Save", design.HasChanges && !services.Settings.DocumentDesigns.HasOwn(DocumentKind.Invoice, null));
    design.PutBackCommand.Execute(null);
    design.RunsOver = true;
    design.ShowKindCommand.Execute(DocumentKind.Quote);
    SaveWindow(designWindow, "tools-design-quote-long");
    Check("Many lines run onto more pages", design.IsQuote && design.Pages.Count > 1);
    designWindow.Close();
}
// Logo pack and favicons, from the SVG logo made above.
{
    var logoWindow = window.ShowTool(ToolKind.Logos, services);
    var logos = logoWindow.Tools;
    Check("Nothing can be made before a logo is chosen", !logos.Logos.HasLogo && !logos.Logos.SaveLogoPackToCommand.CanExecute(null));
    Wait(logos.Logos.OpenLogoAsync(Path.Combine(data, "copies", "notes.txt")), "A file that isn't a logo was tried");
    Check("A file that isn't a picture is turned down in plain words", logos.Logos.LogoProblem && !logos.Logos.HasLogo);
    Wait(logos.Logos.OpenLogoAsync(Path.Combine(data, "logos", "kendal.svg")), "A logo with its own background was opened");
    Check("An SVG with its own background is only offered in colour, and says why",
        logos.Logos.LogoPreviews.Count == 1 && logos.Logos.LogoWarning.StartsWith("It has no see-through background", StringComparison.Ordinal));
    File.WriteAllText(Path.Combine(data, "logos", "kendal-mark.svg"), """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><circle cx="32" cy="32" r="28" fill="#E8590C"/><path d="M18 32h28" stroke="#3D2B1F" stroke-width="6"/></svg>""");
    logos.Logos.LogoName = "";
    Wait(logos.Logos.OpenLogoAsync(Path.Combine(data, "logos", "kendal-mark.svg")), "The logo was opened");
    Check("An SVG logo is shown in colour, all white and all black, with a name from its file",
        logos.Logos.HasLogo && logos.Logos.LogoPreviews.Count == 3 && logos.Logos.LogoName == "Kendal mark" && logos.Logos.LogoInfo.StartsWith("An SVG", StringComparison.Ordinal) && logos.Logos.LogoWarning.Length == 0);
    logos.Logos.LogoName = "Kendal Coffee";
    var made = Path.Combine(data, "logo-made");
    Directory.CreateDirectory(made);
    var zipPath = Path.Combine(made, Webignite.Core.Tools.LogoPack.ZipName(logos.Logos.LogoName));
    Wait(logos.Logos.SaveLogoPackToCommand.ExecuteAsync(zipPath), "The logo pack was made");
    using (var zip = System.IO.Compression.ZipFile.OpenRead(zipPath))
        Check("The logo pack is one zip with every version, the SVG and the note",
            zip.Entries.Count == 30 && zip.Entries.Any(e => e.FullName == "Vector/kendal-coffee.svg") && zip.Entries.Any(e => e.FullName == "White/kendal-coffee-white-1000px.png")
            && logos.Logos.LogoMessage.StartsWith("28 logo files", StringComparison.Ordinal) && logos.Logos.HasLogoMade);
    logos.Logos.FaviconFill = "brown";
    Wait(logos.Logos.SaveFaviconsToCommand.ExecuteAsync(Path.Combine(made, "favicons")), "The favicons were tried with a colour that isn't one");
    Check("A colour that isn't a code is asked for again", logos.Logos.LogoProblem && !Directory.Exists(Path.Combine(made, "favicons")));
    logos.Logos.FaviconFill = "#3D2B1F";
    logos.Logos.FaviconTheme = "#E8590C";
    Wait(logos.Logos.SaveFaviconsToCommand.ExecuteAsync(Path.Combine(made, "favicons")), "The favicons were made");
    Check("The favicon set is saved with the lines to paste",
        File.Exists(Path.Combine(made, "favicons", "favicon.ico")) && File.Exists(Path.Combine(made, "favicons", "apple-touch-icon.png")) && File.Exists(Path.Combine(made, "favicons", "site.webmanifest"))
        && File.Exists(Path.Combine(made, "favicons", "favicon.svg")) && logos.Logos.HasFaviconHtml && logos.Logos.FaviconHtml.Contains("theme-color\" content=\"#E8590C", StringComparison.Ordinal));
    SaveWindow(logoWindow, "tools-logos");
    // The brand sheet: this logo, the palette built in Colours above, and two typefaces.
    Check("The brand sheet shows the palette from Colours and who it is from", logos.Logos.BrandColours.Count == 4 && logos.Logos.BrandColours[0].Tip == "Primary #E8590C");
    logos.Logos.BrandHeadingFont = "A Typeface Nobody Has";
    logos.Logos.BrandBodyFont = "";
    logos.Logos.BrandPreparedBy = "Webignite";
    var sheet = Path.Combine(output, "brand-sheet.pdf");
    Wait(logos.Logos.SaveBrandSheetToCommand.ExecuteAsync(sheet), "The brand sheet was made");
    Check("The brand sheet is one page with the name and the colour codes as real text, and names the missing typeface",
        Until(() => PdfPageCount(sheet) == 1 && PdfReadText(sheet).Contains("Kendal Coffee", StringComparison.Ordinal) && PdfReadText(sheet).Contains("#E8590C", StringComparison.Ordinal))
        && logos.Logos.LogoMessage.Contains("A Typeface Nobody Has isn't installed", StringComparison.Ordinal) && !logos.Logos.LogoProblem);
    SaveWindow(logoWindow, "tools-logos-brand");
    logos.Logos.LogoName = "";
    Check("A brand sheet without a name is asked for one", logos.Logos.BrandSheetProblem() is not null && logos.Logos.LogoProblem);
    logos.Logos.LogoName = "Kendal Coffee";
    Wait(logos.Logos.OpenLogoAsync(Path.Combine(data, "logos", "sign.png")), "A small picture was opened");
    Check("A small picture on a solid background says what will be left out",
        logos.Logos.LogoPreviews.Count == 1 && logos.Logos.LogoWarning.Contains("120 pixels wide", StringComparison.Ordinal) && logos.Logos.LogoWarning.Contains("no see-through background", StringComparison.Ordinal));
    logoWindow.Close();
    Check("Closing the window lets the logo pictures go", logos.Logos.LogoPreviews.Count == 0);
}
// Social images: one wide photo cut to each network's shape.
{
    var photo = Path.Combine(data, "logos", "opening day.jpg");
    using (var drawn = new SkiaSharp.SKBitmap(2400, 1600))
    {
        using (var canvas = new SkiaSharp.SKCanvas(drawn))
        {
            canvas.Clear(new SkiaSharp.SKColor(0xD9, 0xC7, 0xB0));
            using var paint = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0x3D, 0x2B, 0x1F), IsAntialias = true };
            canvas.DrawRect(0, 1100, 2400, 500, paint);
            paint.Color = new SkiaSharp.SKColor(0xE8, 0x59, 0x0C);
            canvas.DrawCircle(1200, 700, 380, paint);
            paint.Color = new SkiaSharp.SKColor(0x1B, 0x6C, 0xA8);
            canvas.DrawRect(120, 200, 420, 620, paint);
        }
        using var jpg = drawn.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        File.WriteAllBytes(photo, jpg.ToArray());
    }
    var socialWindow = window.ShowTool(ToolKind.Social, services);
    var social = socialWindow.Tools;
    Check("The usual sizes are ticked to begin with, and nothing can be saved without a picture",
        social.Social.SocialChoices.Count(c => c.IsOn) == 6 && !social.Social.SaveSocialToCommand.CanExecute(null));
    Wait(social.Social.OpenSocialAsync(photo), "The photo was opened");
    Check("Each ticked size is shown as it will be cut, named after the file",
        Until(() => social.Social.SocialPreviews.Count == 6) && social.Social.SocialName == "opening day" && social.Social.SocialInfo == "2,400 × 1,600 pixels."
        // The photo is too short for a story, so that one alone is marked as enlarged.
        && social.Social.SocialPreviews.Single(p => p.Soft).Label == "Instagram story or reel");
    SaveWindow(socialWindow, "tools-social");
    social.Social.SocialChoices.First(c => c.Size.Label == "LinkedIn page cover").IsOn = true;
    social.Social.SocialChoices.First(c => c.Size.Label == "Facebook post").IsOn = false;
    Check("Ticking and unticking sizes redraws them", Until(() => social.Social.SocialPreviews.Count == 6 && social.Social.SocialPreviews.Any(p => p.Label == "LinkedIn page cover") && social.Social.SocialPreviews.All(p => p.Label != "Facebook post")));
    var socialOut = Path.Combine(data, "social-made");
    Wait(social.Social.SaveSocialToCommand.ExecuteAsync(socialOut), "The social pictures were saved");
    Check("Every ticked size is saved at its exact size, named for where it goes",
        Directory.GetFiles(socialOut).Length == 6 && social.Social.SocialMessage.StartsWith("6 pictures saved. One had to be enlarged", StringComparison.Ordinal) && social.Social.HasSocialMade
        && Until(() => Webignite.Tools.PictureTools.Size(Path.Combine(socialOut, "opening-day-instagram-story-or-reel-1080x1920.jpg")) == (1080, 1920)
            && Webignite.Tools.PictureTools.Size(Path.Combine(socialOut, "opening-day-linkedin-page-cover-1128x191.jpg")) == (1128, 191)));
    Wait(social.Social.OpenSocialAsync(Path.Combine(data, "logos", "sign.png")), "A small picture was opened");
    Check("A picture too small for a size says it will be enlarged", Until(() => social.Social.SocialPreviews.Count == 6 && social.Social.SocialPreviews.All(p => p.Soft)));
    socialWindow.Close();
    Check("Closing the window lets the small pictures go", social.Social.SocialPreviews.Count == 0);
}
Check("Clipboard history is gone from the tools and the widgets", vm.Sidebar.OnMenus().OfType<ToolLink>().All(t => t.Title != "Clipboard history")
    && Webignite.Core.Layout.MyPages.IsGone(Webignite.Core.Layout.WidgetKind.Clipboard));
// Chat with your partner: words, a screenshot and a file, in a small window. Signed in only for the shot.
{
    var me = services.Team().Me!.Id;
    var partnerId = services.Team().Partner!.Id;
    var chatStart = DateTimeOffset.Now.AddMinutes(-40);
    byte[] chatShot;
    using (var shot = window.CaptureRenderedFrame()!)
    using (var shotStream = new MemoryStream())
    {
        shot.Save(shotStream, new PngBitmapEncoderOptions());
        chatShot = shotStream.ToArray();
    }
    var (shotFile, shotParts) = Webignite.Core.Chat.ChatRules.Split("Kendal Coffee menu page.png", chatShot);
    foreach (var part in shotParts)
        services.Store.SaveChatPart(part);
    var pdf = System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 sample");
    var (pdfFile, pdfParts) = Webignite.Core.Chat.ChatRules.Split("Kendal Coffee quote QU-0042.pdf", pdf);
    foreach (var part in pdfParts)
        services.Store.SaveChatPart(part);
    services.Store.SaveChatMessage(new Webignite.Core.Chat.ChatMessage { Id = "snap-chat-1", From = partnerId, Text = "Morning! Did Peter come back on the menu page?", Sent = chatStart });
    services.Store.SaveChatMessage(new Webignite.Core.Chat.ChatMessage { Id = "snap-chat-2", From = me, Text = "Yes, he likes it. Just wants the prices bigger. This is how it looks now:", Files = [shotFile], Sent = chatStart.AddMinutes(4) });
    services.Store.SaveChatMessage(new Webignite.Core.Chat.ChatMessage { Id = "snap-chat-3", From = partnerId, Text = "Looks good. Here's the quote for the extra pages, can you approve it when you're happy?", Files = [pdfFile], Sent = chatStart.AddMinutes(9) });
    services.Secrets.Write("webignite-sync-refresh", "snapshot");
    // Jaco's PC synced a moment ago and he's been using it: he shows Available, and he's read my message.
    services.Store.MarkSent([(Webignite.Core.Sync.SyncKinds.Chat, "snap-chat-2", "snapshot")]);
    services.Chat.TakeIn(new Webignite.Core.Chat.Presence(partnerId, Webignite.Core.Chat.PresenceState.Available, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
        chatStart.AddMinutes(5)));
    var chatWindow = window.ShowChat(services);
    Check("With the chat open, messages are looked for every few seconds", services.ChatOpen);
    Check("The chat reads as WhatsApp's: a day chip, his name with online under it, two ticks on what he's read",
        // The first message is 40 minutes old, so just after midnight its chip says Yesterday.
        chatWindow.Chat.Messages[0].Day == (chatStart.Date == DateTimeOffset.Now.Date ? "Today" : "Yesterday") && !chatWindow.Chat.Messages[1].HasDay && chatWindow.Chat.PartnerName == "Jaco"
        && chatWindow.Chat.PartnerLine == "online" && chatWindow.Chat.Messages[1].Tick == Webignite.Core.Chat.ChatTick.Read);
    Check("The chat shows my partner's status and lets me pick mine", chatWindow.Chat.PartnerShown == Webignite.Core.Chat.PresenceState.Available
        && chatWindow.Chat.PartnerStatusText == "Jaco is available" && chatWindow.Chat.StatusChoices.Count == 3);
    Check("The chat shows both of you, the screenshot as a picture and the file to open",
        chatWindow.Chat.Messages.Count == 3 && chatWindow.Chat.CanChat && chatWindow.Chat.Messages[1].Files.Single().Picture is not null
        && chatWindow.Chat.Messages[2].Files.Single().Picture is null && chatWindow.Chat.Title == "Chat with Jaco");
    chatWindow.Chat.Draft = "Will do, give me ten minutes";
    SaveWindow(chatWindow, "chat");
    // Enter sends; Shift+Enter is a new line.
    chatWindow.Activate();
    chatWindow.FindDescendantOfType<Avalonia.Controls.TextBox>()!.Focus();
    chatWindow.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.Shift, Avalonia.Input.PhysicalKey.Enter, null);
    Dispatcher.UIThread.RunJobs();
    Check("Shift+Enter doesn't send", chatWindow.Chat.Messages.Count == 3);
    chatWindow.Chat.Draft = "Will do, give me ten minutes";
    chatWindow.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Enter, null);
    Dispatcher.UIThread.RunJobs();
    Check("Enter in the box sends the message", chatWindow.Chat.Messages.Count == 4 && chatWindow.Chat.Draft.Length == 0);
    // Stickers: a sheet of six faces is cut into one sticker each, with the confetti beside one kept with it; a click
    // sends one, shown big without a bubble.
    {
        var sheetPath = Path.Combine(data, "Faces.png");
        using (var sheet = new SkiaSharp.SKBitmap(900, 600))
        {
            using (var c = new SkiaSharp.SKCanvas(sheet))
            {
                c.Clear(SkiaSharp.SKColors.White);
                using var face = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(250, 196, 40), IsAntialias = true };
                using var ink = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(60, 40, 30), IsAntialias = true, StrokeWidth = 8, Style = SkiaSharp.SKPaintStyle.Stroke };
                using var eye = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.White, IsAntialias = true };
                using var shirt = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(40, 60, 210), IsAntialias = true };
                for (var i = 0; i < 6; i++)
                {
                    var (cx, cy) = (150 + i % 3 * 300, 150 + i / 3 * 300);
                    c.DrawRoundRect(cx - 95, cy + 40, 190, 80, 30, 30, shirt);
                    c.DrawCircle(cx, cy, 90, face);
                    c.DrawCircle(cx - 32, cy - 20, 18, eye);
                    c.DrawCircle(cx + 32, cy - 20, 18, eye);
                    c.DrawCircle(cx - 32, cy - 20, 7, new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(60, 40, 30), IsAntialias = true });
                    c.DrawCircle(cx + 32, cy - 20, 7, new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(60, 40, 30), IsAntialias = true });
                    c.DrawArc(new SkiaSharp.SKRect(cx - 45, cy - 10 + (i % 2) * 25, cx + 45, cy + 50), i % 2 == 0 ? 20 : 200, 140, false, ink);
                }
                foreach (var (x, y, colour) in new[] { (548, 30, SkiaSharp.SKColors.Red), (760, 50, SkiaSharp.SKColors.Green), (545, 70, SkiaSharp.SKColors.Blue) })
                    c.DrawRect(x, y, 14, 9, new SkiaSharp.SKPaint { Color = colour });
            }
            using var encoded = sheet.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(sheetPath, encoded.ToArray());
        }
        Wait(chatWindow.Chat.AddStickersAsync([sheetPath]), "Stickers were cut from the sheet");
        Check("A sheet of six faces becomes six stickers, shared with my partner",
            services.Chat.Stickers().Count == 6 && services.Chat.Stickers().All(st => st.Picture.Length is > 0 and <= Webignite.Core.Chat.StickerRules.MostBytes));
        var stickerButton = chatView0().GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.Name == "StickerButton");
        stickerButton.Flyout!.ShowAt(stickerButton);
        Dispatcher.UIThread.RunJobs();
        Check("The sticker list shows each with its picture", chatWindow.Chat.Stickers.Count == 6 && chatWindow.Chat.Stickers.All(st => st.Picture is not null));
        SaveWindow(chatWindow, "chat-stickers");
        chatWindow.Chat.Stickers[1].SendCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("A sticker sent goes on its own, big and without a bubble, and the list closes",
            chatWindow.Chat.Messages[^1] is { IsSticker: true, StickerPicture: not null } && chatWindow.Chat.Stickers.Count == 0);
        SaveWindow(chatWindow, "chat-sticker-sent");
        ChatView chatView0() => chatWindow.GetVisualDescendants().OfType<ChatView>().First();
    }
    // Emoji: the standard ones in groups with a search, Lately first.
    {
        string? pickedEmoji = null;
        var picker = new EmojiPicker(() => chatWindow.Chat.RecentEmoji);
        picker.Picked += e => pickedEmoji = e;
        var emojiWindow = new Avalonia.Controls.Window { Width = 384, Height = 400, Content = new Avalonia.Controls.Border { Padding = new Thickness(12), Child = picker } };
        emojiWindow.Show();
        Dispatcher.UIThread.RunJobs();
        SaveWindow(emojiWindow, "chat-emoji");
        Avalonia.Controls.Button EmojiButtons(int i) => picker.GetVisualDescendants().OfType<Avalonia.Controls.WrapPanel>().First().Children.OfType<Avalonia.Controls.Button>().ElementAt(i);
        EmojiButtons(0).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Check("Lately starts with the everyday ones, and a click picks one", pickedEmoji == Webignite.Core.Writing.EmojiList.Starters[0]);
        picker.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().First().Text = "thumbs";
        Dispatcher.UIThread.RunJobs();
        SaveWindow(emojiWindow, "chat-emoji-search");
        Check("Searching finds emoji by name", (EmojiButtons(0).Content as Avalonia.Controls.TextBlock)?.Text == "👍");
        emojiWindow.Close();
    }
    // A new message while the chat isn't in front: a pop-up in the corner of the screen.
    var popUp = new ChatPopUp(() => { });
    popUp.Say("Jaco", "Looks good. Here's the quote for the extra pages, can you approve it when you're happy?");
    SaveWindow(popUp, "chat-pop-up");
    popUp.Close();
    // Files dragged over the chat: the whole window says where they'll go.
    var chatView = chatWindow.GetVisualDescendants().OfType<ChatView>().First();
    var dropHint = chatView.GetVisualDescendants().OfType<Avalonia.Controls.Border>().First(b => b.Name == "DropHint");
    dropHint.IsVisible = true;
    SaveWindow(chatWindow, "chat-drop");
    dropHint.IsVisible = false;
    // Sync has stopped on this PC: the chat says so across the top, as nothing else here would look wrong while the
    // other person sees this PC as last seen days ago. Set straight into the app's own note of it, as a real failed
    // sync would need a server that says no and ten minutes of it.
    {
        Check("While sync works the chat says nothing about it", !chatWindow.Chat.HasSyncTrouble && services.SyncTrouble is null);
        var noted = typeof(AppServices).GetField("syncTrouble", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        noted.SetValue(services, new Webignite.Core.Sync.SyncTrouble("Sign in again.", DateTimeOffset.UtcNow.AddDays(-5)));
        chatWindow.Chat.ShowPresence();
        Dispatcher.UIThread.RunJobs();
        Check("With sync stopped, the chat says since when and why, with a way to Account and sync",
            chatWindow.Chat.HasSyncTrouble && chatWindow.Chat.SyncTroubleLine!.StartsWith("Chat and shared projects stopped syncing on this PC at ", StringComparison.Ordinal)
            && chatWindow.Chat.SyncTroubleLine.EndsWith("Sign in again.", StringComparison.Ordinal));
        SaveWindow(chatWindow, "chat-sync-stopped");
        noted.SetValue(services, null);
        chatWindow.Chat.ShowPresence();
        Dispatcher.UIThread.RunJobs();
        Check("Syncing again, the line goes", !chatWindow.Chat.HasSyncTrouble);
    }
    // A file in a message: right-click to open, copy or save it.
    var fileButton = chatView.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.Classes.Contains("chatfile"));
    fileButton.RaiseEvent(new Avalonia.Input.ContextRequestedEventArgs());
    Dispatcher.UIThread.RunJobs();
    Check("A file in a message offers Open, Copy and Save a copy", fileButton.ContextMenu is { } fileMenu
        && fileMenu.Items.OfType<Avalonia.Controls.MenuItem>().Select(i => i.Header as string).SequenceEqual(["Open", "Copy picture", "Save a copy…"]));
    fileButton.ContextMenu?.Close();
    chatWindow.Close();
    // The Chat button opens the chat, and a second click closes it again.
    Dispatcher.UIThread.RunJobs();
    vm.OpenChatCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var chatOpened = services.ChatOpen;
    vm.OpenChatCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("The Chat button opens the chat, and clicked again closes it", chatOpened && !services.ChatOpen);
    Dispatcher.UIThread.RunJobs();
    Check("Closing the chat goes back to looking every minute", !services.ChatOpen);
    services.Secrets.Delete("webignite-sync-refresh");
}
// Website images: two made-up photos, shrunk for real so the sizes are true.
var photos = Path.Combine(data, "photos");
Directory.CreateDirectory(photos);
foreach (var (name, w, h) in new[] { ("Shop Front (1).jpg", 4032, 3024), ("Team photo.png", 2400, 1600) })
{
    using var bmp = new SkiaSharp.SKBitmap(w, h);
    using (var c = new SkiaSharp.SKCanvas(bmp))
    using (var paint = new SkiaSharp.SKPaint { Shader = SkiaSharp.SKShader.CreateLinearGradient(new(0, 0), new(w, h),
               [new SkiaSharp.SKColor(232, 89, 12), new SkiaSharp.SKColor(28, 29, 33)], SkiaSharp.SKShaderTileMode.Clamp) })
    {
        c.DrawRect(0, 0, w, h, paint);
        var rng = new Random(4);
        for (var i = 0; i < 4000; i++)
            c.DrawCircle(rng.Next(w), rng.Next(h), rng.Next(2, 30), new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256)) });
    }
    using var img = SkiaSharp.SKImage.FromBitmap(bmp);
    using var encoded = img.Encode(name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? SkiaSharp.SKEncodedImageFormat.Png : SkiaSharp.SKEncodedImageFormat.Jpeg, 95);
    File.WriteAllBytes(Path.Combine(photos, name), encoded.ToArray());
}
var imagesWindow = window.ShowTool(ToolKind.Images, services);
ShrinkPhotos(photos, imagesWindow.Tools);
SaveWindow(imagesWindow, "tools-images");
imagesWindow.Close();
// The picture viewer: fitted to the window, the next picture in the folder a key away, turned in the file.
{
    var viewer = window.ShowPicture(Path.Combine(photos, "Team photo.png"), services);
    Check("A picture opens in the viewer, fitted to the window", Until(() => viewer.Picture.Picture is not null)
        && viewer.Picture.Fitting && viewer.Picture.Zoom < 1 && viewer.Picture.Info.Contains("2400 × 1600", StringComparison.Ordinal));
    SaveWindow(viewer, "picture-viewer");
    viewer.Picture.NextCommand.Execute(null);
    Check("The arrow key goes on to the next picture in the folder, and round", Until(() => viewer.Picture.Name == "Shop Front (1).jpg" && viewer.Picture.FullWidth == 4032));
    viewer.Picture.ZoomInCommand.Execute(null);
    Check("Zooming by hand stops it following the window", !viewer.Picture.Fitting);
    var noteBeforeTurn = services.ShowNote;
    services.ShowNote = null; // the Undo note would stay in every picture after this one
    viewer.Picture.TurnRightCommand.Execute(null);
    Check("Turn saves the picture turned", Until(() => Webignite.Tools.PictureTools.Size(Path.Combine(photos, "Shop Front (1).jpg")) == (3024, 4032)
        && viewer.Picture.FullWidth == 3024));
    services.ShowNote = noteBeforeTurn;
    viewer.Picture.AskDeleteCommand.Execute(null);
    Check("Delete asks first", viewer.Picture.ConfirmingDelete);
    viewer.Picture.KeepItCommand.Execute(null);
    var again = window.ShowPicture(Path.Combine(photos, "Team photo.png"), services);
    Check("Opening another picture uses the same viewer", ReferenceEquals(again, viewer) && Until(() => viewer.Picture.Name == "Team photo.png"));
    viewer.Close();
    Check("Closing the viewer lets the picture go", viewer.Picture.Picture is null);

    // The viewer's tools, on copies so the pictures above stay as they are.
    var editing = Path.Combine(data, "editing");
    Directory.CreateDirectory(editing);
    File.Copy(Path.Combine(photos, "Team photo.png"), Path.Combine(editing, "team.png"));
    var team = Path.Combine(editing, "team.png");
    var tools = window.ShowPicture(team, services);
    var pic = tools.Picture;
    Until(() => pic.Picture is not null);
    var showNote = services.ShowNote;
    Action? undo = null;
    // The Undo in the corner for the crop, kept to press below. Only the crop's own: a note from something that
    // finished late (a mail archived a moment ago, say) must not take its place.
    services.ShowNote = (what, _, act) => { if (what.StartsWith("Cropped", StringComparison.Ordinal)) undo = act; };

    pic.StartCropCommand.Execute(null);
    pic.DragCrop(new Point(100 * pic.Zoom, 100 * pic.Zoom), new Point(1300 * pic.Zoom, 900 * pic.Zoom));
    Dispatcher.UIThread.RunJobs();
    SaveWindow(tools, "picture-crop");
    pic.ApplyCropCommand.Execute(null);
    Check("Crop keeps only the part dragged over", Until(() => Webignite.Tools.PictureTools.Size(team) == (1200, 800) && pic.FullWidth == 1200));
    Check("Cropping offers Undo", undo is not null);
    undo?.Invoke();
    Check("Undo puts the picture back as it was", Until(() => Webignite.Tools.PictureTools.Size(team) == (2400, 1600) && pic.FullWidth == 2400));

    pic.StartResizeCommand.Execute(null);
    pic.ResizeWidth = "600";
    Check("Resize fills in the height to keep the shape", pic.ResizeHeight == "400");
    pic.ApplyResizeCommand.Execute(null);
    Check("Resize saves the new size", Until(() => Webignite.Tools.PictureTools.Size(team) == (600, 400)));

    pic.FlipAcrossCommand.Execute(null);
    Check("Flip saves the picture flipped", Until(() => !pic.Busy && pic.Picture is not null && pic.FullWidth == 600));

    pic.ConvertToCommand.Execute("WebP");
    Check("Make a WebP copy shows before and after, beside the original", Until(() => pic.ShowingResult)
        && File.Exists(Path.Combine(editing, "team.webp")) && pic.AfterText.Contains("WEBP", StringComparison.Ordinal));
    SaveWindow(tools, "picture-before-after");
    pic.ThrowResultAwayCommand.Execute(null);
    Check("Throw it away deletes the copy", !File.Exists(Path.Combine(editing, "team.webp")) && !pic.ShowingResult);

    pic.ShrinkForWebCommand.Execute(null);
    Check("Shrink for a website makes a copy in a web folder", Until(() => pic.ShowingResult) && File.Exists(Path.Combine(editing, "web", "team.webp")));
    pic.KeepResultCommand.Execute(null);

    pic.StartPickingCommand.Execute(null);
    pic.PickAt(new Point(10, 10)).GetAwaiter().GetResult();
    Check("Picking from the picture copies the colour and remembers it", pic.PickedHex.StartsWith('#') && services.Settings.RecentColours.FirstOrDefault() == pic.PickedHex);
    services.ShowNote = showNote;
    tools.Close();
}
// Webignite opened again, e.g. from a picture in Explorer, hands over to the copy running and stops.
{
    Check("The first copy of the app keeps it", Webignite.Desktop.SingleCopy.Claim([]));
    string? handed = null;
    Webignite.Desktop.SingleCopy.Listen(opening => handed = opening);
    var given = Path.Combine(photos, "Team photo.png");
    var carriedOn = Task.Run(() => Webignite.Desktop.SingleCopy.Claim([given])).GetAwaiter().GetResult();
    Check("A second start hands its picture to the running copy and stops", !carriedOn && Until(() => handed == given));
    Webignite.Desktop.SingleCopy.Release();
}
calc.Calculator.AddToInvoiceCommand.Execute(null);
calculatorWindow.Close();
Save("tools-calculator-invoice");
vm.Invoices.Editor!.Lines[0].Price = "3 x 650";
Save("invoice-sum");

// Site check, with made-up results (no network here)
// The menu: the dock, and the whole menu behind its More, in Classic and in Airy.
{
    var was = services.Settings.Appearance;
    Open(Page.Overview);
    // The Menu button is no longer offered: a PC that saved it gets the dock, and Settings can't pick it.
    services.Settings.Appearance = was with { Menu = MenuKind.Button, Places = Webignite.Core.Layout.MenuPlaces.Both };
    Dispatcher.UIThread.RunJobs();
    Check("A PC that had the Menu button gets the dock", services.Settings.Appearance.Menu == MenuKind.Dock && vm.MenuPart.IsDockMenu);
    services.Settings.Appearance = was with { Menu = MenuKind.Dock, Places = Webignite.Core.Layout.MenuPlaces.Both };
    Dispatcher.UIThread.RunJobs();
    Check("With the dock there is a bar along the top with no Menu button on it",
        vm.MenuPart.IsDockMenu && !vm.MenuPart.IsMenuOpen
        && !window.GetVisualDescendants().OfType<MenuBarView>().Single().GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Any(t => t.Text == "Menu"));
    vm.MenuPart.ToggleMenuCommand.Execute(null);
    Check("The menu lists the tabs across the top in their order, named as the tabs are, then Settings",
        vm.MenuPart.IsMenuOpen && vm.MenuPart.MenuColumns.Select(c => c.Title).SequenceEqual(["Overview", "Mail", "Planner", "Business", "Computer", "Tools", "Ignis"])
        && vm.MenuPart.MenuColumns[0].Entries.Single().PageKey == "Overview"
        && vm.MenuPart.MenuColumns.Single(c => c.Title == "Planner").Entries.Any(e => e.PageKey == "Home")
        && vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).Count(e => e.IsCurrent) == 1);
    Check("The menu says how things stand beside its pages", vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).Any(e => e.HasFigure));
    Check("Clients and billing has its figure too",
        vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).Count(e => e.HasFigure && e.PageKey is "Billing") == 1);
    Save("menu-open");
    Check("Settings comes last in the menu", vm.MenuPart.MenuColumns[^1].Entries.Any(e => e.PageKey == "Settings") && !vm.MenuPart.MenuColumns[^1].CanFold);
    {
        var tools = vm.MenuPart.MenuColumns.First(c => c.Title == "Tools");
        vm.MenuPart.FoldInMenuCommand.Execute(tools);
        vm.MenuPart.FoldInMenuCommand.Execute(vm.MenuPart.MenuColumns.First(c => c.Title == "Computer"));
        Dispatcher.UIThread.RunJobs();
        Check("A click on a group's heading folds it shut, and the menu stays open",
            vm.MenuPart.IsMenuOpen && vm.MenuPart.MenuColumns.First(c => c.Title == "Tools") is { IsFolded: true, Entries.Count: > 0 }
            && services.Settings.Appearance.MenuFolded is { Count: 2 });
        Save("menu-open-folded");
        vm.MenuPart.ToggleMenuCommand.Execute(null);
        vm.MenuPart.ToggleMenuCommand.Execute(null);
        Check("It opens as it was left", vm.MenuPart.MenuColumns.First(c => c.Title == "Computer").IsFolded);
        vm.MenuPart.FoldInMenuCommand.Execute(vm.MenuPart.MenuColumns.First(c => c.Title == "Tools"));
        vm.MenuPart.FoldInMenuCommand.Execute(vm.MenuPart.MenuColumns.First(c => c.Title == "Computer"));
        Dispatcher.UIThread.RunJobs();
        Check("Another click opens it again", vm.MenuPart.MenuColumns.All(c => !c.IsFolded) && services.Settings.Appearance.MenuFolded is { Count: 0 });
    }
    vm.MenuPart.PickFromMenuCommand.Execute(vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).First(e => e.PageKey == "Billing"));
    Check("Picking Billing from the menu opens one of its tabs and closes the menu", !vm.MenuPart.IsMenuOpen && vm.Selected.Under == Page.Billing);
    vm.MenuPart.ToggleMenuCommand.Execute(null);
    vm.MenuPart.PickFromMenuCommand.Execute(vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).First(e => e.Item is ToolLink { Kind: ToolKind.Calculator }));
    Check("Picking a tool from the menu opens its window and leaves the page", !vm.MenuPart.IsMenuOpen && vm.Selected.Under == Page.Billing);
    Open(Page.Overview);

    services.Settings.Appearance = was with { Menu = MenuKind.Dock, Places = Webignite.Core.Layout.MenuPlaces.Both };
    Dispatcher.UIThread.RunJobs();
    Check("The dock holds the usual pages, with the one on screen lit", vm.MenuPart.IsDockMenu && vm.MenuPart.Dock.Count == DockPages.Usual.Count && vm.MenuPart.Dock.Single(e => e.IsCurrent).PageKey == "Overview");
    Check("Picking the dock in Settings puts the dock and the top bar on screen at once",
        window.GetVisualDescendants().OfType<DockView>().Any() && window.GetVisualDescendants().OfType<MenuBarView>().Any());
    Save("menu-dock");
    vm.MenuPart.ToggleMenuCommand.Execute(null);
    var contacts = vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).First(e => e.PageKey == "Contacts");
    Check("A page not on the dock can be added from the menu", contacts.CanAdd && !contacts.OnDock);
    vm.MenuPart.AddToDockCommand.Execute(contacts);
    Check("Added, it is on the dock and stays there", vm.MenuPart.Dock.Any(e => e.PageKey == "Contacts") && services.Settings.Appearance.Dock!.Contains("Contacts"));
    vm.MenuPart.CloseMenuCommand.Execute(null);
    vm.MenuPart.TakeOffDockCommand.Execute(vm.MenuPart.Dock.First(e => e.PageKey == "Contacts"));
    Check("Taken off, it is gone again", vm.MenuPart.Dock.All(e => e.PageKey != "Contacts"));
    Open(Page.Mail);
    Check("On another page the dock lights that one", vm.MenuPart.Dock.Single(e => e.IsCurrent).PageKey == "Mail");
    Save("menu-dock-mail");
    // Beside the dock and on it: the person's own choice. A tool or a whole group can go on the dock, and the small
    // things left and right of it (the day, chat, a clock) are moved, taken off and put back.
    Check("A new install has only the day left of the dock (the timer is tucked away), chat and a clock right of it",
        vm.DockBarPart.BarLeft.Select(b => b.Widget).SequenceEqual([BarWidget.Today]) && vm.DockBarPart.BarRight.Select(b => b.Widget).SequenceEqual(DockBar.Usual.Right)
        && vm.DockBarPart.ClockText.Length > 0 && vm.DockBarPart.TodayText.Length > 0 && !vm.DockBarPart.DockFloats
        && vm.DockBarPart.BarAvailable.All(b => !b.IsTimer));
    Save("dock-bar-no-timer");
    vm.MenuPart.TakeOffDockCommand.Execute(vm.MenuPart.Dock.First(e => e.PageKey == "Notes"));
    vm.MenuPart.ToggleMenuCommand.Execute(null);
    var webTools = vm.MenuPart.MenuColumns.First(c => c.Heading?.PageKey == DockKeys.Group("computer")).Heading!;
    Check("A whole tab can be added to the dock from the menu, but not the column that isn't one (Settings)",
        webTools.CanAdd && !webTools.OnDock && vm.MenuPart.MenuColumns[^1].Heading is null);
    vm.MenuPart.AddToDockCommand.Execute(webTools);
    var calculator = vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).First(e => e.PageKey == DockKeys.Tool("Calculator"));
    Check("So can a tool", calculator.CanAdd && !calculator.OnDock);
    vm.MenuPart.AddToDockCommand.Execute(calculator);
    vm.MenuPart.CloseMenuCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    {
        var plannerButton = vm.MenuPart.Dock.Single(e => e.PageKey == "Home");
        Check("Planner's button on the dock opens Planner's own menu above it, with the Calendar (and its diary) in it",
            plannerButton.OpensList && !plannerButton.IsGroup && plannerButton.Inside[0].PageKey == "Home"
            && plannerButton.Inside.All(e => e.PageKey != "Diary") && plannerButton.Inside.Any(e => e.PageKey == "Calendar"));
        Check("A page with nothing under it still just opens", vm.MenuPart.Dock.Single(e => e.PageKey == "Mail") is { OpensList: false });
        var dockView = window.GetVisualDescendants().OfType<DockView>().First();
        var holder = new Avalonia.Controls.Window { Width = 320, Height = 620, Content = dockView.GroupPicture(plannerButton) };
        holder.Show();
        SaveWindow(holder, "dock-pop-planner-button");
        holder.Close();
    }
    var dockGroup = vm.MenuPart.Dock.Single(e => e.IsGroup);
    Check("The group on the dock holds what is in it, for the short list above the dock",
        dockGroup.Title == "Computer" && dockGroup.Inside.Count > 2 && dockGroup.Inside.All(e => !e.IsGroup));
    Check("The tool is on the dock too, and both are saved",
        vm.MenuPart.Dock.Any(e => e.PageKey == DockKeys.Tool("Calculator")) && services.Settings.Appearance.Dock!.Contains(DockKeys.Group("computer")));
    Save("menu-dock-group-and-tool");
    // Every group shows in the menu behind More, with everything in it.
    {
        vm.MenuPart.ToggleMenuCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var titles = vm.MenuPart.MenuColumns.Select(c => c.Title).ToList();
        Check("Each tab is in the menu, with everything its ribbon has",
            titles.SequenceEqual(["Overview", "Mail", "Planner", "Business", "Computer", "Tools", "Ignis"])
            && vm.MenuPart.MenuColumns.First(c => c.Title == "Business").Entries.Any(e => e.PageKey == "Billing")
            && vm.MenuPart.MenuColumns.First(c => c.Title == "Mail").Entries.Any(e => e.PageKey == "Contacts")
            && vm.MenuPart.MenuColumns.First(c => c.Title == "Planner").Entries.Any(e => e.PageKey == "MyPages"));
        var plannerHead = vm.MenuPart.MenuColumns.First(c => c.Title == "Planner").Heading;
        Check("Planner's heading can go on the dock, and the columns that aren't a group can't",
            plannerHead is { CanAdd: true, OnDock: false } && vm.MenuPart.MenuColumns.First(c => c.Title == "Ignis").Heading is null);
        vm.MenuPart.AddToDockCommand.Execute(plannerHead);
        Dispatcher.UIThread.RunJobs();
        Save("menu-dock-more");
        // What the pop-ups above the dock hold: Planner's own menu with the projects, and a group of tools.
        {
            var dockView = window.GetVisualDescendants().OfType<DockView>().First();
            foreach (var (name, key) in new[] { ("dock-pop-planner", DockKeys.Group("planner")), ("dock-pop-computer", DockKeys.Group("computer")) })
            {
                var pop = new Avalonia.Controls.Window
                {
                    Width = 320, SizeToContent = Avalonia.Controls.SizeToContent.Height, Padding = new Avalonia.Thickness(16),
                    Content = dockView.GroupPicture(vm.MenuPart.OnDock(key)!),
                };
                pop.Show();
                SaveWindow(pop, name);
                pop.Close();
            }
            var plannerList = vm.MenuPart.OnDock(DockKeys.Group("planner"))!.Inside;
            Check("Planner's pop-up is the Planner tab: its pages, the projects under Work, the planning pages under Plan (Overview is a tab of its own)",
                plannerList.Any(e => e.IsSection && e.Title == "WORK") && plannerList.Any(e => e.IsLink)
                && plannerList.All(e => e.PageKey != "Overview") && plannerList.Any(e => e.PageKey == "Home") && plannerList.Any(e => e.PageKey == "Calendar"));
            var order = vm.MenuPart.Dock.Select(e => e.PageKey).ToList();
            vm.MenuPart.MoveOnDock(vm.MenuPart.Dock[^1], vm.MenuPart.Dock[0], false);
            Dispatcher.UIThread.RunJobs();
            Check("Nothing goes before Overview on the dock", vm.MenuPart.Dock.Select(e => e.PageKey).SequenceEqual(order) && order[0] == "Overview");
            vm.MenuPart.MoveOnDock(vm.MenuPart.Dock[^1], vm.MenuPart.Dock[1], false);
            Dispatcher.UIThread.RunJobs();
            Check("Dragging something along the dock moves it there, and it stays",
                vm.MenuPart.Dock[1].PageKey == order[^1] && vm.MenuPart.Dock[2].PageKey == order[1] && services.Settings.Appearance.Dock![1] == order[^1]);
            vm.MenuPart.MoveOnDock(vm.MenuPart.Dock[1], vm.MenuPart.Dock[^1], true);
            Dispatcher.UIThread.RunJobs();
            Check("Dragged back, the dock is as it was", vm.MenuPart.Dock.Select(e => e.PageKey).SequenceEqual(order));
        }
        Check("Adding to the dock leaves the menu open, and Planner as a group takes the place of its own button",
            vm.MenuPart.IsMenuOpen && vm.MenuPart.Dock.Count(e => e.Title == "Planner") == 1);
        vm.MenuPart.CloseMenuCommand.Execute(null);
        var plannerOnDock = vm.MenuPart.Dock.First(e => e.PageKey == DockKeys.Group("planner"));
        Check("Planner on the dock opens a list of Planner's pages",
            plannerOnDock.IsGroup && plannerOnDock.Inside.Any(e => e.PageKey == "Projects") && plannerOnDock.Inside.Any(e => e.PageKey == "Calendar"));
        vm.MenuPart.TakeOffDockCommand.Execute(plannerOnDock);
        Dispatcher.UIThread.RunJobs();
    }
    Open(dockGroup.Inside.Select(e => e.Item).OfType<Module>().First(m => m.Key == Page.Pdf).Key);
    Check("With a page of the group on screen, the group is the lit one", vm.MenuPart.Dock.Single(e => e.IsCurrent).IsGroup);
    Open(Page.Mail);
    vm.DockBarPart.MoveBarAcrossCommand.Execute(vm.DockBarPart.BarRight.First(b => b.Widget == BarWidget.Chat));
    vm.DockBarPart.TakeOffBarCommand.Execute(vm.DockBarPart.BarRight.First(b => b.IsClock));
    vm.DockBarPart.AddToBarLeftCommand.Execute(vm.DockBarPart.BarAvailable.First(b => b.IsSearch));
    Check("What is beside the dock is moved across, taken off and added",
        vm.DockBarPart.BarLeft.Select(b => b.Widget).SequenceEqual([BarWidget.Today, BarWidget.Chat, BarWidget.Search])
        && vm.DockBarPart.BarRight.Select(b => b.Widget).SequenceEqual([BarWidget.Sync]) && vm.DockBarPart.BarAvailable.Any(b => b.IsClock));
    services.Settings.Appearance = services.Settings.Appearance with { DockFloats = true };
    Dispatcher.UIThread.RunJobs();
    Check("The dock can float over the page", vm.DockBarPart.DockFloats);
    Check("Floating, the dock takes no room of its own under the page",
        window.GetVisualDescendants().OfType<DockView>().FirstOrDefault()?.Parent is Avalonia.Controls.ContentControl { Margin.Top: < 0 });
    Save("menu-dock-floating");
    // The dock is glass, dark or light as picked, and light glass is the one for a dark look.
    {
        var dockView = window.GetVisualDescendants().OfType<DockView>().First();
        Avalonia.Media.Color Glass() => dockView.GetVisualDescendants().OfType<Avalonia.Controls.Border>().First(b => b.Classes.Contains("dock")).Background is Avalonia.Media.ISolidColorBrush b
            ? Avalonia.Media.Color.FromArgb((byte)Math.Round(b.Color.A * b.Opacity), b.Color.R, b.Color.G, b.Color.B) : default;
        var dark = Glass();
        Check("The dock is dark glass to begin with: its colour lets some of the page through, and its side panels match",
            dark.A is > 150 and < 255 && dark.R < 80 && services.Settings.Appearance.DockTone == DockTone.Dark
            && dockView.GetVisualDescendants().OfType<Avalonia.Controls.Border>().Where(b => b.Classes.Contains("glass") && b.IsVisible).All(b => ReferenceEquals(b.Background, dockView.GetVisualDescendants().OfType<Avalonia.Controls.Border>().First(d => d.Classes.Contains("dock")).Background)));
        var before = services.Settings.Appearance;
        services.Settings.Appearance = before with { DockTone = DockTone.Light, Theme = Theme.Dark };
        Dispatcher.UIThread.RunJobs();
        var light = Glass();
        Check("Light glass is light in a dark look too, and still lets the page through", light.R > 200 && light.A is > 150 and < 255);
        Save("menu-dock-light-on-dark");
        services.Settings.Appearance = before with { DockTone = DockTone.Light };
        Dispatcher.UIThread.RunJobs();
        Save("menu-dock-light");
        services.Settings.Appearance = before;
        Dispatcher.UIThread.RunJobs();
        Check("Back to dark glass", Glass() == dark);
    }
    // On a wide screen there is room for everything beside the dock; on a narrow one only what fits whole shows.
    window.Width = 1900;
    Dispatcher.UIThread.RunJobs();
    Save("menu-dock-floating-wide");
    services.Settings.Appearance = services.Settings.Appearance with { DockFloats = false };
    Dispatcher.UIThread.RunJobs();
    Save("menu-dock-wide");
    window.Width = 1280;
    Dispatcher.UIThread.RunJobs();
    vm.DockBarPart.UsualBarCommand.Execute(null);
    services.Settings.Appearance = services.Settings.Appearance with { BarLeft = [], BarRight = [] };
    Dispatcher.UIThread.RunJobs();
    Check("With nothing beside it, the dock stands alone", !vm.DockBarPart.HasBarLeft && !vm.DockBarPart.HasBarRight);
    services.Settings.Appearance = was with { Menu = MenuKind.Dock, Places = Webignite.Core.Layout.MenuPlaces.Both };
    Dispatcher.UIThread.RunJobs();
    Check("A group taken off the dock leaves it as it was", vm.MenuPart.Dock.Count == DockPages.Usual.Count && vm.MenuPart.Dock.All(e => !e.IsGroup) && !vm.DockBarPart.DockFloats);
    Open(Page.Overview);
    services.Settings.Appearance = was with { Menu = MenuKind.Dock, Places = Webignite.Core.Layout.MenuPlaces.Both, Style = LookStyle.Airy, Sidebar = SidebarTone.Light };
    Dispatcher.UIThread.RunJobs();
    Save("menu-dock-airy");
    vm.MenuPart.ToggleMenuCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Save("menu-open-airy");
    vm.MenuPart.CloseMenuCommand.Execute(null);
    services.Settings.Appearance = was;
    Dispatcher.UIThread.RunJobs();
    Check("A PC that had saved the sidebar keeps the dock and the bar, as there is no sidebar any more",
        services.Settings.Appearance.Menu == MenuKind.Dock && vm.MenuPart.IsDockMenu && vm.MenuPart.Dock.Count == DockPages.Usual.Count);
}
// Choosing what is on the menus: the menu opens to edit; an entry taken off is gone from every
// menu and waits under Available; Settings can't go; what is off is still found by search.
{
    var was = services.Settings.Appearance;
    var calculator = vm.Sidebar.OnMenus().OfType<ToolLink>().First(t => t.Kind == ToolKind.Calculator);
    var notes = vm[Page.Notes];
    var billingEntry = vm.Modules.Single(m => m.Key == Page.Billing);
    var before = vm.Sidebar.Items.Count;
    vm.MenuPart.EditMenuCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("The menu opens to choose what is on it, with nothing under Available yet",
        vm.MenuPart.IsMenuOpen && vm.MenuPart.IsMenuEditing && vm.MenuPart.IsDockMenu && vm.MenuPart.MenuAvailable.Count == 0 && vm.MenuPart.NothingAvailable && !vm.MenuPart.HasMenuTakenOff);
    MenuEntry InMenu(object item) => vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).Concat(vm.MenuPart.MenuAvailable).First(e => ReferenceEquals(e.Item, item));
    Check("Each entry is listed once while editing", vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).GroupBy(e => e.Item).All(g => g.Count() == 1));
    vm.MenuPart.PickFromMenuCommand.Execute(InMenu(calculator));
    Dispatcher.UIThread.RunJobs();
    Check("A tool that lives on its area's page comes off without anything to put back: it was never one of the usual ones",
        vm.MenuPart.MenuAvailable.Select(e => e.Title).SequenceEqual(["Calculator"]) && vm.Sidebar.IsOff(calculator) && !vm.MenuPart.HasMenuTakenOff);
    vm.MenuPart.PickFromMenuCommand.Execute(InMenu(calculator));
    vm.MenuPart.PickFromMenuCommand.Execute(InMenu(notes));
    vm.MenuPart.PickFromMenuCommand.Execute(InMenu(billingEntry));
    Dispatcher.UIThread.RunJobs();
    Check("A click takes an entry off: it moves to Available, and the page on screen stays",
        vm.MenuPart.MenuAvailable.Select(e => e.Title).SequenceEqual(["Clients and billing", "Notes"]) && vm.Selected.Under != Page.Billing && vm.MenuPart.IsMenuOpen && vm.MenuPart.HasMenuTakenOff
        && vm.Sidebar.IsOff(notes) && vm.Sidebar.IsOff(billingEntry));
    var settingsEntry = InMenu(vm[Page.Settings]);
    vm.MenuPart.PickFromMenuCommand.Execute(settingsEntry);
    Check("Settings always stays", !settingsEntry.ShowsMinus && !vm.Sidebar.IsOff(vm[Page.Settings]) && settingsEntry.EditTip == "This one always stays");
    Save("menu-edit");
    vm.MenuPart.DoneEditingMenuCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    // Studio is still on the menus under Business, so its heading stays.
    Check("Done goes back to the menu as it is used, and the menus no longer list what was taken off",
        vm.MenuPart.IsMenuOpen && vm.MenuPart.IsMenuBrowsing && vm.Sidebar.Items.Count == before - 2 && vm.MenuPart.MenuColumns.Any(c => c.Title == "Business") && !vm.Sidebar.Items.Contains(notes) && !vm.Sidebar.Items.Contains(billingEntry)
        && !vm.Sidebar.OnMenus().Contains(notes) && !vm.Sidebar.OnMenus().Contains(billingEntry));
    vm.MenuPart.CloseMenuCommand.Execute(null);
    Check("A page taken off is still there to open, by search or a link", vm.Modules.Contains(billingEntry));
    services.Settings.Appearance = was with { Menu = MenuKind.Dock, Places = Webignite.Core.Layout.MenuPlaces.Both, Dock = ["Overview", "Billing", "Contacts"] };
    Dispatcher.UIThread.RunJobs();
    Check("It is off the dock too", vm.MenuPart.Dock.Select(e => e.PageKey).SequenceEqual(["Overview", "Contacts"]));
    vm.MenuPart.ToggleMenuCommand.Execute(null);
    Check("And off the open menu, which offers to edit", vm.MenuPart.IsMenuOpen && vm.MenuPart.IsMenuBrowsing && vm.MenuPart.MenuColumns.SelectMany(c => c.Entries).All(e => e.Title is not ("Clients and billing" or "Notes")) && vm.MenuPart.MenuAvailable.Count == 0);
    vm.MenuPart.EditMenuCommand.Execute(null);
    vm.MenuPart.PickFromMenuCommand.Execute(InMenu(billingEntry));
    Dispatcher.UIThread.RunJobs();
    Check("Clicking it under Available puts it back where it was, on the dock as well",
        !vm.Sidebar.IsOff(billingEntry) && vm.MenuPart.Dock.Select(e => e.PageKey).SequenceEqual(["Overview", "Billing", "Contacts"]) && vm.MenuPart.MenuAvailable.Count == 1);
    // Dragging Notes out of Available onto Files puts it back just there.
    var files = vm[Page.Files];
    vm.MenuPart.MoveInMenu(InMenu(notes), InMenu(files), below: true);
    var entries = vm.Sidebar.OnMenus().ToList();
    Check("An entry dragged out of Available lands where it is dropped", !vm.Sidebar.IsOff(notes) && entries.IndexOf(notes) == entries.IndexOf(files) + 1 && !vm.MenuPart.HasMenuTakenOff);
    vm.MenuPart.PickFromMenuCommand.Execute(InMenu(notes));
    vm.MenuPart.PickFromMenuCommand.Execute(InMenu(calculator));
    vm.MenuPart.PutAllBackOnMenuCommand.Execute(null);
    Check("Put the usual ones back returns the page that was taken off and leaves the tool on its area's page",
        !vm.MenuPart.HasMenuTakenOff && !vm.Sidebar.IsOff(notes) && vm.MenuPart.MenuAvailable.Select(e => e.Title).SequenceEqual(["Calculator"]));
    vm.MenuPart.PickFromMenuCommand.Execute(InMenu(calculator));
    vm.MenuPart.CloseMenuCommand.Execute(null);
    Check("Closing the menu ends the editing", !vm.MenuPart.IsMenuOpen && !vm.MenuPart.IsMenuEditing);
    vm.Sidebar.ResetCommand.Execute(null);
    services.Settings.Appearance = was;
    Dispatcher.UIThread.RunJobs();
}
Open(Page.Crawler);
{
    var crawler = (CrawlerViewModel)vm[Page.Crawler].Main.Page;
    Check("The crawler waits for a website before it can start", !crawler.StartCommand.CanExecute(null));
    crawler.Address = "karoocoffee.co.za";
    Wait(crawler.StartCommand.ExecuteAsync(null), "The crawl finished");
    Check("With no internet the crawl says the site didn't answer, and is ready to go again",
        crawler.MessageIsProblem && crawler.Message.StartsWith("The site didn't answer", StringComparison.Ordinal) && !crawler.IsCrawling && crawler.StartCommand.CanExecute(null));
    // For a site built by JavaScript, with no browser to read it with and then with the stand-in.
    crawler.RunScripts = true;
    browserThere = false;
    Wait(crawler.StartCommand.ExecuteAsync(null), "The crawl was tried without a browser");
    Check("Without a browser a JavaScript crawl says what it needs and doesn't start",
        crawler.MessageIsProblem && crawler.Message.Contains("WebView2", StringComparison.Ordinal) && !crawler.IsCrawling && crawler.StartCommand.CanExecute(null));
    browserThere = true;
    Wait(crawler.StartCommand.ExecuteAsync(null), "The crawl with a browser finished");
    Check("A JavaScript crawl starts a browser for itself and shuts it down when it ends", standInReader is { Started: true, Disposed: true } && !crawler.IsCrawling);
    crawler.RunScripts = false;
    static Webignite.Core.Web.CrawledPage Found(string path, Webignite.Core.Web.PageFacts? facts = null, int status = 200, string? to = null, string? on = "/") => new()
    {
        Url = new Uri("https://karoocoffee.co.za" + path), Status = status, Facts = facts,
        RedirectedTo = to is null ? null : new Uri("https://karoocoffee.co.za" + to), FoundOn = on is null ? null : new Uri("https://karoocoffee.co.za" + on),
    };
    var good = new Webignite.Core.Web.PageFacts { Title = "Karoo Coffee Roasters", Description = "Fresh roasts and rusks, baked daily in Graaff-Reinet.", Headings = ["Karoo Coffee"], Images = ["/cup.jpg"] };
    var pages = new[]
    {
        Found("/", good, on: null),
        Found("/menu", good with { Title = "Menu, prices and opening hours for the Karoo Coffee Roasters café in Graaff-Reinet", Description = "" , ImagesWithoutAlt = ["/a.jpg", "/b.jpg", "/c.jpg"] }),
        Found("/about", good with { Title = "About us" }),
        Found("/specials-2024", status: 404, on: "/menu"),
        Found("/shop", status: 301, to: "/menu"),
        Found("/contact", good with { Title = "Karoo Coffee Roasters", Headings = [] }),
        Found("/thanks", good with { Title = "Thank you", NoIndex = true }),
    };
    var gone = new Webignite.Core.Web.CheckedLink(new Uri("https://karoocoffee.co.za/specials-2024"), 404, null);
    var dead = new Webignite.Core.Web.CheckedLink(new Uri("https://oldsupplier.example/"), 0, "there is no such server");
    var same = Webignite.Core.Web.SiteCrawl.SameTitles(pages);
    var rows = pages.Select(p =>
    {
        IReadOnlyList<Webignite.Core.Web.CheckedLink> broken = p.Url.AbsolutePath == "/menu" ? [gone, dead] : [];
        var problems = Webignite.Core.Web.SiteCrawl.Problems(p, broken).ToList();
        if (same.Contains(p.Url))
            problems.Add("Another page has the same title.");
        return new Webignite.Core.Web.CrawlRow(p, problems, broken);
    }).ToList();
    crawler.ShowResult(new Webignite.Services.CrawlResult(rows, false, false));
    Check("The crawl opens on the pages with something to fix, and counts them",
        crawler.ShowsToFix && crawler.Rows.Count == 6 && crawler.Summary == "7 pages, 6 with something to fix, 2 broken links.");
    Save("crawler");
    crawler.ShowOnlyCommand.Execute(CrawlFilter.BrokenLinks);
    Check("Broken links shows only the page that has them", crawler.Rows.Count == 1 && crawler.Rows[0].Path == "/menu");
    crawler.ShowOnlyCommand.Execute(CrawlFilter.All);
    Check("Every page shows them all, the good one included", crawler.Rows.Count == 7 && crawler.Rows[2].IsFine);
    Check("The spreadsheet has a line for each page under its headings", crawler.Csv.Split("\r\n").Length == 10 && crawler.CsvName.StartsWith("karoocoffee.co.za crawl ", StringComparison.Ordinal));
    crawler.ShowOnlyCommand.Execute(CrawlFilter.ToFix);
}
Open(Page.SiteCheck);
services.Settings.SpeedHistory = new Dictionary<string, IReadOnlyList<Webignite.Core.Web.SpeedRun>>
{
    ["karoocoffee.co.za"] = [new(DateOnly.FromDateTime(DateTime.Today.AddDays(-29)), 38, "7.9 s")],
};
vm.SiteCheck.Show("karoocoffee.co.za", Webignite.Core.Web.DomainReport.Build(new Webignite.Core.Web.DomainLookup
{
    Domain = "karoocoffee.co.za",
    Today = DateOnly.FromDateTime(DateTime.Today),
    Addresses = ["41.203.18.10"],
    NameServers = ["ns1.host-h.net", "ns2.dns-h.com"],
    MailServers = ["10 karoocoffee-co-za.mail.host-h.net"],
    Txt = ["v=spf1 include:spf.host-h.net ~all"],
    CertificateExpires = DateTimeOffset.Now.AddDays(9),
    CertificateIssuer = "Let's Encrypt",
    Dkim = new Dictionary<string, IReadOnlyList<string>> { ["default"] = ["v=DKIM1; k=rsa; p=MIIBIjANBg"], ["google"] = [] },
    RdapJson = $$"""{"events":[{"eventAction":"expiration","eventDate":"{{DateTime.Today.AddDays(200):yyyy-MM-dd}}T00:00:00Z"}],"entities":[{"roles":["registrar"],"vcardArray":["vcard",[["fn",{},"text","xneelo (Pty) Ltd"]]]}]}""",
}), "https://karoocoffee.co.za/", Webignite.Core.Web.SpeedReport.Parse("""
    {"lighthouseResult":{"categories":{"performance":{"score":0.47}},"audits":{
      "largest-contentful-paint":{"displayValue":"5.8 s","numericValue":5800},
      "first-contentful-paint":{"displayValue":"1.6 s","numericValue":1600},
      "total-blocking-time":{"displayValue":"280 ms","numericValue":280},
      "cumulative-layout-shift":{"displayValue":"0.04","numericValue":0.04},
      "speed-index":{"displayValue":"3.9 s","numericValue":3900},
      "modern-image-formats":{"title":"Serve images in modern formats","details":{"type":"opportunity","overallSavingsMs":2400}},
      "offscreen-images":{"title":"Defer offscreen images","details":{"type":"opportunity","overallSavingsMs":1100}},
      "render-blocking-resources":{"title":"Eliminate render-blocking resources","details":{"type":"opportunity","overallSavingsMs":620}}}}}
    """));
Save("site-check");
// Watched sites, with made-up visits.
{
    var now = DateTimeOffset.Now;
    var day = DateOnly.FromDateTime(DateTime.Today);
    var watch = services.Settings.Uptime with { Extra = ["webignite.co.za", "fynbosphysio.co.za", "karoocoffee.co.za"] };
    var sites = new Dictionary<string, Webignite.Core.Web.WatchedSite>();
    void Visit(string domain, params Webignite.Core.Web.UptimePing[] pings)
    {
        Webignite.Core.Web.WatchedSite? site = new() { Domain = domain, Days = [new(day.AddDays(-3), 96, 96), new(day.AddDays(-2), 96, 95), new(day.AddDays(-1), 96, 96)] };
        foreach (var ping in pings)
            site = Webignite.Core.Web.Uptime.Record(site, domain, ping, day).Site;
        sites[domain] = site!;
    }
    Visit("bosveldbuilders.co.za", new Webignite.Core.Web.UptimePing(now, true, 200, 380, now.AddDays(71)));
    Visit("webignite.co.za", new Webignite.Core.Web.UptimePing(now, true, 200, 290, now.AddDays(44)));
    Visit("fynbosphysio.co.za", new Webignite.Core.Web.UptimePing(now.AddMinutes(-30), false, 503, 900, now.AddDays(40), "The site answered with a server error (503)."),
        new(now.AddMinutes(-15), false, null, 20000, null, "The site took longer than 20 seconds to answer."));
    Visit("karoocoffee.co.za", new Webignite.Core.Web.UptimePing(now, true, 200, 6100, now.AddDays(9)));
    services.Settings.Uptime = watch with { Sites = sites };
    vm.SiteCheck.RefreshWatched();
    window.Height = 1500;
    Save("site-watch");
    window.Height = 860;
}

// Is a domain free? Its own small window now: a name tried with the usual endings.
{
    var domainsWindow = window.ShowTool(ToolKind.Domains, services);
    var domains = domainsWindow.Tools.Domains;
    domains.WantedName = "Karoo Coffee";
    foreach (var check in new Webignite.Core.Web.DomainCheck[]
    {
        new("karoocoffee.co.za", Webignite.Core.Web.DomainState.Taken, "Somebody has it: it has name servers. Its registry doesn't publish who or until when."),
        new("karoocoffee.com", Webignite.Core.Web.DomainState.Taken, "Registered through GoDaddy.com, LLC until 14 March 2027 (122 days left)."),
        new("karoocoffee.africa", Webignite.Core.Web.DomainState.Free, "The registry has no such name, so it can be registered."),
        new("karoocoffee.org.za", Webignite.Core.Web.DomainState.LooksFree, "DNS has never heard of it, so it is almost certainly free. The registrar confirms when you order."),
    })
        domains.FreeResults.Add(check);
    domains.FreeMessage = "2 of these are free.";
    domains.Refreshed();
    Dispatcher.UIThread.RunJobs();
    Check("A name is tried with .co.za first, then .com and the rest, in a window of its own",
        Webignite.Core.Web.DomainAvailability.Names("Karoo Coffee").Take(2).SequenceEqual(["karoocoffee.co.za", "karoocoffee.com"]) && domains.HasFreeResults
        && domainsWindow.Width < 700);
    SaveWindow(domainsWindow, "tools-domain-free");
    domainsWindow.Close();
}

// The speed test out of Google's shared allowance: the reason, and where to put a free key of your own.
{
    Open(Page.SiteCheck);
    vm.SiteCheck.SpeedTitle = "https://www.webignite.co.za/";
    vm.SiteCheck.SpeedMessage = "Google only allows a few tests without a key, shared between everyone, and they are used up. Add a free key of your own below and it will work every time.";
    vm.SiteCheck.SpeedMessageProblem = true;
    vm.SiteCheck.AsksForSpeedKey = true;
    Dispatcher.UIThread.RunJobs();
    Check("Out of Google's allowance, the speed test asks for a key and offers where to get one",
        vm.SiteCheck.AsksForSpeedKey && !vm.SiteCheck.HasSpeedKey && vm.SiteCheck.SpeedKeyLink == "Use my own Google key");
    Save("site-speed-key");
    vm.SiteCheck.SpeedKeyTyped = " AIzaExample ";
    vm.SiteCheck.AsksForSpeedKey = false;
    services.Settings.SpeedKey = vm.SiteCheck.SpeedKeyTyped;
    Check("A saved key is kept trimmed", services.Settings.SpeedKey == "AIzaExample");
    services.Settings.SpeedKey = "";
    vm.SiteCheck.SpeedTitle = vm.SiteCheck.SpeedMessage = "";
    vm.SiteCheck.SpeedMessageProblem = false;
}

// Mark-up: a made-up client home page with notes on it
{
    const int w = 1440, h = 900;
    using var site = new SkiaSharp.SKBitmap(w, h);
    using (var c = new SkiaSharp.SKCanvas(site))
    {
        c.Clear(new SkiaSharp.SKColor(250, 247, 242));
        using var dark = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(60, 40, 30) };
        using var orange = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(200, 110, 50) };
        using var grey = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(205, 198, 190) };
        c.DrawRect(0, 0, w, 90, dark);
        using var font = new SkiaSharp.SKFont(SkiaSharp.SKTypeface.Default, 30);
        using var big = new SkiaSharp.SKFont(SkiaSharp.SKTypeface.Default, 64);
        using var white = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.White };
        c.DrawText("Kendal Coffee Roasters", 40, 56, font, white);
        foreach (var (label, x) in new[] { ("Menu", 900), ("Shop", 1020), ("Visit", 1140), ("Contact", 1260) })
            c.DrawText(label, x, 56, font, white);
        c.DrawText("Small-batch coffee", 80, 260, big, dark);
        c.DrawText("from the Kendal", 80, 340, big, dark);
        c.DrawRoundRect(80, 400, 260, 70, 12, 12, orange);
        c.DrawText("Shop now", 140, 446, font, white);
        c.DrawRect(760, 160, 600, 420, grey);
        for (var i = 0; i < 3; i++)
            c.DrawRect(80 + i * 440, 640, 400, 220, grey);
    }
    using var encoded = SkiaSharp.SKImage.FromBitmap(site).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
    using var siteStream = new MemoryStream(encoded.ToArray());
    Open(Page.Markup);
    vm.Markup.Show(new Avalonia.Media.Imaging.Bitmap(siteStream));
    var R = Webignite.Core.Tools.MarkColour.Red;
    vm.Markup.Add(new Webignite.Core.Tools.Mark(Webignite.Core.Tools.MarkKind.Box, R, [new(60, 220), new(720, 360)]));
    vm.Markup.Add(new Webignite.Core.Tools.Mark(Webignite.Core.Tools.MarkKind.Pin, R, [new(730, 215)]));
    vm.Markup.Add(new Webignite.Core.Tools.Mark(Webignite.Core.Tools.MarkKind.Arrow, R, [new(560, 520), new(360, 445)]));
    vm.Markup.Add(new Webignite.Core.Tools.Mark(Webignite.Core.Tools.MarkKind.Pin, R, [new(580, 530)]));
    vm.Markup.Add(new Webignite.Core.Tools.Mark(Webignite.Core.Tools.MarkKind.Highlight, Webignite.Core.Tools.MarkColour.Yellow, [new(880, 20), new(1400, 75)]));
    vm.Markup.Add(new Webignite.Core.Tools.Mark(Webignite.Core.Tools.MarkKind.Pin, Webignite.Core.Tools.MarkColour.Blue, [new(860, 50)]));
    vm.Markup.Pins[0].Comment = "Make the heading one line on phones";
    vm.Markup.Pins[1].Comment = "Button should go to the shop, not the menu";
    vm.Markup.Pins[2].Comment = "Add WhatsApp to the top menu";
    vm.Markup.LoadClients();
    vm.Markup.Client = vm.Markup.Clients.FirstOrDefault();
    vm.Markup.Page = "the home page";
    Save("markup");
    {
        // The picture sits at the top beside the tools, with no gap above it; any colour can be picked from the wheel,
        // and it joins the recent ones.
        var markupView = window.GetVisualDescendants().OfType<MarkupView>().First();
        var pictureCard = markupView.GetVisualDescendants().OfType<Webignite.Desktop.Controls.MarkupCanvas>().First().FindAncestorOfType<Avalonia.Controls.Border>()!;
        var drawCard = markupView.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().First(t => t.Text == "DRAW").FindAncestorOfType<Avalonia.Controls.Border>()!;
        Check("Mark-up's picture starts level with the tools beside it",
            Math.Abs(pictureCard.TranslatePoint(default, markupView)!.Value.Y - drawCard.TranslatePoint(default, markupView)!.Value.Y) < 2);
        Check("Mark-up starts with the three pens as recent colours", vm.Markup.Recent.Count == 3 && vm.Markup.Recent[0].IsOn);
        var teal = new Webignite.Core.Tools.Rgb(0x2A, 0x9D, 0x8F);
        vm.Markup.UsePen(teal);
        Check("A colour from the picker goes first among the recent ones and is the pen", vm.Markup.Pen == teal && vm.Markup.Recent[0].Colour == teal && vm.Markup.Recent[0].IsOn);
        Check("A hex code works too", vm.Markup.UseHex("#7048E8") && vm.Markup.Pen.Hex == "#7048E8" && !vm.Markup.UseHex("not a colour"));
        var pickerButton = markupView.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.Name == "PickerButton");
        Check("Mark-up's button for any colour is a tiny colour wheel drawn with gradients", pickerButton.Content is ColourSwatch { Rainbow: true });
        // The pen's picker beside Mark-up, as it opens from that button (pop-ups aren't drawn in these pictures).
        void ShootPenPicker(string name) => SaveBeside(pickerButton, MarkupView.PenPicker(vm.Markup), name);
        ShootPenPicker("markup-colour-picker");
        {
            var penPicker = MarkupView.PenPicker(vm.Markup);
            var host = new Avalonia.Controls.Window { Width = 320, Height = 480, Content = penPicker };
            host.Show();
            Dispatcher.UIThread.RunJobs();
            penPicker.CodeBox.Text = "1C7ED6";
            penPicker.TakeCode();
            Check("A code typed in the pen's picker is the pen, and joins the recent colours", vm.Markup.Pen.Hex == "#1C7ED6" && vm.Markup.Recent[0].Colour.Hex == "#1C7ED6");
            Check("The pen's picker has no transparency, as a pen is solid, and offers Pastel and the recent colours",
                !penPicker.AlphaBar.IsVisible && !penPicker.OpacityBox.IsVisible && penPicker.ShowPastel && penPicker.Recent is { Count: > 0 });
            penPicker.Pastel = true;
            Check("Pastel is kept for next time, and softens the pen", services.Settings.MarkupPastel
                && Webignite.Core.Tools.ColourCodes.ToHsv(Webignite.Core.Tools.Rgba.From(vm.Markup.Pen)).S <= Webignite.Core.Tools.ColourCodes.PastelMostStrength + 0.01);
            host.Content = null;
            host.Close();
        }
        ShootPenPicker("markup-colour-picker-pastel");
        services.Settings.MarkupPastel = false;
        services.Settings.MarkupColours = [.. Webignite.Core.Tools.MarkColour.Starting];
        vm.Markup.UsePen(Webignite.Core.Tools.MarkColour.Red);
        Dispatcher.UIThread.RunJobs();
    }

    // The colour picker on its own, after Semi.Avalonia's SimpleColorPicker, with the pill that opens it in a form,
    // in the light look and each dark one, and in Airy.
    {
        void ShootPicker(string name)
        {
            var teal = Avalonia.Media.Color.FromRgb(0x39, 0xC4, 0xBB);
            var shown = new SimpleColourPicker { Colour = teal };
            var pill = new ColourButton { Colour = teal };
            var small = new ColourButton { Colour = teal, ShowText = false };
            var solid = new SimpleColourPicker { Colour = Avalonia.Media.Color.FromRgb(0xE8, 0x59, 0x0C), ShowAlpha = false, ShowPastel = true, Format = Webignite.Core.Tools.ColourFormat.Rgb,
                Recent = [Avalonia.Media.Color.FromRgb(0xE0, 0x31, 0x31), Avalonia.Media.Color.FromRgb(0xFC, 0xC4, 0x19), Avalonia.Media.Color.FromRgb(0x19, 0x71, 0xC2), Avalonia.Media.Color.FromRgb(0xE8, 0x59, 0x0C)] };
            var shot = new Avalonia.Controls.Window
            {
                Width = 640, SizeToContent = Avalonia.Controls.SizeToContent.Height,
                Content = new Avalonia.Controls.Border
                {
                    Padding = new Thickness(20),
                    Child = new Avalonia.Controls.StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 40,
                        Children =
                        {
                            new Avalonia.Controls.StackPanel { Spacing = 14, Children = { shown, new Avalonia.Controls.StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { small, pill } } } },
                            solid,
                        },
                    },
                },
            };
            shot.Show();
            SaveWindow(shot, name);
            shot.Content = null;
            shot.Close();
        }
        var was = services.Settings.Appearance;
        ShootPicker("colour-picker-light");
        foreach (var look in new[] { DarkPalette.Webignite, DarkPalette.Midnight, DarkPalette.Dusk })
        {
            services.Settings.Appearance = was with { Theme = Theme.Dark, DarkPalette = look };
            Dispatcher.UIThread.RunJobs();
            ShootPicker($"colour-picker-dark-{look.ToString().ToLowerInvariant()}");
        }
        services.Settings.Appearance = was with { Style = LookStyle.Airy };
        Dispatcher.UIThread.RunJobs();
        ShootPicker("look-airy-colour-picker");
        services.Settings.Appearance = was;
        Dispatcher.UIThread.RunJobs();
    }
    File.WriteAllBytes(Path.Combine(output, "markup-export.png"), vm.Markup.Png()!);
    Console.WriteLine(Webignite.Core.Tools.Markup.Mail("Kendal Coffee Roasters", "Thandi", "the home page", vm.Markup.Marks, "Webignite").Body);

    // Screenshots: the screen frozen under a picker, an area dragged or a window clicked, then text and blur in Mark-up.
    var frozen = window.CaptureRenderedFrame()!;
    var screenArea = new PixelRect(0, 0, frozen.PixelSize.Width, frozen.PixelSize.Height);
    Webignite.Core.Tools.ScreenGrab.Area[] openWindows = [new(232, 0, 600, 400)];
    var picker = new ScreenGrabWindow(frozen, screenArea, 1, openWindows);
    picker.Show();
    picker.Canvas.Press(new Point(300, 150));
    picker.Canvas.Hover(new Point(900, 600));
    Dispatcher.UIThread.RunJobs();
    using (var pickFrame = picker.CaptureRenderedFrame())
    using (var pickFile = File.Create(Path.Combine(output, "screenshot-picking.png")))
        pickFrame?.Save(pickFile, new PngBitmapEncoderOptions());
    picker.Canvas.Release(new Point(900, 600));
    Check("Dragging over the frozen screen picks that area", picker.Picked.IsCompletedSuccessfully && picker.Picked.Result == new Webignite.Core.Tools.ScreenGrab.Area(300, 150, 600, 450));
    var clicker = new ScreenGrabWindow(frozen, screenArea, 1, openWindows);
    clicker.Show();
    clicker.Canvas.Press(new Point(400, 200));
    clicker.Canvas.Release(new Point(401, 201));
    Check("A click takes the whole window under it", clicker.Picked.IsCompletedSuccessfully && clicker.Picked.Result == openWindows[0]);
    var stopper = new ScreenGrabWindow(frozen, screenArea, 1, openWindows);
    stopper.Show();
    stopper.Canvas.Stop();
    Check("Esc stops without a screenshot", stopper.Picked.IsCompletedSuccessfully && stopper.Picked.Result is null);

    // The eyedropper over the same frozen screen: the loupe follows the pointer and a click keeps the colour.
    var dropper = new ColourPickWindow(frozen, screenArea, 1);
    dropper.Show();
    dropper.Canvas.Hover(new Point(370, 668));
    Dispatcher.UIThread.RunJobs();
    using (var dropFrame = dropper.CaptureRenderedFrame())
    using (var dropFile = File.Create(Path.Combine(output, "colour-picking.png")))
        dropFrame?.Save(dropFile, new PngBitmapEncoderOptions());
    var under = dropper.Canvas.Under;
    dropper.Canvas.Pick(new Point(370, 668));
    Check("A click keeps the colour under the pointer", under is not null && dropper.Picked.IsCompletedSuccessfully && dropper.Picked.Result == under);
    var dropStop = new ColourPickWindow(frozen, screenArea, 1);
    dropStop.Show();
    dropStop.Canvas.Stop();
    Check("Esc stops the colour picker without a colour", dropStop.Picked.IsCompletedSuccessfully && dropStop.Picked.Result is null);

    // The ruler over the same frozen screen: pointing measures the stretch under the pointer, dragging a box.
    var ruler = new RulerWindow(frozen, screenArea, 1);
    ruler.Show();
    ruler.Canvas.Hover(new Point(370, 668));
    Dispatcher.UIThread.RunJobs();
    Check("Pointing measures across and down from the pointer", ruler.Canvas.Now is { Width: > 0, Height: > 0 });
    using (var rulerFrame = ruler.CaptureRenderedFrame())
    using (var rulerFile = File.Create(Path.Combine(output, "ruler-pointing.png")))
        rulerFrame?.Save(rulerFile, new PngBitmapEncoderOptions());
    ruler.Canvas.Press(new Point(100, 100));
    ruler.Canvas.Hover(new Point(300, 220));
    Dispatcher.UIThread.RunJobs();
    Check("Dragging measures the box dragged", ruler.Canvas.Now == new Webignite.Core.Tools.Measured(201, 121));
    using (var rulerFrame = ruler.CaptureRenderedFrame())
    using (var rulerFile = File.Create(Path.Combine(output, "ruler-box.png")))
        rulerFrame?.Save(rulerFile, new PngBitmapEncoderOptions());
    ruler.Canvas.Release(new Point(300, 220));
    Check("Letting go keeps the size", ruler.Kept.IsCompletedSuccessfully && ruler.Kept.Result == new Webignite.Core.Tools.Measured(201, 121));
    // Width only, then point to point: two clicks, kept straight across in Width mode.
    var rulerWidth = new RulerWindow(frozen, screenArea, 1);
    rulerWidth.Show();
    rulerWidth.Canvas.Use(Webignite.Core.Tools.RulerMode.Width);
    rulerWidth.Canvas.Hover(new Point(370, 668));
    Dispatcher.UIThread.RunJobs();
    Check("Width only measures across and nothing down", rulerWidth.Canvas.Now is { Width: > 0, Height: 0 });
    using (var rulerFrame = rulerWidth.CaptureRenderedFrame())
    using (var rulerFile = File.Create(Path.Combine(output, "ruler-width.png")))
        rulerFrame?.Save(rulerFile, new PngBitmapEncoderOptions());
    rulerWidth.Canvas.UsePoints(true);
    rulerWidth.Canvas.Press(new Point(120, 300));
    rulerWidth.Canvas.Release(new Point(120, 300));
    rulerWidth.Canvas.Hover(new Point(420, 340));
    Dispatcher.UIThread.RunJobs();
    Check("Point to point in Width mode measures only across, whatever the heights of the two points",
        rulerWidth.Canvas.HasFirstPoint && rulerWidth.Canvas.Now == new Webignite.Core.Tools.Measured(301, 0));
    using (var rulerFrame = rulerWidth.CaptureRenderedFrame())
    using (var rulerFile = File.Create(Path.Combine(output, "ruler-points.png")))
        rulerFrame?.Save(rulerFile, new PngBitmapEncoderOptions());
    rulerWidth.Canvas.Press(new Point(420, 340));
    rulerWidth.Canvas.Release(new Point(420, 340));
    Check("The second point keeps the width", rulerWidth.Kept.IsCompletedSuccessfully && rulerWidth.Kept.Result == new Webignite.Core.Tools.Measured(301, 0));
    // Straight line with both ways allowed: a hand that drifts 6 pixels down still measures dead level.
    var rulerStraight = new RulerWindow(frozen, screenArea, 1);
    rulerStraight.Show();
    rulerStraight.Canvas.Use(Webignite.Core.Tools.RulerLine.Straight);
    rulerStraight.Canvas.Press(new Point(120, 300));
    rulerStraight.Canvas.Release(new Point(120, 300));
    rulerStraight.Canvas.Hover(new Point(420, 306));
    Dispatcher.UIThread.RunJobs();
    Check("A straight line stays level when the pointer drifts", rulerStraight.Canvas.Now == new Webignite.Core.Tools.Measured(301, 0));
    using (var rulerFrame = rulerStraight.CaptureRenderedFrame())
    using (var rulerFile = File.Create(Path.Combine(output, "ruler-straight.png")))
        rulerFrame?.Save(rulerFile, new PngBitmapEncoderOptions());
    rulerStraight.Canvas.Stop();
    // Diagonal, picked from the bar at the top as a click would.
    var rulerDiagonal = new RulerWindow(frozen, screenArea, 1);
    rulerDiagonal.Show();
    Dispatcher.UIThread.RunJobs();
    var barHit = Enumerable.Range(0, 400).Select(i => new Point(screenArea.Width / 2.0 - 200 + i * 2, 30))
        .FirstOrDefault(p => { rulerDiagonal.Canvas.ClickBar(p); return rulerDiagonal.Canvas.Line == Webignite.Core.Tools.RulerLine.Diagonal; });
    Check("The bar at the top picks a diagonal line", rulerDiagonal.Canvas.Line == Webignite.Core.Tools.RulerLine.Diagonal);
    rulerDiagonal.Canvas.Press(new Point(120, 300));
    rulerDiagonal.Canvas.Release(new Point(120, 300));
    rulerDiagonal.Canvas.Hover(new Point(150, 340));
    Dispatcher.UIThread.RunJobs();
    Check("A diagonal line measures its own length", rulerDiagonal.Canvas.Now?.Diagonal == 51);
    using (var rulerFrame = rulerDiagonal.CaptureRenderedFrame())
    using (var rulerFile = File.Create(Path.Combine(output, "ruler-diagonal.png")))
        rulerFrame?.Save(rulerFile, new PngBitmapEncoderOptions());
    rulerDiagonal.Canvas.Stop();
    var rulerStop = new RulerWindow(frozen, screenArea, 1);
    rulerStop.Show();
    rulerStop.Canvas.Stop();
    Check("Esc stops the ruler without a size", rulerStop.Kept.IsCompletedSuccessfully && rulerStop.Kept.Result is null);

    var grabbed = ScreenGrabWindow.Crop(frozen, picker.Picked.Result!.Value);
    frozen.Dispose();
    vm.Markup.Show(grabbed);
    Check("The picked area opens in Mark-up at its own size", vm.Markup.ImageSize == "600 × 450");
    vm.Markup.Add(new Webignite.Core.Tools.Mark(Webignite.Core.Tools.MarkKind.Blur, R, [new(20, 20), new(200, 120)]));
    vm.Markup.AddText(new Webignite.Core.Tools.MarkPoint(240, 40), "Password hidden");
    vm.Markup.Add(new Webignite.Core.Tools.Mark(Webignite.Core.Tools.MarkKind.Arrow, R, [new(380, 80), new(210, 70)]));
    Check("Text and blur are kept as marks", vm.Markup.Marks.Select(m => m.Kind).SequenceEqual([Webignite.Core.Tools.MarkKind.Blur, Webignite.Core.Tools.MarkKind.Text, Webignite.Core.Tools.MarkKind.Arrow]));
    Save("markup-screenshot");
    using (var saved = new Bitmap(new MemoryStream(vm.Markup.Png()!)))
    {
        var pixels = new byte[saved.PixelSize.Width * saved.PixelSize.Height * 4];
        var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            saved.CopyPixels(new PixelRect(saved.PixelSize), pin.AddrOfPinnedObject(), pixels.Length, saved.PixelSize.Width * 4);
        }
        finally
        {
            pin.Free();
        }
        int At(int x, int y) => BitConverter.ToInt32(pixels, (y * saved.PixelSize.Width + x) * 4);
        Check("A blur turns what's under it into squares in the saved picture", At(21, 21) == At(27, 27) && At(21, 21) == At(21, 27));
    }
    vm.Markup.Client = vm.Markup.Clients.First(c => c.Name == "Bramley Builders");
    vm.Markup.SaveToFolderCommand.Execute(null);
    Check("Save puts it in the client's folder", vm.Markup.SavedPath is { } shotPath && Path.GetDirectoryName(shotPath) == Path.Combine(projects, "Bramley Builders") && File.Exists(shotPath));
    vm.Markup.AddToTodoCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var markupTask = window.NewTaskBox?.Part;
    Check("Make a task opens New task for the client, with where the picture is in its notes",
        markupTask is { } shown && shown.Notes.Contains(vm.Markup.SavedPath!, StringComparison.Ordinal) && shown.From == "From a marked-up picture");
    markupTask?.SaveCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Adding it saves it where New task said, and closes the box", markupTask?.Saved is { } markupSaved && window.NewTaskBox is null
        && (markupSaved.InProject ? services.Projects.GetTask(markupSaved.Id) is not null : store.ListTasks().Any(t => t.Id == markupSaved.Id && t.Customer == "Bramley Builders")));

    var shortcutSettings = (SettingsViewModel)vm[Page.Settings].Main.Page;
    shortcutSettings.SetShortcut(Webignite.Core.Tools.GlobalShortcut.Screenshot, "Shift+S");
    Check("A shortcut that would fire while typing is refused", shortcutSettings.ShortcutProblem && services.Settings.Screenshots.Shortcut == "Ctrl+Alt+S");
    shortcutSettings.SetShortcut(Webignite.Core.Tools.GlobalShortcut.Screenshot, "Ctrl+Alt+P");
    Check("Another shortcut is kept", services.Settings.Screenshots.Shortcut == "Ctrl+Alt+P" && !shortcutSettings.ShortcutProblem);
    shortcutSettings.Open("screenshots");
    Open(Page.Settings);
    Save("settings-screenshots");
    shortcutSettings.ShortcutBackCommand.Execute(Webignite.Core.Tools.GlobalShortcut.Screenshot);
    shortcutSettings.SetShortcut(Webignite.Core.Tools.GlobalShortcut.Recording, "Ctrl+Alt+S");
    Check("The recording shortcut can't be the screenshot one", shortcutSettings.ShortcutProblem && services.Settings.Screenshots.RecordShortcut == "Ctrl+Alt+R");
    Open(Page.Markup);

    // Screen recording: the bar while recording, then the recording in Mark-up to trim and save. The video
    // itself is Windows' Media Foundation (tested on the Windows build); here a stand-in gives frames.
    var bar = new RecordingBar(() => TimeSpan.FromSeconds(73), () => { }, sound: true);
    bar.Show();
    Dispatcher.UIThread.RunJobs();
    Check("The bar shows how long it has been recording", Until(() => bar.TimeText == "1:13"));
    using (var barFrame = bar.CaptureRenderedFrame())
    using (var barFile = File.Create(Path.Combine(output, "recording-bar.png")))
        barFrame?.Save(barFile, new PngBitmapEncoderOptions());
    bar.Close();

    var video = Path.Combine(data, "recording.mp4");
    File.WriteAllBytes(video, new byte[2_400_000]);
    var standIn = new StandInVideo(site);
    Check("The client picked in Mark-up stays picked after going to another page", vm.Markup.Client?.Name == "Bramley Builders");
    vm.Markup.ShowRecording(video, TimeSpan.FromSeconds(42), standIn, null);
    var take = vm.Markup.Recording!;
    take.Start = 3.2;
    take.End = 30;
    Check("Moving a handle shows the frame there", Until(() => take.Frame is not null && take.FrameText == "0:30"));
    Check("The part kept is spelled out", take.KeptText == "Keeping 0:03 to 0:30, 0:26 of 0:42");
    Save("markup-recording");
    Wait(take.SaveCommand.ExecuteAsync(null), "Saving the recording");
    Check("Saving cuts it and puts it in the client's folder",
        take.SavedPath is { } savedVideo && Path.GetDirectoryName(savedVideo) == Path.Combine(projects, "Bramley Builders")
        && standIn.Trimmed == (TimeSpan.FromSeconds(3.2), TimeSpan.FromSeconds(30)));
    take.CloseCommand.Execute(null);
    Check("Done throws the temporary recording away", vm.Markup.Recording is null && !File.Exists(video));
}

// Notes: notebooks and folders, a note with headings, a checklist, a table and a link, search, the client's
// page, the quick note, and nothing typed lost on closing.
{
    var notes = services.Notes;
    var mine = notes.Notebooks()[0];
    notes.AddFolder(mine.Id, "Meetings");
    notes.AddFolder(mine.Id, "Ideas");
    var personal = notes.AddNotebook();
    notes.RenameNotebook(personal.Id, "Personal");
    Webignite.Core.Writing.RichDocument Writing(string html) => Webignite.Core.Writing.RichHtml.Read(html);
    var kickoff = notes.New(mine.Id, "Meetings", clientId: "c1");
    notes.Save(kickoff.Id, "Bramley Builders website kick-off", Writing(
        "<h2>What Peter wants</h2><ul><li>A gallery of finished houses, by area</li><li>A quote request form that asks for the plot size</li>"
        + "<li>Their xneelo hosting kept as it is</li></ul><h2>Next steps</h2>"
        + "<ul data-check><li data-checked>Send the sitemap</li><li data-checked>Ask for the logo files</li><li>Get photos of finished projects</li><li>Quote for phase two</li></ul>"
        + "<h3>Pages</h3><table><tr><th>Page</th><th>Who writes it</th></tr><tr><td>Home</td><td>Webignite</td></tr><tr><td>Gallery</td><td>Peter sends photos</td></tr></table>"
        + "<p>Their current site: <a href=\"https://bramleybuilders.co.uk\">bramleybuilders.co.uk</a></p>"));
    var plan = notes.New(mine.Id);
    notes.Save(plan.Id, "This week", Writing("<ul data-check><li data-checked>Invoices out</li><li>Fairfield booking page on phones</li><li>Back up the laptop</li></ul>"));
    notes.Change(plan.Id, n => n with { Pinned = true });
    var portfolio = notes.New(mine.Id, "Ideas");
    notes.Save(portfolio.Id, "Portfolio page ideas", Writing("<p>Show before and after for each site, with the speed score next to it. Invoice clients for the photos?</p>"));
    var braai = notes.New(personal.Id);
    notes.Save(braai.Id, "Braai on Saturday", Writing("<ul data-check><li>Boerewors</li><li>Charcoal</li><li>Ice</li></ul>"));

    Open(Page.Notes);
    var page = vm.Notes;
    Check("Notes opens on the first notebook with its notes, pinned first", page.Place?.Title == "My notes" && page.Rows.Count == 3 && page.Rows[0].Name == "This week");
    page.OpenNote(kickoff.Id);
    Check("A note opens with its title, checklist and table", page.Title == "Bramley Builders website kick-off"
        && page.Document!.Blocks.OfType<Webignite.Core.Writing.TextBlock>().Count(b => b.List == Webignite.Core.Writing.ListKind.Check) == 4
        && page.Document.Blocks.OfType<Webignite.Core.Writing.TableBlock>().Any());
    Check("The list says how much of a checklist is done", page.Rows.Any(r => r.Note.Id == kickoff.Id && r.Detail.Contains("2 of 4 done", StringComparison.Ordinal)));
    Check("A note about a client says who", page.OpenClient?.Name == "Bramley Builders");
    Save("notes");

    page.Query = "invoice";
    Check("Search finds words in titles and in the writing", page.Rows.Select(r => r.Note.Id).ToHashSet().SetEquals([plan.Id, portfolio.Id]));
    Save("notes-search");
    page.Query = "";

    // Typing is saved: on switching notes, and when the app closes.
    page.OpenNote(portfolio.Id);
    page.Title = "Portfolio page";
    page.Document!.Blocks.Add(new Webignite.Core.Writing.TextBlock("Ask Lucy for a quote we can show."));
    page.Revision++;
    Check("Something typed holds the page open", page.HoldsWork);
    page.OpenNote(plan.Id);
    Check("Opening another note saves the one before", notes.Get(portfolio.Id)!.Title == "Portfolio page" && notes.Get(portfolio.Id)!.Text.Contains("Lucy", StringComparison.Ordinal));
    page.Title = "This week, typed before closing";
    Check("Closing the app saves the open note", vm.PrepareToCloseAsync().GetAwaiter().GetResult() is null && notes.Get(plan.Id)!.Title == "This week, typed before closing");

    // The undo note would stay in every picture after this one, as the snapshot clock stands still.
    var showNote = services.ShowNote;
    services.ShowNote = null;
    page.DeleteOpenCommand.Execute(null);
    services.ShowNote = showNote;
    Check("A deleted note waits in Deleted", notes.Get(plan.Id)!.Deleted is not null && page.Rows.All(r => r.Note.Id != plan.Id));
    page.PickPlace(page.Places.First(p => p.Kind == Webignite.Core.Notes.NotePlace.Deleted));
    page.OpenNote(plan.Id);
    Check("It can be read there but not changed", page.OpenIsDeleted && !page.CanEdit);
    page.RestoreOpenCommand.Execute(null);
    Check("Put it back and it's in its notebook again", notes.Get(plan.Id)!.Deleted is null && page.Place?.Kind == Webignite.Core.Notes.NotePlace.Notebook);

    // On the client's page.
    Open(Page.Clients);
    vm.Clients.OpenCommand.Execute(vm.Clients.Rows.First(r => r.Client.Name == "Bramley Builders"));
    Check("Notes about a client show on their page", vm.Clients.Detail!.NoteLinks.Any(l => l.Name == "Bramley Builders website kick-off"));
    Dispatcher.UIThread.RunJobs();
    OpenSection("files");
    if (window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.FoldSection>().FirstOrDefault(f => f.Key == "files") is { } filesRow)
        Avalonia.Controls.ControlExtensions.BringIntoView(filesRow);
    Dispatcher.UIThread.RunJobs();
    Save("client-notes");
    vm.Clients.Detail.NoteLinks.First().OpenCommand.Execute(null);
    Check("Clicking one opens it in Notes", vm.Current.Key == Page.Notes && vm.Notes.Open?.Id == kickoff.Id);

    // Site logins on the client's page: several under one client, passwords hidden until shown, bad addresses caught.
    Open(Page.Clients);
    vm.Clients.OpenCommand.Execute(vm.Clients.Rows.First(r => r.Client.Name == "Bramley Builders"));
    var withLogins = vm.Clients.Detail!;
    withLogins.AddLoginCommand.Execute(null);
    (withLogins.LoginSite, withLogins.LoginAddress, withLogins.LoginUser, withLogins.LoginPassword) = ("WordPress admin", "bramleybuilders.co.uk/wp-admin", "peter", "Bramley#2026!");
    withLogins.SaveLoginCommand.Execute(null);
    withLogins.AddLoginCommand.Execute(null);
    (withLogins.LoginSite, withLogins.LoginAddress, withLogins.LoginUser, withLogins.LoginPassword, withLogins.LoginNotes) = ("Afrihost cPanel", "cp.afrihost.com", "bramley", "kT7#pW2q", "2FA code goes to Peter's phone");
    withLogins.SaveLoginCommand.Execute(null);
    Check("Several logins sit under one client, A to Z", withLogins.Logins.Select(l => l.Site).SequenceEqual(["Afrihost cPanel", "WordPress admin"])
        && services.Clients.Logins(services.Clients.Find("Bramley Builders")!.Id).Count == 2);
    Check("Passwords show as dots until Show is clicked", withLogins.Logins.All(l => l.PasswordText == Webignite.Core.Clients.SiteLogins.Hidden));
    withLogins.Logins[1].RevealCommand.Execute(null);
    Check("Show reveals that one password only", withLogins.Logins[1].PasswordText == "Bramley#2026!" && withLogins.Logins[0].PasswordText == Webignite.Core.Clients.SiteLogins.Hidden);
    withLogins.AddLoginCommand.Execute(null);
    (withLogins.LoginSite, withLogins.LoginAddress, withLogins.LoginUser) = ("Domain at domains.co.za", "javascript:alert(1)", "peter@bramleybuilders.co.uk");
    withLogins.SaveLoginCommand.Execute(null);
    Check("A login address that isn't a web address is caught before saving", withLogins.HasLoginProblems && withLogins.Logins.Count == 2);
    withLogins.LoginAddress = "domains.co.za/login";
    Check("Fixing the address clears the problem", !withLogins.HasLoginProblems);
    withLogins.MakeLoginPasswordCommand.Execute(null);
    Check("Make one fills in a strong password", withLogins.LoginPassword.Length == 20);
    Dispatcher.UIThread.RunJobs();
    OpenSection("logins");
    if (window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.FoldSection>().FirstOrDefault(f => f.Key == "logins") is { } loginsRow)
        Avalonia.Controls.ControlExtensions.BringIntoView(loginsRow);
    Dispatcher.UIThread.RunJobs();
    Save("client-logins");
    withLogins.CancelLoginCommand.Execute(null);
    Check("Cancel leaves the saved logins as they were and forgets the typed password", withLogins.Logins.Count == 2 && withLogins.LoginPassword.Length == 0);

    // Contacts: the people already on client pages become contacts once, linked both ways with their clients.
    Open(Page.Contacts);
    var people = (ContactsViewModel)vm[Page.Contacts].Main.Page;
    Check("People already on client pages become contacts", people.Rows.Any(r => r.Name == "Peter Walsh" && r.Client?.Name == "Bramley Builders"));
    var bramleyId = services.Clients.Find("Bramley Builders")!.Id;
    people.New(bramleyId);
    people.EditName = "Marlene Botha";
    people.EditRole = "Accounts";
    people.Emails[0].Value = "accounts@bramleybuilders.co.uk";
    people.EditGroups = "Hosting clients";
    people.SaveCommand.Execute(null);
    Check("A new person is saved with their client and group", services.Contacts.ForClient(bramleyId).Any(p => p.Name == "Marlene Botha" && p.Groups.SequenceEqual(["Hosting clients"])));
    Dispatcher.UIThread.RunJobs();
    Check("Someone saved without a number shows only the link to add one", people.Phones.Count == 0 && people.AddPhoneText == "+ Add a number");
    Save("contacts");
    people.SaveCommand.Execute(null);
    Check("Saving again keeps their client, after the list of clients was read again", people.EditClient?.Value?.Id == bramleyId
        && services.Contacts.ForClient(bramleyId).Any(p => p.Name == "Marlene Botha"));
    people.PickGroup("Hosting clients");
    Check("Picking a group shows only its people", people.Rows.Count == 1 && people.Rows[0].Name == "Marlene Botha");
    people.PickGroup(ContactsViewModel.AllGroups);
    var marlene = services.Contacts.ForClient(bramleyId).First(p => p.Name == "Marlene Botha");
    var peter = services.Contacts.ForClient(bramleyId).First(p => p.Name == "Peter Walsh");
    people.OpenPerson(peter.Id);
    if (people.Phones.Count == 0)
        people.AddPhoneCommand.Execute(null);
    people.Phones[0].Value = "083 444 5555";
    people.SaveCommand.Execute(null);
    Check("The contact person's new number shows on the client", services.Clients.Get(bramleyId)!.Phone == "083 444 5555");
    {
        // Peter only looked at while Claude adds him to a group: leaving him doesn't put the old copy back.
        var connector = new Webignite.Services.AssistantBusiness(services.Store);
        connector.UpdateContact(peter.Id, groups: ["Builders"]);
        vm.Jobs.LookForAssistants();
        Dispatcher.UIThread.RunJobs();
        people.Keep();
        Check("A person only looked at keeps Claude's change when you move on", services.Contacts.Get(peter.Id)!.Groups.SequenceEqual(["Builders"]));
    }
    people.CloseCommand.Execute(null);

    Open(Page.Clients);
    vm.Clients.OpenCommand.Execute(vm.Clients.Rows.First(r => r.Client.Name == "Bramley Builders"));
    var withPeople = vm.Clients.Detail!;
    withPeople.People.First(p => p.Person.Id == marlene.Id).ToggleInvoicesCommand.Execute(null);
    Check("Invoices can go to several people at a client", withPeople.MailKinds.First(k => k.Kind == Webignite.Core.Clients.MailFor.Invoices).Getting.Any(g => g.Person.Id == marlene.Id));
    foreach (var other in withPeople.People.Where(p => p.Person.Id != marlene.Id && p.GetsInvoices).ToList())
        other.ToggleInvoicesCommand.Execute(null);
    Check("Sending invoices to someone puts their address first on the client", services.Clients.Get(bramleyId)!.Email!.StartsWith("accounts@bramleybuilders.co.uk", StringComparison.Ordinal)
        && withPeople.Email.StartsWith("accounts@bramleybuilders.co.uk", StringComparison.Ordinal));
    Dispatcher.UIThread.RunJobs();
    OpenSection("people");
    if (window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.FoldSection>().FirstOrDefault(f => f.Key == "people") is { } peopleRow)
        Avalonia.Controls.ControlExtensions.BringIntoView(peopleRow);
    Dispatcher.UIThread.RunJobs();
    Save("client-people");
    // Who gets what: Peter gets the quotes too, so they go to Marlene in To and Peter in Cc.
    withPeople.People.First(p => p.Person.Id == peter.Id).ToggleQuotesCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var quotesTo = services.Contacts.SendTo(services.Clients.Get(bramleyId), Webignite.Core.Clients.MailFor.Quotes);
    Check("Quotes for several people go to one in To and the rest in Cc", quotesTo.To is not null && quotesTo.Cc is { Length: > 0 });
    if (window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.FoldSection>().FirstOrDefault(f => f.Key == "checklist") is { } afterPeople)
        Avalonia.Controls.ControlExtensions.BringIntoView(afterPeople);
    Dispatcher.UIThread.RunJobs();
    Save("client-who-gets-what");
    withPeople.ContactPerson = "Peter J Walsh";
    withPeople.SaveCommand.Execute(null);
    Check("Changing the contact person on the client changes them in Contacts", services.Contacts.Get(peter.Id)!.Name == "Peter J Walsh");

    // Contacts in Mail: groups in To, a sender added with a right-click, and a person's mail and documents.
    var bookWithGroups = Task.Run(() => services.AddressBookAsync()).GetAwaiter().GetResult();
    var hosting = Webignite.Core.Mail.AddressBook.Match(bookWithGroups, "hosting").FirstOrDefault();
    Check("Typing a group in To offers the whole group", hosting is { IsGroup: true } && hosting.Members!.Any(m => m.Address == "accounts@bramleybuilders.co.uk"));
    Open(Page.Mail);
    var menuMail = vm.Mail.Messages.FirstOrDefault(m => m.Summary.From?.Address is { } a && Webignite.Core.Clients.ContactRules.WithEmail(services.Contacts.List(), a) is null);
    if (menuMail is not null)
    {
        Wait(vm.Mail.Select(menuMail), "The mail opened");
        var add = vm.Mail.MessageMenu().FirstOrDefault(i => i.Header.EndsWith("to Contacts", StringComparison.Ordinal));
        Check("A mail's right-click offers to add the sender to Contacts", add is not null);
        add?.Run?.Invoke().GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();
        Check("Adding the sender opens them in Contacts", vm.Current.Key == Page.Contacts && people.IsOpen
            && Webignite.Core.Clients.ContactRules.WithEmail(services.Contacts.List(), menuMail.Summary.From!.Address) is not null);
        Check("Once they're in Contacts, the right-click opens them there", vm.Mail.MessageMenu().Any(i => i.Header.EndsWith("in Contacts", StringComparison.Ordinal)));
    }
    Open(Page.Contacts);
    people.OpenPerson(services.Contacts.Get(peter.Id)!.Id);
    Wait(people.TheirMailLoaded, "Their mail was read");
    Check("A person shows their client's quotes and invoices", people.HasTheirDocuments);
    // Import and export: a phone's vCard brings in who isn't here yet; everyone goes out as CSV.
    var cardFile = Path.Combine(data, "phone-contacts.vcf");
    File.WriteAllText(cardFile, "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:Sipho Ndlovu\r\nORG:Fairfield Physio\r\nEMAIL:sipho@fairfieldphysio.co.uk\r\nTEL;TYPE=CELL:072 555 0123\r\nEND:VCARD\r\n"
        + "BEGIN:VCARD\r\nVERSION:3.0\r\nFN:Marlene B\r\nEMAIL:accounts@bramleybuilders.co.uk\r\nEND:VCARD\r\n");
    Wait(people.ImportAsync(cardFile), "The vCard was imported");
    Check("Importing a vCard adds who isn't here yet, with their client", people.FileMessage == "Added 1 person. 1 was in Contacts already."
        && services.Contacts.List().Any(p => p.Name == "Sipho Ndlovu" && p.ClientId == services.Clients.Find("Fairfield Physio")?.Id));
    var csvFile = Path.Combine(data, "contacts.csv");
    Wait(people.ExportAsync(csvFile, ContactFileKind.Csv, groupOnly: false), "Contacts were exported");
    Check("Exporting writes everyone to a CSV with their client", File.ReadAllLines(csvFile).Length == services.Contacts.List().Count + 1
        && File.ReadAllText(csvFile).Contains("Sipho Ndlovu,,Fairfield Physio", StringComparison.Ordinal));
    people.OpenPerson(services.Contacts.Get(peter.Id)!.Id);
    Wait(people.TheirMailLoaded, "Their mail was read again");
    Wait(people.MailedOftenLoaded, "People mailed often were worked out");
    Dispatcher.UIThread.RunJobs();
    Check("The group filter still shows Everyone after the list is read again",
        window.GetVisualDescendants().OfType<Avalonia.Controls.ComboBox>().Any(c => c.Name == "GroupBox" && Equals(c.SelectedItem, ContactsViewModel.AllGroups)));
    Save("contacts-person");
    people.CloseCommand.Execute(null);

    // Writing a mail: the Contacts button adds a group to To, a template fills an empty mail and keeps the signature.
    Open(Page.Mail);
    vm.Mail.WriteCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var writer = vm.Mail.Composer!;
    writer.OpenPeople();
    writer.PeopleSearch = "hosting";
    var hostingRow = writer.PeopleToPick.FirstOrDefault(r => r.Name == "Hosting clients");
    hostingRow?.AddToCommand.Execute(null);
    Check("The Contacts button adds a whole group to To", hostingRow is not null && writer.To.Contains("accounts@bramleybuilders.co.uk", StringComparison.Ordinal));
    writer.PeopleSearch = "";
    services.Settings.MailTemplates =
    [
        Webignite.Core.Mail.MailTemplates.From("Monthly maintenance report", "", "", "Your {client} site this month",
            Webignite.Core.Writing.RichText.FromText("Hi {name},\n\nHere is what we did on your site this month:\n\n- Plugins and WordPress updated\n- Backups checked\n- Uptime 99.9%"), "mt1"),
    ];
    var inserted = writer.UseTemplate(services.Settings.MailTemplates[0]);
    Dispatcher.UIThread.RunJobs();
    Check("A template fills an empty mail with the client filled in and the signature under it", inserted is null
        && writer.Subject == "Your Bramley Builders site this month" && writer.Body.StartsWith("Hi Marlene,", StringComparison.Ordinal) && writer.Document.HasSignature);
    Save("mail-template");
    var peopleButton = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Name == "PeopleButton");
    peopleButton?.Flyout?.ShowAt(peopleButton);
    Dispatcher.UIThread.RunJobs();
    Save("mail-contacts-button");
    peopleButton?.Flyout?.Hide();
    writer.StartSaveTemplateCommand.Execute(null);
    writer.TemplateName = "Monthly maintenance report";
    writer.SaveTemplateCommand.Execute(null);
    Check("A template's name must be its own", writer.HasTemplateProblem && services.Settings.MailTemplates.Count == 1);
    writer.TemplateName = "Monthly report, short";
    writer.SaveTemplateCommand.Execute(null);
    Check("Saving a mail as a template keeps it without the signature", services.Settings.MailTemplates.Count == 2
        && !services.Settings.MailTemplates[1].Html.Contains("Webignite", StringComparison.OrdinalIgnoreCase) && !writer.AskingTemplateName);
    services.Settings.MailTemplates = [];
    writer.DiscardCommand.Execute(null);

    // Spell check: Windows' checker stands in for a small word list here.
    services.Spelling = new StandInSpelling();
    vm.Mail.WriteCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var speller = vm.Mail.Composer!;
    var spellEditor = window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.RichTextEditor>().First();
    spellEditor.Spelling = services.Spelling;
    spellEditor.StartTyping();
    spellEditor.InsertDocument(Webignite.Core.Writing.RichText.FromText("Thanks for teh paymnet"));
    Dispatcher.UIThread.RunJobs();
    var spellMenu = spellEditor.SpellingMenu().OfType<Avalonia.Controls.MenuItem>().ToList();
    Check("A misspelt word offers the right spelling, adding it and ignoring it", spellMenu.Count == 3 && Equals(spellMenu[0].Header, "payment")
        && Equals(spellMenu[1].Header, "Add \"paymnet\" to the dictionary"));
    Save("mail-spelling");
    spellMenu[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    Check("Picking a suggestion swaps the misspelt word", speller.Body.StartsWith("Thanks for teh payment", StringComparison.Ordinal));
    spellEditor.Spelling = null;
    services.Spelling = null;
    speller.DiscardCommand.Execute(null);

    // Projects: a shared website build with headings and tasks, and a personal one.
    {
        var team = services.Team();
        var site = services.Projects.Add(new Webignite.Core.Projects.Project { Id = "snap-site", Name = "Bramley Builders website", Shared = true, ClientId = bramleyId,
            Due = new DateOnly(2026, 12, 4) }).Saved!;
        services.Projects.Add(new Webignite.Core.Projects.Project { Id = "snap-seo", Name = "Webignite SEO month" });
        var design = services.Projects.AddHeading(site.Id, "Design").Saved!;
        var build = services.Projects.AddHeading(site.Id, "Build").Saved!;
        services.Projects.AddHeading(site.Id, "Launch");
        Webignite.Core.Projects.ProjectTask Add(string title, string? heading, string? who = null, DateOnly? due = null, bool done = false, string? parent = null) =>
            services.Projects.AddTask(new Webignite.Core.Projects.ProjectTask { Id = Webignite.Core.Projects.ProjectRules.NewId(), ProjectId = site.Id, HeadingId = heading,
                Title = title, AssignedTo = who, Due = due, Done = done, ParentId = parent }).Saved!;
        Add("Get the logo and photos from Peter", null, team.Me!.Id, new DateOnly(2026, 11, 10));
        var wire = Add("Wireframes for the home page", design.Id, team.Me.Id, new DateOnly(2026, 11, 12), done: true);
        Add("Mobile layout", design.Id, team.Me.Id, done: true, parent: wire.Id);
        Add("Tablet layout", design.Id, parent: wire.Id);
        Add("Colours and fonts", design.Id, team.Partner!.Id, new DateOnly(2026, 11, 14));
        var pages = Add("Build the five pages", build.Id, team.Partner.Id, new DateOnly(2026, 11, 26));
        Add("Contact form to info@", build.Id);
        {
            // As at start-up: the older projects on the client move into the Planner, with their time.
            Check("The older projects on a client move into the Planner once, keeping their ids",
                services.Projects.MergeClientProjects(services.Clients.List()) == 2 && services.Projects.Get("p1") is { ClientId: var movedTo } && movedTo == bramleyId
                && services.Projects.Get("p2") is { Status: Webignite.Core.Projects.ProjectStatus.Done, HourlyRate: 800m }
                && services.Projects.MergeClientProjects(services.Clients.List()) == 0);
            // The client's page lists their projects in the Planner, and one click opens the project there.
            Open(Page.Clients);
            vm.Clients.OpenCommand.Execute(vm.Clients.Rows.First(r => r.Client.Id == bramleyId));
            Dispatcher.UIThread.RunJobs();
            var hubClient = vm.Clients.Detail!;
            var wasOpen = hubClient.Sections.IsOpen("projects");
            if (!wasOpen)
                hubClient.Sections.Toggle("projects");
            Dispatcher.UIThread.RunJobs();
            Check("A client's page has one list of projects, the Planner's, the soonest due first with when it's due",
                hubClient.ProjectRows.FirstOrDefault() is { Name: "Bramley Builders website" } first && first.Line.StartsWith("Due 4 Dec", StringComparison.Ordinal)
                && hubClient.ProjectsSummary.Contains(" project", StringComparison.Ordinal));
            // A project for an agency's own client: added on the client's page, it's a Planner project with who it's for.
            hubClient.NewProjectName = "Homepage build";
            hubClient.NewProjectFor = "Kendal Coffee";
            hubClient.AddProjectCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Check("A project added on the client's page is in the Planner, under the client, with who it's for",
                services.Projects.Projects().FirstOrDefault(p => p.Name == "Homepage build") is { For: "Kendal Coffee" } added && added.ClientId == bramleyId
                && hubClient.ProjectRows.Any(r => r.Name == "Homepage build" && r.For == "For Kendal Coffee"));
            if (window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.FoldSection>().FirstOrDefault(r => r.Key == "projects") is { } projectsRow)
                Avalonia.Controls.ControlExtensions.BringIntoView(projectsRow);
            Dispatcher.UIThread.RunJobs();
            Save("client-planner-projects");
            hubClient.ProjectRows[0].OpenCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Check("Clicking one opens it in the Planner", vm.Selected.Key == Page.Projects
                && ((ProjectsViewModel)vm[Page.Projects].Main.Page).Showing == site.Id);
            if (!wasOpen)
                hubClient.Sections.Toggle("projects");
            if (services.Projects.Projects().FirstOrDefault(p => p.Name == "Homepage build") is { } homepage)
                services.Projects.Delete(homepage.Id);
        }
        {
            // Mail filed under a project: it stays in its folder, and the project in Mail's sidebar lists it.
            var filedQuote = store.ListMailSummaries("m1", "INBOX").First(m => m.Uid == 43);
            store.SaveMailSummaries([Webignite.Core.Mail.MailCategories.With(filedQuote, Webignite.Core.Mail.MailProjects.Keyword(site.Id), true)]);
            Open(Page.Mail);
            vm.Mail.Reload();
            Dispatcher.UIThread.RunJobs();
            Check("Mail's Projects list starts empty: only projects you add show there",
                !vm.Mail.HasProjectGroups && vm.Mail.ProjectsToAdd.Any(p => p.Label == "Bramley Builders · Bramley Builders website"));
            vm.Mail.ProjectsToAdd.First(p => p.Label == "Bramley Builders · Bramley Builders website").AddCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var bramleyGroup = vm.Mail.ProjectGroups.FirstOrDefault(g => g.Client == "Bramley Builders");
            Check("A project added shows under its client, and only that one",
                bramleyGroup is not null && bramleyGroup.Projects.Select(p => p.Name).SequenceEqual(["Bramley Builders website"]) && vm.Mail.ProjectGroups.Count == 1);
            vm.Mail.ToggleProjectsCommand.Execute(null);
            Check("The Projects list folds up and stays folded", vm.Mail.ProjectsFolded && services.Settings.MailProjects.Folded);
            vm.Mail.ToggleProjectsCommand.Execute(null);
            vm.Mail.ToggleCategoriesCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Check("The Categories list folds up and stays folded", vm.Mail.CategoriesFolded && services.Settings.MailCategoriesFolded);
            Save("mail-categories-folded");
            vm.Mail.ToggleCategoriesCommand.Execute(null);
            var siteNode = bramleyGroup!.Projects.First(p => p.Name == "Bramley Builders website");
            vm.Mail.Open(siteNode);
            Dispatcher.UIThread.RunJobs();
            Check("A project shows the mail filed under it, still in its folder",
                vm.Mail.Messages.Select(m => m.Summary.Uid).SequenceEqual([43u]) && vm.Mail.Messages[0].Summary.Folder == "INBOX" && vm.Mail.ListTitle == "Bramley Builders website");
            Wait(vm.Mail.Select(vm.Mail.Messages[0]), "Opening the filed mail");
            var projectMenu = vm.Mail.ProjectMenu();
            Check("The mail's Projects menu ticks the project it's filed under, under its client",
                projectMenu.Any(i => i.Header == "Bramley Builders" && !i.IsEnabled) && projectMenu.Any(i => i.Header.Trim() == "Bramley Builders website" && i.Checked == true)
                && projectMenu.Any(i => i.Header == "More projects"));
            Check("The open mail shows the project it's filed under beside its categories", vm.Mail.Reader?.Categories.Any(c => c.Name == "Bramley Builders website") == true);
            if (window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.DataContext is CategoryNodeViewModel { ProjectId: not null }) is { } projectButton)
                Avalonia.Controls.ControlExtensions.BringIntoView(projectButton, new Avalonia.Rect(0, 0, 10, 60));
            Dispatcher.UIThread.RunJobs();
            Save("mail-projects");
            store.SaveMailSummaries([filedQuote]);
            vm.Mail.Open(vm.Mail.Mailboxes.SelectMany(m => m.Folders).First(f => f.Kind == FolderKind.AllInboxes));
            vm.Mail.Reload();
        }
        Open(Page.Projects);
        var projectsPage = (ProjectsViewModel)vm[Page.Projects].Main.Page;
        projectsPage.OpenProject(site.Id);
        Dispatcher.UIThread.RunJobs();
        Check("The list of projects tucks away while a project is open; Planner's menu lists them", !projectsPage.Panels["list"].IsShown);
        vm.SelectedNav = vm[Page.Projects];
        Dispatcher.UIThread.RunJobs();
        Check("Projects on Planner's menu goes back to all projects, with the list showing", projectsPage.Showing == ProjectsViewModel.ShowingAll && projectsPage.Panels["list"].IsShown);
        {
            // All projects at a glance: every running project in one table, worst status first.
            var glance = projectsPage.GlancePart;
            var glanceRows = glance.Groups.SelectMany(g => g.Items).ToList();
            Check("All projects lists every running project in a table, with its client, status and who's on it",
                glance.Shows && !glance.ShowsPick && glanceRows.Count == Webignite.Core.Projects.ProjectRules.Listed(services.Projects.Projects(), false).Count
                && glanceRows.Any(r => r.Name == site.Name && r.Client == "Bramley Builders" && r.Faces.Count > 0));
            Check("All projects is first under Projects on Planner's menu, and marked", vm.Sidebar.PlannerItems.OfType<ProjectLink>().First().Kind == ProjectLinkKind.All
                && vm.SelectedNav is ProjectLink { Kind: ProjectLinkKind.All });
        }
        Save("projects-all");
        SaveLooks("projects-all");
        {
            var lookWas = services.Settings.Appearance;
            services.Settings.Appearance = lookWas with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite };
            Dispatcher.UIThread.RunJobs();
            Save("projects-all-dark");
            services.Settings.Appearance = lookWas;
            Dispatcher.UIThread.RunJobs();
            var glance = projectsPage.GlancePart;
            glance.Group = glance.GroupChoices.First(g => g.Value == Webignite.Core.Projects.GlanceGroup.Status);
            Dispatcher.UIThread.RunJobs();
            Check("All projects groups by status, worst first", glance.Groups.Count > 0 && glance.Groups.All(g => g.HasTitle));
            Save("projects-all-grouped");
            glance.Group = glance.GroupChoices[0];
            services.Settings.Features = services.Settings.Features.With(Feature.ProjectGlance, false);
            Dispatcher.UIThread.RunJobs();
            var offPage = (ProjectsViewModel)vm[Page.Projects].Main.Page;
            Check("Switched off, Projects says pick a project and Planner's menu has no All projects", offPage.IsClosed && offPage.GlancePart.ShowsPick && !offPage.GlancePart.Shows
                && vm.Sidebar.PlannerItems.OfType<ProjectLink>().All(l => l.Kind != ProjectLinkKind.All));
            Save("projects-all-off");
            services.Settings.Features = services.Settings.Features.With(Feature.ProjectGlance, true);
            Dispatcher.UIThread.RunJobs();
        }
        projectsPage = (ProjectsViewModel)vm[Page.Projects].Main.Page;
        projectsPage.OpenProject(site.Id);
        Dispatcher.UIThread.RunJobs();
        Check("Projects lists shared and personal projects, the client's older projects moved in among the shared",
            projectsPage.SharedProjects.Select(r => r.Name).Order(StringComparer.Ordinal).SequenceEqual(["Bramley Builders website", "New website"])
            && projectsPage.PersonalProjects.Count == 1);
        Check("An open project shows its headings with their tasks", projectsPage.Rows.OfType<SectionRow>().Select(r => r.Name).SequenceEqual(["No heading", "Design", "Build", "Launch"])
            && projectsPage.Rows.OfType<TaskRow>().Count() == 5 && projectsPage.Rows.OfType<TaskRow>().First(r => r.Title.StartsWith("Wireframes", StringComparison.Ordinal)).Subtasks == "1 of 2");
        var contactForm = projectsPage.Rows.OfType<TaskRow>().First(r => r.Title.StartsWith("Contact form", StringComparison.Ordinal));
        contactForm.AssignedTo = contactForm.People[1];
        contactForm.Due = new DateTime(2026, 11, 27);
        Check("Giving a task to someone and dating it in the list saves it, stamped with who did it",
            services.Projects.GetTask(contactForm.Task.Id) is { AssignedTo: { } by, Due: { Day: 27 } } saved && by == team.Me.Id && saved.Fields["assigned"].By == team.Me.Id);
        projectsPage.Drop(projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == contactForm.Task.Id), projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == pages.Id), below: false);
        Check("Dragging a task above another puts it there", services.Projects.AllTasks(site.Id).Where(t => t.HeadingId == build.Id).Select(t => t.Title).First().StartsWith("Contact form", StringComparison.Ordinal));
        projectsPage.MoveTo(projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == contactForm.Task.Id), projectsPage.Sections.First(r => r.Name == "Launch"));
        Check("Moving a task to another heading from its menu", services.Projects.GetTask(contactForm.Task.Id)!.HeadingId == projectsPage.Sections.First(r => r.Name == "Launch").Heading!.Id);
        var adding = projectsPage.Rows.OfType<AddTaskRow>().First(r => r.Section.Name == "Launch");
        adding.Title = "Point the domain at the new site";
        adding.AddCommand.Execute(null);
        Check("A task typed under a heading is added there", projectsPage.Rows.OfType<TaskRow>().Any(r => r.Title == "Point the domain at the new site" && r.Section?.Name == "Launch"));
        Dispatcher.UIThread.RunJobs();
        Save("projects");
SaveLooks("projects");
        projectsPage.EditName = "Bramley Builders new website";
        projectsPage.Keep();
        Check("Renaming a project is saved once typing stops", services.Projects.Get(site.Id)!.Name == "Bramley Builders new website" && projectsPage.TabTitle == "Bramley Builders new website");

        // The task page: notes, subtasks, links, and who made and changed it.
        projectsPage.OpenTaskById(wire.Id);
        Dispatcher.UIThread.RunJobs();
        var taskPage = projectsPage.Detail!;
        Check("Opening a task shows its subtasks and who made it", taskPage.Subtasks.Count == 2 && taskPage.History.StartsWith("Made by Me on", StringComparison.Ordinal)
            && projectsPage.Panels["task"].IsShown);
        taskPage.NewSubtask = "Desktop layout";
        taskPage.AddSubtaskCommand.Execute(null);
        Check("A subtask added on the task page counts in the list", taskPage.Subtasks.Count == 3
            && projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == wire.Id).Subtasks == "1 of 3");
        taskPage.Subtasks.First(r => r.Title == "Tablet layout").Done = true;
        Check("Ticking a subtask off updates its task's count", projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == wire.Id).Subtasks == "2 of 3");
        taskPage.Notes = "Use the photos Peter sent. Keep the home page short.";
        projectsPage.Keep();
        Check("A task's notes are saved once typing stops", services.Projects.GetTask(wire.Id)!.Notes.StartsWith("Use the photos", StringComparison.Ordinal));
        Check("The Subtasks heading counts how many are done, as Asana's", taskPage.SubtaskTally == "2/3" && taskPage.ShowSubtaskBox);
        // A description with formatting keeps it, and its plain words stay for search and templates.
        var described = Webignite.Core.Writing.RichText.FromText("Use the photos Peter sent.\n**Keep the home page short.**");
        taskPage.Description = described;
        taskPage.DescriptionRevision++;
        projectsPage.Keep();
        var withFormat = services.Projects.GetTask(wire.Id)!;
        Check("A description keeps its bold, with its plain words beside it", withFormat.NotesHtml.Contains("<b>", StringComparison.OrdinalIgnoreCase)
            && withFormat.Notes.Contains("Keep the home page short.", StringComparison.Ordinal));
        projectsPage.OpenTaskById(wire.Id);
        Dispatcher.UIThread.RunJobs();
        taskPage = projectsPage.Detail!;
        Check("Opened again, the description comes back formatted", taskPage.Description.Blocks.OfType<Webignite.Core.Writing.TextBlock>()
            .Any(b => b.Runs.Any(r => r.Format.Bold)));
        taskPage.PickClient(taskPage.Clients.First(c => c.Value?.Id == bramleyId));
        Check("A task can be about a client", services.Projects.GetTask(wire.Id)!.ClientId == bramleyId);
        if (taskPage.Documents.Skip(1).FirstOrDefault() is { } linkedDocument)
        {
            taskPage.PickDocument(linkedDocument);
            Check("A task can be about a quote or invoice", services.Projects.GetTask(wire.Id)!.DocumentId == linkedDocument.Value!.Id);
        }
        taskPage.MailSearch = "photos";
        Wait(taskPage.Searched, "Mail to link was found");
        Dispatcher.UIThread.RunJobs();
        if (taskPage.MailFound.FirstOrDefault() is { } hit)
        {
            hit.LinkCommand.Execute(null);
            Check("A mail found by searching can be linked to the task", services.Projects.GetTask(wire.Id)!.Mail?.Subject == hit.Mail.Subject && taskPage.HasMail);
        }
        Dispatcher.UIThread.RunJobs();
        Save("projects-task");
        // The due date's pop-up: a month to pick from, its time, and how it repeats. Drawn in a window of its own,
        // as pop-ups can't be drawn here.
        {
            taskPage.Due = new DateTime(2026, 11, 2);
            taskPage.Repeat = taskPage.Repeats.First(r => r.Value == Webignite.Core.Projects.TaskRepeat.Monthly);
            taskPage.RepeatOnWeekdayCommand.Execute(null);
            taskPage.DueTimeText = "14:00";
            taskPage.SaveDueTime(); // as leaving its box does
            Dispatcher.UIThread.RunJobs();
            var maintenance = services.Projects.GetTask(wire.Id)!;
            Check("A task can repeat on a weekday of the month, with a time, set from its due date",
                maintenance.Repeat == Webignite.Core.Projects.TaskRepeat.Monthly && maintenance.RepeatOn == new Webignite.Core.Projects.MonthDay(1, DayOfWeek.Monday)
                && maintenance.DueTime == new TimeOnly(14, 0) && taskPage.RepeatWords == "Every month on the 1st Monday" && taskPage.DueNote.Contains("every month on the 1st monday", StringComparison.Ordinal));
            taskPage.RepeatEvery = 2;
            Check("And every so many: every 2 months", services.Projects.GetTask(wire.Id)!.RepeatEvery == 2 && taskPage.RepeatUnit == "months");
            taskPage.Due = new DateTime(2026, 11, 12);
            Check("Moved to another day, a weekday repeat follows it", services.Projects.GetTask(wire.Id)!.RepeatOn == new Webignite.Core.Projects.MonthDay(2, DayOfWeek.Thursday));
            taskPage.RepeatEvery = 1;
            taskPage.Due = new DateTime(2026, 11, 2);
            Dispatcher.UIThread.RunJobs();
            var dueBox = window.GetVisualDescendants().OfType<DateBox>().First(b => b.Extra is not null && b.IsEffectivelyVisible);
            var popUp = new Avalonia.Controls.Window
            {
                Width = 320, SizeToContent = Avalonia.Controls.SizeToContent.Height, Padding = new Avalonia.Thickness(16),
                Content = dueBox.Picture(),
            };
            popUp.Show();
            SaveWindow(popUp, "date-pop-up-task");
            popUp.Content = null;
            popUp.Close();
            var plain = new DateBox { SelectedDate = new DateTime(2026, 11, 12), Earliest = new DateTime(2026, 11, 5) };
            var plainWindow = new Avalonia.Controls.Window { Width = 320, SizeToContent = Avalonia.Controls.SizeToContent.Height, Padding = new Avalonia.Thickness(16), Content = plain.Picture() };
            plainWindow.Show();
            SaveWindow(plainWindow, "date-pop-up");
            plainWindow.Close();
            Save("projects-task-repeating");
            taskPage.Repeat = taskPage.Repeats.First(r => r.Value == Webignite.Core.Projects.TaskRepeat.None);
            taskPage.DueTimeText = "";
            Dispatcher.UIThread.RunJobs();
        }
        projectsPage.CloseTaskCommand.Execute(null);
        Check("Closing the task hides its pane", !projectsPage.HasTask && !projectsPage.Panels["task"].IsShown);

        // The board: headings as columns, cards dragged across.
        projectsPage.BoardViewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The board has a column per heading with its tasks as cards", projectsPage.IsBoard
            && projectsPage.Columns.Select(c => c.Section.Name).SequenceEqual(["No heading", "Design", "Build", "Launch"])
            && projectsPage.Columns.First(c => c.Section.Name == "Launch").Cards.Count == 2);
        // A repeating task ticked off by a real click on the tick: the one task stays, done for now, due a month on.
        {
            var launchCard = projectsPage.Columns.First(c => c.Section.Name == "Launch").Cards[0];
            var repeatTitle = launchCard.Title;
            services.Projects.ChangeTask(launchCard.Task.Id, t => t with { Repeat = Webignite.Core.Projects.TaskRepeat.Monthly, Due = today });
            projectsPage.Refresh();
            Dispatcher.UIThread.RunJobs();
            // True when there is still just the one task, done for now, due a month on and back a week before.
            bool Copies()
            {
                var all = services.Projects.AllTasks(launchCard.Task.ProjectId).Where(t => t.Title == repeatTitle).ToList();
                return all.Count == 1 && all[0].Id == launchCard.Task.Id && all[0].Done && all[0].Due == today.AddMonths(1) && all[0].BackOn == today.AddMonths(1).AddDays(-7);
            }
            void Settle()
            {
                for (var i = 0; i < 25; i++)
                {
                    Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(10);
                }
            }
            void StartAgain()
            {
                foreach (var made in services.Projects.AllTasks(launchCard.Task.ProjectId).Where(t => t.Title == repeatTitle && t.Id != launchCard.Task.Id).ToList())
                    services.Projects.DeleteTask(made.Id);
                services.Projects.ChangeTask(launchCard.Task.Id, t => t with { Done = false, Due = today, RepeatFrom = null, BackOn = null });
                projectsPage.Refresh();
                Settle();
            }
            // On its card on the board.
            var tick = window.GetVisualDescendants().OfType<Avalonia.Controls.CheckBox>().First(c => c.IsEffectivelyVisible && c.DataContext is TaskRow { Title: var title } && title == repeatTitle);
            tick.IsChecked = true;
            Settle();
            var fromBoard = Copies();
            // In the list.
            StartAgain();
            projectsPage.ListViewCommand.Execute(null);
            Settle();
            var listTick = window.GetVisualDescendants().OfType<Avalonia.Controls.CheckBox>().First(c => c.IsEffectivelyVisible && c.DataContext is TaskRow { Title: var title } && title == repeatTitle);
            listTick.IsChecked = true;
            Settle();
            var fromList = Copies();
            // In the task's own pane, with the task open.
            StartAgain();
            projectsPage.OpenTaskById(launchCard.Task.Id);
            Settle();
            var paneTick = window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(c => c.IsEffectivelyVisible && c.Classes.Contains("markdone"));
            paneTick.IsChecked = true;
            Settle();
            var fromPane = Copies();
            Check("Ticking a repeating task keeps the one task, done until a week before its next date, wherever it is ticked", fromBoard && fromList && fromPane);
            Check("And each time it was ticked is in its history",
                services.Projects.Activity(launchCard.Task.Id).Count(a => a.Kind == Webignite.Core.Projects.ActivityKind.DoneThisTime) == 3);
            Save("projects-task-repeating-ticked");
            projectsPage.CloseTaskCommand.Execute(null);
            projectsPage.BoardViewCommand.Execute(null);
            Settle();
            foreach (var made in services.Projects.AllTasks(launchCard.Task.ProjectId).Where(t => t.Title == repeatTitle && t.Id != launchCard.Task.Id).ToList())
                services.Projects.DeleteTask(made.Id);
            services.Projects.ChangeTask(launchCard.Task.Id, t => t with { Repeat = Webignite.Core.Projects.TaskRepeat.None, Due = null, Done = false });
            projectsPage.Refresh();
            Dispatcher.UIThread.RunJobs();
        }
        var colours = projectsPage.Columns.SelectMany(c => c.Cards).First(r => r.Title == "Colours and fonts");
        projectsPage.Drop(colours, projectsPage.Columns.First(c => c.Section.Name == "Build"), below: false);
        Check("Dropping a card on a column moves it to the end of that heading",
            projectsPage.Columns.First(c => c.Section.Name == "Build").Cards.Last().Title == "Colours and fonts");
        var buildCard = projectsPage.Columns.First(c => c.Section.Name == "Build").Cards.Last();
        projectsPage.Drop(buildCard, projectsPage.Columns.First(c => c.Section.Name == "Build").Cards.First(), below: false);
        Check("Dropping a card above another moves it up the column",
            projectsPage.Columns.First(c => c.Section.Name == "Build").Cards.First().Title == "Colours and fonts");
        Check("The board is remembered for next time, for this project", projectsPage.Layout.Board
            && services.Settings.ProjectLayouts.Values.Any(l => l.Board));
        var boardLaunch = projectsPage.Columns.First(c => c.Section.Name == "Launch");
        Check("Each column shows how many tasks it has, by its name", boardLaunch.Section.Total == boardLaunch.Cards.Count.ToString(System.Globalization.CultureInfo.CurrentCulture));
        boardLaunch.Add.AtTop = true;
        boardLaunch.Add.IsTyping = true;
        boardLaunch.Add.Title = "Go-live checklist";
        boardLaunch.Add.AddCard();
        boardLaunch = projectsPage.Columns.First(c => c.Section.Name == "Launch");
        Check("The + at a column's top adds a card there and keeps the box open for the next",
            boardLaunch.Cards.First().Title == "Go-live checklist" && boardLaunch.Add.IsTypingTop);
        boardLaunch.Add.IsTyping = false;
        projectsPage.IsAddingColumn = true;
        projectsPage.NewHeadingName = "Aftercare";
        projectsPage.AddHeadingCommand.Execute(null);
        Check("The column at the end of the board adds a heading", projectsPage.Columns.Last().Section.Name == "Aftercare");
        projectsPage.IsAddingColumn = false;
        Check("A card shows a face, a due date and its counts at its foot",
            projectsPage.Columns.SelectMany(c => c.Cards).Any(c => c.HasCardFoot && c.HasWho));
        window.Width = 1900;
        Dispatcher.UIThread.RunJobs();
        Save("projects-board");
        SaveLooks("projects-board");
        // The board in a dark look: columns a step lighter than the page, cards a step lighter than their column.
        {
            var lookWas = services.Settings.Appearance;
            services.Settings.Appearance = lookWas with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite };
            Dispatcher.UIThread.RunJobs();
            Save("projects-board-dark");
            services.Settings.Appearance = lookWas;
            Dispatcher.UIThread.RunJobs();
        }
        window.Width = 1280;
        // Put the project back as it was for the checks after: no Aftercare heading, no extra card.
        services.Projects.DeleteHeading(projectsPage.Columns.Last().Section.Heading!.Id);
        services.Projects.DeleteTask(projectsPage.Columns.SelectMany(c => c.Cards).First(c => c.Title == "Go-live checklist").Task.Id);
        projectsPage.Refresh();
        projectsPage.ListViewCommand.Execute(null);

        // The Overview tab, as Asana's: description, key resources, milestones and status updates.
        var healthBefore = services.Projects.Get(site.Id)!.Health;
        projectsPage.OverviewViewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The Overview tab shows, and the task tools hide", projectsPage.IsOverview && !projectsPage.IsList && !projectsPage.ShowsTaskTools);
        projectsPage.OverviewPart.ProjectDescription = Webignite.Core.Writing.RichText.FromText("Six pages to start, with online booking for site visits in phase two. Peter signs off each page before it goes live.");
        projectsPage.OverviewPart.ProjectDescriptionRevision++;
        projectsPage.Keep();
        Check("The project description is kept once typing stops", services.Projects.Get(site.Id)!.Notes.StartsWith("Six pages", StringComparison.Ordinal));
        projectsPage.OverviewPart.NewLinkUrl = "staging.bramley.co.uk";
        projectsPage.OverviewPart.NewLinkTitle = "Staging site";
        projectsPage.OverviewPart.AddLinkCommand.Execute(null);
        projectsPage.OverviewPart.NewLinkUrl = "figma.com/file/bramley";
        projectsPage.OverviewPart.AddLinkCommand.Execute(null);
        Check("Key resources are added, a bare address made whole and named after its site", projectsPage.OverviewPart.Links.Count == 2
            && projectsPage.OverviewPart.Links[0].Url == "https://staging.bramley.co.uk" && projectsPage.OverviewPart.Links[1].Title == "figma.com");
        projectsPage.OverviewPart.NewMilestone = "Client sign-off";
        projectsPage.OverviewPart.AddMilestoneCommand.Execute(null);
        projectsPage.OverviewPart.SetMilestone(projectsPage.Rows.OfType<TaskRow>().First(r => r.Title == "Point the domain at the new site"), true);
        Check("Milestones show on the Overview, in their order when none has a date",
            projectsPage.OverviewPart.Milestones.Select(m => m.Title).SequenceEqual(["Point the domain at the new site", "Client sign-off"]));
        Check("A task marked as a milestone shows a diamond in the list", projectsPage.Rows.OfType<TaskRow>().Any(r => r.IsMilestone));
        projectsPage.OverviewPart.StartUpdateCommand.Execute(Webignite.Core.Projects.ProjectHealth.AtRisk);
        projectsPage.OverviewPart.UpdateText = "Home page is signed off. Waiting on photos from Peter before the gallery can go in.";
        projectsPage.OverviewPart.PostUpdateCommand.Execute(null);
        Check("A status update posted goes on the Overview and sets the header's status",
            projectsPage.OverviewPart.Updates.Count == 1 && projectsPage.EditHealth == Webignite.Core.Projects.ProjectHealth.AtRisk && !projectsPage.OverviewPart.IsWritingUpdate);
        // People: the client's people on it, with their role and who gets updates; a role from a template waits for someone.
        var peopleClient = services.Projects.Get(site.Id)!.ClientId;
        var peterAshby = services.Contacts.Save(new Webignite.Core.Clients.Person { Id = Webignite.Core.Clients.Person.NewId(), Name = "Peter Ashby", ClientId = peopleClient, Emails = [new("Work", "peter@example.com")] }).Saved!;
        var nomsa = services.Contacts.Save(new Webignite.Core.Clients.Person { Id = Webignite.Core.Clients.Person.NewId(), Name = "Nomsa Dlamini", ClientId = peopleClient, Role = "Office manager", Emails = [new("Work", "nomsa@example.com")] });
        services.Projects.Change(site.Id, p => p with { People = Webignite.Core.Projects.ProjectPeople.Slots(["Finance"]) });
        projectsPage.Refresh();
        Dispatcher.UIThread.RunJobs();
        projectsPage.PeoplePart.StartAddCommand.Execute(null);
        projectsPage.PeoplePart.NewPerson = "Peter Ashby";
        projectsPage.PeoplePart.NewRole = "Decision maker";
        projectsPage.PeoplePart.AddCommand.Execute(null);
        projectsPage.PeoplePart.StartAddCommand.Execute(null);
        projectsPage.PeoplePart.NewPerson = "Nomsa Dlamini";
        projectsPage.PeoplePart.NewRole = "Day-to-day contact";
        projectsPage.PeoplePart.NewGetsUpdates = false;
        projectsPage.PeoplePart.AddCommand.Execute(null);
        Check("People on the Overview: a waiting role, then the people added, with who gets updates",
            projectsPage.PeoplePart.People.Select(r => r.Role).SequenceEqual(["Finance", "Decision maker", "Day-to-day contact"])
            && projectsPage.PeoplePart.People[0].IsWaiting && projectsPage.PeoplePart.UpdatesLine == "Updates go to Peter Ashby."
            && services.Contacts.SendTo(services.Projects.Get(site.Id)!, ownPeople: true).To == peterAshby.Email);
        window.Width = 1900;
        Dispatcher.UIThread.RunJobs();
        Save("projects-overview");
        SaveLooks("projects-overview");
        {
            var lookWas = services.Settings.Appearance;
            services.Settings.Appearance = lookWas with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite };
            Dispatcher.UIThread.RunJobs();
            Save("projects-overview-dark");
            services.Settings.Appearance = lookWas;
            Dispatcher.UIThread.RunJobs();
        }
        projectsPage.PeoplePart.StartAddCommand.Execute(null);
        projectsPage.PeoplePart.NewPerson = "Sipho Mokoena";
        Dispatcher.UIThread.RunJobs();
        Check("A name not in Contacts asks for their email, to add them there too", projectsPage.PeoplePart.IsNewContact);
        Save("projects-overview-add-person");
        projectsPage.PeoplePart.CancelAddCommand.Execute(null);
        {
            // Meetings on the Client tab: notes with two actions, and a line for them on Overview.
            var meetings = projectsPage.ClientPart.Sessions;
            projectsPage.ClientViewCommand.Execute(null);
            meetings.StartAddCommand.Execute(null);
            meetings.Title = "Kick-off";
            meetings.Day = DateTime.Today.AddDays(-3);
            meetings.From = "10:00";
            meetings.Who = "Peter Ashby, Sipho Mokoena";
            meetings.InDiary = false;
            meetings.SaveCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var kickOff = meetings.Past[0];
            kickOff.ToggleCommand.Execute(null);
            kickOff.Document = Webignite.Core.Writing.RichText.FromText("We start with the two front rooms.\n- Colours are agreed\n[ ] Order the sample boards\n[ ] Send the floor plans");
            kickOff.Revision = 1;
            projectsPage.Keep();
            Dispatcher.UIThread.RunJobs();
            Check("A meeting's lines with a box are actions to make into tasks", kickOff.Actions.Count == 2 && kickOff.MakeText == "Make 2 tasks");
            Save("projects-client");
            var lookWas = services.Settings.Appearance;
            services.Settings.Appearance = lookWas with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite };
            Dispatcher.UIThread.RunJobs();
            Save("projects-client-dark");
            services.Settings.Appearance = lookWas;
            services.Projects.Change(site.Id, p => p with { Sessions = [] });
            projectsPage.OverviewViewCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
        }
        window.Width = 1280;
        // Put the project back for the checks after.
        services.Projects.Change(site.Id, p => p with { People = [] });
        services.Contacts.Delete(peterAshby.Id);
        services.Contacts.Delete(nomsa.Saved!.Id);
        services.Projects.DeleteTask(projectsPage.OverviewPart.Milestones.First(m => m.Title == "Client sign-off").Task.Id);
        services.Projects.ChangeTask(projectsPage.OverviewPart.Milestones.First().Task.Id, t => t with { Milestone = false });
        services.Projects.Change(site.Id, p => p with { Health = healthBefore, Updates = [], Links = [] });
        projectsPage.ListViewCommand.Execute(null);
        projectsPage.Refresh();

        // The Timeline tab, as Asana's: bars from start to due under their headings, dragged a day at a time.
        var datedBefore = services.Projects.AllTasks(site.Id).ToDictionary(t => t.Id, t => (t.Start, t.Due));
        var fivePages = services.Projects.AllTasks(site.Id).First(t => t.Title == "Build the five pages");
        services.Projects.ChangeTask(fivePages.Id, t => t with { Start = t.Due!.Value.AddDays(-8) });
        var coloursFirst = services.Projects.AllTasks(site.Id).First(t => t.Title == "Colours and fonts");
        services.Projects.AddDependency(fivePages.Id, coloursFirst.Id);
        services.Projects.ChangeTask(services.Projects.AllTasks(site.Id).First(t => t.Title == "Point the domain at the new site").Id, t => t with { Start = null, Due = null });
        projectsPage.TimelineViewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The Timeline tab shows each heading's dated tasks as bars, and the rest under Unscheduled", projectsPage.IsTimeline
            && projectsPage.TimelinePart.TimelineLanes.Count > 0 && projectsPage.TimelinePart.Unscheduled.Any(r => r.Title == "Point the domain at the new site")
            && projectsPage.TimelinePart.TimelineLanes.SelectMany(l => l.Bars).First(b => b.Title == "Build the five pages").Bar.Length == 9);
        var fiveBar = projectsPage.TimelinePart.TimelineLanes.SelectMany(l => l.Bars).First(b => b.Title == "Build the five pages");
        var fiveDue = fiveBar.Bar.Task.Due!.Value;
        projectsPage.TimelinePart.DragBar(fiveBar, 2, BarEdge.Move);
        Check("Dragging a bar moves its start and due date together", services.Projects.GetTask(fivePages.Id)!.Due == fiveDue.AddDays(2)
            && services.Projects.GetTask(fivePages.Id)!.Start == fiveDue.AddDays(-6));
        projectsPage.TimelinePart.DragBar(projectsPage.TimelinePart.TimelineLanes.SelectMany(l => l.Bars).First(b => b.Title == "Build the five pages"), 3, BarEdge.End);
        Check("Dragging a bar's end stretches it", services.Projects.GetTask(fivePages.Id)!.Due == fiveDue.AddDays(5));
        var domainTask = projectsPage.TimelinePart.Unscheduled.First(r => r.Title == "Point the domain at the new site");
        var launchDay = projectsPage.TimelinePart.TimelineDays.First(d => d.Day == fiveDue.AddDays(9));
        projectsPage.TimelinePart.Schedule(domainTask, launchDay);
        Check("A task with no date dropped on a day of the timeline is due then", services.Projects.GetTask(domainTask.Task.Id)!.Due == launchDay.Day
            && projectsPage.TimelinePart.Unscheduled.All(r => r.Title != "Point the domain at the new site"));
        window.Width = 1900;
        for (var tick = 0; tick < 10; tick++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(15);
        }
        var arrows = window.GetVisualDescendants().OfType<Avalonia.Controls.Canvas>().First(c => c.Name == "TimelineArrows");
        Check("The timeline draws an arrow from a task to the one waiting on it", arrows.Children.Count == 1);
        Save("projects-timeline");
        // Zoomed out to quarters with the phases folded, and back.
        projectsPage.TimelinePart.ZoomToCommand.Execute(Webignite.Core.Projects.TimelineZoom.Quarters);
        projectsPage.TimelinePart.FoldAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The timeline's phases fold to a bar each", projectsPage.TimelinePart.TimelineLanes.Where(l => l.HasPhase).All(l => l.IsFolded && l.Bars.Count == 0) && projectsPage.TimelinePart.AnyPhases);
        Save("projects-timeline-quarters");
        projectsPage.TimelinePart.FoldAllCommand.Execute(null);
        projectsPage.TimelinePart.ZoomToCommand.Execute(Webignite.Core.Projects.TimelineZoom.Weeks);
        // Another page and back: the view is made again for bars already there, and still draws the arrow.
        Open(Page.Invoices);
        Dispatcher.UIThread.RunJobs();
        Open(Page.Projects);
        for (var tick = 0; tick < 10; tick++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(15);
        }
        var arrowsAgain = window.GetVisualDescendants().OfType<Avalonia.Controls.Canvas>().FirstOrDefault(c => c.Name == "TimelineArrows" && c.IsEffectivelyVisible);
        Check("Back on the timeline from another page, the arrow is still drawn", projectsPage.IsTimeline && arrowsAgain is { Children.Count: 1 });

        // The Calendar tab, as Asana's: a month of weeks with each task on its due date.
        projectsPage.CalendarViewCommand.Execute(null);
        // Forward or back to the task's month: early in a month its due date can be in the one before.
        while (projectsPage.TimelinePart.CalendarMonth.Month != fiveDue.Month || projectsPage.TimelinePart.CalendarMonth.Year != fiveDue.Year)
            (new DateOnly(fiveDue.Year, fiveDue.Month, 1) > new DateOnly(projectsPage.TimelinePart.CalendarMonth.Year, projectsPage.TimelinePart.CalendarMonth.Month, 1)
                ? projectsPage.TimelinePart.NextMonthCommand : projectsPage.TimelinePart.PreviousMonthCommand).Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The Calendar tab shows six weeks with tasks on their due dates", projectsPage.IsCalendar && projectsPage.TimelinePart.CalendarCells.Count == 42
            && projectsPage.TimelinePart.CalendarCells.Any(c => c.Tasks.Any(t => t.Title == "Point the domain at the new site")));
        var onCalendar = projectsPage.TimelinePart.CalendarCells.SelectMany(c => c.Tasks).First(t => t.Title == "Point the domain at the new site");
        projectsPage.TimelinePart.MoveToDay(onCalendar, launchDay.Day.AddDays(1));
        Check("A task dragged to another day of the calendar is due then", services.Projects.GetTask(domainTask.Task.Id)!.Due == launchDay.Day.AddDays(1));
        Check("Sort and Group hide on Timeline and Calendar", !projectsPage.ShowsSortGroup);
        Dispatcher.UIThread.RunJobs();
        Save("projects-calendar");
        window.Width = 1280;
        // The project pane dragged wide on a big screen, then the window on a small one: the panes close up to fit.
        projectsPage.ListViewCommand.Execute(null);
        projectsPage.Panels.Show("list", true);
        projectsPage.Panels.Show("task", true);
        projectsPage.Panels.Resized("project", 1700);
        for (var tick = 0; tick < 5; tick++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
        var paneGrid = window.GetVisualDescendants().OfType<PanelGrid>().First(g => g.IsEffectivelyVisible && g.DataContext == projectsPage);
        Check("Panes dragged wide on a big screen fit a small window", paneGrid.Children.Where(c => c.IsVisible && PanelGrid.GetPane(c) is not null)
            .All(c => c.Bounds.Right <= paneGrid.Bounds.Width + 1 && c.Bounds.Width >= Webignite.Core.Layout.Panels.MinWidth - 1)
            && paneGrid.Children.Count(c => c.IsVisible && PanelGrid.GetPane(c) is not null) == 3);
        Save("projects-small-window");
        projectsPage.Panels.Reset();
        // Put the dates back for the checks after, and take the dependency off.
        services.Projects.RemoveDependency(fivePages.Id, coloursFirst.Id);
        foreach (var (id, (start, due)) in datedBefore)
            services.Projects.ChangeTask(id, t => t with { Start = start, Due = due });
        projectsPage.ListViewCommand.Execute(null);
        projectsPage.Refresh();

        // Claude or ChatGPT adds a task through the connector (another process, the same database): the open page
        // shows it at the next look, every 3 seconds, without the app being told. (The headless screen runs no timers.)
        {
            var connector = new Webignite.Services.AssistantPlanner(services.Store);
            var fromClaude = connector.AddTask(site.Id, "Check the contact form on a phone", assignee: "me");
            vm.Jobs.LookForAssistants();
            var seen = Until(() => projectsPage.Rows.OfType<TaskRow>().Any(r => r.Title == "Check the contact form on a phone"));
            Check("A task Claude adds through the connector shows on the open project by itself", seen);
            services.Projects.DeleteTask(fromClaude.Task.Id);
            projectsPage.Refresh();
        }

        // Typing in an open task while Claude changes the same task: neither is lost.
        {
            var connector = new Webignite.Services.AssistantPlanner(services.Store);
            var target = services.Projects.AllTasks(site.Id).First(t => t.ParentId is null && !t.Done);
            projectsPage.OpenTaskById(target.Id);
            Dispatcher.UIThread.RunJobs();
            projectsPage.Detail!.Title = target.Title + " (typed)";
            connector.UpdateTask(target.Id, notes: "Notes from Claude", priority: "high");
            vm.Jobs.LookForAssistants();
            Dispatcher.UIThread.RunJobs();
            Check("A change from Claude doesn't throw away what's being typed in the task", projectsPage.Detail?.Title == target.Title + " (typed)");
            projectsPage.Keep();
            var after = services.Projects.GetTask(target.Id)!;
            Check("Saving the typing keeps Claude's change to the same task", after.Title == target.Title + " (typed)" && after.Notes == "Notes from Claude"
                && after.Priority == Webignite.Core.Projects.TaskPriority.High);
            services.Projects.ChangeTask(target.Id, t => t with { Title = target.Title, Notes = target.Notes, NotesHtml = target.NotesHtml, Priority = target.Priority });
            projectsPage.CloseTaskCommand.Execute(null);
            projectsPage.Refresh();
        }

        // Dependencies, as Asana's: a task waits on others in its project, never round in a circle.
        window.Width = 1900;
        Dispatcher.UIThread.RunJobs();
        projectsPage.OpenTaskById(pages.Id);
        Dispatcher.UIThread.RunJobs();
        var colourTask = services.Projects.AllTasks(site.Id).First(t => t.Title == "Colours and fonts");
        projectsPage.Detail!.AddDependency(colourTask.Id);
        Dispatcher.UIThread.RunJobs();
        Check("A task can wait on another: it's in the pane, the other says what it holds up, and the list marks it",
            projectsPage.Detail!.WaitingOn.Any(w => w.Title == "Colours and fonts")
            && projectsPage.Rows.OfType<TaskRow>().Any(r => r.Task.Id == pages.Id && r.IsWaiting && r.WaitingTip == "Colours and fonts"));
        for (var tick = 0; tick < 20; tick++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(15);
        }
        Save("task-dependencies");
        window.Width = 1280;
        projectsPage.OpenTaskById(colourTask.Id);
        projectsPage.Detail!.FindDependencies();
        Check("The task held up says so, and can't wait on the one waiting on it", projectsPage.Detail!.BlockingText == "Holding up: Build the five pages"
            && projectsPage.Detail.DependencyChoices.All(t => t.Id != pages.Id));
        services.Projects.RemoveDependency(pages.Id, colourTask.Id);
        projectsPage.CloseTaskCommand.Execute(null);
        projectsPage.Refresh();

        // Custom fields, as Asana's: a choice with coloured options and a number, as list columns, card pills and pane rows.
        projectsPage.FieldsPart.NewFieldName = "Stage";
        projectsPage.FieldsPart.NewFieldKind = ProjectFieldsPart.FieldKinds.First(k => k.Value == Webignite.Core.Projects.FieldKind.Choice);
        projectsPage.FieldsPart.NewFieldOptions = "Not started, Doing, Waiting on client, Done";
        projectsPage.FieldsPart.AddFieldCommand.Execute(null);
        projectsPage.FieldsPart.NewFieldName = "Hours";
        projectsPage.FieldsPart.NewFieldKind = ProjectFieldsPart.FieldKinds.First(k => k.Value == Webignite.Core.Projects.FieldKind.Number);
        projectsPage.FieldsPart.AddFieldCommand.Execute(null);
        var stageField = services.Projects.Get(site.Id)!.CustomFields.First(f => f.Name == "Stage");
        var hoursField = services.Projects.Get(site.Id)!.CustomFields.First(f => f.Name == "Hours");
        projectsPage.FieldsPart.SetFieldValue(pages.Id, stageField.Id, "Doing");
        projectsPage.FieldsPart.SetFieldValue(pages.Id, hoursField.Id, "12.5");
        projectsPage.FieldsPart.SetFieldValue(colourTask.Id, stageField.Id, "Waiting on client");
        projectsPage.FieldsPart.SetFieldValue(colourTask.Id, hoursField.Id, "lots");
        Check("A number field turns down words and says why", projectsPage.Message.Contains("number", StringComparison.Ordinal));
        projectsPage.FieldsPart.SetFieldValue(colourTask.Id, hoursField.Id, "3");
        Check("Custom fields show as list columns with each task's value, choices as coloured pills",
            projectsPage.FieldsPart.FieldHeaders.Select(h => h.Name).SequenceEqual(["Stage", "Hours"])
            && projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == pages.Id).FieldCells is [{ IsPill: true, Text: "Doing" }, { Text: var hoursText }]
            && hoursText.Length > 0);
        window.Width = 1900;
        Dispatcher.UIThread.RunJobs();
        for (var tick = 0; tick < 20; tick++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(15);
        }
        Save("projects-fields");
        projectsPage.OpenTaskById(pages.Id);
        Check("The task pane has a row for each field, set as picked", projectsPage.Detail!.FieldEditors.Count == 2
            && projectsPage.Detail.FieldEditors[0].Picked?.Label == "Doing");
        projectsPage.CloseTaskCommand.Execute(null);
        projectsPage.BoardViewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("Board cards show the choices as pills", projectsPage.Columns.SelectMany(c => c.Cards).First(c => c.Task.Id == pages.Id).Pills.Single().Text == "Doing");
        Save("projects-board-fields");
        window.Width = 1280;
        projectsPage.ListViewCommand.Execute(null);
        // Take the fields off again for the checks after.
        services.Projects.RemoveField(site.Id, stageField.Id);
        services.Projects.RemoveField(site.Id, hoursField.Id);
        projectsPage.Refresh();

        // Priority and tags: set on the task page, shown on rows, and filtered by.
        projectsPage.OpenTaskById(pages.Id);
        var tagged = projectsPage.Detail!;
        tagged.Priority = ProjectsViewModel.Priorities.First(p => p.Value == Webignite.Core.Projects.TaskPriority.High);
        tagged.TagsText = "Build, hosting";
        projectsPage.Keep();
        Check("A task's priority and tags are saved", services.Projects.GetTask(pages.Id) is { Priority: Webignite.Core.Projects.TaskPriority.High } withTags
            && withTags.Tags.SequenceEqual(["Build", "hosting"]));
        projectsPage.CloseTaskCommand.Execute(null);
        projectsPage.OpenTaskById(contactForm.Task.Id);
        projectsPage.Detail!.AddTagCommand.Execute("Build");
        Check("A tag used elsewhere in the project is added with a click", services.Projects.GetTask(contactForm.Task.Id)!.Tags.SequenceEqual(["Build"]));
        projectsPage.CloseTaskCommand.Execute(null);
        projectsPage.PickTagFilter(projectsPage.TagFilters.First(t => t.Value == "Build"));
        Check("Filtering by a tag shows only its tasks", projectsPage.Rows.OfType<TaskRow>().Count() == 2 && projectsPage.HasFilter);
        projectsPage.PickPriorityFilter(ProjectsViewModel.PriorityFilters.First(p => p.Value == Webignite.Core.Projects.TaskPriority.High));
        Check("Filtering by priority as well narrows it again", projectsPage.Rows.OfType<TaskRow>().Single().Task.Id == pages.Id);
        var filteredAdd = projectsPage.Rows.OfType<AddTaskRow>().First(r => r.Section.Name == "Build");
        filteredAdd.Title = "Speed test the pages";
        filteredAdd.AddCommand.Execute(null);
        Check("A task added while filtered takes the filter, so it stays in view",
            projectsPage.Rows.OfType<TaskRow>().Any(r => r.Title == "Speed test the pages" && r.IsHigh && r.Tags.Any(t => t.Name == "Build")));
        projectsPage.ClearFilterCommand.Execute(null);
        projectsPage.PickTagFilter(projectsPage.TagFilters.First(t => t.Value == "Build"));
        Dispatcher.UIThread.RunJobs();
        Save("projects-tags");
        projectsPage.ClearFilterCommand.Execute(null);

        // My tasks: everything given to me, by when it's due; opened beside the list; the timer started from one.
        projectsPage.ShowMineCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var myTasks = projectsPage.MyRows.OfType<TaskRow>().ToList();
        Check("My tasks lists what's given to me or to nobody across projects, grouped by when it's due", projectsPage.IsMyTasks && myTasks.Count > 0
            && myTasks.All(r => Webignite.Core.Projects.ProjectRules.IsMine(r.Task, team.Me.Id) && !r.Task.Done) && projectsPage.MyRows.OfType<MyGroupRow>().Any()
            && myTasks.Any(r => r.Task.AssignedTo == team.Me.Id) && myTasks.Any(r => r.Task.AssignedTo is null)
            && myTasks.All(r => r.Task.AssignedTo != team.Partner!.Id));
        projectsPage.OpenTaskCommand.Execute(myTasks[0]);
        Check("A task opens beside My tasks", projectsPage.IsMyTasks && projectsPage.Detail?.Task.Id == myTasks[0].Task.Id);
        projectsPage.Detail!.StartTimerCommand.Execute(null);
        Check("The timer starts on a task, with its client", services.Timer.Running is { } timing
            && timing.Note.StartsWith(myTasks[0].Title, StringComparison.Ordinal) && timing.ClientId == bramleyId);
        services.Timer.Stop();
        // My own to-dos show in My tasks with what's given to me, as Asana's; the box adds one.
        projectsPage.CloseTaskCommand.Execute(null);
        projectsPage.MyTodosPart.NewTodo = "Renew the Kendal Coffee domain";
        projectsPage.MyTodosPart.AddTodoCommand.Execute(null);
        Check("My tasks lists tasks with no project beside the project ones, and the box adds one",
            projectsPage.MyRows.OfType<TodoRow>().Any(r => r.Title == "Renew the Kendal Coffee domain")
            && projectsPage.MySummary.EndsWith("to do, soonest first.", StringComparison.Ordinal));
        Check("There's no To-do page any more: to-dos live in My tasks", !Enum.GetNames<Page>().Contains("Todo"));
        // Both-tick to-dos and to-dos given away: To check with Confirm and Not done yet, Given to … with the ones you gave.
        {
            services.Projects.Everyday();
            var partnerSaid = new Webignite.Core.Projects.Stamp(team.Partner!.Id, DateTimeOffset.UtcNow.AddHours(-1));
            var toCheck = services.Store.SaveProjectTask(Webignite.Core.Projects.ProjectRules.Stamped(null, Webignite.Core.Projects.BothTick.Make(
                new Webignite.Core.Tasks.TaskItem { Id = "snap-both", Title = "Send Bramley the signed contract" }, team.Me.Id, 60, null, "snap-both")
                with { Done = true }, partnerSaid));
            var given = services.Projects.AddTask(Webignite.Core.Projects.Everyday.Give(
                new Webignite.Core.Tasks.TaskItem { Id = "snap-give", Title = "Phone the printer about the proofs" }, team.Partner.Id, null, "snap-give")).Saved!;
            projectsPage.ShowMineCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var checkRow = projectsPage.MyRows.OfType<BothTickRow>().FirstOrDefault(r => r.Task.Id == toCheck.Id);
            Check("A both-tick to-do the partner ticked waits under To check, with Confirm and Not done yet",
                checkRow is { CanCheck: true } && projectsPage.MyRows.OfType<MyGroupRow>().Any(g => g.Title == "To check")
                && checkRow.Line == $"{team.Partner.Name} says it's done");
            Check("A to-do given to the partner shows under Given to, not as one of mine",
                projectsPage.MyRows.OfType<MyGroupRow>().Any(g => g.Title == $"Given to {team.Partner.Name}")
                && projectsPage.MyRows.OfType<TaskRow>().Count(r => r.Task.Id == given.Id) == 1
                && services.Projects.Mine(team.Me.Id).All(t => t.Id != given.Id));
            Check("The Everyday list is never shown as a project", projectsPage.SharedProjects.Concat(projectsPage.PersonalProjects).All(p => p.Project.Id != Webignite.Core.Projects.Everyday.Id));
            checkRow?.NotDoneCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Save("my-tasks-both-tick");
            checkRow?.CancelSendBackCommand.Execute(null);
            services.Projects.DeleteTask(toCheck.Id);
            services.Projects.DeleteTask(given.Id);
            projectsPage.ShowMineCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
        }
        window.Width = 1900;
        for (var tick = 0; tick < 10; tick++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(15);
        }
        Save("projects-my-tasks");
        window.Width = 1280;
        projectsPage.CloseTaskCommand.Execute(null);

        // My tasks with a due date show in Planner, for the week they're due.
        var dated = services.Projects.Mine(team.Me.Id).Where(t => t.Due is not null).OrderBy(t => t.Due).First();
        var planner = WeekPage();
        while (planner.Days[0].Date > dated.Due)
            planner.PreviousWeekCommand.Execute(null);
        while (planner.Days[^1].Date < dated.Due)
            planner.NextWeekCommand.Execute(null);
        Check("My dated project tasks show in Planner", planner.Days.SelectMany(d => d.Items).Any(i => i.Item.Kind == Webignite.Core.Calendar.AgendaKind.ProjectTask
            && i.Title.StartsWith(dated.Title, StringComparison.Ordinal)));
        planner.ThisWeekCommand.Execute(null);
        MonthAgain();

        // A mail's right-click adds it to a project as a task, linked to the mail.
        Open(Page.Mail);
        if (vm.Mail.Messages.FirstOrDefault() is { } projectMail)
        {
            Wait(vm.Mail.Select(projectMail), "The mail opened");
            var addTo = vm.Mail.MessageMenu().FirstOrDefault(i => i.Header == "Make a task in a project");
            var into = addTo?.Items.FirstOrDefault(i => i.Header == "Bramley Builders new website");
            into?.Run?.Invoke().GetAwaiter().GetResult();
            Check("A mail is added to a project as a task, with the mail linked", into is not null
                && services.Projects.AllTasks(site.Id).Any(t => t.Mail?.Uid == projectMail.Summary.Uid && t.AssignedTo == team.Me.Id));
        }

        // Studio: every client a dot on a dark map, with its projects, websites and renewals circling.
        {
            Open(Page.Studio);
            var studio = (StudioViewModel)vm.Current.Page;
            Dispatcher.UIThread.RunJobs();
            var map = window.GetVisualDescendants().OfType<Webignite.Desktop.Views.StudioView>().First().Canvas;
            map.Settle();
            Check("Studio has a dot for every client, and what is done for them around it",
                studio.Stars.Count(p => p.Star.ParentId is null) >= services.Clients.List().Count && studio.Stars.Any(p => p.Star.Kind == Webignite.Core.Studio.StarKind.Project));
            Save("studio-map");
            var biggest = studio.Stars.Where(p => p.Star.ParentId is null).OrderByDescending(p => studio.Stars.Count(q => q.Star.ParentId == p.Star.Id)).First();
            studio.SelectedId = biggest.Star.Id;
            Dispatcher.UIThread.RunJobs();
            map.Settle();
            Check("Picking a client flies in to it and lists what circles it", studio.HasPicked && studio.PickedAround.Count > 0);
            Save("studio-map-client");
            studio.Demo = true;
            Dispatcher.UIThread.RunJobs();
            map.Settle();
            Check("The demo studio is a full made-up one, with no real client on it",
                studio.Stars.Count(p => p.Star.ParentId is null) == 27 && !studio.Stars.Any(p => services.Clients.List().Any(c => c.Name == p.Star.Name)));
            Save("studio-map-demo");
            studio.SelectedId = studio.Stars.First(p => p.Star.Name == "Modic Digital").Star.Id;
            Dispatcher.UIThread.RunJobs();
            map.Settle();
            Save("studio-map-demo-client");
            studio.ShowLinesCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.GetVisualDescendants().OfType<Webignite.Desktop.Views.StudioView>().First().LinesCanvas?.Settle();
            Save("studio-lines-demo");
            // Wall: a card for every client; the first turned over to show its back.
            studio.ShowWallCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var wallPanel = window.GetVisualDescendants().OfType<Webignite.Desktop.Views.StudioView>().First().WallPanel;
            wallPanel?.Settle();
            wallPanel?.Turn(0, toBack: true);
            Dispatcher.UIThread.RunJobs();
            Check("The wall has a card for every client in the demo studio", studio.Wall.Count == 27 && wallPanel is { IsEffectivelyVisible: true }
                && wallPanel.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Any(t => t.Text == "G3" && t.IsEffectivelyVisible));
            Save("studio-wall-demo");
            // A planet dragged somewhere stays there, and Reset layout puts it back.
            {
                studio.ShowMapCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                var modic = studio.Stars.First(p => p.Star.Name == "Modic Digital");
                map.Drag(modic.Star.Id, -0.7, -0.55);
                Dispatcher.UIThread.RunJobs();
                map.Settle();
                var there = studio.Stars.First(p => p.Star.Name == "Modic Digital");
                Check("A planet dragged to a place stays there, and a link offers to reset the layout",
                    Math.Abs(there.X + 0.7) < 0.001 && Math.Abs(there.Y + 0.55) < 0.001 && studio.HasMoved
                    && window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Any(b => b.Content as string == "Reset layout" && b.IsEffectivelyVisible));
                Save("studio-map-dragged");
                studio.ResetLayoutCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Check("Reset layout puts it back", studio.Stars.First(p => p.Star.Name == "Modic Digital") == modic && !studio.HasMoved);
            }
            // The same with a real pointer: press on a planet, drag, let go. It stays where it was dropped, and one
            // click on a client does not fly in; a double click does.
            {
                studio.SelectedId = null;
                Dispatcher.UIThread.RunJobs();
                map.Settle();
                Dispatcher.UIThread.RunJobs();
                var g3 = studio.Stars.First(p => p.Star.Name == "G3");
                Point OnWindow(string id) => map.TranslatePoint(map.PlaceOnScreen(id)!.Value, window)!.Value;
                var from = OnWindow(g3.Star.Id);
                var to = new Point(from.X + 140, from.Y - 90);
                window.MouseDown(from, Avalonia.Input.MouseButton.Left);
                for (var step = 1; step <= 6; step++)
                    window.MouseMove(new Point(from.X + (to.X - from.X) * step / 6, from.Y + (to.Y - from.Y) * step / 6), Avalonia.Input.RawInputModifiers.LeftMouseButton);
                window.MouseUp(to, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                map.Settle();
                Dispatcher.UIThread.RunJobs();
                var dropped = studio.Stars.First(p => p.Star.Name == "G3");
                var now = OnWindow(g3.Star.Id);
                // Up by 90 pixels exactly, and well to the right. (How far right in pixels depends on the page's width,
                // which in this narrow window grows when the Reset layout link appears.)
                Check("A planet dragged with the pointer stays where it is dropped",
                    studio.HasMoved && dropped.X > g3.X + 0.15 && dropped.Y < g3.Y - 0.15 && Math.Abs(now.Y - to.Y) < 4);
                Check("Dragging a planet does not pick it", studio.SelectedId is null);
                // One click: nothing. Two: flies in.
                window.MouseDown(now, Avalonia.Input.MouseButton.Left);
                window.MouseUp(now, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                var afterOne = studio.SelectedId;
                window.MouseDown(now, Avalonia.Input.MouseButton.Left);
                window.MouseUp(now, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Check("One click on a client does nothing, and a double click flies in to it", afterOne is null && studio.SelectedId == g3.Star.Id);
                map.Settle();
                Save("studio-map-flown-in");
                studio.SelectedId = null;
                studio.ResetLayoutCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
            }
            // Present: a copy filling the screen. Esc lets go of a picked client first, then closes it; so does Close.
            {
                studio.ShowMapCommand.Execute(null);
                var presenting = Webignite.Desktop.Views.StudioView.PresentingWindow(services, studio);
                var presentingClosed = false;
                presenting.Closed += (_, _) => presentingClosed = true;
                presenting.WindowState = Avalonia.Controls.WindowState.Normal;
                presenting.Width = 1280;
                presenting.Height = 760;
                presenting.Show();
                Dispatcher.UIThread.RunJobs();
                var shownPage = (StudioViewModel)((Webignite.Desktop.Views.StudioView)presenting.Content!).DataContext!;
                ((Webignite.Desktop.Views.StudioView)presenting.Content!).Canvas.Settle();
                Check("Presenting shows the same picture, with the demo studio kept", shownPage.Presenting && shownPage.Demo && shownPage.IsMap);
                SaveWindow(presenting, "studio-present");
                void Esc() => presenting.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Escape });
                shownPage.SelectedId = shownPage.Stars[0].Star.Id;
                Esc();
                Dispatcher.UIThread.RunJobs();
                Check("While presenting, Esc with a client picked lets go of it and stays open", shownPage.SelectedId is null && !presentingClosed);
                Esc();
                Dispatcher.UIThread.RunJobs();
                Check("While presenting, Esc with nothing picked closes the window", presentingClosed);
                var again = Webignite.Desktop.Views.StudioView.PresentingWindow(services, studio);
                var againClosed = false;
                again.Closed += (_, _) => againClosed = true;
                again.WindowState = Avalonia.Controls.WindowState.Normal;
                again.Show();
                Dispatcher.UIThread.RunJobs();
                var closeButton = again.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.Name == "ClosePresenting");
                closeButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Check("While presenting, the Close button closes the window", closeButton.IsEffectivelyVisible || againClosed ? againClosed : false);
            }
            studio.ShowMapCommand.Execute(null);
            studio.Demo = false;
            studio.SelectedId = null;
            Dispatcher.UIThread.RunJobs();
            // Lines: each running project as a line, a stop for each heading, a marker where the work has got to.
            studio.ShowLinesCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var studioView = window.GetVisualDescendants().OfType<Webignite.Desktop.Views.StudioView>().First();
            studioView.LinesCanvas?.Settle();
            Check("Lines draws each running project with its headings as stops",
                studio.Lines.Count >= 1 && studio.Lines.Any(l => l.Stops.Count >= 4 && l.Stops[^1].Name == "Done")
                && studioView.LinesCanvas is { IsEffectivelyVisible: true });
            Save("studio-lines");
            studio.ShowMapCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Check("Back on the map, the lines are let go", studioView.LinesCanvas is null);
        }

        // A repeating task ticked off comes back; a project kept as a template starts another.
        Open(Page.Projects);
        projectsPage.OpenProject(site.Id);
        var repeating = projectsPage.Rows.OfType<TaskRow>().First(r => r.Title == "Get the logo and photos from Peter");
        projectsPage.OpenTaskById(repeating.Task.Id);
        projectsPage.Detail!.Repeat = ProjectsViewModel.Repeats.First(r => r.Value == Webignite.Core.Projects.TaskRepeat.Weekly);
        projectsPage.CloseTaskCommand.Execute(null);
        projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == repeating.Task.Id).Done = true;
        Check("Ticking off a weekly task keeps the one task, done until its next week", projectsPage.Rows.OfType<TaskRow>().Count(r => r.Title == repeating.Title) == 1
            && projectsPage.Rows.OfType<TaskRow>().Any(r => r.Title == repeating.Title && r.Done && r.Task.BackOn is not null
            // Its next due date is a whole number of weeks on, whatever today is (the task's date is a fixed one).
            && r.Task.Due > repeating.Task.Due && (r.Task.Due!.Value.DayNumber - repeating.Task.Due!.Value.DayNumber) % 7 == 0 && r.Repeats));
        projectsPage.SaveAsTemplateCommand.Execute(null);
        Check("A project is kept as a template", projectsPage.Templates.Any(t => t.Name == "Bramley Builders new website" && t.Headings.Count == 3));
        projectsPage.NewProjectName = "Kendal Coffee website";
        projectsPage.NewFromTemplate(projectsPage.Templates.First());
        Dispatcher.UIThread.RunJobs();
        Check("A new project from a template has its headings and tasks, none done or given to anyone", projectsPage.EditName == "Kendal Coffee website"
            && projectsPage.Sections.Select(x => x.Name).Skip(1).SequenceEqual(["Design", "Build", "Launch"])
            && projectsPage.Rows.OfType<TaskRow>().Any() && projectsPage.Rows.OfType<TaskRow>().All(r => !r.Done && r.Task.AssignedTo is null));
        Check("A new project from a template has no due date of its own", projectsPage.EditDue is null);
        Check("A repeating task ticked off for now is still in a template, once",
            projectsPage.Rows.OfType<TaskRow>().Count(r => r.Title == repeating.Title) == 1);
        Save("projects-template");

        // Planner's menu (the Planner column behind More, and Planner's list on the dock): each running project by name,
        // then Templates. My tasks are My day, above.
        MenuEntry InPlannerMenu(Func<MenuEntry, bool> which)
        {
            if (!vm.MenuPart.IsMenuOpen)
                vm.MenuPart.ToggleMenuCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            return vm.MenuPart.MenuColumns.First(c => c.Title == "Planner").Entries.First(which);
        }
        var links = vm.Sidebar.PlannerItems.OfType<ProjectLink>().ToList();
        Check("Planner's menu lists All projects, each running project and Templates under Projects, and no My tasks of its own",
            links.Select(l => l.Title).SequenceEqual(["All projects", "Bramley Builders new website", "Webignite SEO month", "Kendal Coffee website", "Templates"])
            || (links.All(l => l.Kind != ProjectLinkKind.MyTasks) && links.Last().Kind == ProjectLinkKind.Templates
                && links.Any(l => l.Title == "Kendal Coffee website") && links.Any(l => l.Title == "Bramley Builders new website")));
        Check("The project open on the page is the one marked in Planner's menu", vm.SelectedNav is ProjectLink { Title: "Kendal Coffee website" }
            && InPlannerMenu(e => e.Title == "Kendal Coffee website").IsCurrent);
        vm.MenuPart.PickFromMenuCommand.Execute(InPlannerMenu(e => e.Title == "Bramley Builders new website"));
        Dispatcher.UIThread.RunJobs();
        Check("A project picked from Planner's menu opens it, and closes the menu", !vm.MenuPart.IsMenuOpen && projectsPage.EditName == "Bramley Builders new website" && vm.SelectedNav is ProjectLink { Title: "Bramley Builders new website" });
        projectsPage.GoToMyDayCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("My tasks on the list of projects opens My day", vm.Selected.Key == Page.Home && vm.Current.Page is ProjectsViewModel { IsMyDay: true, IsMyTasks: true });
        Open(Page.Projects);
        Dispatcher.UIThread.RunJobs();
        vm.MenuPart.PickFromMenuCommand.Execute(InPlannerMenu(e => e.Item is ProjectLink { Kind: ProjectLinkKind.Templates }));
        Dispatcher.UIThread.RunJobs();
        Check("Templates in Planner's menu opens the gallery: my templates and the ones that come with the app", projectsPage.GalleryPart.IsGallery
            && projectsPage.GalleryPart.GalleryCards.Count == projectsPage.Templates.Count + Webignite.Core.Projects.BuiltInTemplates.All.Count
            && vm.SelectedNav is ProjectLink { Kind: ProjectLinkKind.Templates });
        window.Width = 1920;
        window.Height = 1080;
        Dispatcher.UIThread.RunJobs();
        Save("template-gallery");
        projectsPage.GalleryPart.ShowCategory(Webignite.Core.Projects.BuiltInTemplates.Marketing);
        Check("A category shows only its templates, its chip picked", projectsPage.GalleryPart.GalleryCards.All(c => c.Category == "Marketing")
            && projectsPage.GalleryPart.GalleryChips.Single(c => c.IsOn).Name == "Marketing");
        projectsPage.GalleryPart.ShowCategory(ProjectGalleryPart.AllTemplates);
        projectsPage.GalleryPart.GalleryCards.First(c => c.Name == "Web design process").OpenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("A template opens to show its headings and tasks, ready to name", projectsPage.GalleryPart.IsPreviewing && projectsPage.GalleryPart.PreviewHeadings.Count == 5
            && projectsPage.GalleryPart.PreviewName == "Web design process");
        Save("template-preview");
        projectsPage.GalleryPart.PreviewName = "Fairfield Physio website";
        projectsPage.GalleryPart.UseTemplateCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var fromGallery = services.Projects.Projects().First(p => p.Name == "Fairfield Physio website");
        Check("Use template makes the project with its headings, tasks, colour and icon, and opens it", projectsPage.EditName == "Fairfield Physio website"
            && services.Projects.Headings(fromGallery.Id).Count == 5 && services.Projects.AllTasks(fromGallery.Id).Count > 15
            && fromGallery is { Icon: "PageLayout", Colour: "Blue" });
        services.Projects.Delete(fromGallery.Id);
        // A project made blank (as from a client's page) takes a template once: Use a template opens the gallery
        // for it, and the template lays its columns and tasks on the board; then the button goes.
        var blank = services.Projects.Add(new Webignite.Core.Projects.Project { Id = Webignite.Core.Projects.ProjectRules.NewId(), Name = "Black Orange Website" }).Saved!;
        projectsPage.OpenProject(blank.Id);
        Dispatcher.UIThread.RunJobs();
        Check("A blank project offers Use a template", projectsPage.CanUseTemplate);
        projectsPage.UseTemplateHereCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("Use a template opens the gallery for that project, websites first", projectsPage.GalleryPart is { IsGallery: true, IsApplying: true, ApplyHeading: "Pick a template for Black Orange Website" }
            && Webignite.Core.Projects.BuiltInTemplates.Categories[0] == "Websites");
        Save("template-gallery-for-a-project");
        projectsPage.GalleryPart.GalleryCards.First(c => c.Name == "Website design and build").OpenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The opened template offers Use on the project, with no name to type and no question on an empty board",
            projectsPage.GalleryPart is { ApplyWords: "Use on Black Orange Website", ApplyEmpty: true, IsStartingNew: false });
        Save("template-preview-for-a-project");
        projectsPage.GalleryPart.UseTemplateCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The template is laid on the project's board, once: the button goes", projectsPage.EditName == "Black Orange Website" && !projectsPage.CanUseTemplate
            && services.Projects.Headings(blank.Id).Count == 8 && services.Projects.Get(blank.Id)?.Template == "Website design and build");
        Save("template-laid-on-a-project");
        services.Projects.Delete(blank.Id);
        window.Width = 1280;
        window.Height = 860;
        Dispatcher.UIThread.RunJobs();
        vm.SelectedNav = vm[Page.Projects];
        Open(Page.Overview);
        Check("Another page takes the mark off the project entries", vm.SelectedNav is Module { Key: Page.Overview });

        // Planner: its button on the dock opens My day, and its menu has its own pages with Home first.
        Check("The main menus have a Planner entry and no Projects or Planning groups",
            vm.Sidebar.Items.OfType<SectionLink>().Any(l => l.Title == "Planner")
            && !vm.Sidebar.Items.OfType<Module>().Any(m => m.InPlanner)
            && !vm.Sidebar.Items.OfType<NavGroup>().Any(g => g.Key is "projects" or "planning"));
        vm.MenuPart.PickFromMenuCommand.Execute(vm.MenuPart.Dock.Single(e => e.PageKey == "Home"));
        Dispatcher.UIThread.RunJobs();
        var myDayPage = (ProjectsViewModel)vm.Current.Page;
        Check("Planner on the dock opens My day, and Planner's menu has My day, Projects, Lists, Calendar, Briefs, Find a time, Renewals and, tucked at the end, Time (Inbox waits for someone to share with)",
            vm.Selected.Key == Page.Home && vm.Selected.InPlanner && myDayPage.IsMyDay && myDayPage.IsMyTasks
            && vm.Sidebar.PlannerItems.OfType<Module>().Select(m => m.Title).SequenceEqual(["My day", "Projects", "Lists", "Calendar", "Briefs", "Find a time", "Renewals", "Time"])
            && !vm.Sidebar.PlannerItems.OfType<ProjectLink>().Any(l => l.Kind == ProjectLinkKind.MyTasks));
        Check("My day says the day, then lists my tasks by when they're due, with nothing of the old Home left", myDayPage.MyHeading == "My day"
            && myDayPage.MyDayLine.EndsWith(DateTime.Today.ToString("dddd d MMMM", System.Globalization.CultureInfo.CurrentCulture) + ".", StringComparison.Ordinal)
            && myDayPage.MyRows.OfType<MyGroupRow>().Any() && myDayPage.TabTitle == "My day");
        services.Store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "myday-call", Title = "Call with Peter about the gallery", Date = DateOnly.FromDateTime(DateTime.Today),
            Start = new TimeOnly(15, 0), End = new TimeOnly(15, 30), Location = "Zoom", JoinLink = "https://zoom.us/j/5550100300" });
        myDayPage.Refresh();
        myDayPage.ShowMine();
        Check("My day lists today's meetings above the tasks, with Join for one held online",
            myDayPage.TodayMeetings.Any(m => m.Title == "Call with Peter about the gallery" && m.CanJoin) && myDayPage.HasTodayMeetings);
        window.Width = 1920;
        window.Height = 1080;
        Dispatcher.UIThread.RunJobs();
        Save("planner-home");
SaveLooks("planner-home");
        services.Store.DeleteEvent("myday-call");
        window.Width = 1280;
        window.Height = 860;
        Dispatcher.UIThread.RunJobs();
        var weekInCalendar = WeekPage();
        Check("The week is inside Calendar, in Planner", vm.Selected.Title == "Calendar" && vm.Selected.InPlanner
            && vm.Sidebar.PlannerItems.OfType<Module>().All(m => m.Title != "Week"));
        Check("Week's list without a day has project tasks as well as tasks with no project",
            weekInCalendar.Unplanned.Any(u => u.About == "No project") && weekInCalendar.Unplanned.Any(u => u.About != "No project"));
        {
            // A day before the task's start can't be its due date: Week says so instead of the pick quietly not taking.
            var weekPage = weekInCalendar;
            var undated = weekPage.Unplanned.First(u => u.About != "No project");
            var undatedTask = services.Projects.Mine(services.Me().Id).First(t => t.Due is null && t.Title == undated.Title);
            services.Projects.ChangeTask(undatedTask.Id, t => t with { Start = DateOnly.FromDateTime(DateTime.Today).AddDays(60) });
            weekPage.Refresh();
            var again = weekPage.Unplanned.First(u => u.Title == undated.Title && u.About != "No project");
            again.PlanFor = again.Days[0];
            Check("Week shows why a day picked for a task didn't take", weekPage.Message.Contains("before the start date", StringComparison.Ordinal)
                && services.Projects.GetTask(undatedTask.Id)!.Due is null);
            services.Projects.ChangeTask(undatedTask.Id, t => t with { Start = undatedTask.Start });
            weekPage.Refresh();
        }
        MonthAgain();
        window.Width = 1280;
        window.Height = 860;
        Open(Page.Overview);

        // A project's header as Asana's: its coloured square, a star and how it's going.
        projectsPage.OpenProject(site.Id);
        Open(Page.Projects);
        projectsPage.PickColourCommand.Execute("Aqua");
        projectsPage.PickIconCommand.Execute("Star");
        projectsPage.SetHealthCommand.Execute(Webignite.Core.Projects.ProjectHealth.AtRisk);
        var webignite = services.Projects.Projects().First(p => p.Name == "Webignite SEO month");
        projectsPage.OpenProject(webignite.Id);
        projectsPage.ToggleFavouriteCommand.Execute(null);
        projectsPage.OpenProject(site.Id);
        Dispatcher.UIThread.RunJobs();
        var stored = services.Projects.Get(site.Id)!;
        Check("A project keeps the colour, icon and status picked in its header", stored is { Colour: "Aqua", Icon: "Star", Health: Webignite.Core.Projects.ProjectHealth.AtRisk }
            && projectsPage.HealthText == "At risk");
        var projectLinks = vm.Sidebar.PlannerItems.OfType<ProjectLink>().Where(l => l.Kind == ProjectLinkKind.Project).ToList();
        Check("Planner's menu shows each project's coloured square, starred ones first", projectLinks.First().Title == "Webignite SEO month"
            && projectLinks.Single(l => l.Id == site.Id) is { TileColour: "Aqua", TileIcon: "Star", HasTile: true });
        window.Width = 1920;
        window.Height = 1080;
        Dispatcher.UIThread.RunJobs();
        Save("project-header");

        // Drag and drop, with the mouse as a person would: press, move, let go. A press without a move still clicks.
        {
            Point Centre(Avalonia.Controls.Control c, double up = 0.5) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height * up), window) ?? default;
            void Press(Point at) => window.MouseDown(at, Avalonia.Input.MouseButton.Left);
            void MoveTo(Point from, Point to)
            {
                for (var step = 1; step <= 6; step++)
                    window.MouseMove(new Point(from.X + (to.X - from.X) * step / 6, from.Y + (to.Y - from.Y) * step / 6), Avalonia.Input.RawInputModifiers.LeftMouseButton);
                Dispatcher.UIThread.RunJobs();
            }
            void Let(Point at)
            {
                window.MouseUp(at, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            void DragOnto(Avalonia.Controls.Control from, Avalonia.Controls.Control to, double up)
            {
                var start = Centre(from);
                var end = Centre(to, up);
                Press(start);
                MoveTo(start, end);
                Let(end);
            }
            Avalonia.Controls.Control Row(Avalonia.Controls.ItemsControl list, object item) => list.ContainerFromItem(item)!;

            var time = vm.Sidebar.PlannerItems.OfType<Module>().First(m => m.Key == Page.Time);
            var week = vm.Sidebar.PlannerItems.OfType<Module>().First(m => m.Key == Page.Calendar);
            vm.Sidebar.MoveTo(time, week, below: false);
            Dispatcher.UIThread.RunJobs();
            var planKeys = vm.Sidebar.PlannerItems.OfType<Module>().Select(m => m.Key).ToList();
            Check("A page under Plan moved above another goes there", planKeys.IndexOf(Page.Time) == planKeys.IndexOf(Page.Calendar) - 1);
            Check("Diary isn't in Planner's menu: it's a view of the Calendar", vm.Sidebar.PlannerItems.OfType<Module>().All(m => m.Key != Page.Diary));
            Check("To-do isn't in Planner's menu: its to-dos show in My tasks", vm.Sidebar.PlannerItems.OfType<Module>().All(m => m.Title != "To-do"));
            Open(Page.Calendar);

            // A task dragged in a project's list.
            var dragMe = services.Projects.AddTask(new Webignite.Core.Projects.ProjectTask { Id = "snap-drag", ProjectId = site.Id, Title = "Drag me to SEO" }).Saved!;
            Open(Page.Projects);
            projectsPage.OpenProject(site.Id);
            Dispatcher.UIThread.RunJobs();
            var taskList = window.GetVisualDescendants().OfType<Avalonia.Controls.ItemsControl>().First(c => c.Name == "TaskList");
            var dragRow = projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == dragMe.Id);
            var firstRow = projectsPage.Rows.OfType<TaskRow>().First();
            DragOnto(Row(taskList, dragRow), Row(taskList, firstRow), 0.2);
            Check("A task dragged above the first task lands first", projectsPage.Rows.OfType<TaskRow>().First().Task.Id == dragMe.Id);
            services.Projects.DeleteTask(dragMe.Id);
            projectsPage.Refresh();
            Dispatcher.UIThread.RunJobs();

            // Headings drag in the list, and as columns on the board; one order serves both. Tall, so every heading shows.
            window.Height = 1300;
            Dispatcher.UIThread.RunJobs();
            List<string> HeadingNames() => [.. projectsPage.Rows.OfType<SectionRow>().Where(r => r.IsHeading).Select(r => r.Name)];
            var launch = projectsPage.Rows.OfType<SectionRow>().First(r => r.Name == "Launch");
            var designHeading = projectsPage.Rows.OfType<SectionRow>().First(r => r.Name == "Design");
            taskList.ScrollIntoView(designHeading);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            DragOnto(Row(taskList, launch), Row(taskList, designHeading), 0.2);
            Check("A heading dragged above another moves there with its tasks", HeadingNames().SequenceEqual(["Launch", "Design", "Build"])
                && projectsPage.Sections.First(r => r.Name == "Launch").Tasks.Count == 2);
            projectsPage.BoardViewCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var board = window.GetVisualDescendants().OfType<Avalonia.Controls.ItemsControl>().First(c => c.Name == "Board");
            var buildColumn = projectsPage.Columns.First(c => c.Section.Name == "Build");
            var launchColumn = projectsPage.Columns.First(c => c.Section.Name == "Launch");
            var columnTop = Row(board, buildColumn).TranslatePoint(new Point(Row(board, buildColumn).Bounds.Width / 2, 14), window) ?? default;
            var launchLeft = Row(board, launchColumn).TranslatePoint(new Point(10, 14), window) ?? default;
            Press(columnTop);
            MoveTo(columnTop, launchLeft);
            Save("drag-board-column");
            Let(launchLeft);
            Check("A board column dragged to the left of another moves there, and the list follows", HeadingNames().SequenceEqual(["Build", "Launch", "Design"]));
            projectsPage.ListViewCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            // Ctrl+click picks two tasks; dragging one takes both, in their order.
            var coloursRow = projectsPage.Rows.OfType<TaskRow>().First(r => r.Title == "Colours and fonts");
            var speed = projectsPage.Rows.OfType<TaskRow>().First(r => r.Title == "Speed test the pages");
            foreach (var pick in new[] { coloursRow, speed })
            {
                var p = Centre(Row(taskList, pick), 0.5);
                p = p.WithX(p.X - Row(taskList, pick).Bounds.Width / 2 + 20);
                window.MouseDown(p, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.Control);
                window.MouseUp(p, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
            }
            Check("Ctrl+click picks tasks to drag together", projectsPage.PickedCount == 2 && coloursRow.IsPicked && speed.IsPicked);
            var designAdd = projectsPage.Rows.OfType<AddTaskRow>().First(a => a.Section.Name == "Design");
            var start = Centre(Row(taskList, coloursRow));
            Press(start);
            MoveTo(start, Centre(Row(taskList, designAdd), 0.2));
            Save("drag-picked-tasks");
            Let(Centre(Row(taskList, designAdd), 0.2));
            var designTasks = projectsPage.Sections.First(r => r.Name == "Design").Tasks.Select(t => t.Title).ToList();
            Check("Both picked tasks land at the end of Design, in their order", designTasks.TakeLast(2).SequenceEqual(["Colours and fonts", "Speed test the pages"]));

            projectsPage.ClearPicks();
            // Subtasks: a task dragged onto the open task's subtasks becomes one; dragged back to the list, a task again.
            var wireframes = projectsPage.Rows.OfType<TaskRow>().First(r => r.Title == "Wireframes for the home page");
            projectsPage.OpenTaskById(wireframes.Task.Id);
            Dispatcher.UIThread.RunJobs();
            var area = window.GetVisualDescendants().OfType<Avalonia.Controls.StackPanel>().First(c => c.Name == "SubtaskArea");
            var speedRow = projectsPage.Rows.OfType<TaskRow>().First(r => r.Title == "Speed test the pages");
            var subsBefore = projectsPage.Detail!.Subtasks.Count;
            DragOnto(Row(taskList, speedRow), area, 0.5);
            Check("A task dragged onto the open task's subtasks becomes its last subtask", projectsPage.Detail.Subtasks.Count == subsBefore + 1
                && projectsPage.Detail.Subtasks[^1].Title == "Speed test the pages" && services.Projects.GetTask(speedRow.Task.Id)?.ParentId == wireframes.Task.Id);
            var subList = window.GetVisualDescendants().OfType<Avalonia.Controls.ItemsControl>().First(c => c.Name == "SubtaskList");
            Dispatcher.UIThread.RunJobs();
            DragOnto(Row(subList, projectsPage.Detail.Subtasks[^1]), Row(subList, projectsPage.Detail.Subtasks[0]), 0.2);
            Check("A subtask dragged above the first one moves there", projectsPage.Detail.Subtasks[0].Title == "Speed test the pages");
            var firstTask = projectsPage.Rows.OfType<TaskRow>().First(r => r.Section?.Name == "Build");
            start = Centre(Row(subList, projectsPage.Detail.Subtasks[0]));
            Press(start);
            MoveTo(start, Centre(Row(taskList, firstTask)));
            Save("drag-subtask-out");
            Let(Centre(Row(taskList, firstTask)));
            Check("A subtask dragged onto the list becomes a task there", services.Projects.GetTask(speedRow.Task.Id) is { ParentId: null } back
                && projectsPage.Sections.First(r => r.Name == "Build").Tasks[0].Id == back.Id && projectsPage.Detail.Subtasks.Count == subsBefore);
            projectsPage.CloseTaskCommand.Execute(null);
            window.Height = 1080;
            Dispatcher.UIThread.RunJobs();

            // The List tab as Asana's: folding headings, subtasks opened out under their task, sort and group.
            var designRow = projectsPage.Rows.OfType<SectionRow>().First(r => r.Name == "Design");
            designRow.FoldCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Check("A heading folds up to its name, and stays folded", projectsPage.Rows.OfType<SectionRow>().First(r => r.Name == "Design").IsFolded
                && projectsPage.Rows.OfType<TaskRow>().All(r => r.Section?.Name != "Design") && projectsPage.Layout.Folded.Count == 1);
            projectsPage.Rows.OfType<SectionRow>().First(r => r.Name == "Design").FoldCommand.Execute(null);
            var withSubs = projectsPage.Rows.OfType<TaskRow>().First(r => r.HasSubtasks);
            withSubs.ExpandCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Check("A task's arrow shows its subtasks under it, set in", projectsPage.Rows.OfType<TaskRow>().Any(r => r.IsSubtask));
            window.Width = 1920;
            Dispatcher.UIThread.RunJobs();
            Save("list-tab");
            projectsPage.SortByCommand.Execute(Webignite.Core.Projects.TaskSort.DueDate);
            Check("Sorting by due date orders each heading and turns dragging into order off", !projectsPage.CanReorder && projectsPage.SortText == "Sort: Due date");
            projectsPage.GroupByCommand.Execute(Webignite.Core.Projects.TaskGroup.Assignee);
            Dispatcher.UIThread.RunJobs();
            Check("Grouping by assignee makes a group per person", projectsPage.Rows.OfType<SectionRow>().Select(r => r.Title).Contains("No one")
                && projectsPage.Rows.OfType<SectionRow>().All(r => r.IsMadeGroup) && projectsPage.Columns.All(c => c.Section.IsSection));
            Save("list-grouped");
            projectsPage.GroupByCommand.Execute(Webignite.Core.Projects.TaskGroup.Sections);
            projectsPage.SortByCommand.Execute(Webignite.Core.Projects.TaskSort.None);
            withSubs = projectsPage.Rows.OfType<TaskRow>().First(r => r.HasSubtasks);
            withSubs.ExpandCommand.Execute(null);
            projectsPage.BoardViewCommand.Execute(null);
            projectsPage.OpenProject("snap-seo");
            Dispatcher.UIThread.RunJobs();
            var seoOnList = projectsPage.IsList;
            projectsPage.OpenProject(site.Id);
            Dispatcher.UIThread.RunJobs();
            Check("Each project keeps its own list or board", seoOnList && projectsPage.IsBoard);
            projectsPage.ListViewCommand.Execute(null);

            // Attachments, as Asana's: a picture attached shows in the task pane, becomes the card's cover, and is in Files.
            var shotPath = Path.Combine(data, "Shopfront.png");
            File.WriteAllBytes(shotPath, logo);
            var briefPath = Path.Combine(data, "Brief.pdf");
            File.WriteAllBytes(briefPath, new byte[12_000]);
            var coloursTask = projectsPage.Rows.OfType<TaskRow>().First(r => r.Title == "Colours and fonts");
            projectsPage.OpenTaskById(coloursTask.Task.Id);
            projectsPage.FilesPart.Attach(coloursTask.Task.Id, [shotPath, briefPath]);
            var attachedUntil = DateTime.UtcNow.AddSeconds(5);
            while (projectsPage.Detail!.Attachments.Any(a => a.IsPicture && !a.HasPicture) && DateTime.UtcNow < attachedUntil)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            Check("Files attached show in the task pane, the picture shown small", projectsPage.Detail.Attachments.Count == 2
                && projectsPage.Detail.Attachments.Any(a => a.IsPicture && a.HasPicture && a.IsCover));
            Check("A paperclip in the list counts the files", projectsPage.Rows.OfType<TaskRow>().First(r => r.Title == "Colours and fonts").AttachmentCount == "2");
            Save("task-attachments");
            projectsPage.BoardViewCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var coverCard = projectsPage.Columns.SelectMany(c => c.Cards).First(r => r.Title == "Colours and fonts");
            var coverUntil = DateTime.UtcNow.AddSeconds(5);
            while (coverCard.Cover?.HasPicture != true && DateTime.UtcNow < coverUntil)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            Check("The picture is the card's cover on the board", coverCard.HasCover && coverCard.Cover?.HasPicture == true);
            Save("board-cover");
            projectsPage.FilesViewCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Check("The Files tab lists every file in the project, with its task", projectsPage.IsFiles && !projectsPage.IsList && !projectsPage.IsBoard
                && projectsPage.FilesPart.ProjectFiles.Count == 2 && projectsPage.FilesPart.ProjectFiles.All(f => f.TaskTitle == "Colours and fonts"));
            Save("project-files");
            var pdfRow = projectsPage.FilesPart.ProjectFiles.First(f => !f.IsPicture);
            pdfRow.RemoveCommand.Execute(null);
            Check("Removing a file takes it off the task and out of Files", projectsPage.FilesPart.ProjectFiles.Count == 1
                && services.Projects.GetTask(coloursTask.Task.Id)!.Attachments.Count == 1);
            // Files dropped from Windows on a task's row: it lights up while they're over it, and they're attached to it.
            projectsPage.ListViewCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var dropRow = projectsPage.Rows.OfType<TaskRow>().First(r => r.Title == "Build the five pages");
            var dropBorder = window.GetVisualDescendants().OfType<Avalonia.Controls.Border>()
                .First(b => b.DataContext == dropRow && b.Classes.Contains("taskrow") && b.IsEffectivelyVisible);
            dropBorder.Classes.Add("filedrop");
            Save("list-file-drop");
            dropBorder.Classes.Remove("filedrop");
            projectsPage.FilesPart.AttachTo(dropRow, [briefPath]);
            var dropped = services.Projects.GetTask(dropRow.Task.Id)!;
            Check("Files dropped on a task's row are attached to it, and it says so", dropped.Attachments.Count == 1
                && projectsPage.Message == "Attached Brief.pdf to Build the five pages.");
            services.Projects.Detach(dropRow.Task.Id, dropped.Attachments[0].Id);
            // Comments and All activity, as Asana's: a comment posted shows in the feed and counts in the list.
            projectsPage.ListViewCommand.Execute(null);
            projectsPage.OpenTaskById(coloursTask.Task.Id);
            Dispatcher.UIThread.RunJobs();
            var talk = projectsPage.Detail!;
            talk.NewComment = "Jaco, the client prefers the darker green. Can you swap it?";
            talk.PostCommentCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Check("A comment posted shows in the task's feed, by me, today", talk.Feed.Count == 1 && talk.Feed[0].IsComment && talk.Feed[0].When.StartsWith("Today", StringComparison.Ordinal)
                && talk.NewComment.Length == 0);
            Check("A speech bubble in the list counts the comments", projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == coloursTask.Task.Id).CommentCount == 1);
            talk.ShowAllActivityCommand.Execute(null);
            Check("All activity adds what happened: attached, removed, and the comment", talk.Feed.Count > 1
                && talk.Feed.Any(f => f.Text.StartsWith("attached", StringComparison.Ordinal)) && talk.Feed.Any(f => f.IsComment));
            window.Width = 1920;
            window.Height = 1300;
            Dispatcher.UIThread.RunJobs();
            var paneScroll = window.GetVisualDescendants().OfType<Avalonia.Controls.Border>().First(b => b.Name == "TaskPane")
                .GetVisualDescendants().OfType<Avalonia.Controls.ScrollViewer>().First();
            paneScroll.Offset = new Vector(0, 10_000);
            Dispatcher.UIThread.RunJobs();
            Save("task-activity");
            // Likes, followers and @mentions, as Asana's.
            talk.ShowCommentsCommand.Execute(null);
            talk.ToggleLikeCommand.Execute(null);
            talk.Feed[0].ToggleLikeCommand.Execute(null);
            var partnerName = services.Team().Partner!.Name;
            talk.NewComment = "Thanks @" + partnerName[..2];
            Dispatcher.UIThread.RunJobs();
            Check("Typing @ and the start of a name suggests who to mention", talk.MentionSuggestions.Contains(partnerName));
            Check("A liked task and comment show the thumbs-up with a count, and I follow the task I made",
                talk.ILikeIt && talk.LikeCount == "1" && talk.Feed[0].ILikeIt && talk.Feed[0].LikeCount == "1" && talk.IFollow);
            paneScroll.Offset = new Vector(0, 10_000);
            Dispatcher.UIThread.RunJobs();
            Save("task-likes");
            talk.MentionCommand.Execute(partnerName);
            Check("Picking who to mention finishes their name", talk.NewComment == $"Thanks @{partnerName} " && !talk.HasMentionSuggestions);
            talk.NewComment = "";
            paneScroll.Offset = default;
            window.Height = 1080;
            talk.ShowCommentsCommand.Execute(null);
            talk.Feed[0].DeleteCommand.Execute(null);
            Check("Deleting my comment takes it out of the feed and the list's count", talk.Feed.Count == 0
                && projectsPage.Rows.OfType<TaskRow>().First(r => r.Task.Id == coloursTask.Task.Id).CommentCount == 0);
            projectsPage.CloseTaskCommand.Execute(null);
            projectsPage.ListViewCommand.Execute(null);
            window.Width = 1920;
            Dispatcher.UIThread.RunJobs();

            vm.Sidebar.ResetCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

        }

        // Asana's own looks, light and dark: Home, a project, and its colour and icon picker.
        Check("Asana's 16 colours and 32 icons each have a brush and a drawing", Webignite.Core.Projects.ProjectLooks.Colours.All(c => ProjectColours.Brush.Convert(c, typeof(object), null, System.Globalization.CultureInfo.InvariantCulture) is not null)
            && Webignite.Core.Projects.ProjectLooks.Icons.All(i => ProjectColours.Icon.Convert(i, typeof(object), null, System.Globalization.CultureInfo.InvariantCulture) is not null));
        foreach (var (theme, name) in new[] { (Theme.Light, "light"), (Theme.Dark, "dark") })
        {
            services.Settings.Appearance = services.Settings.Appearance with { Theme = theme, LightPalette = LightPalette.Asana, DarkPalette = DarkPalette.Asana };
            Dispatcher.UIThread.RunJobs();
            Open(Page.Home);
            Save($"asana-{name}-home");
            Open(Page.Projects);
            projectsPage.OpenProject(site.Id);
            Dispatcher.UIThread.RunJobs();
            Save($"asana-{name}-project");
            var picker = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => Avalonia.Controls.ToolTip.GetTip(b) as string == "Set colour and icon");
            picker.Flyout?.ShowAt(picker);
            Dispatcher.UIThread.RunJobs();
            Save($"asana-{name}-picker");
            picker.Flyout?.Hide();
        }
        services.Settings.Appearance = services.Settings.Appearance with { Theme = Theme.Light, LightPalette = LightPalette.Webignite, DarkPalette = DarkPalette.Webignite };
        Dispatcher.UIThread.RunJobs();
        window.Width = 1280;
        window.Height = 860;
        Open(Page.Overview);

        // My pages: a page of widgets the person puts together, saved by name in the sidebar.
        Open(Page.MyPages);
        var myPages = (MyPagesViewModel)vm[Page.MyPages].Main.Page;
        Check("My pages starts with a word on what they're for", myPages.NoPages);
        Save("my-pages-empty");
        vm.SelectedNav = vm.Sidebar.Items.OfType<MyPageLink>().Single(l => l.Id is null);
        Dispatcher.UIThread.RunJobs();
        Check("New page on the menu makes a page and opens it to arrange", myPages.IsPage && myPages.IsEditing
            && vm.Sidebar.Items.OfType<MyPageLink>().Any(l => l.Title == "My page"));
        myPages.EditName = "Monday";
        myPages.Keep();
        foreach (var kind in new[] { WidgetKind.MyTasks, WidgetKind.Today, WidgetKind.Month, WidgetKind.Note, WidgetKind.Timer, WidgetKind.Calculator })
            myPages.AddWidget(kind);
        myPages.AddWidget(WidgetKind.Project, site.Id);
        myPages.AddWidget(WidgetKind.Client, services.Clients.List().First(c => c.Name == "Bramley Builders").Id);
        myPages.AddWidget(WidgetKind.Files);
        var filesBody = (FilesBody)myPages.Widgets.Single(w => w.Kind == WidgetKind.Files).Body;
        filesBody.Go(data);
        Check("The Files widget lists a folder's files, folders first, and keeps the folder with the page",
            Until(() => filesBody.Lines.Count > 0) && filesBody.Folder == data
            && services.Settings.MyPages.Single().Widgets.Single(w => w.Kind == WidgetKind.Files).Target == data
            && filesBody.Lines.SkipWhile(l => l.IsFolder).All(l => l.IsFile));
        ((NoteBody)myPages.Widgets.First(w => w.Kind == WidgetKind.Note).Body).Text = "Call Peter after 10 about the photos";
        myPages.Keep();
        Dispatcher.UIThread.RunJobs();
        var savedPage = services.Settings.MyPages.Single();
        Check("A page keeps its name, its widgets and a note's words", savedPage.Name == "Monday" && savedPage.Widgets.Count == 9
            && savedPage.Widgets.Single(w => w.Kind == WidgetKind.Note).Text == "Call Peter after 10 about the photos"
            && vm.Sidebar.Items.OfType<MyPageLink>().Any(l => l.Title == "Monday"));
        myPages.AddWidget(WidgetKind.NeedsYou);
        myPages.AddWidget(WidgetKind.Mail);
        // A mailbox reads its mail off the screen's thread.
        MailboxViewModel Mailbox(WidgetKind kind)
        {
            var box = ((MailBody)myPages.Widgets.Single(w => w.Kind == kind).Body).Box;
            Wait(box.Loaded, "A mailbox on My pages reads its mail");
            return box;
        }
        Mailbox(WidgetKind.Mail);
        Check("Needs you and the mail widget show what Overview and Mail have", myPages.Widgets.Single(w => w.Kind == WidgetKind.NeedsYou).Body is NeedsYouBody { Lines.Count: > 0 }
            && myPages.Widgets.Single(w => w.Kind == WidgetKind.Mail).Body is MailBody { Box.Mail.Messages.Count: > 0 } mailBody && mailBody.Title!.StartsWith("Mail inbox", StringComparison.Ordinal));
        savedPage = services.Settings.MyPages.Single();
        Check("Widgets go on the grid without overlapping", savedPage.Widgets.All(x => savedPage.Widgets.All(y => x.Id == y.Id || !MyPages.Overlap(x, y))));
        Check("The project widget shows the project's open tasks", myPages.Widgets.Single(w => w.Kind == WidgetKind.Project).Body is TasksBody { Lines.Count: > 0 } projectBody
            && projectBody.Title == "Bramley Builders new website");
        var noteWidget = myPages.Widgets.First(w => w.Kind == WidgetKind.Note);
        myPages.BeginArranging();
        myPages.MoveTo(noteWidget, 0, 0);
        myPages.EndArranging();
        myPages.BeginArranging();
        myPages.ResizeTo(noteWidget, 16, 12);
        myPages.EndArranging();
        savedPage = services.Settings.MyPages.Single();
        Check("Dragging a widget to the top left puts it there and moves the others out of its way", noteWidget is { Column: 0, Row: 0, Width: 16, Height: 12 }
            && savedPage.Widgets.Single(w => w.Kind == WidgetKind.Note) is { Column: 0, Row: 0, Width: 16, Height: 12 }
            && savedPage.Widgets.All(x => savedPage.Widgets.All(y => x.Id == y.Id || !MyPages.Overlap(x, y))));
        var timerWidget = myPages.Widgets.Single(w => w.Kind == WidgetKind.Timer);
        var (timerColumn, timerRow) = (timerWidget.Column, timerWidget.Row);
        myPages.BeginArranging();
        myPages.MoveTo(timerWidget, 37, 150);
        myPages.EndArranging();
        Check("A widget stays where it's dropped, gaps and all, on a fine grid", timerWidget is { Column: 36, Row: 150 }
            && services.Settings.MyPages.Single().Widgets.Single(w => w.Kind == WidgetKind.Timer) is { Column: 36, Row: 150 });
        myPages.BeginArranging();
        myPages.MoveTo(timerWidget, timerColumn, timerRow);
        myPages.EndArranging();
        Save("my-pages-arranging");
        var filesWidget = myPages.Widgets.Single(w => w.Kind == WidgetKind.Files);
        myPages.BeginArranging();
        myPages.ResizeTo(filesWidget, 16, 22);
        myPages.EndArranging();
        myPages.BeginArranging();
        myPages.MoveTo(filesWidget, 32, 0);
        myPages.EndArranging();
        myPages.ToggleEditingCommand.Execute(null);
        window.Width = 1920;
        window.Height = 1080;
        Dispatcher.UIThread.RunJobs();
        Check("The page on screen is the one marked on the menu", vm.SelectedNav is MyPageLink { Title: "Monday" });
        Save("my-pages");
        window.Width = 1280;
        window.Height = 860;
        myPages.ShowList();
        Check("My pages lists the pages made", myPages.Cards.Count == 1 && myPages.Cards[0].Name == "Monday");
        // A note longer than its widget scrolls inside it.
        {
            var notePages = (MyPagesViewModel)vm.Current.Page;
            var listWasShowing = notePages.Showing is null;
            if (listWasShowing)
                notePages.OpenPage(services.Settings.MyPages.First(p => p.Widgets.Any(w => w.Kind == WidgetKind.Note)).Id);
            Dispatcher.UIThread.RunJobs();
            var longNote = (NoteBody)notePages.Widgets.First(w => w.Kind == WidgetKind.Note).Body;
            var was = longNote.Text;
            longNote.Text = string.Join("\n", Enumerable.Range(1, 60).Select(i => $"Line {i} of a long note"));
            Dispatcher.UIThread.RunJobs();
            var noteScroll = window.GetVisualDescendants().OfType<Webignite.Desktop.Views.NoteWidgetView>().First()
                .GetVisualDescendants().OfType<Avalonia.Controls.ScrollViewer>().First();
            Check("A long note scrolls inside its widget", noteScroll.Extent.Height > noteScroll.Viewport.Height + 100 && noteScroll.Viewport.Height > 40);
            noteScroll.Offset = new Avalonia.Vector(0, 400);
            Dispatcher.UIThread.RunJobs();
            Save("my-pages-long-note");
            // Ctrl+B in a note makes bold and does nothing else; Ctrl+K away from writing opens search.
            {
                var noteEditor = window.GetVisualDescendants().OfType<Webignite.Desktop.Views.NoteWidgetView>().First()
                    .GetVisualDescendants().OfType<Webignite.Desktop.Controls.RichTextEditor>().First();
                noteEditor.Focus();
                Dispatcher.UIThread.RunJobs();
                var sidebarChanges = 0;
                void Counted(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => sidebarChanges++;
                vm.Sidebar.PropertyChanged += Counted;
                var boldBefore = noteEditor.CurrentFormat.Bold;
                window.KeyPress(Avalonia.Input.Key.B, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.B, null);
                Dispatcher.UIThread.RunJobs();
                vm.Sidebar.PropertyChanged -= Counted;
                Check("Ctrl+B in a note makes bold and does nothing else", noteEditor.CurrentFormat.Bold != boldBefore && sidebarChanges == 0);
                window.KeyPress(Avalonia.Input.Key.B, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.B, null);
                Dispatcher.UIThread.RunJobs();
                // Bullets by the keyboard: Ctrl+Shift+8 turns the line into a bullet, and again turns it back.
                bool Bulleted() => longNote.Document.Blocks.OfType<Webignite.Core.Writing.TextBlock>().Any(b => b.List == Webignite.Core.Writing.ListKind.Bullet);
                window.KeyPress(Avalonia.Input.Key.D8, Avalonia.Input.RawInputModifiers.Control | Avalonia.Input.RawInputModifiers.Shift, Avalonia.Input.PhysicalKey.Digit8, null);
                Dispatcher.UIThread.RunJobs();
                var bulleted = Bulleted();
                window.KeyPress(Avalonia.Input.Key.D8, Avalonia.Input.RawInputModifiers.Control | Avalonia.Input.RawInputModifiers.Shift, Avalonia.Input.PhysicalKey.Digit8, null);
                Dispatcher.UIThread.RunJobs();
                Check("Ctrl+Shift+8 in a note turns bullets on, and off again", bulleted && !Bulleted());
                // Away from any writing, Ctrl+K still opens search.
                // The typing is moved out of the note, into the page's name, which has no use for the key.
                window.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().First(t => t.Name == "PageName").Focus();
                Dispatcher.UIThread.RunJobs();
                window.KeyPress(Avalonia.Input.Key.K, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.K, null);
                Dispatcher.UIThread.RunJobs();
                Check("Away from writing, Ctrl+K still opens search", vm.Search.IsOpen);
                vm.Search.Hide();
                Dispatcher.UIThread.RunJobs();
            }
            longNote.Text = was;
            longNote.Keep();
            if (listWasShowing)
                notePages.ShowList();
            Dispatcher.UIThread.RunJobs();
        }
        // A page said to be for a client is listed under that client in the sidebar; the others stay loose.
        {
            var forClient = services.Clients.List().First();
            var ownPages = (MyPagesViewModel)vm.Current.Page;
            var openId = ownPages.Showing;
            if (openId is null)
                ownPages.OpenPage(services.Settings.MyPages[0].Id);
            ownPages.SetClient(forClient.Id);
            Dispatcher.UIThread.RunJobs();
            Check("A page for a client is under that client's heading on the menu, and says who it is for",
                vm.Sidebar.Items.OfType<MyPageGroupLink>().Any(g => g.Title == forClient.Name) && ownPages.ForText == "For " + forClient.Name);
            Save("my-pages-for-client");
            ownPages.SetClient(null);
            Dispatcher.UIThread.RunJobs();
            Check("Taken off the client, the heading goes", !vm.Sidebar.Items.OfType<MyPageGroupLink>().Any());
            if (openId is null)
                ownPages.ShowList();
        }
        Save("my-pages-list");
        myPages.NewPage();
        myPages.EditName = "Morning";
        foreach (var kind in new[] { WidgetKind.NeedsYou, WidgetKind.Mail, WidgetKind.MyTasks })
            myPages.AddWidget(kind);
        myPages.ToggleEditingCommand.Execute(null);
        window.Width = 1920;
        window.Height = 1080;
        Dispatcher.UIThread.RunJobs();
        Check("A second page shows on the menu under its name", vm.Sidebar.Items.OfType<MyPageLink>().Select(l => l.Title).Take(2).SequenceEqual(["Monday", "Morning"]));
        Save("my-pages-morning");
        // Widgets wear a colour softly, each in one of three ways, and one client's mail has a widget of its own.
        {
            myPages.AddWidget(WidgetKind.ClientMail, services.Clients.List().First(c => c.Name == "Fairfield Physio").Id);
            WidgetViewModel Of(WidgetKind kind) => myPages.Widgets.Single(w => w.Kind == kind);
            var clientMail = Mailbox(WidgetKind.ClientMail);
            Check("A client's mail widget lists the mail to and from that client only, wherever it is filed",
                clientMail.Mail.Messages.Count > 0 && clientMail.Mail.Messages.All(m => m.ClientName == "Fairfield Physio" || m.Who.Contains("Lucy", StringComparison.Ordinal))
                && clientMail.Heading.StartsWith("Mail, Fairfield Physio", StringComparison.Ordinal));
            // Heading, body and top line each take a colour of their own.
            Of(WidgetKind.NeedsYou).Wear(new TileLook { Head = "#FBCFC0", Body = "#FDDDBE" });
            Of(WidgetKind.Mail).Wear(new TileLook { Head = "#C6E3F7" });
            Of(WidgetKind.MyTasks).Wear(new TileLook { Line = "#D3D1F8", Body = "#EFD0EE", Strength = 40 });
            Of(WidgetKind.ClientMail).Wear(new TileLook { Head = "#CFE3CC", Body = "#C5ECDB", Line = "#C2EBEB", Strength = 100 });
            Dispatcher.UIThread.RunJobs();
            var kept = services.Settings.MyPages.Single(p => p.Name == "Morning").Widgets;
            Check("A widget's heading, body and line colours and their intensity are kept with the page",
                kept.Single(w => w.Kind == WidgetKind.Mail).Look is { Head: "#C6E3F7", Body: null, Line: null, Strength: WidgetLooks.UsualStrength }
                && kept.Single(w => w.Kind == WidgetKind.ClientMail).Look is { Head: "#CFE3CC", Body: "#C5ECDB", Line: "#C2EBEB", Strength: 100 });
            var parts = window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.TintedPart>().ToList();
            Avalonia.Media.Color Resource(string key)
            {
                Avalonia.Controls.ResourceNodeExtensions.TryFindResource(window, key, window.ActualThemeVariant, out var brush);
                return ((Avalonia.Media.ISolidColorBrush)brush!).Color;
            }
            var surface = Resource("Surface");
            // Even the faintest writing on a tile must still be read, whatever colour and intensity were picked.
            bool Readable(Avalonia.Media.Color on)
            {
                var text = Resource("Muted");
                return Webignite.Core.Tools.Colours.Contrast(new(on.R, on.G, on.B), new(text.R, text.G, text.B)) >= WidgetLooks.LeastContrast;
            }
            IEnumerable<Avalonia.Media.Color> Painted(WidgetKind kind, Webignite.Desktop.Controls.TintPart part) =>
                parts.Where(t => t.Part == part && ReferenceEquals(t.DataContext, Of(kind))).Select(t => t.Background).OfType<Avalonia.Media.ISolidColorBrush>().Select(b => b.Color);
            var (needsHead, needsBody) = (Painted(WidgetKind.NeedsYou, Webignite.Desktop.Controls.TintPart.Head).Single(), Painted(WidgetKind.NeedsYou, Webignite.Desktop.Controls.TintPart.Card).Single());
            Check("A widget's heading and body show their own colours, and the writing on both can be read",
                needsHead != needsBody && needsHead != surface && needsBody != surface && Readable(needsHead) && Readable(needsBody));
            Check("A widget with only its heading coloured has a plain body",
                Painted(WidgetKind.Mail, Webignite.Desktop.Controls.TintPart.Head).Single() != surface && Painted(WidgetKind.Mail, Webignite.Desktop.Controls.TintPart.Card).Single() == surface);
            Of(WidgetKind.NeedsYou).Wear(new TileLook { Head = "#2B1A66", Body = "#102040", Strength = 100 });
            Dispatcher.UIThread.RunJobs();
            Check("Dark colours set to full are held back to tints the writing can be read on",
                Painted(WidgetKind.NeedsYou, Webignite.Desktop.Controls.TintPart.Head).All(Readable) && Painted(WidgetKind.NeedsYou, Webignite.Desktop.Controls.TintPart.Card).All(Readable));
            Of(WidgetKind.NeedsYou).Wear(new TileLook { Head = "#FBCFC0", Body = "#FDDDBE" });
            Dispatcher.UIThread.RunJobs();
            Save("my-pages-colours");
            // A narrow window: the widgets go under each other at a readable width, in place of being squeezed.
            {
                var wideWindow = window.Width;
                var board = window.GetVisualDescendants().OfType<Webignite.Desktop.Controls.WidgetGrid>().First();
                Check("With room, widgets sit where they were put", !board.IsReflowed);
                window.Width = 900;
                Dispatcher.UIThread.RunJobs();
                Check("On a narrow window the widgets stack, none narrower than a quarter of a full page",
                    board.IsReflowed && board.Children.All(c => c.Bounds.Width >= 12 * Webignite.Core.Layout.MyPages.LeastColumnPitch - board.Gap - 1)
                    && board.Children.All(c => c.Bounds.Right <= board.Bounds.Width + 1));
                Save("my-pages-narrow");
                window.Width = wideWindow;
                Dispatcher.UIThread.RunJobs();
                Check("Wide again, the page is as it was arranged", !board.IsReflowed);
            }
            // The same page in a dark look: the colours are mixed into the dark surface, so they are deep tints there.
            {
                var light = services.Settings.Appearance;
                services.Settings.Appearance = light with { Theme = Theme.Dark };
                Dispatcher.UIThread.RunJobs();
                // There a pastel is worn as a deep shade of its own hue, so it comes through instead of going grey:
                // the main writing keeps the full contrast, the faint writing a little less.
                bool ReadableOnDark(Avalonia.Media.Color on)
                {
                    var (text, faint) = (Resource("Text"), Resource("Muted"));
                    var rgb = new Webignite.Core.Tools.Rgb(on.R, on.G, on.B);
                    return Webignite.Core.Tools.Colours.Contrast(rgb, new(text.R, text.G, text.B)) >= WidgetLooks.LeastContrast
                        && Webignite.Core.Tools.Colours.Contrast(rgb, new(faint.R, faint.G, faint.B)) >= WidgetLooks.LeastFaintOnDark;
                }
                Check("In a dark look the same pastels are deep shades of their own colour, and the writing can be read on them",
                    Painted(WidgetKind.NeedsYou, Webignite.Desktop.Controls.TintPart.Card).All(c => c != needsBody && ReadableOnDark(c)
                        && Webignite.Core.Tools.Colours.ToHsl(new(c.R, c.G, c.B)).S > 0.3));
                Save("my-pages-colours-dark");
                services.Settings.Appearance = light;
                Dispatcher.UIThread.RunJobs();
            }
            var view = window.GetVisualDescendants().OfType<MyPagesView>().First();
            var picker = new Avalonia.Controls.Window { Width = 360, SizeToContent = Avalonia.Controls.SizeToContent.Height, Padding = new Avalonia.Thickness(14), Content = view.ColourPicture(Of(WidgetKind.NeedsYou)) };
            picker.Show();
            SaveWindow(picker, "my-pages-colour-picker");
            picker.Close();
            Of(WidgetKind.Mail).Wear(null);
            Dispatcher.UIThread.RunJobs();
            Check("No colours at all makes a widget plain again", !Painted(WidgetKind.Mail, Webignite.Desktop.Controls.TintPart.Head).Any(c => c != surface)
                && services.Settings.MyPages.Single(p => p.Name == "Morning").Widgets.Single(w => w.Kind == WidgetKind.Mail).Look is null);
        }
        // A page for a project: its mail widget lists only the mail filed under the project, and My tasks only
        // the project's tasks, each with a switch in its heading to show everything again.
        {
            var project = services.Projects.Projects().First(p => p.ClientId is not null);
            var inbox = services.Store.ListMailSummaries("m1", "INBOX").OrderByDescending(m => m.Date).ToList();
            var filed = inbox.Take(2).Select(m => Webignite.Core.Mail.MailCategories.With(m, Webignite.Core.Mail.MailProjects.Keyword(project.Id), true)).ToList();
            services.Store.SaveMailSummaries(filed);
            myPages.NewPage();
            myPages.EditName = project.Name;
            myPages.SetProject(project.Id);
            foreach (var kind in new[] { WidgetKind.Mail, WidgetKind.MyTasks, WidgetKind.Today, WidgetKind.NeedsYou, WidgetKind.Note })
                myPages.AddWidget(kind);
            myPages.AddWidget(WidgetKind.ClientMoney, project.ClientId);
            Dispatcher.UIThread.RunJobs();
            var money = (ClientMoneyBody)myPages.Widgets.Single(w => w.Kind == WidgetKind.ClientMoney).Body;
            Check("A client's quotes and invoices widget names the client and sums up what they owe",
                money.Title == "Quotes and invoices, " + money.Client?.Name && money.Summary.Length > 0 && (money.IsEmpty || money.Rows.Count > 0));
            var pageMail = myPages.Widgets.Single(w => w.Kind == WidgetKind.Mail);
            var lines = Mailbox(WidgetKind.Mail).Mail.Messages.Select(l => l.Summary.Subject).ToList();
            Check("On a project's page the mail widget lists only the mail filed under the project",
                lines.Count == 2 && filed.All(f => lines.Contains(f.Subject)) && pageMail.Title.StartsWith("Mail, " + project.Name, StringComparison.Ordinal)
                && !pageMail.CanKeepTo && !myPages.Widgets.Single(w => w.Kind == WidgetKind.Note).CanKeepTo);
            Check("Today and Needs you on a project's page say whose they are",
                myPages.Widgets.Single(w => w.Kind == WidgetKind.Today).Title == "Today, " + project.Name
                && myPages.Widgets.Single(w => w.Kind == WidgetKind.NeedsYou) is { CanKeepTo: true } needs && needs.Title == "Needs you, " + project.Name);
            Save("my-pages-for-project");
            ((MailBody)pageMail.Body).Box.Picks!().First(p => p.Header == "Whole inbox").Run!().Forget("Picking the whole inbox");
            Check("Whole inbox picked on it, the mail widget lists the whole inbox",
                Mailbox(WidgetKind.Mail) is { PickText: "Whole inbox", Mail.Messages.Count: > 2 });
            myPages.DeletePageCommand.Execute(null);
            services.Store.SaveMailSummaries(inbox.Take(2));
            Dispatcher.UIThread.RunJobs();
        }
        // Any card in the app can be coloured the same way, by a right-click on its heading.
        {
            Webignite.Desktop.Controls.TileColours.Watch();
            Open(Page.SiteCheck);
            Dispatcher.UIThread.RunJobs();
            Avalonia.Controls.Border Card(string heading) => window.GetVisualDescendants().OfType<Avalonia.Controls.Border>()
                .First(b => b.Classes.Contains("card") && b.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Any(t => t.Classes.Contains("h2") && t.Text == heading));
            var free = Card("Watched sites");
            var before = free.Background;
            Avalonia.Controls.ResourceNodeExtensions.TryFindResource(window, "Surface", window.ActualThemeVariant, out var surfaceBrushNow);
            var surfaceNow = ((Avalonia.Media.ISolidColorBrush)surfaceBrushNow!).Color;
            bool Plain(Avalonia.Controls.Border card) => card.Background is Avalonia.Media.ISolidColorBrush b && b.Color == surfaceNow && ReferenceEquals(card.Background, before);
            Check("A card nobody coloured is left exactly as its style draws it", Webignite.Desktop.Controls.TileColours.LookOf(free) is null && Plain(free));
            Webignite.Desktop.Controls.TileColours.Wear(free, new TileLook { Head = "#C6E3F7", Body = "#E2D2F5", Line = "#CBD8F7", Strength = 90 });
            Dispatcher.UIThread.RunJobs();
            Check("A coloured card has its heading's colour above its body's, painted as one background, and is kept",
                free.Background is Avalonia.Media.LinearGradientBrush { GradientStops.Count: >= 4 } && services.Settings.TileLooks.Count == 1
                && Webignite.Desktop.Controls.TileColours.LookOf(free) is { Head: "#C6E3F7", Body: "#E2D2F5", Strength: 90 });
            Save("card-colours");
            var cardPicker = new Avalonia.Controls.Window { Width = 360, SizeToContent = Avalonia.Controls.SizeToContent.Height, Padding = new Avalonia.Thickness(14), Content = Webignite.Desktop.Controls.TileColours.Picker(free, () => { }) };
            cardPicker.Show();
            SaveWindow(cardPicker, "card-colour-picker");
            cardPicker.Close();
            // Left and come back to: the page is built again and the card is painted as it comes on screen.
            var name = Webignite.Desktop.Controls.TileColours.Key(free);
            Open(Page.Overview);
            Open(Page.SiteCheck);
            Dispatcher.UIThread.RunJobs();
            var again = Card("Watched sites");
            Check("The card is known by the same name each time its page is opened, and is painted again",
                Webignite.Desktop.Controls.TileColours.Key(again) == name && again.Background is Avalonia.Media.LinearGradientBrush
                && window.GetVisualDescendants().OfType<Avalonia.Controls.Border>().Count(b => b.Classes.Contains("card") && b.Background is Avalonia.Media.LinearGradientBrush) == 1);
            Webignite.Desktop.Controls.TileColours.Wear(again, null);
            Dispatcher.UIThread.RunJobs();
            Check("No colours at all makes the card plain again and nothing is kept",
                again.Background is Avalonia.Media.ISolidColorBrush plain && plain.Color == surfaceNow && services.Settings.TileLooks.Count == 0);
        }
        window.Width = 1280;
        window.Height = 860;
        Open(Page.Overview);
    }

    // The quick note from any program: what is typed is kept however the box closes.
    var quick = new QuickNoteWindow(services) { Typed = "Call the bank about the card\nThey said to phone after 9\n[ ] Card number ready" };
    quick.Show();
    Dispatcher.UIThread.RunJobs();
    using (var quickFrame = quick.CaptureRenderedFrame())
    using (var quickFile = File.Create(Path.Combine(output, "quick-note.png")))
        quickFrame?.Save(quickFile, new PngBitmapEncoderOptions());
    quick.Close();
    Check("A quick note goes into Notes with its title and checklist", quick.Saved is { Title: "Call the bank about the card", Checks: 1 }
        && Until(() => vm.Notes.Rows.Any(r => r.Name == "Call the bank about the card")));

    // The same box makes a to-do or an event.
    var quickTodo = new QuickNoteWindow(services) { Typed = "Send Bramley the sitemap\nThe PDF from Friday's meeting" };
    quickTodo.Show(Webignite.Core.Tools.CaptureKind.Todo);
    quickTodo.Due = Webignite.Core.Tools.CaptureDue.Tomorrow;
    quickTodo.Show();
    Dispatcher.UIThread.RunJobs();
    using (var todoFrame = quickTodo.CaptureRenderedFrame())
    using (var todoFile = File.Create(Path.Combine(output, "quick-todo.png")))
        todoFrame?.Save(todoFile, new PngBitmapEncoderOptions());
    quickTodo.SaveAndClose();
    Check("A quick to-do goes on the list, due tomorrow, with its notes", quickTodo.SavedTodo is { Title: "Send Bramley the sitemap", Notes: "The PDF from Friday's meeting" } todoSaved
        && todoSaved.Due == DateOnly.FromDateTime(DateTime.Today).AddDays(1) && store.ListTasks().Any(t => t.Id == todoSaved.Id));

    var quickEvent = new QuickNoteWindow(services) { Typed = "Site walk-through with Peter" };
    quickEvent.Show(Webignite.Core.Tools.CaptureKind.Event);
    quickEvent.Time = "after lunch";
    quickEvent.Show();
    quickEvent.SaveAndClose();
    Check("An event with a time that can't be read stays open and says why", quickEvent.IsVisible && quickEvent.SavedEvent is null);
    quickEvent.Time = "14:00-15:30";
    Dispatcher.UIThread.RunJobs();
    using (var eventFrame = quickEvent.CaptureRenderedFrame())
    using (var eventFile = File.Create(Path.Combine(output, "quick-event.png")))
        eventFrame?.Save(eventFile, new PngBitmapEncoderOptions());
    quickEvent.SaveAndClose();
    Check("A quick event goes in the calendar at its time", quickEvent.SavedEvent is { Title: "Site walk-through with Peter" } eventSaved
        && eventSaved.Start == new TimeOnly(14, 0) && eventSaved.End == new TimeOnly(15, 30) && store.GetEvent(eventSaved.Id) is not null);

    var quickLost = new QuickNoteWindow(services) { Typed = "Dentist" };
    quickLost.Show(Webignite.Core.Tools.CaptureKind.Event);
    quickLost.Time = "sometime";
    quickLost.Show();
    quickLost.Close();
    Check("Closed anyway, an event that can't be saved is kept as a note", quickLost.Saved is { } lostNote && lostNote.Text.Contains("sometime", StringComparison.Ordinal));

    // The New task panel, as a mail opens it: where the task goes (the client's only project) is shown before it's added.
    var newTaskClient = services.Clients.Add("Mokoena Plumbing");
    var clientProject = services.Projects.Add(new Webignite.Core.Projects.Project
    {
        Id = Webignite.Core.Projects.ProjectRules.NewId(), Name = "Mokoena Plumbing website", ClientId = newTaskClient.Id,
    }).Saved;
    var newTaskPart = new NewTaskPart(services, new Webignite.Core.Tasks.TaskStart
    {
        Title = "Send the sitemap", ClientId = newTaskClient.Id, Customer = newTaskClient.Name, Due = DateOnly.FromDateTime(DateTime.Today).AddDays(2),
        Notes = "They want it before the content workshop.", From = "From a mail from Thabo Mokoena, which asks for it \"by Thursday\"",
    });
    var newTask = new NewTaskWindow(newTaskPart);
    newTask.Show();
    Dispatcher.UIThread.RunJobs();
    using (var newTaskFrame = newTask.CaptureRenderedFrame())
    using (var newTaskFile = File.Create(Path.Combine(output, "new-task.png")))
        newTaskFrame?.Save(newTaskFile, new PngBitmapEncoderOptions());
    Check("New task picks the client's only project and lists My tasks first", clientProject is not null
        && newTaskPart.Place.ProjectId == clientProject.Id && newTaskPart.Places[0].IsMyTasks);
    newTaskPart.CancelCommand.Execute(null);
    Check("Cancel closes New task and adds nothing", !newTask.IsVisible && newTaskPart.Saved is null);

    // The tasks drawer, from the floating button on the right edge, over the page that's open.
    Open(Page.Overview);
    vm.OpenTasksDrawerCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var drawer = vm.TasksDrawer!;
    Save("tasks-drawer");
    Check("The tasks drawer opens on today, over the page, and the button hides", drawer.IsToday && !vm.ShowTasksButton && vm.Selected == vm[Page.Overview]);
    Check("The drawer lists the day's tasks, each saying where it lives", drawer.OnDay.Concat(drawer.Late).All(r => r.Line.Length > 0));
    drawer.AddCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Save("tasks-drawer-add");
    Check("Add a task opens New task inside the drawer, due on the day shown", drawer.Adding?.Due == DateTime.Today);
    drawer.BackCommand.Execute(null);
    if (drawer.OnDay.Concat(drawer.Late).FirstOrDefault() is { } drawerRow)
    {
        drawerRow.EditCommand.Execute(null);
        drawer.Editing!.Time.Text = "14:30";
        drawer.Editing.Time.Remind = drawer.Editing.Time.RemindChoices.First(c => c.Minutes == 15);
        Dispatcher.UIThread.RunJobs();
        Save("tasks-drawer-edit");
        Check("Edit details opens the task's details inside the drawer, with its time and reminder", drawer.Editing is not null && drawer.Editing.Time.HasTime);
        drawer.BackCommand.Execute(null);
    }
    drawer.NextDayCommand.Execute(null);
    Check("The arrows show the next day", drawer.DayTitle == "Tomorrow");
    drawer.CloseCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Close lets the drawer go and brings the button back", vm.TasksDrawer is null && vm.ShowTasksButton);

    // The button moves only up and down the right side: a drag moves it (and doesn't open the drawer), never off the
    // side, and a press that doesn't move still opens the drawer.
    if (window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Name == "TasksFloat") is { } tasksButton)
    {
        Point Middle() => tasksButton.TranslatePoint(new Point(tasksButton.Bounds.Width / 2, tasksButton.Bounds.Height / 2), window) ?? default;
        void DragTo(Point to)
        {
            var from = Middle();
            window.MouseDown(from, Avalonia.Input.MouseButton.Left);
            for (var step = 1; step <= 6; step++)
                window.MouseMove(new Point(from.X + (to.X - from.X) * step / 6, from.Y + (to.Y - from.Y) * step / 6), Avalonia.Input.RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        var rightEdge = tasksButton.Margin.Left;
        DragTo(new Point(640, 300));
        window.MouseMove(new Point(-10, -10));
        Save("tasks-button-moved");
        Check("The Tasks button dragged towards the middle stays on the right side, moved down to where it was dropped, without opening the drawer",
            vm.TasksDrawer is null && vm.TasksPlace.Across == 1 && tasksButton.Margin.Left == rightEdge && Math.Abs(Middle().Y - 300) < 30);
        Check("The Tasks button draws its shadow whole, not cut off into dark square corners", !tasksButton.ClipToBounds);
        var press = Middle();
        window.MouseDown(press, Avalonia.Input.MouseButton.Left);
        window.MouseUp(press, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Check("A click on the moved button still opens the drawer", vm.TasksDrawer is not null);
        vm.TasksDrawer?.CloseCommand.Execute(null);
        vm.MoveTasksButton(Webignite.Core.Layout.FloatPlace.Start);
        window.MouseMove(new Point(-10, -10));
        Dispatcher.UIThread.RunJobs();
    }

    // A reminder: a card at the top right that stays until it's ticked off, snoozed, opened or put away.
    var remindAt = DateTime.Today.AddHours(13).AddMinutes(45);
    services.Store.SaveTask(new Webignite.Core.Tasks.TaskItem
    {
        Id = "snapshot-reminder", Title = "Phone Thabo about the sitemap", Due = DateOnly.FromDateTime(DateTime.Today), DueTime = new TimeOnly(14, 0),
        Created = DateTimeOffset.UtcNow,
    });
    vm.Remind(remindAt.AddMinutes(5));
    Dispatcher.UIThread.RunJobs();
    Save("reminder-card");
    Check("A to-do due at a time shows a reminder card with Done and Snooze", vm.ReminderCards.Any(c => c.Title == "Phone Thabo about the sitemap" && c.CanTickOff));
    foreach (var card in vm.ReminderCards.ToList())
        card.PutAwayCommand.Execute(null);
    services.Store.DeleteTask("snapshot-reminder");

    var notesSettings = (SettingsViewModel)vm[Page.Settings].Main.Page;
    notesSettings.Open("notes");
    Open(Page.Settings);
    Save("settings-notes");
    notesSettings.SetShortcut(Webignite.Core.Tools.GlobalShortcut.QuickNote, "Ctrl+Alt+S");
    Check("The quick-note shortcut can't be the screenshot one", notesSettings.QuickNoteProblem && services.Settings.Notes.QuickShortcut == "Ctrl+Alt+N");
    Open(Page.Notes);
}

// Right-click on rows all round the app: clients, invoices, to-dos.
{
    int MenuSize<T>(Page page) where T : Avalonia.Controls.Control
    {
        Open(page);
        Dispatcher.UIThread.RunJobs();
        return window.GetVisualDescendants().OfType<T>().Where(c => c.Classes.Contains("row") || c.Classes.Contains("trow") || c.Classes.Contains("taskrow"))
            .Select(c => c.ContextMenu?.Items.Count ?? 0).DefaultIfEmpty(0).Max();
    }
    Check("Clients have a right-click menu", MenuSize<Avalonia.Controls.Button>(Page.Clients) >= 8);
    vm.Invoices.Editor = null;
    Check("Invoices have a right-click menu", MenuSize<Avalonia.Controls.Button>(Page.Invoices) >= 4);
    services.Go.MyTasks();
    Dispatcher.UIThread.RunJobs();
    var firstTodo = ((ProjectsViewModel)vm.Current.Page).MyRows.OfType<TodoRow>().First(t => !t.Done);
    firstTodo.SetDue(DateOnly.FromDateTime(DateTime.Today).AddDays(1));
    Check("A to-do in My tasks moves its due day", store.ListTasks().First(t => t.Id == firstTodo.Todo.Id).Due == DateOnly.FromDateTime(DateTime.Today).AddDays(1));
    Open(Page.Clients);
    vm.Clients.NewQuoteForCommand.Execute(vm.Clients.Rows.First(r => r.Client.Name == "Fairfield Physio"));
    Check("New quote for them opens a quote for that client", vm.Clients.Detail?.Editor is { CustomerName: "Fairfield Physio" });
    vm.Clients.Detail!.Editor!.BackCommand.Execute(null);
    vm.Clients.Detail.BackCommand.Execute(null);
}

// Ctrl+K search
vm.Search.Show();
Wait(vm.Search.MailLoaded, "Search read the mail");
vm.Search.Query = "kendal";
Save("search");
Wait(vm.Search.FilesLoaded, "Search read the file names");
vm.Search.Query = "bramley";
var kinds = vm.Search.Results.Select(r => r.Kind).ToHashSet();
Check("Ctrl+K finds notes, site logins and files too", kinds.Contains(Webignite.Core.Search.HitKind.Note)
    && kinds.Contains(Webignite.Core.Search.HitKind.Login) && kinds.Contains(Webignite.Core.Search.HitKind.File));
File.WriteAllText(Path.Combine(projects, "Bramley Builders", "brief-notes.txt"), "Peter wants the retaining wall along the back done first.");
vm.Search.Query = "retaining wall";
Wait(vm.Search.InsideLoaded, "Search looked inside the files");
Check("Ctrl+K finds a file by the words inside it", vm.Search.Results.Any(r => r.Kind == Webignite.Core.Search.HitKind.File && r.Title == "brief-notes.txt"));
Save("search-inside");
var tagName = services.FileTags.Tags.First(t => services.FileTags.Count(t.Id) > 0).Name;
vm.Search.Hide();
vm.Search.Show();
vm.Search.Query = tagName;
Check("Ctrl+K finds files by their tag", vm.Search.Results.Any(r => r.Kind == Webignite.Core.Search.HitKind.File && r.Detail.Contains(tagName, StringComparison.Ordinal)));
vm.Search.Query = "bramley";
Check("A site login in Ctrl+K never shows its password", vm.Search.Results.Where(r => r.Kind == Webignite.Core.Search.HitKind.Login)
    .All(r => !(r.Title + r.Detail).Contains("Bramley#2026!", StringComparison.Ordinal)));
Save("search-more");
vm.Search.Query = "marlene";
Check("Ctrl+K finds people in Contacts", vm.Search.Results.Any(r => r.Kind == Webignite.Core.Search.HitKind.Person && r.Title == "Marlene Botha"));
vm.Search.Query = "wordpress";
vm.Search.OpenChosen();
Check("Opening a site login opens its client", vm.Clients.Detail?.Title == "Bramley Builders" && !vm.Search.IsOpen);
vm.Clients.Detail?.BackCommand.Execute(null);

// New mail while another page is open: a count beside Mail and a note in the corner.
var mailIds = store.ListMailAccounts().Select(a => a.Id).ToList();
services.Settings.MailCheck = new Webignite.Core.Mail.MailCheckSettings { Announced = mailIds.ToDictionary(id => id, _ => 0u) };
var mailCheck = vm.CheckMailAsync();
// Let the note's fade-in finish before the picture.
for (var tick = 0; tick < 40; tick++)
{
    Dispatcher.UIThread.RunJobs();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Thread.Sleep(15);
}
Save("mail-new-note");

// Settings, Xero, Deleted in Ignis only: an invoice in Xero deleted here is listed to bring back; Undo puts it back.
var inXeroToDelete = store.List(Webignite.Core.Documents.DocumentKind.Invoice).First(d => d.Xero.Id is not null && Webignite.Core.Documents.Approvals.CanDeleteHere(d));
var deletedFromIgnis = services.Documents.Delete(inXeroToDelete.Id, out _);
Check("An invoice in Xero can be deleted in Ignis, and Xero's copy is kept out", deletedFromIgnis is not null && store.Get(inXeroToDelete.Id) is null
    && services.Documents.LeftOut().Any(l => l.XeroId == inXeroToDelete.Xero.Id));
vm.Selected = vm[Page.Settings];
var xeroSettings = (SettingsViewModel)vm.Current.Page;
xeroSettings.Open("backups");
xeroSettings.Open("xero");
Dispatcher.UIThread.RunJobs();
Check("Settings, Xero lists what was deleted in Ignis only", xeroSettings.ShowXeroLeftOut && xeroSettings.XeroLeftOut.Count == 1);
Save("settings-xero-left-out");
services.Documents.Restore(deletedFromIgnis!);
Check("Undo puts it back and takes it off the list", store.Get(inXeroToDelete.Id) is not null && services.Documents.LeftOut().Count == 0);

// Settings, Xero, Use Xero: unticked it asks first; off, what was open in Xero is Ignis's own and Xero's parts hide.
var openInXero = Webignite.Core.Xero.XeroSwitch.ToTakeOver(store.List());
xeroSettings.UseXero = false;
Dispatcher.UIThread.RunJobs();
Check("Unticking Use Xero asks first and changes nothing until the yes", xeroSettings.AskingXeroOff && services.UsesXero && openInXero > 0
    && xeroSettings.XeroOffQuestion.Contains($"The {openInXero} quotes and invoices", StringComparison.Ordinal));
Save("settings-xero-asking-off");
xeroSettings.StopXeroCommand.Execute(null);
Dispatcher.UIThread.RunJobs();
Check("Off, nothing reaches Xero and nothing is left open in it", !services.UsesXero && services.XeroApi is null && Webignite.Core.Xero.XeroSwitch.ToTakeOver(store.List()) == 0);
Check("Off, Settings keeps only the switch for Xero and numbers quotes and invoices itself", !xeroSettings.UsesXero && xeroSettings.NumbersTitle == "Quote and invoice numbers");
Save("settings-xero-off");
vm.Selected = vm[Page.Invoices];
Dispatcher.UIThread.RunJobs();
Check("Without Xero the invoices have no Bring in from Xero, and drafts are not sent yet rather than not in Xero",
    !vm.Invoices.UsesXero && !vm.Invoices.Headline.Contains("Xero", StringComparison.Ordinal));
Save("invoices-without-xero");
var takenOver = store.List(DocumentKind.Invoice).First(d => d.FromXero is not null && d.Status == DocumentStatus.Issued);
vm.Invoices.Editor = new DocumentEditorViewModel(takenOver, services, () => vm.Invoices.Editor = null);
Dispatcher.UIThread.RunJobs();
Check("An invoice taken over from Xero is paid off here, with no Xero buttons",
    vm.Invoices.Editor.CanRecordPayment && !vm.Invoices.Editor.HasXeroLink && !vm.Invoices.Editor.ShowCheck && vm.Invoices.Editor.NumberNote.StartsWith("Taken over from Xero", StringComparison.Ordinal));
Save("invoice-taken-over-from-xero");
vm.Invoices.Editor = null;
services.Settings.Documents = services.Settings.Documents with { UseXero = true };

void SeedMail()
{
    var now = DateTimeOffset.Now;
    var work = store.SaveMailAccount(new Webignite.Core.Mail.MailAccount
    {
        Id = "m1", DisplayName = "Eddie, Webignite", Address = "eddie@webignite.co.za",
        ImapHost = "mail.webignite.co.za", SmtpHost = "smtp.webignite.co.za", Created = now,
        Signature = "Eddie Teichert\nWebignite  ·  webignite.co.za",
    });
    var accounts = store.SaveMailAccount(new Webignite.Core.Mail.MailAccount
    {
        Id = "m2", DisplayName = "Webignite Accounts", Address = "accounts@webignite.co.za",
        ImapHost = "mail.webignite.co.za", SmtpHost = "smtp.webignite.co.za", SendsInvoices = true, Created = now,
    });
    void Folder(string account, string path, string name, Webignite.Core.Mail.FolderRole role, int unread = 0) =>
        store.SaveMailFolder(new Webignite.Core.Mail.MailFolder { AccountId = account, Path = path, Name = name, Role = role, Unread = unread });
    foreach (var id in new[] { work.Id, accounts.Id })
    {
        Folder(id, "INBOX", "Inbox", Webignite.Core.Mail.FolderRole.Inbox, id == work.Id ? 2 : 1);
        Folder(id, "INBOX.Drafts", "Drafts", Webignite.Core.Mail.FolderRole.Drafts);
        Folder(id, "INBOX.Sent", "Sent", Webignite.Core.Mail.FolderRole.Sent);
        Folder(id, "INBOX.Archive", "Archive", Webignite.Core.Mail.FolderRole.Archive);
        Folder(id, "INBOX.Junk", "Junk", Webignite.Core.Mail.FolderRole.Junk);
        Folder(id, "INBOX.Trash", "Trash", Webignite.Core.Mail.FolderRole.Trash);
    }
    Folder(work.Id, "INBOX.Clients", "Clients", Webignite.Core.Mail.FolderRole.Other);
    Folder(work.Id, "INBOX.Clients.Kendal", "Kendal", Webignite.Core.Mail.FolderRole.Other);

    services.Settings.MailCategories =
    [
        new Webignite.Core.Mail.MailCategory("clients", "Clients", "blue"),
        new Webignite.Core.Mail.MailCategory("waiting", "Waiting on someone", "purple"),
        new Webignite.Core.Mail.MailCategory("accounts", "Accounts", "orange"),
    ];
    Webignite.Core.Mail.MailSummary Mail(string account, uint uid, string fromName, string from, string subject, string preview, TimeSpan ago, bool seen, bool attachments = false, bool flagged = false, string[]? categories = null) => new()
    {
        AccountId = account, Folder = "INBOX", Uid = uid, Date = now - ago,
        From = new(fromName, from), To = [new(null, account == work.Id ? work.Address : accounts.Address)],
        Subject = subject, Preview = preview, Seen = seen, HasAttachments = attachments, Flagged = flagged, Keywords = categories ?? [],
    };
    store.SaveMailSummaries(
    [
        Mail(work.Id, 44, "Thandi Mokoena", "thandi@kendalcoffee.co.uk", "New product photos for the shop", "Hi Eddie, here are the new photos for the online shop. Could you swap them in before Friday?", TimeSpan.FromMinutes(25), false, attachments: true, categories: ["clients"]),
        Mail(work.Id, 43, "Peter Walsh", "peter@bramleybuilders.co.uk", "Re: Website quote", "Thanks, the quote looks good. Can we start in the first week of December?", TimeSpan.FromHours(2), false, categories: ["clients", "waiting"]),
        Mail(work.Id, 41, "Lucy Dawson", "lucy@fairfieldphysio.co.uk", "Booking page not loading on phones", "Morning Eddie, a few patients say the booking page just spins on their phones.", TimeSpan.FromHours(5), true, attachments: true, flagged: true, categories: ["clients"])
            with { MessageId = "<b2@fairfieldphysio.co.uk>", InReplyTo = "<b1@fairfieldphysio.co.uk>" },
        // The first mail in Lucy's conversation, so the reader shows the stack.
        Mail(work.Id, 38, "Lucy Dawson", "lucy@fairfieldphysio.co.uk", "Booking page slow",
            "Hi Eddie, is the booking page slow for you too? It took ages this morning, and two patients phoned to say they gave up halfway through choosing a time, which has never happened before. From: Eddie <eddie@webignite.co.za> Sent: Monday", TimeSpan.FromDays(1), true)
            with { MessageId = "<b1@fairfieldphysio.co.uk>" },
        Mail(work.Id, 40, "xneelo", "noreply@xneelo.co.za", "Your hosting renewal for webignite.co.za", "Your hosting package renews on 15 December 2026.", TimeSpan.FromDays(2), true),
        Mail(work.Id, 39, "Google Search Console", "sc-noreply@google.com", "New coverage issue for fairfieldphysio.co.uk", "Search Console has found a new issue on your site.", TimeSpan.FromDays(4), true),
        Mail(accounts.Id, 12, "Kendal Coffee Roasters", "accounts@kendalcoffee.co.uk", "Proof of payment INV-0107", "Good day, please find attached proof of payment for INV-0107.", TimeSpan.FromHours(1), false, attachments: true, categories: ["accounts"]),
        Mail(accounts.Id, 11, "FNB", "inContact@fnb.co.za", "Your statement is ready", "Your monthly statement for account ending 4410 is ready.", TimeSpan.FromDays(3), true),
    ]);

    var message = new MimeKit.MimeMessage();
    message.From.Add(new MimeKit.MailboxAddress("Lucy Dawson", "lucy@fairfieldphysio.co.uk"));
    message.To.Add(new MimeKit.MailboxAddress(null, work.Address));
    message.Subject = "Booking page not loading on phones";
    var body = new MimeKit.BodyBuilder
    {
        HtmlBody = "<p>Morning Eddie,</p><p>A few patients say the booking page just spins on their phones. It seems fine on my laptop. "
            + "I've attached two screenshots one of them sent me.</p><p>Could you have a look today? We have a lot of bookings coming in for December.</p>"
            + "<p>Thanks so much,<br/>Lucy<br/><span style=\"color:#666\">Fairfield Physio · <a href=\"https://fairfieldphysio.co.uk\">fairfieldphysio.co.uk</a></span></p>",
    };
    body.Attachments.Add("booking-phone-1.png", new byte[48_211], new MimeKit.ContentType("image", "png"));
    body.Attachments.Add("booking-phone-2.png", new byte[51_877], new MimeKit.ContentType("image", "png"));
    body.Attachments.Add("booking-report.pdf", SamplePdf("Booking page report", "Fairfield Physio, 3 November 2026", "The booking page spins on phones after the date is picked."),
        new MimeKit.ContentType("application", "pdf"));
    message.Body = body.ToMessageBody();
    using var mime = new MemoryStream();
    message.WriteTo(mime);
    store.SaveMailBody(work.Id, "INBOX", 41, mime.ToArray());
}

void Sample(string customer, DocumentKind kind, params (string Description, decimal Quantity, decimal Price)[] lines) =>
    store.Save(new StoredDocument
    {
        Id = StoredDocument.NewId(),
        Document = DocumentDefaults.Complete(new Document
        {
            Kind = kind,
            Origin = DocumentOrigin.New,
            Customer = new Customer { Name = customer },
            Lines = lines.Select(l => new Line { Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Price }).ToList(),
        }, new DocumentSettings(), DateOnly.FromDateTime(DateTime.Today)),
    });

// Nothing typed is lost: an invoice replaced by another one, and one left open when the app closes, are both saved.
{
    var invoices = store.List(DocumentKind.Invoice).Where(d => d.Xero.State == Webignite.Core.Xero.XeroWriteState.None && d.Status is DocumentStatus.Draft or DocumentStatus.AwaitingApproval).Take(2).ToList();
    vm.Invoices.OpenDocument(invoices[0]);
    vm.Invoices.Editor!.Reference = "Typed before another opened";
    vm.Invoices.OpenDocument(invoices[1]);
    vm.Invoices.Editor!.Reference = "Typed before closing";
    var problem = vm.PrepareToCloseAsync().GetAwaiter().GetResult();
    var kept = store.Get(invoices[0].Id)!.Document.Reference == "Typed before another opened"
        && store.Get(invoices[1].Id)!.Document.Reference == "Typed before closing" && problem is null;
    Check("Open invoices were saved when replaced and on closing", kept);
    vm.Invoices.Editor = null;
}

// Last, as its note stays on screen while the snapshot clock stands still.
// Every page on a big screen and in a small window: pages use the room they are given, Settings keeps a
// reading width, and the month fills the window both ways.
{
    foreach (var (size, width, height) in new[] { ("big", 1920.0, 1080.0), ("small", 1280.0, 800.0) })
    {
        window.Width = width;
        window.Height = height;
        foreach (var page in Enum.GetValues<Page>())
        {
            Open(page);
            Save($"size-{size}-{page.ToString().ToLowerInvariant()}");
        }
    }
    window.Width = 1920;
    window.Height = 1080;
    Open(Page.Calendar);
    Dispatcher.UIThread.RunJobs();
    var calendarView = window.GetVisualDescendants().OfType<CalendarView>().First();
    var days = calendarView.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Where(b => b.Classes.Contains("day")).ToList();
    // The month runs down to just above the dock, which with the bar along the top leaves each day a little over 100 high.
    var dockTop = window.GetVisualDescendants().OfType<DockView>().First().TranslatePoint(new Point(0, 0), window)?.Y ?? 0;
    var monthBottom = days.Count > 0 ? days[^1].TranslatePoint(new Point(0, days[^1].Bounds.Height), window)?.Y ?? 0 : 0;
    Check("On a big screen the calendar's days grow to fill the height, down to the dock",
        days.Count >= 28 && days[0].Bounds.Height > 100 && dockTop - monthBottom is >= 0 and < 80);
    var monthScroller = calendarView.GetVisualDescendants().OfType<Avalonia.Controls.ScrollViewer>().First(s => s.Name == "MonthScroller");
    Check("On a big screen the month fits without scrolling", monthScroller.Extent.Height <= monthScroller.Viewport.Height + 1);
    Open(Page.Retainers);
    Dispatcher.UIThread.RunJobs();
    var listPage = window.GetVisualDescendants().OfType<RetainersView>().FirstOrDefault();
    Check("On a big screen a list page is wider than the old reading width", listPage is { Bounds.Width: > 1200 });
    Open(Page.Settings);
    Dispatcher.UIThread.RunJobs();
    var settings = window.GetVisualDescendants().OfType<SettingsView>().FirstOrDefault();
    Check("Settings keeps a reading width on a big screen", settings is { Bounds.Width: <= 1040 });

    // Calendar and Planner sized by dragging: kept, and a fresh copy of the page opens at that size.
    var calendarPage = (CalendarViewModel)vm[Page.Calendar].Main.Page;
    calendarPage.KeepMonthHeight(420);
    var sizedCalendar = vm.OpenAnother(Page.Calendar);
    Dispatcher.UIThread.RunJobs();
    var sizedView = window.GetVisualDescendants().OfType<CalendarView>().First(v => v.IsEffectivelyVisible);
    var sizedScroller = sizedView.GetVisualDescendants().OfType<Avalonia.Controls.ScrollViewer>().First(s => s.Name == "MonthScroller");
    Check("A month dragged shorter opens at that height", sizedScroller.Bounds.Height is > 300 and < 420
        && services.Settings.CalendarSizes.MonthHeight == 420);
    Save("calendar-sized");
    calendarPage.KeepMonthHeight(null);
    vm.CloseTab(sizedCalendar);
    {
        // The week from today, with hours: two meetings at the same time sit side by side, outlined as a clash, and
        // a task can be added on a day from its +.
        var plannerPage = WeekPage();
        var weekToday = DateOnly.FromDateTime(DateTime.Today);
        services.Store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "week-a", Title = "Call with the bank", Date = weekToday, Start = new TimeOnly(9, 30), End = new TimeOnly(10, 30) });
        services.Store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "week-b", Title = "School run", Date = weekToday, Start = new TimeOnly(10, 0), End = new TimeOnly(10, 45) });
        plannerPage.Refresh();
        Dispatcher.UIThread.RunJobs();
        Check("The week starts today", plannerPage.Days[0].Date == weekToday && plannerPage.WeekTitle.StartsWith("Today to ", StringComparison.Ordinal));
        var clash = plannerPage.Days[0].Timed.Where(t => t.Item.Title is "Call with the bank" or "School run").ToList();
        Check("Two meetings at once sit side by side and are marked as a clash", clash.Count == 2 && clash.All(t => t.Overlaps && t.Lanes >= 2) && clash.Select(t => t.Lane).Distinct().Count() == 2);
        Save("week-hours");
        plannerPage.Days[2].StartAddingCommand.Execute(null);
        plannerPage.Days[2].NewTask = "Ring the florist";
        plannerPage.Days[2].AddCommand.Execute(null);
        Check("A task added on a day is due that day", store.ListTasks().Any(t => t.Title == "Ring the florist" && t.Due == weekToday.AddDays(2)));
        services.Store.DeleteEvent("week-a");
        services.Store.DeleteEvent("week-b");
    }
    MonthAgain();
    window.Width = 1280;
    window.Height = 860;
    Open(Page.Overview);
}

// Inbox, as Asana's: what my partner did on a task of mine, a mention, a like and a task given to me.
{
    var project = services.Projects.Projects().First(p => p.Shared);
    var me = services.Me().Id;
    var partner = services.Team().Partner!;
    var asPartner = new Webignite.Services.ProjectService(services.Store, () => partner.Id);
    var mine = services.Projects.AddTask(new Webignite.Core.Projects.ProjectTask { Id = Webignite.Core.Projects.ProjectRules.NewId(), ProjectId = project.Id, Title = "Ask the client for their logo files" }).Saved!;
    asPartner.AddComment(mine.Id, $"@{services.Me().Name} they sent them through. They're in the shared folder now.");
    asPartner.LikeTask(mine.Id, true);
    asPartner.ChangeTask(mine.Id, t => t with { Done = true });
    var given = asPartner.AddTask(new Webignite.Core.Projects.ProjectTask { Id = Webignite.Core.Projects.ProjectRules.NewId(), ProjectId = project.Id, Title = "Send the client the colour options" }).Saved!;
    asPartner.ChangeTask(given.Id, t => t with { AssignedTo = me });
    Open(Page.Inbox);
    Dispatcher.UIThread.RunJobs();
    var inboxPage = (InboxViewModel)vm[Page.Inbox].Main.Page;
    var rows = inboxPage.Rows.OfType<InboxRow>().ToList();
    Check("Inbox lists what my partner did: given to me, completed, liked and mentioned, newest first, all unread",
        rows.Count == 4 && rows.All(r => r.IsUnread) && rows[0].Line.EndsWith("assigned this task to you", StringComparison.Ordinal)
        && rows.Any(r => r.Line.EndsWith("mentioned you", StringComparison.Ordinal) && r.HasSnippet)
        && rows.Any(r => r.Line.EndsWith("liked your task", StringComparison.Ordinal)));
    Check("Inbox groups them under Today", inboxPage.Rows.OfType<InboxHeading>().Single().Title == "Today");
    Wait(Task.Run(services.Inbox.Unread), "Counting Inbox");
    Save("inbox");
    rows[1].ArchiveCommand.Execute(null);
    Check("Archiving takes one out of Activity and reads it", inboxPage.Rows.OfType<InboxRow>().Count() == 3 && services.Inbox.Unread() == 3);
    inboxPage.ShowArchiveCommand.Execute(null);
    Check("Archive shows it, ready to move back", inboxPage.Rows.OfType<InboxRow>().Single().IsArchived);
    inboxPage.ShowActivityCommand.Execute(null);
    inboxPage.MarkAllReadCommand.Execute(null);
    Check("Mark all as read reads them all", services.Inbox.Unread() == 0 && inboxPage.Rows.OfType<InboxRow>().All(r => !r.IsUnread) && !inboxPage.HasUnread);
    Open(Page.Overview);
}

// A project's Messages tab, as Asana's: a conversation with a reply from my partner, and the Share button.
{
    var project = services.Projects.Projects().First(p => p.Shared);
    var partner = services.Team().Partner!;
    var asPartner = new Webignite.Services.ProjectService(services.Store, () => partner.Id);
    services.Go.ProjectMessages(project.Id);
    Dispatcher.UIThread.RunJobs();
    var projectsPage = (ProjectsViewModel)vm[Page.Projects].Main.Page;
    Check("Messages opens on its own tab with no task tools", projectsPage.IsMessages && !projectsPage.ShowsTaskTools && projectsPage.MessagesPart.NoMessages);
    projectsPage.MessagesPart.NewMessageSubject = "Kick-off";
    projectsPage.MessagesPart.NewMessageText = "Site map and the first wireframes are in the shared folder. Launch is planned for the 20th.";
    projectsPage.MessagesPart.PostMessageCommand.Execute(null);
    var kickOff = services.Projects.Messages(project.Id)[0].Start;
    asPartner.PostMessage(project.Id, "", $"@{services.Me().Name} the 20th works for me. I'll have the copy done by the 14th.", kickOff.Id);
    asPartner.LikeMessage(kickOff.Id, true);
    projectsPage.Refresh();
    Dispatcher.UIThread.RunJobs();
    Check("A message posted shows with my partner's reply and like", projectsPage.MessagesPart.MessageThreads.Count == 1
        && projectsPage.MessagesPart.MessageThreads[0].Replies.Count == 1 && projectsPage.MessagesPart.MessageThreads[0].Start.LikeCount == "1"
        && projectsPage.MessagesPart.NewMessageSubject.Length == 0);
    Save("project-messages");
    projectsPage.ListViewCommand.Execute(null);
    Open(Page.Overview);
}

// An error on the screen's thread is logged and shown as a note; the app keeps going. Exits with an error if not.
{
    Webignite.Data.AppLog.UseRoot(data);
    Background.CatchUnhandled();
    Dispatcher.UIThread.Post(() => throw new InvalidOperationException("A test problem from the snapshot tool."));
    Dispatcher.UIThread.RunJobs();
    var logged = File.Exists(Webignite.Data.AppLog.CurrentFile(DateTimeOffset.Now))
        && File.ReadAllText(Webignite.Data.AppLog.CurrentFile(DateTimeOffset.Now)).Contains("A test problem from the snapshot tool.");
    Check("An error on the screen's thread was caught and logged", logged);
    Save("problem-note");
}

// Folders for clients and projects, for the person who switched that on: a note offers one, a click makes it.
{
    var offered = new List<(string Title, string Text, Action? Act)>();
    var noteBefore = services.ShowNote;
    services.ShowNote = (title, text, act) => offered.Add((title, text, act));
    var g3 = services.Clients.Change(services.Clients.Add("Francois Booyse").Id, c => c with { Company = "G3" })!;
    Webignite.Desktop.Files.FolderOffers.Offer(services, g3);
    Check("No folder is offered until that is switched on", offered.Count == 0 && !services.Settings.Files.OfferFolders);
    var template = Path.Combine(projects, "_TEMPLATE-new-site");
    Directory.CreateDirectory(Path.Combine(template, "Design"));
    File.WriteAllText(Path.Combine(template, "Brief.txt"), "What the site is for");
    services.Settings.Files = services.Settings.Files with { OfferFolders = true, ProjectTemplate = template };
    Webignite.Desktop.Files.FolderOffers.Offer(services, g3);
    Check("A new client's folder is offered under the company's name", offered.Count == 1 && offered[0].Text.EndsWith(Path.Combine("Projects", "G3") + ".", StringComparison.Ordinal)
        && !Directory.Exists(Path.Combine(projects, "G3")));
    offered[0].Act!();
    Check("A click makes it and keeps it on the client", Directory.Exists(Path.Combine(projects, "G3")) && services.Clients.Get(g3.Id)!.Folder == Path.Combine(projects, "G3"));
    var trimax = services.Clients.Change(services.Clients.Add("Trimax").Id, c => c with { Direct = true })!;
    offered.Clear();
    Webignite.Desktop.Files.FolderOffers.Offer(services, trimax);
    Check("A client we work with directly goes with the other direct clients", offered.Count == 1 && offered[0].Text.EndsWith(Path.Combine("Projects", "Webignite", "Trimax") + ".", StringComparison.Ordinal));

    // A project gets its client: its folder is offered inside the client's, started from the template.
    var (amos, _) = services.Projects.Add(new Webignite.Core.Projects.Project { Id = Webignite.Core.Projects.ProjectRules.NewId(), Name = "Amos website" });
    Open(Page.Projects);
    var folderPage = (ProjectsViewModel)vm[Page.Projects].Main.Page;
    folderPage.Refresh();
    folderPage.OpenProject(amos!.Id);
    Check("A project without a client has no folder part", !folderPage.ShowProjectFolder);
    offered.Clear();
    folderPage.PickClient(folderPage.ClientChoices.First(c => c.Value?.Id == g3.Id));
    var amosFolder = Path.Combine(projects, "G3", "Amos website");
    Check("Giving a project its client offers its folder inside the client's", offered.Count == 1 && offered[0].Text.EndsWith(Path.Combine("Projects", "G3", "Amos website") + ".", StringComparison.Ordinal)
        && folderPage is { ShowProjectFolder: true, HasProjectFolder: false });
    offered[0].Act!();
    for (var i = 0; i < 300 && !folderPage.HasProjectFolder; i++)
    {
        Thread.Sleep(10);
        Dispatcher.UIThread.RunJobs();
    }
    Check("A click makes it with what is in the template folder", folderPage.ProjectFolderPath == amosFolder && File.Exists(Path.Combine(amosFolder, "Brief.txt")) && Directory.Exists(Path.Combine(amosFolder, "Design")));
    // Notes about a project: started from its Overview, kept in Notes, listed back on the project.
    folderPage.NewProjectNoteCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("A new note from a project is about it and its client, and opens in Notes", vm.Selected.Key == Page.Notes
        && vm.Notes.Open is { } projectNote && projectNote.ProjectId == amos.Id && projectNote.ClientId == g3.Id && vm.Notes.OpenProject?.Id == amos.Id);
    vm.Notes.Title = "Kick-off meeting";
    vm.Notes.Keep();
    Save("note-about-project");
    Open(Page.Projects);
    folderPage.Refresh();
    Check("The project's Overview lists its notes", folderPage.ProjectNotes.Count == 1 && folderPage.ProjectNotes[0].Name == "Kick-off meeting");
    services.Go.ProjectNotes(amos.Id, amos.Name);
    Check("Notes can show only a project's notes", vm.Notes.Place is { Kind: Webignite.Core.Notes.NotePlace.Project } && vm.Notes.Rows.Count == 1);
    Open(Page.Projects);
    folderPage.OverviewViewCommand.Execute(null);
    Save("project-folder");

    // A rename offers to rename the folder; the project's folder inside follows.
    offered.Clear();
    var renamed = services.Clients.Change(g3.Id, c => c with { Company = "G3 Creative" })!;
    Webignite.Desktop.Files.FolderOffers.OfferRename(services, services.Clients.Get(g3.Id)! with { Company = "G3" }, renamed);
    Check("A client's new name offers to rename their folder", offered.Count == 1 && Directory.Exists(Path.Combine(projects, "G3")));
    offered[0].Act!();
    Check("A click renames it, and the project's folder is still found", Directory.Exists(Path.Combine(projects, "G3 Creative", "Amos website")) && !Directory.Exists(Path.Combine(projects, "G3"))
        && services.Clients.Get(g3.Id)!.Folder == Path.Combine(projects, "G3 Creative")
        && services.Settings.Files.ProjectFolders[amos.Id] == Path.Combine(projects, "G3 Creative", "Amos website"));
    services.ShowNote = noteBefore;

    Open(Page.Settings);
    var folderSettings = (SettingsViewModel)vm.Current.Page;
    folderSettings.Refresh();
    folderSettings.Open("files");
    Save("settings-folders");
    Open(Page.Clients);
    vm.Clients.Refresh();
    Check("The client list shows the company, with the name invoices go to beneath", vm.Clients.Rows.Any(r => r.Name == "G3 Creative" && r.Contact.StartsWith("Francois Booyse", StringComparison.Ordinal)));
    Save("clients-company");
}

// Needs you lines can be dismissed, Today's items cleared where they are, and the app's notes are kept under the bell.
{
    Action? undo = null;
    var noteWas = services.ShowNote;
    services.ShowNote = (_, text, act) => { if (text == Webignite.Core.Overview.NoteHistory.UndoText) undo = act; };
    store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "today-1", Title = "Phone the printer", Due = DateOnly.FromDateTime(DateTime.Today), Created = DateTimeOffset.UtcNow });
    store.SaveEvent(new Webignite.Core.Calendar.CalendarEvent { Id = "today-e", Title = "Coffee with Thandi", Date = DateOnly.FromDateTime(DateTime.Today), Start = new TimeOnly(15, 0) });
    Open(Page.Overview);
    vm.Overview.Refresh();
    if (vm.Overview.HasMoreSummary)
        vm.Overview.ToggleSummaryCommand.Execute(null);
    var needs = vm.Overview.Summary.Count;
    var goes = vm.Overview.Summary.First(l => !l.CanWaveOff);
    var goesText = goes.Text;
    Check("Every Needs you line has one way off: Dismiss, or No reply needed for mail", goes.WaveOffLabel == "Dismiss"
        && vm.Overview.Summary.Where(l => l.CanWaveOff).All(l => l.WaveOffLabel == "No reply needed"));
    goes.WaveOffCommand.Execute(null);
    Check("A Needs you line can be dismissed, and stays away when the page is read again", vm.Overview.Summary.All(l => l.Text != goesText)
        && services.Settings.NeedsYouDismissed.Count == 1 && undo is not null);
    vm.Overview.Refresh();
    Check("It is still gone after a refresh", vm.Overview.Summary.All(l => l.Text != goesText));
    undo!();
    Check("Undo puts the line back", vm.Overview.Summary.Any(l => l.Text == goesText) && services.Settings.NeedsYouDismissed.Count == 0);

    var todo = vm.Overview.Today.First(i => i.Title == "Phone the printer");
    var meeting = vm.Overview.Today.First(i => i.Title == "Coffee with Thandi");
    Check("Today's items say what clearing them does", todo is { CanClear: true, ClearLabel: "Done" } && meeting is { CanClear: true, ClearLabel: "Dismiss" }
        && todo.KindAndClear.EndsWith("Done", StringComparison.Ordinal) && meeting.KindAndClear.StartsWith("Event", StringComparison.Ordinal));
    Save("overview-today-clear");
    todo.Clear();
    Check("Done on Today ticks the to-do off", store.ListTasks().First(t => t.Id == "today-1").Done && vm.Overview.Today.All(i => i.Title != "Phone the printer"));
    undo!();
    Check("Undo unticks it", !store.ListTasks().First(t => t.Id == "today-1").Done && vm.Overview.Today.Any(i => i.Title == "Phone the printer"));
    vm.Overview.Today.First(i => i.Title == "Coffee with Thandi").Clear();
    Check("Dismiss takes an event off Today and leaves it in the calendar", vm.Overview.Today.All(i => i.Title != "Coffee with Thandi") && store.GetEvent("today-e") is not null);
    store.DeleteEvent("today-e");
    store.ChangeTask("today-1", t => t with { Done = true });
    services.ShowNote = noteWas;

    // A long day: Today shows its first 12 things with Show more, so opening the app doesn't draw a row for each.
    {
        vm.Overview.Refresh();
        var before = vm.Overview.TodayRows.All.Count;
        for (var i = 1; i <= 20; i++)
            store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = $"long-{i}", Title = $"Check site {i} after the update", Due = DateOnly.FromDateTime(DateTime.Today), Created = DateTimeOffset.UtcNow });
        vm.Overview.Refresh();
        Dispatcher.UIThread.RunJobs();
        Check("A long day shows its first 12 things, with Show more for the rest",
            vm.Overview.Today.Count == 12 && vm.Overview.TodayRows.MoreText == $"Show {before + 20 - 12} more");
        // The picture is of Today, which sits below the fold: the page is scrolled to it, then back.
        var todayCard = window.GetVisualDescendants().OfType<Avalonia.Controls.Border>().First(b => b.Name == "TodayCard");
        var overviewScroller = todayCard.FindAncestorOfType<Avalonia.Controls.ScrollViewer>()!;
        overviewScroller.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        Save("overview-long-day");
        overviewScroller.ScrollToHome();
        vm.Overview.TodayRows.ToggleCommand.Execute(null);
        Check("Show more shows the whole day, and offers to show fewer", vm.Overview.Today.Count == before + 20 && vm.Overview.TodayRows.MoreText == "Show fewer");
        vm.Overview.TodayRows.ToggleCommand.Execute(null);
        Open(Page.Home);
        var home = (ProjectsViewModel)vm[Page.Home].Main.Page;
        home.ShowMine();
        Dispatcher.UIThread.RunJobs();
        Check("My day shows the first few of a long day, with Show more for the rest",
            home.MyRows.OfType<TodoRow>().Count(r => r.Todo.Id.StartsWith("long-", StringComparison.Ordinal)) < 20 && home.MyRows.OfType<MyMoreRow>().Any());
        Save("home-long-day");
        home.MyRows.OfType<MyMoreRow>().First().ShowAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("Show more shows the whole group", home.MyRows.OfType<TodoRow>().Count(r => r.Todo.Id.StartsWith("long-", StringComparison.Ordinal)) == 20);
        Save("home-long-day-all");
        for (var i = 1; i <= 20; i++)
            store.DeleteTask($"long-{i}");
        Open(Page.Overview);
        vm.Overview.Refresh();
    }

    services.Settings.NoteHistory = [];
    vm.ShowNotifications();
    var noteOpened = false;
    vm.KeepNote("kendalcoffee.co.uk is down", "It stopped answering at 10:41.", () => noteOpened = true);
    vm.KeepNote("Deleted the quote", Webignite.Core.Overview.NoteHistory.UndoText, () => { });
    vm.KeepNote("Payment received", "Kendal Coffee Roasters paid INV-0107.", null);
    Check("Notes are kept under the bell, newest first, without the offers to undo", vm.Notifications.Count == 2 && vm.UnseenNotifications == 2
        && vm.Notifications[0].Title == "Payment received" && vm.Notifications[1].CanOpen && !vm.Notifications[0].CanOpen);
    vm.NotificationsSeen();
    vm.Notifications[1].OpenCommand.Execute(null);
    Check("Opening the list marks them seen, and a note still opens what it was about", vm.UnseenNotifications == 0 && noteOpened);
    vm.Notifications[0].DismissCommand.Execute(null);
    Check("A note can be dismissed, and all of them cleared", vm.Notifications.Count == 1 && services.Settings.NoteHistory.Count == 1);
    vm.ClearNotificationsCommand.Execute(null);
    Check("Clear all empties the list", vm.Notifications.Count == 0 && vm.NoNotifications);
}

// A mail being written opens in a window of its own when that is switched on, and the page goes on showing the mail being read.
{
    services.Settings.ComposeInWindow = true;
    Open(Page.Mail);
    var writing = vm.Mail;
    if (writing.Composer is not null)
        writing.Composer.DiscardCommand.Execute(null);
    writing.WriteCommand.Execute(null);
    if (writing.Composer is { } newMail)
        newMail.Subject = "Proofs for Friday";
    Dispatcher.UIThread.RunJobs();
    var composeWindow = window.ComposeWindows.FirstOrDefault();
    Check("A new mail opens in a window of its own, named after its subject, not tied to the main window",
        composeWindow is { Title: "Proofs for Friday", Owner: null } && writing is { ComposerOut: true, ShowComposerHere: false });
    if (composeWindow is not null)
    {
        SaveWindow(composeWindow, "mail-compose-window");
        var fresh = writing.Composer!;
        Check("A new mail shows Cc, Bcc and Reply-To as buttons, with no boxes for them", !fresh.ShowCc && !fresh.ShowBcc && !fresh.ShowReplyTo);
        fresh.OpenBccCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("Clicking Bcc opens only the Bcc box", fresh is { ShowBcc: true, ShowCc: false, ShowReplyTo: false });
        SaveWindow(composeWindow, "mail-compose-window-bcc");
        // Made big (as when maximised), the mail and its boxes stretch to fill the window.
        composeWindow.WindowState = Avalonia.Controls.WindowState.Maximized;
        composeWindow.Width = 1600;
        composeWindow.Height = 1000;
        Dispatcher.UIThread.RunJobs();
        SaveWindow(composeWindow, "mail-compose-window-big");
        var composeView = composeWindow.GetVisualDescendants().OfType<ComposeView>().FirstOrDefault();
        Check("A mail's window made big stretches the mail to fill it",
            composeView is not null && composeView.Bounds.Width >= composeWindow.ClientSize.Width - 1 && composeView.Bounds.Height >= composeWindow.ClientSize.Height - 1);
        composeWindow.WindowState = Avalonia.Controls.WindowState.Normal;
        composeWindow.Width = 780;
        composeWindow.Height = 720;
        // Closing a mail with something typed asks in a pop-up over it; Keep writing leaves it as it was.
        composeWindow.Close();
        Dispatcher.UIThread.RunJobs();
        Check("Closing a typed mail with the window's X asks whether to save it as a draft, and the window stays",
            fresh.AskingToDiscard && window.ComposeWindows.Count == 1);
        SaveWindow(composeWindow, "mail-compose-close-question");
        fresh.KeepWritingCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("Keep writing goes back to the mail", !fresh.AskingToDiscard && window.ComposeWindows.Count == 1);
    }
    writing.Composer!.DiscardCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Closing the mail closes its window", writing.Composer is null && window.ComposeWindows.Count == 0);
    services.Settings.ComposeInWindow = false;
}

// A draft Claude saved in Drafts: one click opens it in the editor, saying who drafted it, here or in a window of its
// own that fits on the screen. With another mail being written, the draft says so where you look, with Show that mail.
{
    var draftsFolder = store.ListMailFolders(invoiceBox.Id).FirstOrDefault(f => f.Role == Webignite.Core.Mail.FolderRole.Drafts);
    if (draftsFolder is null)
    {
        draftsFolder = new Webignite.Core.Mail.MailFolder { AccountId = invoiceBox.Id, Path = "Drafts", Name = "Drafts", Role = Webignite.Core.Mail.FolderRole.Drafts };
        store.SaveMailFolder(draftsFolder);
    }
    var proofs = new Webignite.Core.Mail.OutgoingMail
    {
        AccountId = invoiceBox.Id, To = [new("Thandi Mokoena", "thandi@kendalcoffee.co.za")], Subject = "Brochure proofs",
        Body = "Hi Thandi,\n\nThe brochure proofs are attached. Shout if anything needs changing before Friday." + Webignite.Core.Mail.Replies.StartBody(invoiceBox.Signature),
    };
    var drafted = Webignite.Mail.MailComposer.Build(proofs, invoiceBox, files: [("Brochure proofs.pdf", new byte[24_000])]);
    drafted.Headers.Add(Webignite.Mail.MailComposer.DraftedByHeader, "Claude");
    const uint proofsUid = 9001;
    store.SaveMailBody(invoiceBox.Id, draftsFolder.Path, proofsUid, Webignite.Mail.MailComposer.ToBytes(drafted));
    store.SaveMailSummaries([new Webignite.Core.Mail.MailSummary
    {
        AccountId = invoiceBox.Id, Folder = draftsFolder.Path, Uid = proofsUid, MessageId = drafted.MessageId, Date = DateTimeOffset.Now,
        From = new(invoiceBox.DisplayName, invoiceBox.Address), To = proofs.To, Subject = proofs.Subject, Seen = true, HasAttachments = true,
        Preview = "The brochure proofs are attached.",
    }]);
    Open(Page.Mail);
    var drafts = vm.Mail;
    if (drafts.Composer is not null)
        drafts.Composer.DiscardCommand.Execute(null);
    drafts.Reload();
    drafts.Open(drafts.Mailboxes.SelectMany(m => m.Folders).First(f => f.Kind == FolderKind.Folder && f.Mailbox.Id == invoiceBox.Id && f.Path == draftsFolder.Path));
    void ClickDraft()
    {
        var clicked = drafts.Select(drafts.Messages.First(r => r.Summary.Uid == proofsUid));
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!clicked.IsCompleted && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }
    ClickDraft();
    Check("One click on a draft Claude saved opens it in the editor, saying who drafted it, with its file",
        drafts.Composer is { HasDraftedBy: true, Heading: "Draft", Attachments.Count: 1 } && drafts.ShowComposerHere);
    Save("mail-assistant-draft");
    drafts.Composer!.DiscardCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();

    services.Settings.ComposePlace = null;
    services.Settings.ComposeInWindow = true;
    drafts.Reader!.EditDraftCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    var draftWindow = window.ComposeWindows.FirstOrDefault();
    var onScreen = window.Screens.ScreenFromWindow(window)?.WorkingArea;
    Check("In a window of its own, the draft opens no bigger than the screen and wholly on it",
        draftWindow is not null && draftWindow.Height <= WindowFit.StartHeight
        && (onScreen is not { } area || (draftWindow.Position.X >= area.X && draftWindow.Position.Y >= area.Y
            && draftWindow.Position.Y + (draftWindow.Height + WindowFit.FrameHeight) <= area.Bottom + 1)));
    if (draftWindow is not null)
    {
        SaveWindow(draftWindow, "mail-assistant-draft-window");
        draftWindow.Width = 700;
        draftWindow.Position = new PixelPoint(draftWindow.Position.X + 10, draftWindow.Position.Y);
    }
    drafts.Composer!.CloseCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("A mail window's size and place are kept for the next one on this PC", services.Settings.ComposePlace is { Width: 700 });

    // Another mail with something typed in it, in its own window: clicking the draft says so in the reader.
    drafts.WriteCommand.Execute(null);
    drafts.Composer!.Subject = "Hosting renewal";
    Dispatcher.UIThread.RunJobs();
    ClickDraft();
    Check("With another mail being written, clicking the draft says so where you look, with Show that mail",
        drafts.Reader is { WritingElsewhere: true } && drafts.Composer is { Subject: "Hosting renewal" });
    Save("mail-assistant-draft-writing-elsewhere");
    drafts.Reader!.ShowWritingCommand.Execute(null);
    Check("Show that mail clears the note", drafts.Reader is { WritingElsewhere: false });
    drafts.Composer!.DiscardCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    services.Settings.ComposeInWindow = false;
    store.DeleteMailMessages(invoiceBox.Id, draftsFolder.Path, [proofsUid]);
    services.Settings.ComposePlace = null;
}

// Mail's From Claude and ChatGPT: on top of the folders with a count while anything waits, listing the mail they
// prepared and the drafts they saved, newest first, each to open or let go. In every menu layout and look.
{
    var draftsPath = store.ListMailFolders(invoiceBox.Id).First(f => f.Role == Webignite.Core.Mail.FolderRole.Drafts).Path;
    var drafted = Webignite.Mail.MailComposer.Build(new Webignite.Core.Mail.OutgoingMail
    {
        AccountId = invoiceBox.Id, To = [new("Thandi Mokoena", "thandi@kendalcoffee.co.za")], Subject = "Brochure proofs",
        Body = "Hi Thandi,\n\nThe brochure proofs are attached. Shout if anything needs changing before Friday.",
    }, invoiceBox);
    drafted.Headers.Add(Webignite.Mail.MailComposer.DraftedByHeader, "Claude");
    const uint proofsUid = 9002;
    store.SaveMailBody(invoiceBox.Id, draftsPath, proofsUid, Webignite.Mail.MailComposer.ToBytes(drafted));
    store.SaveMailSummaries([new Webignite.Core.Mail.MailSummary
    {
        AccountId = invoiceBox.Id, Folder = draftsPath, Uid = proofsUid, MessageId = drafted.MessageId, Date = DateTimeOffset.Now.AddMinutes(-12),
        From = new(invoiceBox.DisplayName, invoiceBox.Address), To = [new("Thandi Mokoena", "thandi@kendalcoffee.co.za")], Subject = "Brochure proofs", Seen = true,
        Preview = "Hi Thandi, The brochure proofs are attached. Shout if anything needs changing before Friday.",
    }]);
    var proposalsWere = services.Proposals.Waiting;
    store.SetSetting("assistant-proposals", new List<Webignite.Core.Assistants.AssistantProposal>
    {
        new()
        {
            Id = "snap-chase", Kind = Webignite.Core.Assistants.ProposalKind.Chase, From = "ChatGPT", Created = DateTimeOffset.Now.AddMinutes(-3),
            Title = "Chase Bramley Builders for the site photos", To = "pieter@bramleybuilders.co.za", Subject = "Photos for the new site",
            Body = "Hi Pieter,\n\nJust checking in on the photos from the Sandton job. Could you send them by Friday so the gallery page can go live?\n\nThanks,\nEddie",
        },
        new()
        {
            Id = "snap-task", Kind = Webignite.Core.Assistants.ProposalKind.Task, From = "Claude", Created = DateTimeOffset.Now.AddMinutes(-1),
            Title = "Renew the SSL for kendalcoffee.co.za", TaskLine = "Renew the SSL for kendalcoffee.co.za Friday",
        },
    });
    Open(Page.Mail);
    var mailPage = vm.Mail;
    if (mailPage.Composer is not null)
        mailPage.Composer.DiscardCommand.Execute(null);
    mailPage.Reload();
    var fromAssistants = mailPage.Mailboxes[0].Folders.FirstOrDefault(f => f.Kind == FolderKind.FromAssistants);
    Check("From Claude and ChatGPT is on top of the folders with a count of the mail waiting (a task stays on Overview)",
        fromAssistants is { UnreadText: "2" } && mailPage.Mailboxes[0].Folders[0] == fromAssistants);
    mailPage.Open(fromAssistants!);
    Dispatcher.UIThread.RunJobs();
    Check("It lists the chase and the draft, newest first, each with Open and Decline or Delete draft",
        mailPage.AssistantsPart.Items.Select(i => i.DismissText).SequenceEqual(["Decline", "Delete draft"]) && mailPage.ShowsAssistants);
    var layoutWas = services.Settings.Appearance;
    foreach (var (places, name) in new[] { (MenuPlaces.Both, "tabs-dock"), (MenuPlaces.Top, "tabs"), (MenuPlaces.Dock, "dock"), (MenuPlaces.Side, "side") })
    {
        services.Settings.Appearance = layoutWas with { Places = places };
        Dispatcher.UIThread.RunJobs();
        Save($"mail-from-assistants-{name}");
    }
    services.Settings.Appearance = layoutWas;
    Dispatcher.UIThread.RunJobs();
    SaveLooks("mail-from-assistants");
    services.Settings.Appearance = layoutWas with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite };
    Dispatcher.UIThread.RunJobs();
    Save("mail-from-assistants-dark");
    services.Settings.Appearance = layoutWas with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite, Style = LookStyle.Airy };
    Dispatcher.UIThread.RunJobs();
    Save("mail-from-assistants-dark-airy");
    services.Settings.Appearance = layoutWas;
    Dispatcher.UIThread.RunJobs();

    // Declined in Mail, it goes from Overview too.
    mailPage.AssistantsPart.Items[0].DismissCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Declining in Mail takes it off Overview's list too", services.Proposals.Waiting.All(p => p.Id != "snap-chase")
        && mailPage.AssistantsPart.Items.Count == 1);
    store.SetSetting("assistant-proposals", proposalsWere.ToList());
    store.DeleteMailMessages(invoiceBox.Id, draftsPath, [proofsUid]);
    mailPage.Reload();
    Check("With nothing waiting, the row goes once you leave it", mailPage.Mailboxes[0].Folders.All(f => f.Kind != FolderKind.FromAssistants || f.IsCurrent));
    mailPage.Open(mailPage.Mailboxes[0].Folders.First(f => f.Kind != FolderKind.FromAssistants));
    mailPage.Reload();
    Check("With nothing waiting and another folder open, From Claude and ChatGPT isn't there", mailPage.Mailboxes[0].Folders.All(f => f.Kind != FolderKind.FromAssistants));
}

// Quotes and invoices made in Webignite instead of Xero: numbered here, locked, paid off here.
{
    services.Settings.Documents = services.Settings.Documents with { MakeInWebignite = true };
    Open(Page.Invoices);
    vm.Invoices.NewCommand.Execute(null);
    var own = vm.Invoices.Editor!;
    own.CustomerName = "Fairfield Physio";
    own.Lines[0].Description = "Booking page changes";
    own.Lines[0].Price = "1800";
    Dispatcher.UIThread.RunJobs();
    Check("With invoices made in Webignite, a draft offers Approve and email instead of Create draft in Xero",
        own.ShowIssue && !own.ShowCreate && own.IssueButtonText == "Approve and email");
    Save("own-invoice-draft");
    Wait(own.IssueOnlyCommand.ExecuteAsync(null), "Making an invoice final in Webignite");
    Dispatcher.UIThread.RunJobs();
    var ownNumber = own.Title;
    Check("Made final, it carries on from the numbers there are and can't be changed",
        own.IsIssued && ownNumber.StartsWith("INV-", StringComparison.Ordinal) && !own.CanType && own.CanRecordPayment);
    Save("own-invoice-issued");
    Wait(own.StartPaymentCommand.ExecuteAsync(null), "Starting a payment");
    own.PaymentAmountText = "800";
    own.PaymentNote = "EFT";
    Wait(own.RecordPaymentCommand.ExecuteAsync(null), "Recording part of a payment");
    Dispatcher.UIThread.RunJobs();
    Check("Part of it paid, the rest is still owed", own.PaymentHint.Contains("1 000.00", StringComparison.Ordinal) || own.XeroMessage.Contains("still owed", StringComparison.Ordinal));
    Save("own-invoice-part-paid");
    own.StartCreditCommand.Execute(null);
    own.CreditAmountText = "";
    own.CreditReason = "Second round of changes not needed";
    Wait(own.DraftCreditCommand.ExecuteAsync(null), "Making a credit note for the rest");
    Dispatcher.UIThread.RunJobs();
    var credited = services.Documents.List(Webignite.Core.Documents.DocumentKind.Invoice).Single(d => d.Own?.Number == ownNumber);
    Check("A credit note for the rest gets its own number and leaves nothing owed",
        credited.Own!.Credits.Count == 1 && credited.Own.Credits[0].Number.StartsWith("CN-", StringComparison.Ordinal)
        && Webignite.Core.Documents.OwnInvoicing.Due(credited) == 0 && credited.Settled?.As == Webignite.Core.Documents.Settlement.Paid);
    var books = Webignite.Core.Books.Postings.All(services.Documents.List(), Webignite.Core.Books.ChartOfAccounts.Default);
    Check("Its invoice, payment and credit note are in the books, and they balance",
        books.Count(e => e.SourceId == credited.Id) == 3 && Webignite.Core.Books.BookReports.Trial(Webignite.Core.Books.ChartOfAccounts.Default, books, DateOnly.MaxValue).Balances);
    Save("own-invoice-credited");
    own.BackCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("The list says Sent and Not sent yet rather than Xero", vm.Invoices.ShowChips.Any(c => c.Label == "Sent") || vm.Invoices.Rows.Any(r => r.Number == ownNumber));
    Save("own-invoices-list");
    {
        // Both PCs made one final at once and gave it the same number: the list says so, and which to put right.
        var original = services.Documents.List(DocumentKind.Invoice).First(d => d.Own?.Number == ownNumber);
        var twin = services.Documents.Put(original with { Id = "twin-" + original.Id, Own = original.Own! with { Credits = [], Payments = [] }, Settled = null });
        vm.Invoices.Refresh();
        Dispatcher.UIThread.RunJobs();
        Check("The same number on two invoices made here shows as a problem", vm.Invoices.HasClash && vm.Invoices.Clash!.Contains(ownNumber, StringComparison.Ordinal));
        Save("own-invoices-clash");
        services.Documents.Change(twin.Id, d => OwnInvoicing.Void(d, DateTimeOffset.Now));
        vm.Invoices.Refresh();
        Dispatcher.UIThread.RunJobs();
        Check("Voiding one puts it right and the problem goes", !vm.Invoices.HasClash);
    }
    Check("Right-click on one made final here offers Email it; a draft here offers Make final and email",
        vm.Invoices.Rows.First(r => r.Number == ownNumber && r.Stored.Own?.Voided is null) is { CanEmail: true, CanIssueAndEmail: false }
        && vm.Invoices.Rows.Where(r => r.Stored.Status == DocumentStatus.Draft && !r.InXero).All(r => r.CanIssueAndEmail && !r.CanEmail));
    {
        // Bills follow the same switch: kept here, owed until marked paid, and paying one adds it to the month.
        Open(Page.Money);
        var ownBillsPage = (MoneyViewModel)window.GetVisualDescendants().OfType<MoneyView>().First().DataContext!;
        ownBillsPage.Refresh();
        Check("With quotes and invoices made here, bills are kept here too", ownBillsPage.OwnBills && !ownBillsPage.HasBills);
        ownBillsPage.StartBillByHandCommand.Execute(null);
        ownBillsPage.BillSupplier = "xneelo (Pty) Ltd";
        ownBillsPage.BillNumber = "INV-7790";
        ownBillsPage.BillTotal = "1899.00";
        ownBillsPage.BillDue = DateTime.Today.AddDays(-2);
        ownBillsPage.BillDate = DateTime.Today.AddDays(-9);
        ownBillsPage.BillCategory = "Hosting and servers";
        ownBillsPage.BillDescription = "Dedicated server, November";
        Wait(ownBillsPage.DraftBillCommand.ExecuteAsync(null), "Keeping a bill");
        var keptBill = store.ListSupplierBills().SingleOrDefault(b => b.Number == "INV-7790");
        Check("A bill typed in is kept, owed and overdue, under its kind of expense",
            keptBill is { Total: 1899m, Category: "Hosting and servers", Paid: null } && ownBillsPage.OwnBillRows.Single().IsOverdue && ownBillsPage.BillsSummary.Contains("overdue", StringComparison.Ordinal));
        Save("money-own-bills");
        ownBillsPage.OwnBillRows.Single().PayCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var paidBill = store.GetSupplierBill(keptBill!.Id);
        Check("Marking it paid adds the expense to the month, linked to the bill, and nothing is owed",
            paidBill is { Paid: not null } && ownBillsPage.ExpenseRows.Any(r => r.Party == "xneelo (Pty) Ltd" && r.Amount == Webignite.Core.Documents.Money.Show(1899m))
            && ownBillsPage.BillsSummary == "No bills to pay." && !ownBillsPage.OwnBillRows.Single().IsOwed);
        if (paidBill?.PaidEntryId is { } paidEntry)
            store.DeleteEntry(paidEntry);
        store.DeleteSupplierBill(keptBill.Id);
    }
    services.Settings.Documents = services.Settings.Documents with { MakeInWebignite = false };
}

// The Planner as a new person sees it: every Planner page from an empty start, then from the demo, for
// docs/planner-review.md. Saved under review/ in the output folder.
{
    var reviewOut = Path.Combine(output, "review");
    Directory.CreateDirectory(reviewOut);
    var wasDir = Environment.GetEnvironmentVariable(Webignite.Data.DataPaths.EnvironmentVariable);
    foreach (var (prefix, withDemo) in new[] { ("empty", false), ("demo", true) })
    {
        var folder = Directory.CreateTempSubdirectory("webignite-snapshot-review-").FullName;
        Environment.SetEnvironmentVariable(Webignite.Data.DataPaths.EnvironmentVariable, folder);
        var reviewStore = new LocalStore(Path.Combine(folder, "review.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        var reviewServices = AppServices.ForDemo(reviewStore);
        reviewServices.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off, Menu = Webignite.Core.Layout.MenuKind.Dock };
        if (withDemo)
            DemoLoader.LoadIfEmpty(reviewServices, DateOnly.FromDateTime(DateTime.Today));
        var reviewVm = new MainViewModel(reviewServices);
        var reviewWindow = new MainWindow { DataContext = reviewVm, Width = 1280, Height = 860 };
        reviewWindow.Show();
        void Shot(string name)
        {
            for (var i = 0; i < 4; i++)
                Dispatcher.UIThread.RunJobs();
            using var frame = reviewWindow.CaptureRenderedFrame();
            using var file = File.Create(Path.Combine(reviewOut, $"{prefix}-{name}.png"));
            frame?.Save(file, new PngBitmapEncoderOptions());
            Console.WriteLine($"Saved review/{prefix}-{name}");
        }
        void At(Page page, string name)
        {
            reviewVm.GoTo(page);
            Shot(name);
        }
        At(Page.Home, "home");
        At(Page.Inbox, "inbox");
        reviewVm.GoTo(Page.Projects);
        var plannerProjects = (ProjectsViewModel)reviewVm[Page.Projects].Main.Page;
        plannerProjects.ShowAll();
        Shot("projects");
        plannerProjects.ShowMine();
        Shot("my-tasks");
        plannerProjects.ShowTemplates();
        Shot("templates");
        if (reviewServices.Store.ListProjects().FirstOrDefault() is { } first)
        {
            plannerProjects.OpenProject(first.Id);
            foreach (var (command, name) in new[]
                     {
                         (plannerProjects.ListViewCommand, "project-list"), (plannerProjects.BoardViewCommand, "project-board"),
                         (plannerProjects.OverviewViewCommand, "project-overview"), (plannerProjects.TimelineViewCommand, "project-timeline"),
                         (plannerProjects.CalendarViewCommand, "project-calendar"),
                     })
            {
                command.Execute(null);
                Shot(name);
            }
            plannerProjects.ListViewCommand.Execute(null);
        }
        reviewVm.GoTo(Page.Calendar);
        var reviewCalendar = (CalendarViewModel)reviewVm[Page.Calendar].Main.Page;
        reviewCalendar.IsWeek = false;
        Shot("calendar-month");
        reviewCalendar.IsWeek = true;
        Shot("calendar-week");
        reviewCalendar.IsWeek = false;
        reviewVm.GoTo(Page.Calendar);
        ((CalendarViewModel)reviewVm[Page.Calendar].Main.Page).ShowDiary(DateOnly.FromDateTime(DateTime.Today));
        Shot("diary");
        ((CalendarViewModel)reviewVm[Page.Calendar].Main.Page).ShowMonthCommand.Execute(null);
        At(Page.Time, "time");
        reviewWindow.Close();
    }
    Environment.SetEnvironmentVariable(Webignite.Data.DataPaths.EnvironmentVariable, wasDir);
}

// Demo data: a store of its own, loaded with the invented companies, and the app opened on it with the banner.
{
    var demoFolder = Directory.CreateTempSubdirectory("webignite-snapshot-demo-").FullName;
    var wasDataDir = Environment.GetEnvironmentVariable(Webignite.Data.DataPaths.EnvironmentVariable);
    Environment.SetEnvironmentVariable(Webignite.Data.DataPaths.EnvironmentVariable, demoFolder); // receipts land here
    var demoKey = RandomNumberGenerator.GetBytes(32);
    var demoStore = new LocalStore(Path.Combine(demoFolder, "demo.db"), new Vault(demoKey));
    var demoServices = AppServices.ForDemo(demoStore);
    demoServices.Settings.PaTools = true; // the demo shows the personal assistant tools: trips, family and kit
    demoServices.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off, Menu = Webignite.Core.Layout.MenuKind.Dock };
    var demoToday = DateOnly.FromDateTime(DateTime.Today);
    Check("The demo loads into its empty folder", DemoLoader.LoadIfEmpty(demoServices, demoToday));
    Check("And only once", !DemoLoader.LoadIfEmpty(demoServices, demoToday));
    var demoVm = new MainViewModel(demoServices);
    var demoWindow = new MainWindow { DataContext = demoVm, Width = 1280, Height = 860 };
    demoWindow.Show();
    void SaveDemo(Page page, string name)
    {
        demoVm.GoTo(page);
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
        using var frame = demoWindow.CaptureRenderedFrame();
        using var file = File.Create(Path.Combine(output, name + ".png"));
        frame?.Save(file, new PngBitmapEncoderOptions());
        Console.WriteLine("Saved " + name);
    }
    Check("The demo says so across the top", demoVm.IsDemo && !vm.IsDemo);
    SaveDemo(Page.Overview, "demo-overview");
    {
        // Every diary is changed from Overview: a new appointment, then an existing one opened to change.
        var demoOverview = (OverviewViewModel)demoVm[Page.Overview].Main.Page;
        Check("Overview's figures are the business's: money owed, quotes waiting, tasks overdue and decisions",
            demoOverview.DecisionsCard.Figure == "5" && demoOverview.OwedCard.Figure.Length > 0);
        demoOverview.ToggleFigureCommand.Execute("Decisions");
        Check("A click on Needs a decision shows those mails with what can be done there",
            demoOverview.FigureRows.Count == 5 && demoOverview.FigureRows[0].Actions.Any(a => a.Label == "Not a decision"));
        SaveDemo(Page.Overview, "demo-overview-decisions");
        demoOverview.ToggleFigureCommand.Execute("Owed");
        Check("Money owed shows the invoices past their date, each with Draft a reminder",
            demoOverview.OwedOpen && demoOverview.FigureRows.All(r => r.Actions.Any(a => a.Label == "Draft a reminder")));
        SaveDemo(Page.Overview, "demo-overview-owed");
        demoOverview.CloseFigureCommand.Execute(null);
        // Each card folds to its heading, takes a height, or hides until Customise brings it back.
        CardLayouts.Change(l => l.Fold("overview.diaries", true).Height("overview.sweep", 120));
        Dispatcher.UIThread.RunJobs();
        demoWindow.Height = 1900;
        SaveDemo(Page.Overview, "demo-overview-cards-folded");
        demoWindow.Height = 860;
        var cards = demoWindow.GetVisualDescendants().OfType<Webignite.Desktop.Controls.FoldCard>().ToList();
        Check("A folded card shows only its heading, and a sized one keeps its height",
            cards.Any(c => c.Key == "overview.diaries") && services.Settings.CardLayout.IsFolded("overview.diaries")
            && services.Settings.CardLayout.HeightOf("overview.sweep") == 120);
        CardLayouts.Change(l => l.Hide("overview.diaries", true));
        Dispatcher.UIThread.RunJobs();
        Check("A hidden card goes", demoWindow.GetVisualDescendants().OfType<Webignite.Desktop.Controls.FoldCard>().Single(c => c.Key == "overview.diaries").IsVisible == false);
        CardLayouts.Change(_ => new Webignite.Core.Layout.CardLayout());
        Dispatcher.UIThread.RunJobs();
        demoOverview.DiaryPart.AddCommand.Execute(null);
        demoOverview.DiaryPart.Editor!.Title = "Call with the accountant";
        SaveDemo(Page.Overview, "demo-overview-new-appointment");
        demoOverview.DiaryPart.Editor.CancelCommand.Execute(null);
        demoOverview.DiaryPart.Days[0].Rows[0].EditCommand.Execute(null);
        Check("Picking an appointment opens it to change", demoOverview.DiaryPart.Editor is { IsNew: false });
        demoOverview.DiaryPart.Editor!.CancelCommand.Execute(null);
    }
    // The ribbon under the tabs, as Word has one: the pages and tools of the tab whose page is on screen.
    Check("Business's ribbon has the five billing pages first, then the rest",
        demoVm.DrawerPart.For(AppArea.Business).Select(i => i.Title).Take(5).SequenceEqual(["Clients", "Quotes", "Invoices", "Money", "Recurring"]));
    demoVm.GoTo(Page.Overview);
    Dispatcher.UIThread.RunJobs();
    Check("On Overview there is no ribbon: it is a tab of its own", !demoVm.DrawerPart.HasRibbon && demoVm.OverviewTab.IsOn);
    // A click on Planner's tab shows its ribbon over Overview; a page picked there opens.
    demoVm.PeekArea(AppArea.Planner);
    Dispatcher.UIThread.RunJobs();
    Check("A click on Planner's tab shows its ribbon over Overview, nothing marked", demoVm.DrawerPart.RibbonArea == AppArea.Planner
        && demoVm.DrawerPart.ShowsRibbon && !demoVm.DrawerPart.RibbonItems.Any(i => i.IsCurrent) && demoVm.Selected.Key == Page.Overview);
    demoVm.DrawerPart.RibbonItems.First(i => i.Title == "Calendar").OpenCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Picking a page in the ribbon opens it and marks it", demoVm.Selected.Key == Page.Calendar && demoVm.DrawerPart.RibbonItems.Single(i => i.IsCurrent).Title == "Calendar");
    demoVm.GoTo(Page.Quotes);
    Dispatcher.UIThread.RunJobs();
    Check("On Quotes the ribbon shows Accounts, Quotes marked", demoVm.DrawerPart.RibbonArea == AppArea.Business && demoVm.DrawerPart.RibbonItems.Single(i => i.IsCurrent).Title == "Quotes");
    SaveDemo(Page.Quotes, "ribbon-accounts");
    demoVm.DrawerPart.ToggleRibbonCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Ctrl+F1 folds the ribbon away", !demoVm.DrawerPart.ShowsRibbon && demoServices.Settings.Appearance.RibbonFolded);
    // With the ribbon folded, Accounts' pages show as card tabs above the page (Styles/Tabs.axaml).
    Check("With the ribbon folded, Quotes shows Accounts' pages as tabs above it", demoVm.ShowBillingStrip);
    SaveDemo(Page.Quotes, "billing-tabs-folded");
    demoVm.DrawerPart.ToggleRibbonCommand.Execute(null);
    {
        // What's new after an update: the newest note's lines, fixes by area, and Got it.
        vm.WhatsNewPart.Show();
        Dispatcher.UIThread.RunJobs();
        Save("whats-new");
        // A note can hold fixes alone, said by area.
        var firstLine = WhatsNew.Newest.Added.Count > 0 ? WhatsNew.Newest.Added[0] : WhatsNew.Newest.Fixes;
        Check("What's new shows the newest note's lines", window.GetVisualDescendants().OfType<WhatsNewNoteView>().Any(v => v.IsEffectivelyVisible)
            && window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == firstLine));
        vm.WhatsNewPart.CloseCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("Got it closes it and remembers it was seen", !window.GetVisualDescendants().OfType<WhatsNewView>().Any()
            && services.Settings.WhatsNewSeen == WhatsNew.Newest.Id);
    }
    SaveDemo(Page.Mail, "demo-mail");
    {
        // The Mail picks: Summarise this conversation, one mail at a time (Focus), people notes and Haven't been in touch.
        var demoMail = (MailViewModel)demoVm[Page.Mail].Main.Page;
        var threadRow = demoMail.Messages.FirstOrDefault(r => r.Thread.Count == 4);
        Check("The demo has a long conversation to summarise", threadRow is not null);
        if (threadRow is not null)
        {
            Wait(demoMail.Select(threadRow), "The conversation opened");
            Check("A long conversation offers Summarise this conversation", demoMail.Reader?.CanSummarise == true);
            Wait(demoMail.SummaryPart.Summarise(), "The conversation was summarised");
            Check("The summary says who wants what, what was agreed and what's still open, with a brief for Sam and Alex",
                demoMail.SummaryPart.Card is { } summaryCard && summaryCard.Text.Contains("Who wants what:", StringComparison.Ordinal)
                && summaryCard.Text.Contains("Agreed:", StringComparison.Ordinal) && summaryCard.Briefs.Count == 2);
            SaveDemo(Page.Mail, "summary");
            demoMail.SummaryPart.CloseCommand.Execute(null);
        }
        demoMail.FocusPart.Start(demoMail.Categories.Single(c => c.Name == "Wants time"));
        Until(() => demoMail.Reader is { IsLoading: false });
        SaveDemo(Page.Mail, "focus");
        Check("Focus fills Mail with one mail, its big actions and how many are left",
            demoMail.FocusPart.Showing is not null && demoMail.FocusPart.Progress.EndsWith("left in Wants time", StringComparison.Ordinal)
            && demoWindow.GetVisualDescendants().OfType<MailFocusView>().Any(v => v.IsEffectivelyVisible)
            && !demoWindow.GetVisualDescendants().OfType<PanelGrid>().Any(g => g.IsEffectivelyVisible && g.DataContext is MailViewModel));
        var focusLeft = demoMail.FocusPart.Left;
        demoMail.FocusPart.HandleKey("J");
        Until(() => demoMail.Reader is { IsLoading: false });
        Check("J skips to the next mail", demoMail.FocusPart.Left == focusLeft - 1);
        // The look follows the app's own settings, which the demo window shares.
        var appearanceBefore = services.Settings.Appearance;
        services.Settings.Appearance = appearanceBefore with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite };
        SaveDemo(Page.Mail, "focus-dark");
        services.Settings.Appearance = appearanceBefore;
        Dispatcher.UIThread.RunJobs();
        demoMail.FocusPart.HandleKey("Escape");
        Dispatcher.UIThread.RunJobs();
        Check("Esc leaves Focus and lets its screen go", !demoMail.FocusPart.IsOn && !demoWindow.GetVisualDescendants().OfType<MailFocusView>().Any());

        demoVm.GoTo(Page.Contacts);
        Dispatcher.UIThread.RunJobs();
        var demoPeople = (ContactsViewModel)demoVm[Page.Contacts].Main.Page;
        demoPeople.OpenPerson("demo-p-daniel");
        Wait(demoPeople.LastInTouchLoaded, "Last in touch was worked out");
        Check("Daniel's notes, assistant and Keep in touch show on his page",
            demoPeople.EditPreferences.Contains("Allergic to nuts", StringComparison.Ordinal) && demoPeople.EditAssistantName == "Chloe Hart"
            && demoPeople.EditKeepInTouch?.Value == 1 && demoPeople.LastInTouchText.StartsWith("Last in touch", StringComparison.Ordinal));
        Dispatcher.UIThread.RunJobs();
        if (demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.Button>().LastOrDefault(b => b.Content as string == "Save" && b.IsEffectivelyVisible) is { } notesEnd)
            Avalonia.Controls.ControlExtensions.BringIntoView(notesEnd);
        SaveDemo(Page.Contacts, "contact-notes");

        demoVm.GoTo(Page.Overview);
        Dispatcher.UIThread.RunJobs();
        var touchOverview = (OverviewViewModel)demoVm[Page.Overview].Main.Page;
        touchOverview.Refresh();
        Wait(touchOverview.TouchLook, "Who to keep in touch with was worked out");
        Dispatcher.UIThread.RunJobs();
        Check("Overview lists Grace under Haven't been in touch", touchOverview.TouchCard?.Rows.Any(r => r.Name == "Grace Whitfield") == true);
        demoWindow.Height = 1100;
        Dispatcher.UIThread.RunJobs();
        if (demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.Button>().LastOrDefault(b => b.Content as string == "Snooze 2 weeks") is { } touchEnd)
            Avalonia.Controls.ControlExtensions.BringIntoView(touchEnd);
        SaveDemo(Page.Overview, "keep-in-touch");
        demoWindow.Height = 860;
    }
    SaveDemo(Page.Invoices, "demo-invoices");
    {
        // Step 8: two companies, each billing its own way. The switch shows one company's; neither is VAT registered.
        var demoInvoices = (DocumentsViewModel)demoVm[Page.Invoices].Main.Page;
        Check("Every demo invoice says its company, and the list badges each while all show",
            demoInvoices.Rows.Count > 0 && demoInvoices.Rows.All(r => r.Badge is not null && r.Stored.Document.CompanyId is "sales" or "books"));
        demoInvoices.Companies.Picked = demoInvoices.Companies.Choices.Single(c => c.Value == "books");
        Dispatcher.UIThread.RunJobs();
        Check("The company switch shows only Alex Mercer Books's invoices, without badges",
            demoInvoices.Rows.Count >= 3 && demoInvoices.Rows.All(r => r.Stored.Document.CompanyId == "books" && r.Badge is null));
        SaveDemo(Page.Invoices, "demo-invoices-one-company");
        demoInvoices.NewCommand.Execute(null);
        var homesEditor = demoInvoices.Editor!;
        homesEditor.CustomerName = "Kingsmead Academy";
        homesEditor.Lines[0].Description = "School visit: writing workshop";
        homesEditor.Lines[0].Quantity = "1";
        homesEditor.Lines[0].Price = "1500";
        Dispatcher.UIThread.RunJobs();
        Check("A new invoice starts as the company picked, with no VAT as it isn't VAT registered",
            homesEditor.Company?.Value.Id == "books" && !homesEditor.HasVat && homesEditor.Total.Contains("1,500.00", StringComparison.Ordinal));
        SaveDemo(Page.Invoices, "demo-invoice-vat");
        homesEditor.Company = homesEditor.CompanyChoices.Single(c => c.Value.Id == "sales");
        Check("Switching to Mercer Sales Systems keeps it without VAT", !homesEditor.HasVat && homesEditor.Total.Contains("1,500.00", StringComparison.Ordinal));
        homesEditor.Keep();
        homesEditor.DeleteCommand.Execute(null);
        demoInvoices.Companies.Picked = demoInvoices.Companies.Choices[0];
        Dispatcher.UIThread.RunJobs();
    }
    SaveDemo(Page.Quotes, "demo-quotes");
    SaveDemo(Page.Money, "demo-money");
    {
        // Step 12: the Cards tab: receipts due on the 24 hour clock, the books on Sam's card flagged, budgets.
        var demoMoney = (MoneyViewModel)demoVm[Page.Money].Main.Page;
        demoMoney.ShowCardsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The Cards tab has the three cards, receipts past 24 hours and the books flagged as Alex Mercer Books'",
            demoMoney.CardsTab is { Cards.Count: 3, HasReceipts: true } cardsTab && cardsTab.Receipts.Any(r => r.Late)
            && cardsTab.Wrong.Any(w => w.What.StartsWith("Waterstones", StringComparison.Ordinal)));
        demoWindow.Height = 1500;
        SaveDemo(Page.Money, "demo-money-cards");
        demoWindow.Height = 860;
        demoMoney.ShowMonthCommand.Execute(null);
    }
    SaveDemo(Page.Approvals, "demo-to-approve");
    {
        // Step 9: the sweep finds the demo's clash today, tells it in a note, and lists what it found on Overview.
        var swept = demoServices.Sweep.Run(DateTimeOffset.Now, sweeping: true, tellEvenIfQuiet: true);
        Check("The sweep finds the demo's clash today as urgent, with receipts and a chase",
            swept.Any(a => a.Urgent && a.Kind == Webignite.Core.Alerts.AlertKind.Diary) && swept.Any(a => a.Kind == Webignite.Core.Alerts.AlertKind.Receipt));
        demoVm.GoTo(Page.Overview);
        Dispatcher.UIThread.RunJobs();
        var sweptOverview = (OverviewViewModel)demoVm[Page.Overview].Main.Page;
        sweptOverview.Refresh();
        Check("Overview lists what the sweep found, urgent first", sweptOverview.HasSweep && sweptOverview.SweepRows[0].Urgent);
        SaveDemo(Page.Overview, "demo-sweep-overview");
        // Step 10: changes that would fix the clash, made only when clicked.
        Check("Overview proposes a change for the demo's clash, made only when clicked", sweptOverview.DiaryPart.HasProposals
            && sweptOverview.DiaryPart.Proposals[0].Text.StartsWith("Move ", StringComparison.Ordinal));
        var proposalsShot = demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().FirstOrDefault(t => t.Text == "CHANGES THAT WOULD FIX THEM");
        if (proposalsShot is not null)
            Avalonia.Controls.ControlExtensions.BringIntoView(proposalsShot);
        SaveDemo(Page.Overview, "demo-diary-proposals");
        // Step 17: what Claude prepared waits on Overview for Confirm or Decline.
        sweptOverview.Refresh();
        Check("Overview shows what Claude and ChatGPT prepared, each to Confirm or Decline", sweptOverview.Proposals.Count == 3);
        var proposalsCard = demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().FirstOrDefault(t => t.Text == "Waiting for you to confirm");
        if (proposalsCard is not null)
            Avalonia.Controls.ControlExtensions.BringIntoView(proposalsCard);
        SaveDemo(Page.Overview, "demo-proposals");
        // Step 14: the daily summary and weekly agenda, written from the demo.
        var (_, demoDaily) = Webignite.Core.Overview.Briefs.Daily(BriefDrafts.Facts(demoServices), "Eddie");
        Check("Today's summary is written from the demo, with what needs a decision", demoDaily.Contains("Approve the invoice", StringComparison.Ordinal));
        demoVm.GoTo(Page.Settings);
        Dispatcher.UIThread.RunJobs();
        ((SettingsViewModel)demoVm[Page.Settings].Main.Page).Open("reminders");
        SaveDemo(Page.Settings, "demo-settings-sweeps");
        ((SettingsViewModel)demoVm[Page.Settings].Main.Page).Open("diaries");
        SaveDemo(Page.Settings, "demo-settings-diaries-google");
        // The diaries are edited in place, the same with the personal assistant tools on or off.
        var diarySettings = (SettingsViewModel)demoVm[Page.Settings].Main.Page;
        Check("Diaries and hours has its own editor", diarySettings.ShowDiaries && diarySettings.DiarySetup is not null);
    }
    SaveDemo(Page.Calendar, "demo-calendar");
    {
        // The calendar's look across its views: one card, the weekday band, today's warm fill; and in the dark looks and Airy.
        var lookCalendar = (CalendarViewModel)demoVm[Page.Calendar].Main.Page;
        Check("The calendar's month names the view and the month, and each 1st in the grid names its month",
            lookCalendar.ViewName == "Month" && lookCalendar.BigTitle == lookCalendar.MonthTitle && lookCalendar.ShowsStepper
            && lookCalendar.Days.Where(d => d.Date.Day == 1).All(d => d.DayLabel != d.DayNumber) && lookCalendar.WeekdayHeads.Count == 7);
        lookCalendar.ShowWeekCommand.Execute(null);
        SaveDemo(Page.Calendar, "demo-calendar-week");
        Check("The week's big title is the month or months it falls in", lookCalendar.ViewName == "Week" && lookCalendar.BigTitle.Length > 0 && lookCalendar.ShowsStepper);
        lookCalendar.ShowDiaryViewCommand.Execute(null);
        SaveDemo(Page.Calendar, "demo-calendar-diary");
        lookCalendar.ShowMonthCommand.Execute(null);
        // The windows follow the app's own settings for their look, so the demo is drawn dark through those.
        var lightLook = services.Settings.Appearance;
        foreach (var dark in new[] { DarkPalette.Webignite, DarkPalette.Midnight, DarkPalette.Dusk, DarkPalette.Warm, DarkPalette.Asana })
        {
            services.Settings.Appearance = lightLook with { Theme = Theme.Dark, DarkPalette = dark };
            SaveDemo(Page.Calendar, dark == DarkPalette.Webignite ? "demo-calendar-dark" : $"demo-calendar-dark-{dark.ToString().ToLowerInvariant()}");
        }
        lookCalendar.ShowWeekCommand.Execute(null);
        SaveDemo(Page.Calendar, "demo-calendar-week-dark-asana");
        lookCalendar.ShowMonthCommand.Execute(null);
        services.Settings.Appearance = lightLook with { Style = LookStyle.Airy };
        SaveDemo(Page.Calendar, "demo-calendar-airy");
        services.Settings.Appearance = lightLook;
        Dispatcher.UIThread.RunJobs();
    }
    {
        // Step 7: the two weeks ahead, with busy days and clashes.
        var demoCalendar = (CalendarViewModel)demoVm[Page.Calendar].Main.Page;
        demoCalendar.ShowFortnightCommand.Execute(null);
        Check("The two weeks ahead mark today's clash", demoCalendar.FortnightDays.Count == 14 && demoCalendar.FortnightDays[0].HasClashes);
        SaveDemo(Page.Calendar, "demo-two-weeks");
        demoCalendar.ShowMonthCommand.Execute(null);
    }
    {
        // PA automation 1: the morning sweep, seeded in the demo as if it ran at 08:00, at the top of My day.
        demoVm.GoTo(Page.Home);
        Dispatcher.UIThread.RunJobs();
        var morningPage = (ProjectsViewModel)demoVm[Page.Home].Main.Page;
        var morning = morningPage.Morning;
        Check("My day opens on Your morning: the sort, mail gone quiet, diary problems and receipts",
            morning is { HasSortLine: true, HasQuietLine: true, HasDiaryLine: true, HasReceiptsLine: true, CanUndoSort: true, CanUndoReceipts: true }
            && morning.QuietRows.Count == 0 && morning.ReceiptsLine == "Matched 1 receipt to card spends, 1 to check");
        SaveDemo(Page.Home, "myday-morning");
        morning!.ToggleSortCommand.Execute(null);
        Check("The sort line opens the groups it filled, each opening Mail at that group",
            morning.SortRows.Count > 0 && morning.SortRows.All(r => r.Words.Length > 0));
        var firstGroup = demoServices.Settings.Morning.Groups.First(g => g.Count > 0).Keyword;
        morning.SortRows[0].OpenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("Opening a group shows Mail at that group", demoVm.Selected?.Key == Page.Mail && demoVm.Mail.CurrentCategory?.Keyword == firstGroup);
        demoVm.GoTo(Page.Home);
        Dispatcher.UIThread.RunJobs();
        morning.ToggleQuietCommand.Execute(null);
        morning.ToggleDiaryCommand.Execute(null);
        morning.ToggleReceiptsCommand.Execute(null);
        Check("Opening the lines lists the mail to chase, the diary fixes and the receipts to check",
            morning.QuietRows.Count == 3 && morning.DiaryRows.Any(r => r.CanFix) && morning.ReceiptRows.Count(r => r.ToCheck) == 1 && morning.ReceiptRows.Count(r => r.Kept) == 1);
        demoWindow.Height = 1300;
        SaveDemo(Page.Home, "myday-morning-expanded");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Dark, DarkPalette = DarkPalette.Midnight };
        Palettes.Apply(demoServices.Settings.Appearance);
        SaveDemo(Page.Home, "myday-morning-dark");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Light };
        Palettes.Apply(demoServices.Settings.Appearance);
        demoWindow.Height = 860;
        morning.ToggleSortCommand.Execute(null);
        morning.ToggleQuietCommand.Execute(null);
        morning.ToggleDiaryCommand.Execute(null);
        morning.ToggleReceiptsCommand.Execute(null);
        demoVm.GoTo(Page.Overview);
        Dispatcher.UIThread.RunJobs();
        Check("Overview has a line from the morning sweep", ((OverviewViewModel)demoVm[Page.Overview].Main.Page).MorningLine.StartsWith("Your morning: Sorted", StringComparison.Ordinal));
        demoVm.GoTo(Page.Settings);
        Dispatcher.UIThread.RunJobs();
        var morningSettings = (SettingsViewModel)demoVm[Page.Settings].Main.Page;
        morningSettings.Open("reminders");
        Dispatcher.UIThread.RunJobs();
        Check("Settings has the morning sweep's card: 08:00, Monday to Friday, every step on",
            morningSettings.MorningSweep is { Time: "08:00", SortInbox: true, GoneQuiet: true, DiaryCheck: true, Receipts: true } card
            && card.Days.Count(d => d.IsOn) == 5);
        var morningHeading = demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Content as string == "Run the morning sweep now");
        if (morningHeading is not null)
            Avalonia.Controls.ControlExtensions.BringIntoView(morningHeading);
        SaveDemo(Page.Settings, "settings-morning");
    }
    {
        // PA automation 2: the Friday reconcile, seeded in the demo as if it ran at 15:00 on the last Friday, on My day.
        demoVm.GoTo(Page.Home);
        Dispatcher.UIThread.RunJobs();
        var fridayPage = (ProjectsViewModel)demoVm[Page.Home].Main.Page;
        var friday = fridayPage.Friday;
        Check("My day shows Your Friday reconcile: spends, the other company, categories, chases, budgets and money in",
            friday is { HasCompaniesLine: true, HasCategoriesLine: true, HasChaseLine: true, HasBudgetsLine: true, HasMoneyLine: true, HasSummary: true, CanUndoCategories: true }
            && friday.SpendsLine.Contains("spends this week", StringComparison.Ordinal) && friday.Spends.Rows.Count == 0);
        SaveDemo(Page.Home, "myday-reconcile");
        friday!.Spends.ToggleCommand.Execute(null);
        friday.Companies.ToggleCommand.Execute(null);
        friday.Categories.ToggleCommand.Execute(null);
        friday.Chase.ToggleCommand.Execute(null);
        friday.Budgets.ToggleCommand.Execute(null);
        friday.Money.ToggleCommand.Execute(null);
        Check("Opening the lines lists missing receipts, Move, categories, a chase per card holder, budgets and the overdue invoice",
            friday.Spends.Rows.Count > 0 && friday.Companies.Rows.Count > 0 && friday.Categories.Rows.Count == 2 && friday.Chase.Rows.Count == 2
            && friday.Budgets.Rows.OfType<FridayBudgetRow>().Any(b => b.Problem) && friday.Money.Rows.OfType<FridayOverdueRow>().Any());
        demoWindow.Height = 1500;
        SaveDemo(Page.Home, "myday-reconcile-expanded");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Dark, DarkPalette = DarkPalette.Midnight };
        Palettes.Apply(demoServices.Settings.Appearance);
        SaveDemo(Page.Home, "myday-reconcile-dark");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Light };
        Palettes.Apply(demoServices.Settings.Appearance);
        demoWindow.Height = 860;
        foreach (var list in new[] { friday.Spends, friday.Companies, friday.Categories, friday.Chase, friday.Budgets, friday.Money })
            list.ToggleCommand.Execute(null);
        demoVm.GoTo(Page.Overview);
        Dispatcher.UIThread.RunJobs();
        Check("Overview has a line from the Friday reconcile", ((OverviewViewModel)demoVm[Page.Overview].Main.Page).FridayLine.StartsWith("Your Friday reconcile: ", StringComparison.Ordinal));
        demoVm.GoTo(Page.Settings);
        Dispatcher.UIThread.RunJobs();
        var fridaySettings = (SettingsViewModel)demoVm[Page.Settings].Main.Page;
        fridaySettings.Open("reminders");
        Dispatcher.UIThread.RunJobs();
        Check("Settings has the Friday reconcile's card: Friday at 15:00, every step on",
            fridaySettings.FridayReconcile is { Time: "15:00", DayIndex: 4, Receipts: true, Companies: true, Categories: true, Chase: true, Budgets: true, MoneyIn: true, Summary: true });
        var fridayButton = demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Content as string == "Run the reconcile now");
        if (fridayButton is not null)
            Avalonia.Controls.ControlExtensions.BringIntoView(fridayButton);
        SaveDemo(Page.Settings, "settings-reconcile");
    }
    {
        // PA automation 3: the month-end, seeded in the demo as if it ran at 09:00 today, on My day.
        demoVm.GoTo(Page.Home);
        Dispatcher.UIThread.RunJobs();
        var monthEndPage = (ProjectsViewModel)demoVm[Page.Home].Main.Page;
        var monthEnd = monthEndPage.MonthEnd;
        Check("My day shows Your month-end: the packs, receipts missing and the accountants' mails",
            monthEnd is { HasPacksLine: true, HasMissingLine: true, HasAccountantLine: true } && monthEnd.Packs.Rows.Count == 0
            && monthEnd.PacksLine!.StartsWith("Packs ready for 2 companies", StringComparison.Ordinal));
        void ShowMonthEnd()
        {
            Dispatcher.UIThread.RunJobs();
            if (demoWindow.GetVisualDescendants().OfType<MonthEndCardView>().FirstOrDefault() is { } view)
                Avalonia.Controls.ControlExtensions.BringIntoView(view);
            Dispatcher.UIThread.RunJobs();
        }
        ShowMonthEnd();
        SaveDemo(Page.Home, "myday-month-end");
        monthEnd!.Packs.ToggleCommand.Execute(null);
        monthEnd.Missing.ToggleCommand.Execute(null);
        monthEnd.Accountant.ToggleCommand.Execute(null);
        Check("Opening the lines lists each pack with Open the folder, a chase per card holder and each accountant's mail",
            monthEnd.Packs.Rows.Count == 2 && monthEnd.Missing.Rows.Count > 0 && monthEnd.Accountant.Rows.OfType<MonthAccountantRow>().Count() == 2);
        demoWindow.Height = 1500;
        ShowMonthEnd();
        SaveDemo(Page.Home, "myday-month-end-expanded");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Dark, DarkPalette = DarkPalette.Midnight };
        Palettes.Apply(demoServices.Settings.Appearance);
        SaveDemo(Page.Home, "myday-month-end-dark");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Light };
        Palettes.Apply(demoServices.Settings.Appearance);
        demoWindow.Height = 860;
        foreach (var list in new[] { monthEnd.Packs, monthEnd.Missing, monthEnd.Accountant })
            list.ToggleCommand.Execute(null);
        demoVm.GoTo(Page.Overview);
        Dispatcher.UIThread.RunJobs();
        Check("Overview has a line from the month-end", ((OverviewViewModel)demoVm[Page.Overview].Main.Page).MonthEndLine.StartsWith("Your month-end for ", StringComparison.Ordinal));
        demoVm.GoTo(Page.Settings);
        Dispatcher.UIThread.RunJobs();
        var monthEndSettings = (SettingsViewModel)demoVm[Page.Settings].Main.Page;
        monthEndSettings.Open("reminders");
        Dispatcher.UIThread.RunJobs();
        Check("Settings has the month-end's card: the first working day at 09:00, every step on, an accountant per company",
            monthEndSettings.MonthEnd is { Time: "09:00", RuleIndex: 0, Pack: true, Missing: true, Tidy: true, Accountant: true } me
            && me.Accountants.Count == 2 && me.Accountants.All(a => !a.EndsWith("no accountant yet", StringComparison.Ordinal)));
        var monthEndButton = demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Content as string == "Run now for last month");
        if (monthEndButton is not null)
            Avalonia.Controls.ControlExtensions.BringIntoView(monthEndButton);
        SaveDemo(Page.Settings, "settings-month-end");
    }
    {
        // Shop names with several spellings: Settings, Shops, and This is the same shop as… on a spend's right-click menu.
        demoVm.GoTo(Page.Settings);
        Dispatcher.UIThread.RunJobs();
        var shopSettings = (SettingsViewModel)demoVm[Page.Settings].Main.Page;
        shopSettings.Open("shops");
        Dispatcher.UIThread.RunJobs();
        Check("Settings, Shops lists the demo's shops with their spellings and how many spends each matches",
            shopSettings.Shops.Shops.Count == 2 && shopSettings.Shops.Shops.Single(s => s.Name == "Pret A Manger") is { Matches: "3 spends in the last year" } pret
            && pret.Spellings.Select(c => c.Text).SequenceEqual(["PRET A MANGER", "PRET*A*MANGER"]));
        var shopsHeading = demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().FirstOrDefault(t => t.Text == "Shops" && t.Classes.Contains("h2"));
        if (shopsHeading is not null)
            Avalonia.Controls.ControlExtensions.BringIntoView(shopsHeading);
        SaveDemo(Page.Settings, "settings-shops");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Dark, DarkPalette = DarkPalette.Midnight };
        Palettes.Apply(demoServices.Settings.Appearance);
        SaveDemo(Page.Settings, "settings-shops-dark");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Light };
        Palettes.Apply(demoServices.Settings.Appearance);

        demoVm.GoTo(Page.Home);
        Dispatcher.UIThread.RunJobs();
        var shopCard = ((ProjectsViewModel)demoVm[Page.Home].Main.Page).Friday!;
        shopCard.Categories.ToggleCommand.Execute(null);
        var hobbycraft = shopCard.Categories.Rows.OfType<FridayCategoryRow>().Single(r => r.Spend.StartsWith("Hobbycraft", StringComparison.Ordinal));
        var pretRow = shopCard.Categories.Rows.OfType<FridayCategoryRow>().FirstOrDefault(r => r.Spend.StartsWith("Pret A Manger · PRET*A*MANGER LDN", StringComparison.Ordinal));
        var spendMenu = hobbycraft.Menu();
        var sameShop = spendMenu.Single(l => l.Header == "This is the same shop as…");
        Check("A spend's right-click menu offers This is the same shop as… with each shop and New shop name…; the card shows the shop's name with the bank's text",
            sameShop.Items.Select(i => i.Header).SequenceEqual(["Pret A Manger", "Waterstones", "-", "New shop name…"]) && pretRow is not null);
        Avalonia.Controls.Border MenuBox(IEnumerable<Avalonia.Controls.Control> items)
        {
            var panel = new Avalonia.Controls.StackPanel();
            panel.Children.AddRange(items);
            return new() { Classes = { "card" }, Padding = new Avalonia.Thickness(4), Width = 260, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Child = panel };
        }
        var menuPicture = new Avalonia.Controls.Window
        {
            Width = 620, SizeToContent = Avalonia.Controls.SizeToContent.Height, Padding = new Avalonia.Thickness(14),
            Content = new Avalonia.Controls.StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new Avalonia.Controls.TextBlock { Text = "Right-click on Hobbycraft, Friday reconcile, Categories", Classes = { "muted" } },
                    new Avalonia.Controls.StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6,
                        Children = { MenuBox(Menus.Build(spendMenu)), MenuBox(Menus.Build(sameShop.Items)) },
                    },
                    new Avalonia.Controls.Border { Classes = { "card" }, Padding = new Avalonia.Thickness(10), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                        Child = ShopNameFlyout.Build(Webignite.Core.Finance.Shops.NameFrom("Hobbycraft"), _ => { }) },
                },
            },
        };
        menuPicture.Show();
        SaveWindow(menuPicture, "spend-menu");
        menuPicture.Close();
        shopCard.Categories.ToggleCommand.Execute(null);
    }
    SaveDemo(Page.Home, "demo-planner-home");
    {
        // Step 5: every task is for someone and belongs to a company, each a dot in its colour; My day can show one person's.
        var myDayPage = (ProjectsViewModel)demoVm[Page.Home].Main.Page;
        Check("Demo tasks are for Sam, Alex or the family, with their companies",
            demoServices.Projects.EveryTask().All(t => t.For is "sam" or "alex" or "family")
            && demoServices.Projects.EveryTask().Any(t => t.CompanyId == "books"));
        myDayPage.FilterFor = myDayPage.ForFilters.Single(f => f.Label == "Alex");
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
        Check("My day can show just Alex's tasks", myDayPage.MyRows.OfType<TaskRow>().Any() && myDayPage.MyRows.OfType<TaskRow>().All(r => r.ForName == "Alex"));
        SaveDemo(Page.Home, "demo-my-day-alex");
        myDayPage.FilterFor = myDayPage.ForFilters[0];
        // Step 6: the matrix on My day, and the tasks waiting on others with a chase once they're overdue for one.
        Check("My day lists what waits on others, the long wait marked for a chase",
            myDayPage.WaitingRows.Any(w => w.DueANudge && w.Title.Contains("TransPennine", StringComparison.Ordinal)) && myDayPage.WaitingRows.Any(w => !w.DueANudge));
        myDayPage.MyDayMatrixCommand.Execute(null);
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
        Check("My day as a matrix puts high-priority tasks due soon in Do now",
            myDayPage.MatrixBoxes.Count == 4 && myDayPage.MatrixBoxes[0].Tasks.Any(t => t.Title == "Book Sam's train to London"));
        SaveDemo(Page.Home, "demo-my-day-matrix");
        myDayPage.MyDayListCommand.Execute(null);
        demoVm.GoTo(Page.Settings);
        Dispatcher.UIThread.RunJobs();
        var demoSettings = (SettingsViewModel)demoVm[Page.Settings].Main.Page;
        demoSettings.Open("people");
        SaveDemo(Page.Settings, "demo-settings-people");
        // With the personal assistant tools off, only the companies show: nobody to work for.
        demoSettings.PaTools = false;
        Dispatcher.UIThread.RunJobs();
        Check("Companies without the PA tools has no People you work for", demoSettings.ShowPeople && !demoSettings.ShowPaPeople);
        SaveDemo(Page.Settings, "demo-settings-companies-pa-off");
        demoSettings.PaTools = true;
        Dispatcher.UIThread.RunJobs();
        var homesRow = demoSettings.People.Companies.Single(c => c.Name == "Alex Mercer Books Ltd");
        homesRow.ToggleBillingCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("A company's Billing says it isn't VAT registered and has its own numbers", homesRow.Billing is { VatRegistered: false, InvoicePrefix: "AMB-" });
        SaveDemo(Page.Settings, "demo-settings-company-billing");
        homesRow.ToggleBillingCommand.Execute(null);
    }
    {
        // On a big screen My day and Overview stay in a centred column: the add box's button sits beside the box,
        // not across the screen from it.
        demoWindow.Width = 2560;
        demoWindow.Height = 1080;
        SaveDemo(Page.Home, "demo-wide-my-day");
        var addBox = demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().FirstOrDefault(t => t.PlaceholderText?.StartsWith("Add a task", StringComparison.Ordinal) == true && t.IsEffectivelyVisible);
        Check("On a wide screen the add-task box is a reading width, not the whole window", addBox is { Bounds.Width: > 300 and < 1040 });
        SaveDemo(Page.Overview, "demo-wide-overview");
        var scrolling = Avalonia.Controls.NameScopeExtensions.Find<Avalonia.Controls.TransitioningContentControl>(demoWindow, "ScrollingHost");
        Check("On a wide screen Overview stays in a centred column", scrolling is { Bounds.Width: <= 1440 } && scrolling.Bounds.X > 400);
        demoWindow.Width = 1280;
        demoWindow.Height = 860;
    }
    SaveDemo(Page.Projects, "demo-projects");
    {
        // A project's board: Alex's book launch in its columns.
        var boardProjects = (ProjectsViewModel)demoVm[Page.Projects].Main.Page;
        boardProjects.OpenProject("demo-proj-launch");
        boardProjects.BoardViewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The book launch shows as a board with its three columns",
            boardProjects.Columns.Where(c => c.Section.Heading is not null).Select(c => c.Section.Heading!.Name).SequenceEqual(["Before launch", "Launch week", "After launch"]));
        SaveDemo(Page.Projects, "demo-projects-board");
        boardProjects.ListViewCommand.Execute(null);
    }
    {
        // Colour coding: Settings, Colours in light and dark, the week's chips by diary and by kind, a board with
        // coloured labels, and the top bar with Mail in a colour of the person's own.
        demoVm.GoTo(Page.Settings);
        Dispatcher.UIThread.RunJobs();
        var colourSettings = (SettingsViewModel)demoVm[Page.Settings].Main.Page;
        colourSettings.Open("colours");
        Dispatcher.UIThread.RunJobs();
        var colourPart = colourSettings.Colours;
        Check("Settings, Colours has the presets, the five areas, the demo's people, companies and diaries, the eight kinds and the labels",
            colourPart.Presets.Count >= 16 && colourPart.Areas.Count == 5 && colourPart.People.Count == 3 && colourPart.Companies.Count == 2
            && colourPart.Diaries.Count == 3 && colourPart.Kinds.Count == 8 && colourPart.Labels.Any(l => l.Name == "School"));
        Check("The demo's people, companies and diaries each have a colour of their own",
            colourPart.People.Concat(colourPart.Companies).Select(r => r.Code).Distinct().Count() == 5);
        var colourHeading = demoWindow.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().FirstOrDefault(t => t.Text == "Colours" && t.Classes.Contains("h2"));
        if (colourHeading is not null)
            Avalonia.Controls.ControlExtensions.BringIntoView(colourHeading);
        demoWindow.Height = 1900;
        SaveDemo(Page.Settings, "settings-colours");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Dark, DarkPalette = DarkPalette.Midnight };
        Palettes.Apply(demoServices.Settings.Appearance);
        SaveDemo(Page.Settings, "settings-colours-dark");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Light };
        Palettes.Apply(demoServices.Settings.Appearance);
        demoWindow.Height = 860;

        demoVm.GoTo(Page.Calendar);
        Dispatcher.UIThread.RunJobs();
        var colourCalendar = (CalendarViewModel)demoVm[Page.Calendar].Main.Page;
        colourCalendar.ShowWeekCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var weekChips = colourCalendar.Week!.Days.SelectMany(d => d.Timed.Select(t => t.Item).Concat(d.AllDay)).ToList();
        Check("By diary, the week's entries take their diary's colour", weekChips.Any(c => c.IsEvent && c.Look is not null) && weekChips.Where(c => !c.IsEvent).All(c => c.Look is null));
        SaveDemo(Page.Calendar, "colours-week-by-diary");
        demoServices.Settings.ColourCoding = demoServices.Settings.ColourCoding with { ChipsBy = Webignite.Core.Layout.ChipColouring.Kind };
        colourCalendar.Refresh();
        Dispatcher.UIThread.RunJobs();
        var kindChips = colourCalendar.Week!.Days.SelectMany(d => d.Timed.Select(t => t.Item)).Where(c => c.IsEvent).Select(c => c.Look?.Back).Distinct().Count();
        Check("By kind, the week's entries show more than one kind's colour", kindChips > 1);
        SaveDemo(Page.Calendar, "colours-week-by-kind");
        colourCalendar.ShowMonthCommand.Execute(null);
        SaveDemo(Page.Calendar, "colours-month-by-kind");
        demoServices.Settings.ColourCoding = demoServices.Settings.ColourCoding with { ChipsBy = Webignite.Core.Layout.ChipColouring.Diary };
        colourCalendar.Refresh();

        var labelProjects = (ProjectsViewModel)demoVm[Page.Projects].Main.Page;
        demoVm.GoTo(Page.Projects);
        labelProjects.OpenProject("demo-proj-family");
        labelProjects.BoardViewCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Check("The family board's cards carry their labels as coloured chips",
            labelProjects.Columns.SelectMany(c => c.Cards).OfType<TaskRow>().Any(r => r.Tags.Any(t => t.Name == "School")));
        SaveDemo(Page.Projects, "colours-board-labels");
        labelProjects.ListViewCommand.Execute(null);

        colourPart.Areas.Single(a => a.Name == "Mail").PickCommand.Execute("#F76C5E");
        Check("Mail's own colour is laid over the look's", Application.Current!.Resources.ContainsKey("AreaMail"));
        SaveDemo(Page.Overview, "colours-top-bar");
        colourPart.Areas.Single(a => a.Name == "Mail").ResetCommand.Execute(null);
        Check("Back to the look's colours takes Mail's own away", !Application.Current.Resources.ContainsKey("AreaMail"));
    }
    {
        // Planner picks: Sam's and Alex's lists, Plan my day, meeting briefs and Find a time, light and one dark.
        void Dark(bool on)
        {
            demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = on ? Theme.Dark : Theme.Light, DarkPalette = DarkPalette.Midnight };
            Palettes.Apply(demoServices.Settings.Appearance);
        }
        demoVm.GoTo(Page.Lists);
        Dispatcher.UIThread.RunJobs();
        var lists = (PersonListsViewModel)demoVm[Page.Lists].Main.Page;
        Check("Lists has a list for Sam and one for Alex, Sam's open with his train and his diary ask",
            lists.People.Select(p => p.Name).SequenceEqual(["Sam", "Alex"]) && lists.Heading == "Sam's list"
            && lists.Sections.SelectMany(x => x.Lines).Any(l => l.Title == "Train to London next week"));
        demoWindow.Height = 1300;
        SaveDemo(Page.Lists, "planner-lists-sam");
        lists.People[1].PickCommand.Execute(null);
        Check("Alex's list has what is needed from him", lists.Sections.Single(x => x.Heading == "Need from you").Lines.Count >= 2);
        SaveDemo(Page.Lists, "planner-lists-alex");
        Dark(true);
        SaveDemo(Page.Lists, "planner-lists-alex-dark");
        Dark(false);

        demoVm.GoTo(Page.Home);
        Dispatcher.UIThread.RunJobs();
        var planPage = (ProjectsViewModel)demoVm[Page.Home].Main.Page;
        planPage.OpenPlanDayCommand.Execute(null);
        planPage.PlanDay!.PlanNextCommand.Execute(null);
        Check("Plan my day suggests times for tomorrow's tasks", planPage.PlanDay.Rows.Count > 0);
        demoWindow.Height = 2300; // below the morning, Friday and month-end cards
        SaveDemo(Page.Home, "planner-plan-my-day");
        Dark(true);
        SaveDemo(Page.Home, "planner-plan-my-day-dark");
        Dark(false);
        planPage.PlanDay.CloseCommand.Execute(null);
        demoWindow.Height = 1300;

        var greenway = demoServices.Store.ListEvents(demoToday.AddDays(1), demoToday.AddDays(1)).Single(e => e.Title == "Greenway Software: pipeline rebuild review");
        demoServices.Go.Brief(greenway.Id);
        Dispatcher.UIThread.RunJobs();
        var briefsPage = (MeetingBriefsViewModel)demoVm[Page.Briefs].Main.Page;
        Check("The brief for tomorrow's Greenway call has its client, mails, money and agenda",
            briefsPage.ClientName == "Greenway Software Ltd" && briefsPage.Sections.Any(x => x.Heading == "Invoices and quotes") && briefsPage.Sections.Any(x => x.Heading == "Agenda"));
        Check("The brief is made as a PDF", briefsPage.MakePdf() is { Length: > 1000 });
        SaveDemo(Page.Briefs, "planner-meeting-brief");
        Dark(true);
        SaveDemo(Page.Briefs, "planner-meeting-brief-dark");
        Dark(false);

        demoServices.Go.FindTime(new FindTimeStart { PeopleIds = ["sam", "alex"], Others = [new Webignite.Core.Mail.MailPerson("Daniel Okafor", "daniel@brightwaterlogistics.example")], Title = "Brightwater kick-off rehearsal", Minutes = 60 });
        Dispatcher.UIThread.RunJobs();
        var findPage = (FindTimeViewModel)demoVm[Page.FindTime].Main.Page;
        Check("Find a time offers 3 to 5 times free for Sam and Alex, and Megan's answer to the playbook call shows Book this",
            findPage.Options.Count is >= 3 and <= 5 && findPage.Offers.Any(o => o.Times.Any(t => t.Picked && t.CanBook)));
        SaveDemo(Page.FindTime, "planner-find-a-time");
        Dark(true);
        SaveDemo(Page.FindTime, "planner-find-a-time-dark");
        Dark(false);
        demoWindow.Height = 860;
    }
    {
        // Planner picks: renewals, both times for someone abroad, a contact's time zone; one dark shot.
        demoVm.GoTo(Page.Renewals);
        Dispatcher.UIThread.RunJobs();
        var demoRenewals = (RenewalsViewModel)demoVm[Page.Renewals].Main.Page;
        Check("Renewals has the demo's car insurance coming up in six days",
            demoRenewals.Due.Any(r => r.Title == "Sam's car insurance (the Volvo)" && r.DueWords == "Renews in 6 days") && demoRenewals.All.Count >= 4);
        demoWindow.Height = 1300;
        SaveDemo(Page.Renewals, "planner-renewals");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Dark, DarkPalette = DarkPalette.Midnight };
        Palettes.Apply(demoServices.Settings.Appearance);
        SaveDemo(Page.Renewals, "planner-renewals-dark");
        demoServices.Settings.Appearance = demoServices.Settings.Appearance with { Theme = Theme.Light };
        Palettes.Apply(demoServices.Settings.Appearance);
        demoRenewals.Edit(demoRenewals.Due[0].Renewal);
        SaveDemo(Page.Renewals, "planner-renewals-change");
        demoRenewals.ClearCommand.Execute(null);

        demoVm.GoTo(Page.Overview);
        Dispatcher.UIThread.RunJobs();
        var zonesOverview = (OverviewViewModel)demoVm[Page.Overview].Main.Page;
        zonesOverview.Refresh();
        Check("Overview's Diaries card shows New York's time beside the call with Hudson Lane Books, and the 3am Sydney call is a problem",
            zonesOverview.DiaryPart.Days.SelectMany(d => d.Rows).Any(r => r.Title == "Call with Hudson Lane Books" && r.Time.Contains("New York", StringComparison.Ordinal))
            && zonesOverview.DiaryPart.Flags.Any(f => f.Kind == Webignite.Core.Calendar.DiaryFlagKind.OutsideTheirHours));
        demoWindow.Height = 2800;
        SaveDemo(Page.Overview, "planner-overview-time-zones");
        demoWindow.Height = 860;
        demoVm.GoTo(Page.Calendar);
        Dispatcher.UIThread.RunJobs();
        var zonesCalendar = (CalendarViewModel)demoVm[Page.Calendar].Main.Page;
        zonesCalendar.IsWeek = false;
        zonesCalendar.IsDiary = false;
        zonesCalendar.Refresh();
        Check("The Calendar's day panel shows both times", zonesCalendar.SelectedItems.Any(i => i.TimeAndAbroad.Contains("New York", StringComparison.Ordinal)));
        SaveDemo(Page.Calendar, "planner-calendar-day-both-times");
        zonesCalendar.IsDiary = true;
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
        demoWindow.Height = 1800;
        SaveDemo(Page.Calendar, "planner-diary-both-times");
        demoWindow.Height = 860;
        zonesCalendar.IsDiary = false;

        demoVm.GoTo(Page.Contacts);
        Dispatcher.UIThread.RunJobs();
        var zonesContacts = (ContactsViewModel)demoVm[Page.Contacts].Main.Page;
        zonesContacts.OpenPerson("demo-p-jordan");
        Check("A contact keeps their time zone", zonesContacts.EditTimeZone?.Value == "America/New_York");
        SaveDemo(Page.Contacts, "planner-contact-time-zone");
    }
    demoWindow.Close();
    Environment.SetEnvironmentVariable(Webignite.Data.DataPaths.EnvironmentVariable, wasDataDir);
}

// The demo walkthrough (Settings, Help and what's new): the web studio demo in a store of its own, at 1920 by 1080,
// waiting on each step for Next. Its title card, a client, All projects and a project's People, in light and dark.
{
    var walkFolder = Directory.CreateTempSubdirectory("webignite-snapshot-walk-").FullName;
    var wasDataDir = Environment.GetEnvironmentVariable(Webignite.Data.DataPaths.EnvironmentVariable);
    Environment.SetEnvironmentVariable(Webignite.Data.DataPaths.EnvironmentVariable, walkFolder);
    var walkKey = RandomNumberGenerator.GetBytes(32);
    var walkServices = AppServices.ForDemo(new LocalStore(Path.Combine(walkFolder, "walk.db"), new Vault(walkKey)));
    walkServices.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off };
    DemoLoader.LoadStudio(walkServices, DateOnly.FromDateTime(DateTime.Today), DateTimeOffset.Now);
    Check("The walkthrough's web studio demo loads with its clients and projects",
        walkServices.Store.ListClients().Count >= 8 && walkServices.Projects.Get("s-proj-bramley")?.People.Count == 2);
    var walkVm = new MainViewModel(walkServices);
    var walkWindow = new MainWindow { DataContext = walkVm, Width = 1920, Height = 1080 };
    walkWindow.Show();
    void SaveWalk(string name)
    {
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
        using var frame = walkWindow.CaptureRenderedFrame();
        using var file = File.Create(Path.Combine(output, name + ".png"));
        frame?.Save(file, new PngBitmapEncoderOptions());
        Console.WriteLine("Saved " + name);
    }
    var walk = walkWindow.PlayTour(walkServices, walkVm, Webignite.Desktop.Showcase.TourClock.Fast, countdown: false);
    Check("The demo walkthrough plays on the studio demo, waiting for Next", walk is { Waits: true });
    if (walk is not null)
    {
        Check("It opens on its title card, with Next and Back", Until(() => walk.IsCard && walk.Index == 0));
        SaveWalk("walkthrough-title");
        var walkSteps = Webignite.Core.Showcase.WalkthroughScript.Steps.ToList();
        foreach (var (doing, name) in new[] { ("walk.client", "walkthrough-client"), ("walk.projects.all", "walkthrough-all-projects") })
        {
            var at = walkSteps.FindIndex(st => st.Do == doing);
            walk.GoTo(at);
            Check($"The walkthrough stays on its step ({name}) with the caption up", Until(() => walk.Index == at && walk.IsStep));
            SaveWalk(name);
        }
        var people = walkSteps.FindIndex(st => st.Target == "text:People");
        walk.GoTo(people);
        Check("A project's People are outlined", Until(() => walk.Index == people && walk.IsStep && walk.Hole is not null));
        SaveWalk("walkthrough-people");
        var walkLook = walkServices.Settings.Appearance;
        walkServices.Settings.Appearance = walkLook with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite };
        Palettes.Apply(walkServices.Settings.Appearance);
        SaveWalk("walkthrough-people-dark");
        walkServices.Settings.Appearance = walkLook;
        Palettes.Apply(walkLook);
        walk.Stop();
        Check("Stop ends the walkthrough, every outline found", Until(() => !walk.IsRunning) && walk.Missed.Count == 0);
    }
    walkWindow.Close();
    Environment.SetEnvironmentVariable(Webignite.Data.DataPaths.EnvironmentVariable, wasDataDir);
}

// Flyouts and menus as WinUI 3 has them: a flyout, a menu with an icon, a shortcut, a greyed line, a separator, a
// submenu and a tick, a right-click menu and a yes-or-no question on its button, in light and dark and in Airy.
{
    var wasLook = services.Settings.Appearance;
    foreach (var (look, name) in new[]
    {
        (wasLook with { Theme = Theme.Light, LightPalette = LightPalette.Webignite, Style = LookStyle.Classic }, "light"),
        (wasLook with { Theme = Theme.Dark, DarkPalette = DarkPalette.Webignite, Style = LookStyle.Classic }, "dark"),
        (wasLook with { Theme = Theme.Light, LightPalette = LightPalette.Asana, Style = LookStyle.Classic }, "asana-light"),
        (wasLook with { Theme = Theme.Dark, DarkPalette = DarkPalette.Midnight, Style = LookStyle.Classic }, "midnight"),
        (wasLook with { Theme = Theme.Dark, DarkPalette = DarkPalette.Dusk, Style = LookStyle.Classic }, "dusk"),
        (wasLook with { Theme = Theme.Light, LightPalette = LightPalette.Webignite, Style = LookStyle.Airy }, "airy"),
    })
    {
        services.Settings.Appearance = look;
        Dispatcher.UIThread.RunJobs();
        var cart = new Avalonia.Controls.Button { Content = "Empty cart", Classes = { "quiet" } };
        cart.Flyout = new Avalonia.Controls.Flyout
        {
            Content = new Avalonia.Controls.StackPanel { Spacing = 12, Children =
            {
                new Avalonia.Controls.TextBlock { Text = "All items will be removed. Do you want to continue?", FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new Avalonia.Controls.Button { Content = "Yes, empty my cart", Classes = { "primary" } },
            } },
        };
        var more = new Avalonia.Controls.Button { Content = "More", Classes = { "quiet" } };
        more.Flyout = new Avalonia.Controls.MenuFlyout
        {
            Placement = Avalonia.Controls.PlacementMode.BottomEdgeAlignedLeft,
            Items =
            {
                new Avalonia.Controls.MenuItem { Header = "Select all", InputGesture = Avalonia.Input.KeyGesture.Parse("Ctrl+A") },
                new Avalonia.Controls.MenuItem { Header = "Delete", InputGesture = Avalonia.Input.KeyGesture.Parse("Delete"), IsEnabled = false },
                new Avalonia.Controls.Separator(),
                new Avalonia.Controls.MenuItem { Header = "Move to", Items = { new Avalonia.Controls.MenuItem { Header = "Clients" }, new Avalonia.Controls.MenuItem { Header = "Receipts" } } },
                new Avalonia.Controls.MenuItem { Header = "Insert a picture", Icon = new Icon { Data = (Avalonia.Media.Geometry)Avalonia.Controls.ResourceNodeExtensions.FindResource(Application.Current!, "Icon.Picture")!, Size = 14 } },
                new Avalonia.Controls.MenuItem { Header = "Group into conversations", ToggleType = Avalonia.Controls.MenuItemToggleType.CheckBox, IsChecked = true },
            },
        };
        var voidIt = new Avalonia.Controls.Button { Content = "Void in Xero", Classes = { "quiet" } };
        ConfirmFlyout.SetQuestion(voidIt, "Void INV-0107 in Xero? It stays in Xero marked void, no longer owed, and can't be undone.");
        ConfirmFlyout.SetYes(voidIt, "Yes, void it in Xero");
        var voided = 0;
        ConfirmFlyout.SetCommand(voidIt, new CommunityToolkit.Mvvm.Input.RelayCommand(() => voided++));
        var row = new Avalonia.Controls.Border { Classes = { "card" }, Width = 320, Padding = new Thickness(16), Child = new Avalonia.Controls.TextBlock { Text = "Mercer Studio Ltd: right-click for its menu" } };
        var gallery = new Avalonia.Controls.Window
        {
            Width = 960, Height = 440,
            Content = new Avalonia.Controls.Grid
            {
                Background = (Avalonia.Media.IBrush)Avalonia.Controls.ResourceNodeExtensions.FindResource(Application.Current!, "Canvas")!,
                Children =
                {
                    new Avalonia.Controls.StackPanel { Margin = new Thickness(24), Spacing = 16, Children =
                    {
                        new Avalonia.Controls.StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 220, Children = { cart, more, voidIt } },
                        row,
                        new Avalonia.Controls.Border { Classes = { "card" }, Height = 220, Padding = new Thickness(16), Child = new Avalonia.Controls.TextBlock { Text = "A card under the pop-ups, so their edge and shadow can be seen." } },
                    } },
                },
            },
        };
        gallery.Show();
        Dispatcher.UIThread.RunJobs();
        void Shot(string what)
        {
            Dispatcher.UIThread.RunJobs();
            using var frame = gallery.CaptureRenderedFrame();
            using var file = File.Create(Path.Combine(output, $"{what}-{name}.png"));
            frame?.Save(file, new PngBitmapEncoderOptions());
            Console.WriteLine($"Saved {what}-{name}");
        }
        cart.Flyout.ShowAt(cart);
        Shot("flyout");
        Check($"A flyout has WinUI's corners and edge ({name})", gallery.GetVisualDescendants().OfType<Avalonia.Controls.FlyoutPresenter>().SingleOrDefault() is { CornerRadius.TopLeft: 8, BorderThickness.Top: 1 });
        cart.Flyout.Hide();
        more.Flyout.ShowAt(more);
        Dispatcher.UIThread.RunJobs();
        var moveTo = gallery.GetVisualDescendants().OfType<Avalonia.Controls.MenuItem>().First(m => (string?)m.Header == "Move to");
        moveTo.Open();
        Shot("menu");
        var lines = gallery.GetVisualDescendants().OfType<Avalonia.Controls.MenuItem>().Where(m => m.IsEffectivelyVisible).ToList();
        Check($"Menu lines are 26 high and their words line up, with an icon, a tick or neither ({name})", lines.All(m => m.Bounds.Height >= 26)
            && lines.Select(m => m.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(p => p.Name == "PART_HeaderPresenter").TranslatePoint(new Point(), m)?.X).Distinct().Count() == 1);
        more.Flyout.Hide();
        // As Menus.Show makes it, placed under the row rather than at a pointer this script hasn't got.
        var rowMenu = new Avalonia.Controls.ContextMenu
        {
            Placement = Avalonia.Controls.PlacementMode.BottomEdgeAlignedLeft,
            ItemsSource = Menus.Build([new MenuLine("Open", () => { }) { Shortcut = "Enter" }, new MenuLine("Write a mail", () => { }), new MenuLine("Copy email address", () => { }), MenuLine.Separator, new MenuLine("Remove", () => { })]),
        };
        rowMenu.Open(row);
        Shot("context");
        rowMenu.Close();
        voidIt.Flyout!.ShowAt(voidIt);
        Shot("confirm");
        Check($"A yes-or-no question opens on its button and nothing happens without the yes ({name})", voidIt.Flyout is ConfirmFlyout { YesButton: not null } && voided == 0);
        voidIt.Flyout.Hide();
        gallery.Close();
    }
    services.Settings.Appearance = wasLook;
    Dispatcher.UIThread.RunJobs();
}

Check("The new-mail check finished", mailCheck.IsCompletedSuccessfully);
if (failures.Count > 0)
{
    Console.WriteLine($"{failures.Count} check(s) failed: {string.Join("; ", failures)}");
    Environment.Exit(Here.IsMac ? 0 : 1);
}

// The repository's top folder, found from where the tool runs, so it works from any folder.
static string RepoRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Webignite.slnx")))
                return dir.FullName;
    throw new DirectoryNotFoundException("Run the screenshot tool from inside the Webignite repository.");
}

// A small, real PDF for the attachment preview: one A4 page with three lines of text.
static byte[] SamplePdf(params string[] lines)
{
    var text = string.Join("\n", lines.Select((l, i) => $"BT /F1 {(i == 0 ? 22 : 13)} Tf 60 {760 - i * 34} Td ({l}) Tj ET"));
    string[] objects =
    [
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
        $"<< /Length {text.Length} >>\nstream\n{text}\nendstream",
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    ];
    var pdf = new System.Text.StringBuilder("%PDF-1.4\n");
    var offsets = new List<int>();
    for (var i = 0; i < objects.Length; i++)
    {
        offsets.Add(pdf.Length);
        pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
    }
    var xref = pdf.Length;
    pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
    foreach (var offset in offsets)
        pdf.Append($"{offset:D10} 00000 n \n");
    pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    return System.Text.Encoding.ASCII.GetBytes(pdf.ToString());
}

// Stands in for Windows' Media Foundation in the screenshots: frames from a picture, and a note of what was trimmed.
/// <summary>Stands in for Windows' spell checker: two known misspellings and their fixes.</summary>
sealed class StandInSpelling : Webignite.Core.Writing.ISpelling
{
    private readonly Dictionary<string, string> fixes = new() { ["teh"] = "the", ["paymnet"] = "payment" };
    public string Language => "en-ZA";
    public int Revision { get; private set; }
    public bool IsWrong(string word) => fixes.ContainsKey(word);
    public IReadOnlyList<string> Suggest(string word) => fixes.TryGetValue(word, out var fix) ? [fix] : [];

    public void Add(string word)
    {
        fixes.Remove(word);
        Revision++;
    }

    public void Ignore(string word) => Add(word);
}

/// <summary>A page reader with no browser behind it: it notes that it was started and shut down.</summary>
sealed class StandInReader : Webignite.Desktop.Web.IPageReader
{
    public bool Started { get; private set; }
    public bool Disposed { get; private set; }

    public Task StartAsync()
    {
        Started = true;
        return Task.CompletedTask;
    }

    public Task<string?> ReadAsync(Uri address, CancellationToken cancel) => Task.FromResult<string?>(null);

    public void Dispose() => Disposed = true;
}

/// <summary>A browser that opens nothing: it says a page opened, hands back a small picture, and notes what it was asked.</summary>
sealed class StandInBrowser : Webignite.Desktop.Web.IWebEngine
{
    // The smallest PNG there is: one clear pixel.
    private const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    public StandInBrowser() => View = new Avalonia.Controls.Border
    {
        Background = Avalonia.Media.Brushes.White,
        Child = new Avalonia.Controls.StackPanel
        {
            Margin = new Avalonia.Thickness(40, 32), Spacing = 14,
            Children =
            {
                new Avalonia.Controls.TextBlock { Text = "Kendal Coffee", FontSize = 30, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = Avalonia.Media.Brushes.Black },
                new Avalonia.Controls.TextBlock { Text = "Menu", FontSize = 20, Foreground = Avalonia.Media.Brushes.Black },
                new Avalonia.Controls.TextBlock { Text = "(The page itself is drawn here by WebView2 on Windows. This is a stand-in for the screenshot tool.)", Foreground = Avalonia.Media.Brushes.Gray },
            },
        },
    };

    public Avalonia.Controls.Control View { get; }
    public bool Started { get; private set; }
    public bool Disposed { get; private set; }
    public bool FailNext { get; set; }
    public List<string> Calls { get; } = [];
    public List<string> Asked { get; } = [];
    public Webignite.Core.Web.PdfChoices? Pdf { get; private set; }

    public event Action<Uri>? Loading;
    public event Action<Webignite.Core.Web.PageOpened>? Opened;

    public Task StartAsync()
    {
        Started = true;
        return Task.CompletedTask;
    }

    public void Open(Uri address)
    {
        Loading?.Invoke(address);
        var there = !address.Host.StartsWith("nothere.", StringComparison.Ordinal);
        Opened?.Invoke(new Webignite.Core.Web.PageOpened(address, there, there ? 200 : 0, there ? "Menu | Kendal Coffee" : "",
            there ? "" : Webignite.Core.Web.PageCapture.Problem(0, "HostNameNotResolved")));
    }

    public Task<string> DevToolsAsync(string method, string parametersJson)
    {
        Calls.Add(method);
        Asked.Add(parametersJson);
        return Task.FromResult(method switch
        {
            "Runtime.evaluate" => """{"result":{"type":"number","value":2400}}""",
            "Page.captureScreenshot" => "{\"data\":\"" + Pixel + "\"}",
            _ => "{}",
        });
    }

    public Task<bool> SavePdfAsync(string path, Webignite.Core.Web.PdfChoices choices)
    {
        if (FailNext)
        {
            FailNext = false;
            return Task.FromResult(false);
        }
        Pdf = choices;
        File.WriteAllText(path, "%PDF-1.4");
        return Task.FromResult(true);
    }

    public void Dispose() => Disposed = true;
}

sealed class StandInVideo(SkiaSharp.SKBitmap picture) : IVideoTools
{
    public (TimeSpan Start, TimeSpan End)? Trimmed { get; private set; }

    public TimeSpan Length(string path) => TimeSpan.FromSeconds(42);

    public RecordingFrame? FrameAt(string path, TimeSpan at)
    {
        using var bgra = picture.Copy(SkiaSharp.SKColorType.Bgra8888);
        return new RecordingFrame(bgra.Bytes, bgra.Width, bgra.Height);
    }

    public void Trim(string path, string output, TimeSpan start, TimeSpan end)
    {
        Trimmed = (start, end);
        File.Copy(path, output, overwrite: true);
    }
}

/// <summary>A web with nothing on it: every request fails as it would with no internet.</summary>
sealed class NoWeb : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.NameResolutionError));
}

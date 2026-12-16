using System.Security.Cryptography;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Webignite.Core;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Demo;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Layout;
using Webignite.Core.Mail;
using Webignite.Core.Notes;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Core.Xero;
using Webignite.Data;
using Webignite.Desktop;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;
using Webignite.Xero.Auth;

// Pictures of Ignis for the website, with made-up South African sample data (Sample.cs), light look,
// tabs on top and the dock, 1600 by 1000 drawn at twice the size. Run on Linux:
//   mkdir -p /home/Nadia/Documents
//   HOME=/home/Nadia TZ=Africa/Johannesburg SHOWCASE_DATA=/home/Nadia/Documents/Webignite \
//     dotnet run --project tools/Showcase -- <folder>
// HOME and SHOWCASE_DATA make the Files page show a sensible path; TZ gives SAST times. Delete /home/Nadia after.
var output = args.Length > 0 ? args[0] : "showcase";
Directory.CreateDirectory(output);
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("en-ZA");
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("en-ZA");
var data = Environment.GetEnvironmentVariable("SHOWCASE_DATA") ?? Directory.CreateTempSubdirectory("ignis-showcase-").FullName;
Directory.CreateDirectory(data);
Environment.SetEnvironmentVariable("WEBIGNITE_DATA_DIR", data);
var key = RandomNumberGenerator.GetBytes(32);
var store = new LocalStore(Path.Combine(data, "showcase.db"), new Vault(key));
var services = new AppServices(store) { TokenStore = new MemoryTokenStore(), VaultKeySource = () => key, NewBrowser = () => null, NewPageReader = () => null, Secrets = new MemorySecretStore() };
services.Settings.Backups = new Webignite.Core.Backups.BackupSettings { Folder = Path.Combine(data, "Backups") };
services.Settings.ComposeInWindow = false;
services.Settings.Documents = services.Settings.Documents with { UseXero = true };
App.Services = services;

AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();

var today = DateOnly.FromDateTime(DateTime.Today);
var now = DateTimeOffset.Now;
DemoLoader.Load(services, Sample.Build(today, now));
// What the demo loader sets for its own story, put back to a plain business.
services.Settings.Companies = new Webignite.Core.People.CompanySettings();
services.Settings.Cards = new CardSettings();
services.Settings.Shops = new ShopSettings();
services.Settings.Bank = new BankSettings();
services.Settings.Trips = [];
services.Settings.Family = [];
services.Settings.KitLists = [];
services.Settings.TravelProfiles = [];
services.Settings.ColourCoding = new ColourCodingSettings { Tags = new Dictionary<string, string> { ["design"] = "#5B4B8A", ["content"] = "#F2B84B", ["seo"] = "#4FB3BF", ["launch"] = "#C8553D" } };
services.Settings.Diaries = new DiarySettings { Calendars = [new("work", "Work", "#586BA4"), new("team", "Team", "#2A9D8F")] };
services.Settings.Team = new TeamSettings
{
    Me = new Teammate { Id = "me", Name = "Nadia" },
    Partner = new Teammate { Id = "partner", Name = "Ruan" },
};
services.Settings.MailCategories = [.. Triage.BuiltIn.Where(g => g.Keyword != Triage.Family).Select(g => new MailCategory(g.Keyword, g.Name, g.Colour))];
store.SetSetting("assistant-proposals", new List<Webignite.Core.Assistants.AssistantProposal>());
store.SaveMailAccount(store.ListMailAccounts().First(a => a.Id == DemoData.SamMailbox) with
{
    DisplayName = "Webignite", Address = "hello@webignite.example", ImapHost = "imap.webignite.example", SmtpHost = "smtp.webignite.example", Signature = "Nadia\nWebignite",
});
store.SaveMailAccount(store.ListMailAccounts().First(a => a.Id == DemoData.BooksMailbox) with
{
    DisplayName = "Webignite accounts", Address = "accounts@webignite.example", ImapHost = "imap.webignite.example", SmtpHost = "smtp.webignite.example", Signature = "Accounts\nWebignite",
});
foreach (var account in store.ListMailAccounts())
    services.Secrets.Write(Webignite.Mail.MailService.SecretName(account), "sample");
// Real-looking sizes for the sample files.
foreach (var file in Directory.EnumerateFiles(Path.Combine(data, "Clients"), "*", SearchOption.AllDirectories))
{
    var when = File.GetLastWriteTime(file);
    var size = Path.GetExtension(file).ToLowerInvariant() switch { ".pdf" => 180_000, ".docx" => 42_000, ".xlsx" => 26_000, ".svg" => 14_000, ".png" or ".jpg" => 1_400_000, _ => 9_000 };
    var bytes = new byte[size + Math.Abs(file.GetHashCode() % 20_000)];
    File.WriteAllBytes(file, bytes);
    File.SetLastWriteTime(file, when);
}
services.Settings.MorningSweep = services.Settings.MorningSweep with { On = false };
services.Settings.FridayReconcile = services.Settings.FridayReconcile with { On = false };
services.Settings.MonthEnd = services.Settings.MonthEnd with { On = false };
services.Settings.Morning = new Webignite.Core.Alerts.MorningResult();
services.Settings.Friday = new Webignite.Core.Alerts.FridayResult();
services.Settings.MonthEndResult = new Webignite.Core.Alerts.MonthEndResult();
services.Settings.MorningLastRun = null;
services.Settings.FridayLastRun = null;
services.Settings.MonthEndLast = null;
services.Settings.WhatsNewSeen = Webignite.Core.WhatsNew.Newest.Id;
services.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off, Menu = MenuKind.Dock, Places = MenuPlaces.Both, Theme = Theme.Light };

var vm = new MainViewModel(services);
vm.Sidebar.ShowOnMenus(SidebarViewModel.KeyOf(Page.Studio), false);
var window = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
window.Show();
// Drawn at twice the size, as a high-resolution screen would.
{
    var impl = window.PlatformImpl!;
    var set = impl.GetType().GetInterfaces().First(i => i.Name == "IHeadlessWindow").GetMethod("SetRenderScaling")!;
    set.Invoke(impl, [2.0]);
}
Settle();

void Settle()
{
    for (var i = 0; i < 20; i++)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(10);
    }
}

void Wait(Task task)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    while (!task.IsCompleted && DateTime.UtcNow < until)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(15);
    }
}

void Save(string name)
{
    Settle();
    // The sample mailboxes can't reach a server; leave out the note that says so.
    vm.Mail.Status = "";
    vm.Mail.StatusIsProblem = false;
    Dispatcher.UIThread.RunJobs();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    using var frame = window.CaptureRenderedFrame();
    using var file = File.Create(Path.Combine(output, name + ".png"));
    frame?.Save(file, new PngBitmapEncoderOptions());
    Console.WriteLine($"Saved {name} {frame?.PixelSize}");
}

void Try(string name, Action show)
{
    try
    {
        show();
        Save(name);
    }
    catch (Exception e)
    {
        Console.WriteLine($"FAILED {name}: {e}");
    }
}

Try("01-overview", () => vm.GoTo(Page.Overview));
Try("02-my-day", () => vm.GoTo(Page.Home));
Try("03-mail", () =>
{
    vm.GoTo(Page.Mail);
    vm.Mail.Reload();
    Settle();
    vm.Mail.Status = "";
    vm.Mail.StatusIsProblem = false;
    var row = vm.Mail.Messages.First(m => m.Summary.Subject.StartsWith("Quote for a new website", StringComparison.Ordinal));
    Wait(vm.Mail.Select(row));
});
Try("04-clients", () =>
{
    vm.GoTo(Page.Clients);
    vm.Clients.OpenCommand.Execute(vm.Clients.Rows.First(r => r.Client.Name == "Bramley Builders"));
});
Try("05-contacts", () => vm.GoTo(Page.Contacts));
Try("06-quotes", () =>
{
    vm.GoTo(Page.Clients);
    vm.Clients.Detail?.BackCommand.Execute(null);
    vm.GoTo(Page.Quotes);
});
Try("07-invoices", () => vm.GoTo(Page.Invoices));
Try("08-invoice", () =>
{
    // Looks signed in to Xero for this one picture only; nothing is sent.
    services.TokenStore.WriteRefreshToken("sample");
    services.Settings.Xero = services.Settings.Xero with { ClientId = "sample", TenantId = "sample", AccountCode = "200" };
    vm.Invoices.OpenDocument(store.List(DocumentKind.Invoice).First(d => d.Id == "s-d-hillcrest"));
});
Try("09-money", () =>
{
    vm.Invoices.Editor?.BackCommand.Execute(null);
    services.TokenStore.Clear();
    services.Settings.Xero = services.Settings.Xero with { TenantId = null };
    vm.GoTo(Page.Money);
});
Try("10-reports", () =>
{
    var money = (MoneyViewModel)vm.Current.Page;
    money.ShowReportsCommand.Execute(null);
});
Try("11-project-board", () =>
{
    vm.GoTo(Page.Projects);
    var projects = (ProjectsViewModel)vm[Page.Projects].Main.Page;
    projects.OpenProject("s-proj-bramley");
    Settle();
    projects.BoardViewCommand.Execute(null);
});
Try("12-project-list", () => ((ProjectsViewModel)vm[Page.Projects].Main.Page).ListViewCommand.Execute(null));
Try("13-project-timeline", () => ((ProjectsViewModel)vm[Page.Projects].Main.Page).TimelineViewCommand.Execute(null));
Try("14-calendar", () => vm.GoTo(Page.Calendar));
Try("15-calendar-week", () =>
{
    var calendar = (CalendarViewModel)vm[Page.Calendar].Main.Page;
    calendar.IsWeek = true;
});
Try("16-files", () =>
{
    vm.GoTo(Page.Files);
    vm.Files.GoTo(Path.Combine(data, "Clients", "Bramley Builders"));
});
Try("17-notes", () => vm.GoTo(Page.Notes));
Try("18-search", () =>
{
    vm.GoTo(Page.Overview);
    vm.Search.Show();
    vm.Search.Query = "bramley";
});
Console.WriteLine("Done");
Environment.Exit(0);

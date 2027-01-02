using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Webignite.Core.Layout;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Tools;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>
/// Mail's chips that fold and its buttons in the ribbon, the small tools (money calculators, converter, clock,
/// launcher), the project progress widget and the client at a glance.
/// </summary>
public sealed class SmallItemsPageTests
{
    private static AppServices Demo(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        return demo;
    }

    [Fact]
    public Task The_client_and_contact_fold_away_and_stay_folded_for_the_next_mail() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var client = app.Services.Clients.Add("Karoo Coffee");
        app.Services.Clients.Change(client.Id, c => c with { Email = "sam@karoocoffee.co.za" });
        app.Store.SaveMailAccount(Account);
        using var mail = new MailViewModel(app.Services);
        var reader = new MailReaderViewModel(From("sam@karoocoffee.co.za", 1), Account, app.Services, mail);
        Assert.True(reader.ShowsChips);
        Assert.StartsWith("Fold away Karoo Coffee", reader.ChipsTip, StringComparison.Ordinal);

        reader.ToggleChipsCommand.Execute(null);
        Assert.False(reader.ShowsChips);
        Assert.True(reader.HasChips);
        Assert.StartsWith("Show Karoo Coffee", reader.ChipsTip, StringComparison.Ordinal);

        // The next mail from them is folded too, and one from a stranger has no arrow.
        Assert.False(new MailReaderViewModel(From("sam@karoocoffee.co.za", 2), Account, app.Services, mail).ShowsChips);
        Assert.False(new MailReaderViewModel(From("stranger@example.com", 3), Account, app.Services, mail).HasChips);
    });

    private static readonly MailAccount Account = new() { Id = "a", DisplayName = "Me", Address = "me@example.com", ImapHost = "mail.invalid", SmtpHost = "smtp.invalid" };

    private static MailSummary From(string address, uint uid) =>
        new() { AccountId = "a", Folder = "INBOX", Uid = uid, Subject = "Photos", Date = DateTimeOffset.Now, From = new MailPerson(null, address) };

    [Fact]
    public Task Mails_buttons_are_in_the_ribbon_under_the_tabs_and_over_the_mail_otherwise() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        void Places(MenuPlaces places) => demo.Settings.Appearance = demo.Settings.Appearance with { Menu = MenuKind.Dock, Places = places };
        Places(MenuPlaces.Top);
        var main = new MainViewModel(demo);
        Assert.Null(main.DrawerPart.RibbonMail);
        main.Selected = main[Page.Mail];
        var mail = (MailViewModel)main.Current.Page;
        Assert.Same(mail, main.DrawerPart.RibbonMail);
        Assert.True(mail.ActionsInRibbon);
        Assert.Null(mail.RowActions);

        // Looking at another tab's ribbon puts them back over the mail, as does another page.
        main.PeekArea(AppArea.Computer);
        Assert.False(mail.ActionsInRibbon);
        main.PeekArea(AppArea.Mail);
        Assert.True(mail.ActionsInRibbon);
        main.Selected = main[Page.Contacts];
        Assert.Null(main.DrawerPart.RibbonMail);
        main.Selected = main[Page.Mail];

        // With the side menu there is no ribbon, so the row is over the mail.
        Places(MenuPlaces.Side);
        main.MenuPart.MenuKindChanged();
        Assert.Null(main.DrawerPart.RibbonMail);
        Assert.False(mail.ActionsInRibbon);
    });

    [Theory]
    [InlineData(100, 400, 1000, 500d, 500)] // over the open mail
    [InlineData(100, 400, 1000, 800d, 600)] // no room from there: further left
    [InlineData(100, 400, 1000, 50d, 100)] // never over the pages
    [InlineData(100, 400, 1000, null, 100)] // no open mail on screen: straight after the pages
    [InlineData(100, 400, 300, 200d, 100)]
    public void The_ribbons_second_part_starts_over_the_open_mail(double pages, double buttons, double width, double? split, double starts) =>
        Assert.Equal(starts, Webignite.Desktop.Controls.RibbonSplit.Start(pages, buttons, width, split));

    [Fact]
    public Task Mails_ribbon_buttons_follow_the_open_mail() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        demo.Settings.Appearance = demo.Settings.Appearance with { Menu = MenuKind.Dock, Places = MenuPlaces.Top };
        var main = new MainViewModel(demo);
        var window = new Views.MainWindow { DataContext = main, Width = 1800, Height = 800 };
        window.Show();
        main.Selected = main[Page.Mail];
        var mail = (MailViewModel)main.Current.Page;
        var buttons = window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "RibbonMailPart");
        var before = Lined();

        mail.Panels.Resized("messages", 520);
        var after = Lined();
        Assert.NotEqual(before, after);

        // Folded, the small icons keep their place over it too.
        main.DrawerPart.ToggleRibbonCommand.Execute(null);
        Assert.Equal(after, Lined());
        window.Width = 1500;
        Lined();
        window.Close();

        double Lined()
        {
            for (var i = 0; i < 3; i++)
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var reader = mail.ReaderLeft!.Value;
            Assert.Equal(reader, buttons.TranslatePoint(default, window)!.Value.X, 1.5);
            return reader;
        }
    });

    [Fact]
    public Task The_money_calculators_answer_as_you_type() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var sums = new MoneySumsToolViewModel(app.Services);
        Assert.Equal("15", sums.VatRate);
        Assert.False(sums.HasLines);
        sums.VatAmount = "2 x 500";
        Assert.Equal(Core.Documents.Money.Show(1150), sums.Lines.Single(l => l.Main).Value);
        sums.TakeOffVatCommand.Execute(null);
        Assert.Equal(Core.Documents.Money.Show(869.57m), sums.Lines.Single(l => l.Main).Value);

        sums.ShowPartCommand.Execute(MoneySumPart.Markup);
        sums.Cost = "100";
        sums.PriceValue = "100%";
        sums.StartFromCommand.Execute(PriceFrom.Margin);
        Assert.Contains("under 100%", sums.Hint, StringComparison.Ordinal);
        sums.PriceValue = "79228162514264337593543950335";
        Assert.Empty(sums.Lines);

        sums.ShowPartCommand.Execute(MoneySumPart.Loan);
        (sums.LoanAmount, sums.LoanRate, sums.LoanYears) = ("100000", "12", "5");
        Assert.Equal(Core.Documents.Money.Show(2224.44m), sums.Lines[0].Value);
        sums.LoanYears = "99999999999999999999";
        Assert.Empty(sums.Lines);
    });

    private sealed class Rates(string? answer) : HttpMessageHandler
    {
        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(answer is null ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : new HttpResponseMessage { Content = new StringContent(answer) });
        }
    }

    [Fact]
    public Task The_converter_asks_for_rates_once_and_uses_the_kept_ones_offline() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var web = new Rates("""{"base":"EUR","date":"2026-12-31","rates":{"USD":1.0585,"ZAR":19.1336}}""");
        var services = new AppServices(app.Store) { WebHttp = new HttpClient(web) };
        var tool = new ConverterToolViewModel(services);
        tool.Amount = "2.54";
        Assert.Equal("1 in", tool.Answer);
        Assert.Equal(0, web.Asked);

        tool.Measure = tool.Measures.First(m => m.Measure == Measure.Money);
        await tool.Loaded;
        Assert.Equal(1, web.Asked);
        tool.Amount = "10";
        Assert.Equal(("USD", "ZAR"), (tool.From!.Currency, tool.To!.Currency));
        Assert.Equal(Core.Documents.Money.Show(180.76m, "ZAR"), tool.Answer);
        tool.SwapCommand.Execute(null);
        Assert.Equal(Core.Documents.Money.Show(0.55m, "USD"), tool.Answer);

        // Opened again the same day it asks nothing; half a day on with no internet the kept ones still answer.
        var again = new ConverterToolViewModel(services) { Measure = tool.Measure };
        await again.Loaded;
        Assert.Equal(1, web.Asked);
        services.Settings.ExchangeRates = services.Settings.ExchangeRates with { Asked = DateTimeOffset.Now.AddDays(-2) };
        var down = new Rates(null);
        var offline = new AppServices(app.Store) { WebHttp = new HttpClient(down) };
        var later = new ConverterToolViewModel(offline);
        later.Measure = later.Measures.First(m => m.Measure == Measure.Money);
        await later.Loaded;
        Assert.Equal(1, down.Asked);
        Assert.NotEqual("", later.Answer);
        Assert.Contains("2026", later.Note, StringComparison.Ordinal);
    });

    [Fact]
    public Task An_alarm_and_a_countdown_go_off_with_the_clock_closed_and_missed_ones_are_said() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var notes = new List<string>();
        app.Services.ShowNote = (title, _, _) => notes.Add(title);
        var clock = app.Services.AlarmClock;
        var now = new DateTimeOffset(new DateTime(2027, 1, 2, 9, 0, 0, DateTimeKind.Local));
        var sounds = 0;
        clock.Now = () => now;
        clock.Sound = () => sounds++;
        using (var tool = new ClockToolViewModel(app.Services))
        {
            tool.NewTime = "nope";
            tool.AddAlarmCommand.Execute(null);
            Assert.True(tool.NoAlarms);
            (tool.NewTime, tool.NewLabel) = ("10:00", "Stand-up");
            tool.AddAlarmCommand.Execute(null);
            Assert.Equal("Stand-up · Once", tool.AlarmRows.Single().About);
            tool.StartMinutesCommand.Execute("25");
            Assert.Equal("25:00", tool.CountdownText);
            now = now.AddMinutes(5);
            tool.RunCountdownCommand.Execute(null);
            Assert.True(tool.CountdownPaused);
            now = now.AddMinutes(5);
            tool.RunCountdownCommand.Execute(null);
            Assert.Equal("20:00", tool.CountdownText);
        }

        now = now.AddMinutes(20);
        clock.Look();
        Assert.Equal(["Countdown done"], notes);
        Assert.Equal("Countdown done", clock.Ringing);
        now = now.AddMinutes(30);
        clock.Look();
        clock.Look();
        Assert.Equal(["Countdown done", "10:00, Stand-up"], notes);
        Assert.Equal(2, sounds);
        clock.StopRinging();
        Assert.Null(clock.Ringing);
        Assert.False(clock.Settings.Alarms.Single().On);

        // Switched on again and the PC asleep past it: said as missed, without the noise.
        using var back = new ClockToolViewModel(app.Services);
        back.AlarmRows.Single().On = true;
        now = now.AddDays(2);
        clock.Look();
        Assert.Equal("Missed: 10:00, Stand-up", notes[^1]);
        Assert.Equal(2, sounds);
    });

    [Fact]
    public Task The_stopwatch_goes_on_while_the_clock_is_closed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var now = DateTimeOffset.Now;
        app.Services.AlarmClock.Now = () => now;
        using (var tool = new ClockToolViewModel(app.Services))
            tool.RunStopwatchCommand.Execute(null);
        now = now.AddSeconds(65);
        using var again = new ClockToolViewModel(app.Services);
        Assert.Equal("01:05.0", again.StopwatchText);
        again.LapCommand.Execute(null);
        now = now.AddSeconds(10);
        again.LapCommand.Execute(null);
        Assert.Equal(["00:10.0", "01:05.0"], again.Laps.Select(l => l.Time));
        again.RunStopwatchCommand.Execute(null);
        now = now.AddSeconds(10);
        Assert.Equal(TimeSpan.FromSeconds(75), app.Services.AlarmClock.StopwatchTime);
        again.ResetStopwatchCommand.Execute(null);
        Assert.False(again.StopwatchStarted);
    });

    [Fact]
    public Task A_change_on_one_launcher_shows_on_another_and_removing_can_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var window = new LauncherToolViewModel(app.Services);
        using var widget = new LauncherToolViewModel(app.Services);
        window.NewSite = "fnb.co.za";
        window.AddSiteCommand.Execute(null);
        Assert.Equal("", window.NewSite);
        window.AddFolder(Path.GetTempPath());
        Assert.Equal(2, widget.Items.Count);

        widget.Items[0].RenameCommand.Execute(null);
        widget.Items[0].Name = "Bank";
        widget.Items[0].RenamedCommand.Execute(null);
        Assert.Equal("Bank", window.Items[0].Name);
        window.Items[0].RemoveCommand.Execute(null);
        Assert.Single(widget.Items);
        app.Services.UndoLast();
        Assert.Equal("Bank", widget.Items[0].Name);

        window.AddProgram(Path.Combine(Path.GetTempPath(), "gone.exe"));
        window.Items[^1].OpenCommand.Execute(null);
        Assert.Contains("isn't there any more", window.Message, StringComparison.Ordinal);
    });

    [Fact]
    public Task A_projects_progress_shows_its_milestones_and_what_is_late() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var site = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "New website" }).Saved!;
        ProjectTask Task(string title, int due, bool done = false, bool milestone = false) =>
            new() { Id = ProjectRules.NewId(), ProjectId = site.Id, Title = title, Due = today.AddDays(due), Done = done, Milestone = milestone };
        foreach (var task in new[] { Task("Brief", -9, done: true), Task("Design signed off", -2, milestone: true), Task("Copy", -1), Task("Launch", 20, milestone: true) })
            app.Store.SaveProjectTask(task);
        using var body = new ProgressBody(app.Services, site.Id);
        Assert.Equal("New website", body.Title);
        Assert.Equal("25%", body.Percent);
        Assert.Equal("1 of 4 tasks done", body.Done);
        Assert.Equal(["Design signed off", "Launch"], body.Milestones.Select(m => m.Name));
        Assert.Equal("2 days late", body.Milestones[0].When);
        Assert.Equal(["Copy"], body.Late.Select(l => l.Name));
        using var gone = new ProgressBody(app.Services, "nothing");
        Assert.True(gone.IsMissing);
    });

    [Fact]
    public Task A_clients_page_opens_on_the_glance_and_a_line_opens_what_it_is_about() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var client = app.Services.Clients.Add("Karoo Coffee");
        app.Add(Core.Documents.DocumentKind.Quote, "Karoo Coffee", "Website", 900);
        // A layout saved before there was a glance: it goes on top, open.
        app.Services.Settings.SetSectionLayout("client", new SectionLayout { Order = ["mail", "todo", "documents"], Open = ["mail"] });
        var page = new ClientDetailViewModel(app.Services.Clients.Get(client.Id)!, false, app.Services, () => { });
        await page.MailLoaded;
        Assert.Equal("glance", page.Sections.Layout.Order[0]);
        Assert.True(page.Sections.IsOpen("glance"));
        Assert.Equal("Nothing owed, 1 waiting on you", page.GlanceSummary);
        page.GlanceOnYou.Single().OpenCommand.Execute(null);
        Assert.False(page.IsShowingClient);
        page.Editor = null;
    });
}

using Webignite.Core.Alerts;
using Webignite.Core.Demo;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>PA automation 3: My day's Your month-end card on the demo, as if the month-end ran at 09:00 today.</summary>
public sealed class MonthEndPageTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static DateOnly Month => DemoData.MonthEndMonth(Today);

    private static AppServices Demo(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, Today);
        demo.Settings.PaTools = true; // card spends and receipts are personal assistant tools
        return demo;
    }

    private static MonthEndCardPart Card(ProjectsViewModel myDay) => Assert.IsType<MonthEndCardPart>(myDay.MonthEnd);

    private static List<MoneyEntry> MonthSpends(AppServices demo, string company) =>
        [.. MonthEnd.SpendsFor(demo.Store.ListEntries(Month, Month.AddMonths(1).AddDays(-1)), company, Month)];

    [Fact]
    public Task My_day_shows_the_month_end_and_each_company_s_pack_is_in_its_folder() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        var result = demo.Settings.MonthEndResult;
        Assert.Equal(Month, result.Month);
        Assert.Equal(Month, demo.Settings.MonthEndLast);
        Assert.StartsWith($"Your month-end for ", card.Title, StringComparison.Ordinal);
        Assert.StartsWith("Packs ready for 2 companies for ", card.PacksLine, StringComparison.Ordinal);
        Assert.Equal("Mails to 2 accountants are ready to check", card.AccountantLine);
        Assert.Empty(card.Packs.Rows); // the lists are made only when opened

        var studio = result.Packs.Single(p => p.CompanyId == DemoData.SalesId);
        var spends = MonthSpends(demo, DemoData.SalesId);
        Assert.Equal(spends.Count, studio.Spends);
        Assert.Equal(spends.Count(s => s.Receipt is not null), studio.Receipts);
        Assert.EndsWith(Path.Combine("Companies", DemoData.Sales, "Month-end", MonthEnd.FolderName(Month)), studio.Folder, StringComparison.Ordinal);
        Assert.Equal(studio.Receipts, Directory.GetFiles(Path.Combine(studio.Folder, "Receipts")).Length);
        Assert.Single(Directory.GetFiles(Path.Combine(studio.Folder, "Bills")));
        Assert.Single(Directory.GetFiles(Path.Combine(studio.Folder, "Statements")));
        Assert.True(File.Exists(Path.Combine(studio.Folder, studio.Sheet)));
        Assert.True(File.Exists(Path.Combine(studio.Folder, studio.PersonalSheet)));
        Assert.NotNull(studio.Zip);
        Assert.True(studio.SummaryToMake, "the demo's summary is made when first opened");
        // The sheet keeps each spend's own words beside the shop.
        var sheet = File.ReadAllText(Path.Combine(studio.Folder, studio.Sheet));
        Assert.StartsWith("Date,Card,Shop,Original text,", sheet, StringComparison.Ordinal);
        // The Shop column is the saved shop's name (PRET*A*MANGER LDN as Pret A Manger), Original text the card's own
        // words, the ones kept at import for spends a bank rule renamed (ClickUp from CLICKUP* UNLIMITED ...).
        foreach (var spend in spends.Where(s => !(s.Party ?? "").Contains(',', StringComparison.Ordinal)))
            Assert.Contains($",{MonthEnd.ShopOf(spend, demo.Settings.Shops)},{spend.AsOnStatement},", sheet, StringComparison.Ordinal);
        if (spends.Any(s => s.Party == "PRET*A*MANGER LDN"))
            Assert.Contains($",Pret A Manger,PRET*A*MANGER LDN,", sheet, StringComparison.Ordinal);
        if (spends.Any(s => s.Party == "ClickUp"))
            Assert.Contains($",ClickUp,{DemoData.ClickUpText},", sheet, StringComparison.Ordinal);

        // A receipt's original stays where it was: copied, never moved.
        var withReceipt = spends.First(s => s.Receipt is not null);
        Assert.NotNull(demo.Receipts.PathOf(withReceipt));

        // Already done for this month, so the minute's look does nothing more.
        demo.MonthEnd.Tick(DateTimeOffset.Now);
        Assert.False(demo.MonthEnd.IsRunning);
        Assert.Equal(result.At, demo.Settings.MonthEndResult.At);

        var overview = new OverviewViewModel(demo);
        Assert.StartsWith("Your month-end for ", overview.MonthEndLine, StringComparison.Ordinal);
        overview.Dispose();
        myDay.Dispose();
    });

    [Fact]
    public Task Running_again_copies_only_what_is_new_and_open_the_folder_makes_the_summary() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        string? opened = null;
        demo.Go.OpenFolderAction = (path, _) => opened = path;
        var studio = demo.Settings.MonthEndResult.Packs.Single(p => p.CompanyId == DemoData.SalesId);
        Assert.True(studio.Copied > 0);

        var nine = Today.ToDateTime(new TimeOnly(9, 0));
        demo.MonthEnd.SeedDemo(new DateTimeOffset(nine, TimeZoneInfo.Local.GetUtcOffset(nine)), Month);
        var again = demo.Settings.MonthEndResult.Packs.Single(p => p.CompanyId == DemoData.SalesId);
        Assert.Equal(0, again.Copied);
        Assert.Equal(studio.Copied, again.Skipped);

        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        card.Packs.ToggleCommand.Execute(null);
        var row = card.Packs.Rows.Cast<MonthPackRow>().Single(r => r.Name == DemoData.Sales);
        await row.OpenFolderCommand.ExecuteAsync(null);
        Assert.Equal(studio.Folder, opened);
        Assert.True(File.Exists(Path.Combine(studio.Folder, studio.Summary)));
        Assert.False(demo.Settings.MonthEndResult.Packs.Single(p => p.CompanyId == DemoData.SalesId).SummaryToMake);
        myDay.Dispose();
    });

    [Fact]
    public Task Draft_a_chase_and_the_accountant_draft_open_in_mail_and_never_send() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var opened = new List<OutgoingMail>();
        demo.Go.ComposeMailAction = (mail, _, afterSent, beforeSend) =>
        {
            opened.Add(mail);
            Assert.Null(afterSent);
            Assert.Null(beforeSend);
            return true;
        };
        var sentBefore = demo.Store.ListMailSummaries(DemoLoader.MailAccountId, "Sent").Count;
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);

        card.Accountant.ToggleCommand.Execute(null);
        var studio = card.Accountant.Rows.Cast<MonthAccountantRow>().Single(r => r.Name == DemoData.Sales);
        Assert.StartsWith("To Hannah Lowe, hannah@loweandpartners.example.", studio.About, StringComparison.Ordinal);
        await studio.OpenDraftCommand.ExecuteAsync(null);
        var mail = Assert.Single(opened);
        Assert.Equal("hannah@loweandpartners.example", Assert.Single(mail.To).Address);
        Assert.Equal($"{DemoData.Sales}: receipts and statements for {MonthEnd.MonthName(Month)}", mail.Subject);
        Assert.StartsWith("Hi Hannah,", mail.Body, StringComparison.Ordinal);
        Assert.Equal([MonthEnd.SummaryName(Month), MonthEnd.SheetName(Month), MonthEnd.ZipName(Month)], mail.Attachments.Select(a => a.FileName));
        Assert.All(mail.Attachments, a => Assert.True(File.Exists(a.FilePath)));
        Assert.Contains("Nothing goes until you click Send", card.Message, StringComparison.Ordinal);

        if (card.HasMissingLine && card.CanOpenMissing)
        {
            card.Missing.ToggleCommand.Execute(null);
            card.Missing.Rows.Cast<MonthChaseRow>().First().DraftChaseCommand.Execute(null);
            Assert.Equal(2, opened.Count);
            Assert.StartsWith("Receipt", opened[1].Subject, StringComparison.Ordinal);
        }

        Assert.Equal(sentBefore, demo.Store.ListMailSummaries(DemoLoader.MailAccountId, "Sent").Count);
        myDay.Dispose();
    });

    [Fact]
    public Task Undo_puts_back_the_categories_set_and_move_has_undo_too() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        // Pret brought in as Other again: its past spends say Office, so a run sets it.
        var pret = MonthSpends(demo, DemoData.SalesId).Where(s => s.Party == "Pret A Manger").MaxBy(s => s.Date);
        if (pret is null)
            return; // early in a month the demo's week falls in the month before
        demo.Store.SaveEntry(pret with { Category = "Other" });
        // Two earlier Office spends make the category sure. Which of the demo's Pret spends fall in the month moves with
        // the day (on a Friday early in a month the week's Pret is already in the new month, leaving only one), so one
        // more is put well before the month, where it changes none of the month's spends.
        demo.Store.SaveEntry(pret with { Id = "test-pret-earlier", Date = Month.AddDays(-20), Category = "Office", Receipt = null });
        var nine = Today.ToDateTime(new TimeOnly(9, 0));
        demo.MonthEnd.SeedDemo(new DateTimeOffset(nine, TimeZoneInfo.Local.GetUtcOffset(nine)), Month);
        string Category() => demo.Store.ListEntries(pret.Date, pret.Date).Single(e => e.Id == pret.Id).Category!;
        Assert.Equal("Office", Category());

        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        Assert.True(card.CanUndoCategories);
        card.UndoCategoriesCommand.Execute(null);
        Assert.Equal("Other", Category());
        Assert.False(card.CanUndoCategories);

        card.Companies.ToggleCommand.Execute(null);
        if (card.Companies.Rows.Cast<MonthCompanyRow>().FirstOrDefault(r => r.Spend.StartsWith("Ryman", StringComparison.Ordinal)) is { } ryman)
        {
            var entry = MonthSpends(demo, DemoData.SalesId).Single(s => s.Party == "Ryman");
            ryman.MoveCommand.Execute(null);
            Assert.Equal(DemoData.BooksId, demo.Store.ListEntries(entry.Date, entry.Date).Single(e => e.Id == entry.Id).CompanyId);
            Assert.True(demo.UndoLast());
            Assert.Equal(DemoData.SalesId, demo.Store.ListEntries(entry.Date, entry.Date).Single(e => e.Id == entry.Id).CompanyId);
        }

        card.DismissCommand.Execute(null);
        Assert.Null(myDay.MonthEnd);
        myDay.Dispose();
    });

    [Fact]
    public Task Settings_has_the_month_end_card_and_run_now_does_last_month() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var settings = new SettingsViewModel(demo);
        settings.Open("reminders");
        var monthEnd = settings.MonthEnd;
        Assert.Equal("09:00", monthEnd.Time);
        Assert.Equal(0, monthEnd.RuleIndex);
        Assert.True(monthEnd.Pack && monthEnd.Missing && monthEnd.Tidy && monthEnd.Accountant);
        Assert.Contains($"{DemoData.Books}: Ravi Desai, ravi@desaiandco.example", monthEnd.Accountants);
        monthEnd.RuleIndex = 1;
        monthEnd.Day = "3";
        Assert.Equal(new MonthEndSettings { Rule = MonthEndDay.DayOfMonth, DayOfMonth = 3 }, demo.Settings.MonthEnd);
        monthEnd.Day = "40";
        Assert.Equal("Type a day of the month from 1 to 31.", monthEnd.Message);
        monthEnd.OpenPeopleCommand.Execute(null);
        Assert.Equal("people", settings.Current.Key);

        await demo.MonthEnd.RunNowAsync();
        Assert.Equal(MonthEnd.LastMonth(Today), demo.Settings.MonthEndResult.Month);
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), demo.Settings.MonthEndResult.Day);
        Assert.All(demo.Settings.MonthEndResult.Packs, p => Assert.True(File.Exists(Path.Combine(p.Folder, p.Summary))));
        settings.Dispose();
    });
}

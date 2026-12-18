using Webignite.Core.Alerts;
using Webignite.Core.Demo;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>PA automation 2: My day's Your Friday reconcile card on the demo, as if the reconcile ran at 15:00 on the last Friday.</summary>
public sealed class FridayReconcilePageTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private static DateOnly Friday => Today.AddDays(-DemoData.ReconcileDaysAgo(Today));

    private static AppServices Demo(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, Today);
        demo.Settings.PaTools = true; // card spends and receipts are personal assistant tools
        return demo;
    }

    private static FridayCardPart Card(ProjectsViewModel myDay) => Assert.IsType<FridayCardPart>(myDay.Friday);

    private static MoneyEntry Entry(AppServices demo, string party) =>
        demo.Store.ListEntries(Friday.AddDays(-7), Today).Single(e => e.Party == party && e.Date >= Friday.AddDays(-6));

    [Fact]
    public Task My_day_shows_the_week_s_reconcile_with_a_line_a_step() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        var result = demo.Settings.Friday;
        Assert.Equal(Friday, result.Day);
        Assert.Equal(new TimeOnly(15, 0), TimeOnly.FromDateTime(result.At.LocalDateTime));

        Assert.Matches(@"^\d+ spends this week: \d+ have receipts, \d+ missing; \d+ looks? like the other company; 1 needs a category$", card.SpendsLine);
        // Ryman, and on a Friday or Saturday also the Waterstones books from the day before.
        Assert.Matches(@"^\d spends? looks? like the other company's$", card.CompaniesLine);
        Assert.Equal("Set 1 category from past spends, 1 to choose", card.CategoriesLine);
        Assert.StartsWith("Budgets: ", card.BudgetsLine, StringComparison.Ordinal);
        Assert.Contains(result.Budgets, b => b.Title == "Capital on Tap, Alex Mercer Books, Office" && b.Near);
        Assert.Matches(@"^\d+ receipts still missing: (Sam|Alex) \d+, (Sam|Alex) \d+$", card.ChaseLine);
        Assert.StartsWith("Money in: 2 invoices overdue", card.MoneyLine, StringComparison.Ordinal);
        Assert.True(card.HasSummary);
        Assert.Empty(card.Spends.Rows); // the lists are made only when opened

        card.Spends.ToggleCommand.Execute(null);
        var missing = card.Spends.Rows.Cast<FridaySpendRow>().Select(r => r.Spend).ToList();
        Assert.Contains(missing, s => s.StartsWith("Viking", StringComparison.Ordinal));
        Assert.Contains(missing, s => s.StartsWith("Hobbycraft", StringComparison.Ordinal));
        Assert.Contains(missing, s => s.StartsWith("Trainline", StringComparison.Ordinal));
        card.Companies.ToggleCommand.Execute(null);
        var ryman = card.Companies.Rows.Cast<FridayCompanyRow>().Single(r => r.Spend.StartsWith("Ryman", StringComparison.Ordinal));
        Assert.Equal("Move to Alex Mercer Books Ltd", ryman.MoveText);

        // Already run this week, so the minute's look does nothing more.
        demo.FridayReconcile.Tick(DateTimeOffset.Now);
        Assert.False(demo.FridayReconcile.IsRunning);
        Assert.Equal(result.At, demo.Settings.Friday.At);

        // Overview has a line.
        var overview = new OverviewViewModel(demo);
        Assert.StartsWith("Your Friday reconcile: ", overview.FridayLine, StringComparison.Ordinal);
        overview.Dispose();
        myDay.Dispose();
    });

    [Fact]
    public Task With_the_personal_assistant_tools_off_neither_routine_runs_or_shows() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        demo.Settings.PaTools = false;

        // Due on Friday afternoon, but card spends are someone else's admin: nothing starts.
        demo.Settings.FridayLastRun = null;
        var due = new DateTimeOffset(Friday.ToDateTime(new TimeOnly(15, 30)));
        Assert.True(Webignite.Core.Alerts.FridayReconcile.Due(demo.Settings.FridayReconcile, null, due));
        demo.FridayReconcile.Tick(due);
        Assert.False(demo.FridayReconcile.IsRunning);
        demo.MonthEnd.Tick(DateTimeOffset.Now);
        Assert.False(demo.MonthEnd.IsRunning);

        // The results the demo has are kept, but no card on My day and no line on Overview.
        var myDay = new ProjectsViewModel(demo, myDay: true);
        Assert.Null(myDay.Friday);
        Assert.Null(myDay.MonthEnd);
        var overview = new OverviewViewModel(demo);
        Assert.Equal("", overview.FridayLine);
        Assert.Equal("", overview.MonthEndLine);
        overview.Dispose();
        myDay.Dispose();
    });

    [Fact]
    public Task Undo_puts_back_the_categories_set_and_takes_off_a_kept_receipt() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        Assert.Equal("Office", Entry(demo, "PRET*A*MANGER LDN").Category);

        card.UndoCategoriesCommand.Execute(null);
        Assert.Equal("Other", Entry(demo, "PRET*A*MANGER LDN").Category);
        Assert.False(card.CanUndoCategories);
        Assert.Equal("2 spends need a category", card.CategoriesLine);

        // Back in the list to choose, with Use Office.
        card.Categories.ToggleCommand.Execute(null);
        var pret = card.Categories.Rows.Cast<FridayCategoryRow>().Single(r => r.Spend.StartsWith("Pret", StringComparison.Ordinal));
        Assert.Equal("Use Office", pret.UseText);
        pret.UseCommand.Execute(null);
        Assert.Equal("Office", Entry(demo, "PRET*A*MANGER LDN").Category);
        Assert.Equal("1 spend needs a category", card.CategoriesLine);
        Assert.True(demo.UndoLast());
        Assert.Equal("Other", Entry(demo, "PRET*A*MANGER LDN").Category);

        // A receipt the reconcile kept from mail: Undo takes it off again.
        var trainline = Entry(demo, "Trainline");
        var receipt = ReceiptKeeping.KeepQuietly(demo, trainline.Id, trainline.Date, "Trainline.pdf", [1, 2, 3]);
        Assert.NotNull(receipt);
        demo.Settings.Friday = demo.Settings.Friday with
        {
            ReceiptsChecked = true,
            // Only the kept receipt: on a Friday one of the demo's mails falls in the week and would be one to check.
            ToCheck = [],
            Kept = [new ReceiptFound { EntryId = trainline.Id, EntryDate = trainline.Date, Party = "Trainline", Amount = trainline.Amount, AccountId = "a", Folder = "INBOX", FileName = receipt.FileName }],
        };
        demo.FridayReconcile.Refresh();
        Assert.Equal("Matched 1 receipt in this week's mail", card.ReceiptsLine);
        Assert.True(card.CanUndoReceipts);
        card.UndoReceiptsCommand.Execute(null);
        Assert.Null(Entry(demo, "Trainline").Receipt);
        Assert.False(card.CanUndoReceipts);
        myDay.Dispose();
    });

    [Fact]
    public Task Move_puts_a_spend_on_the_other_company_and_undo_puts_it_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        card.Companies.ToggleCommand.Execute(null);
        bool Flagged() => card.Companies.Rows.Cast<FridayCompanyRow>().Any(r => r.Spend.StartsWith("Ryman", StringComparison.Ordinal));
        card.Companies.Rows.Cast<FridayCompanyRow>().Single(r => r.Spend.StartsWith("Ryman", StringComparison.Ordinal)).MoveCommand.Execute(null);
        Assert.Equal(DemoData.BooksId, Entry(demo, "Ryman").CompanyId);
        Assert.False(Flagged());

        Assert.True(demo.UndoLast());
        Assert.Equal(DemoData.SalesId, Entry(demo, "Ryman").CompanyId);
        Assert.True(Flagged());
        myDay.Dispose();
    });

    [Fact]
    public Task Draft_a_chase_and_the_weekly_summary_open_drafts_and_never_send() => Ui.Run(async () =>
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

        card.Chase.ToggleCommand.Execute(null);
        var sam = card.Chase.Rows.Cast<FridayChaseRow>().Single(r => r.Who == DemoData.Sam);
        sam.DraftChaseCommand.Execute(null);
        var chase = Assert.Single(opened);
        Assert.Equal("sam@mercersales.example", Assert.Single(chase.To).Address);
        Assert.StartsWith("Receipt", chase.Subject, StringComparison.Ordinal);
        Assert.StartsWith("Hi Sam,", chase.Body, StringComparison.Ordinal);
        Assert.Contains("Trainline", chase.Body, StringComparison.Ordinal);
        Assert.Contains("Nothing goes until you click Send", card.Message, StringComparison.Ordinal);

        card.DraftSummaryCommand.Execute(null);
        Assert.Equal(2, opened.Count);
        Assert.StartsWith("Agenda for", opened[1].Subject, StringComparison.Ordinal);
        Assert.Contains("Card spends this week", opened[1].Body, StringComparison.Ordinal);
        Assert.Contains("Mercer Sales Systems Ltd: R\u00a0", opened[1].Body, StringComparison.Ordinal);

        // An overdue invoice's chase needs Xero to read it first; the demo has none, so nothing opens.
        card.Money.ToggleCommand.Execute(null);
        await ((FridayOverdueRow)card.Money.Rows[0]).DraftChaseCommand.ExecuteAsync(null);
        Assert.Equal(2, opened.Count);
        Assert.Equal("Connect Xero in Settings first.", card.Message);

        Assert.Equal(sentBefore, demo.Store.ListMailSummaries(DemoLoader.MailAccountId, "Sent").Count);
        myDay.Dispose();
    });

    [Fact]
    public Task Dismiss_hides_the_card_and_a_run_now_brings_it_back() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        Card(myDay).DismissCommand.Execute(null);
        Assert.Null(myDay.Friday);

        await demo.FridayReconcile.RunNowAsync();
        var card = Card(myDay);
        Assert.Equal(Today, demo.Settings.Friday.Day);
        Assert.Equal(Today, demo.Settings.FridayLastRun);
        Assert.Contains("this week", card.SpendsLine, StringComparison.Ordinal);
        myDay.Dispose();
    });
}

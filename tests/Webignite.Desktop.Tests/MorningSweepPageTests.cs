using Webignite.Core.Alerts;
using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>PA automation 1: My day's Your morning card on the demo, as if the morning sweep ran at 08:00.</summary>
public sealed class MorningSweepPageTests
{
    private static AppServices Demo(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        return demo;
    }

    private static MorningCardPart Card(ProjectsViewModel myDay) => Assert.IsType<MorningCardPart>(myDay.Morning);

    [Fact]
    public Task My_day_opens_on_the_morning_s_results() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);

        Assert.StartsWith("Sorted 76 mails: 7 invoices and payments, 26 meetings and calls, 5 need a decision", card.SortLine, StringComparison.Ordinal);
        Assert.Equal("3 mails have gone quiet", card.QuietLine);
        Assert.Contains("diary problem", card.DiaryLine, StringComparison.Ordinal);
        Assert.Equal("Matched 1 receipt to card spends, 1 to check", card.ReceiptsLine);
        Assert.Empty(card.QuietRows); // the lists are made only when opened

        card.ToggleQuietCommand.Execute(null);
        Assert.Equal(["Workshop day: final headcount and dietary needs", "Noah's check-up: could we move it?", "Northdale: tech sheet and parking pass"], card.QuietRows.Select(r => r.Subject));
        card.ToggleDiaryCommand.Execute(null);
        Assert.Contains(card.DiaryRows, r => r.CanFix); // today's clash has a change that fixes it

        // Already run today, so the minute's look does nothing more.
        var at = demo.Settings.Morning.At;
        demo.MorningSweep.Tick(DateTimeOffset.Now);
        Assert.False(demo.MorningSweep.IsRunning);
        Assert.Equal(at, demo.Settings.Morning.At);
        myDay.Dispose();
    });

    [Fact]
    public Task Undo_takes_off_only_what_the_sort_put_on_and_the_receipts_it_kept() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        var ivy = demo.Settings.Morning.Kept.Single();
        Assert.Equal("Dishoom", ivy.Party);
        Assert.NotNull(demo.Store.ListEntries(ivy.EntryDate, ivy.EntryDate).Single(e => e.Id == ivy.EntryId).Receipt);

        card.UndoSortCommand.Execute(null);
        Assert.True(demo.Settings.Morning.SortUndone);
        Assert.All(Summaries.Inbox(demo, 300), m => Assert.Null(Triage.Current(m)));
        Assert.Equal("The sorting was undone", card.SortLine);
        Assert.False(card.CanUndoSort);

        card.UndoReceiptsCommand.Execute(null);
        Assert.Null(demo.Store.ListEntries(ivy.EntryDate, ivy.EntryDate).Single(e => e.Id == ivy.EntryId).Receipt);
        Assert.False(card.CanUndoReceipts);
        myDay.Dispose();
    });

    [Fact]
    public Task Use_this_keeps_the_receipt_and_not_this_turns_it_down_for_good() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        card.ToggleReceiptsCommand.Execute(null);
        var check = Assert.Single(card.ReceiptRows, r => r.ToCheck);
        Assert.StartsWith("Waterstones", check.Spend, StringComparison.Ordinal);

        check.UseThisCommand.Execute(null);
        var tp = demo.Store.ListEntries(DateOnly.FromDateTime(DateTime.Today).AddDays(-1), DateOnly.FromDateTime(DateTime.Today))
            .Single(e => e.Party == "Waterstones");
        Assert.Equal("Invoice-WS-88214.pdf", tp.Receipt?.FileName);
        Assert.Empty(demo.Settings.Morning.ToCheck);
        Assert.Equal("Matched 1 receipt to card spends", card.ReceiptsLine);

        // Not this, on a fresh copy of the morning: the pair is remembered so it isn't offered again.
        var found = new ReceiptFound { EntryId = "x", EntryDate = tp.Date, AccountId = "a", Folder = "INBOX", MailKey = "m@x", Party = "Shell" };
        demo.Settings.Morning = demo.Settings.Morning with { ToCheck = [found] };
        demo.MorningSweep.NotThis(found);
        Assert.Contains("m@x|x", demo.Settings.ReceiptMatches.NotThis);
        Assert.Empty(demo.Settings.Morning.ToCheck);
        myDay.Dispose();
    });

    [Fact]
    public Task Draft_a_chase_opens_a_reply_in_mail_and_never_sends() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        OutgoingMail? opened = null;
        demo.Go.ComposeMailAction = (mail, _, afterSent, beforeSend) =>
        {
            opened = mail;
            Assert.Null(afterSent);
            Assert.Null(beforeSend);
            return true;
        };
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        card.ToggleQuietCommand.Execute(null);
        var sentBefore = demo.Store.ListMailSummaries(DemoLoader.MailAccountId, "Sent").Count;

        card.QuietRows[0].DraftChaseCommand.Execute(null);

        Assert.NotNull(opened);
        Assert.Equal("daniel@brightwaterlogistics.example", Assert.Single(opened.To).Address);
        Assert.Equal("Re: Workshop day: final headcount and dietary needs", opened.Subject);
        Assert.Equal("demo-sent-01@demo.example", opened.InReplyTo);
        Assert.StartsWith("Hi Daniel,", opened.Body, StringComparison.Ordinal);
        Assert.Contains("Nothing goes until you click Send", card.Message, StringComparison.Ordinal);
        Assert.Equal(sentBefore, demo.Store.ListMailSummaries(DemoLoader.MailAccountId, "Sent").Count);
        myDay.Dispose();
    });

    [Fact]
    public Task Stop_waiting_takes_a_mail_off_and_undo_puts_it_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Card(myDay);
        card.ToggleQuietCommand.Execute(null);

        card.QuietRows[0].StopWaitingCommand.Execute(null);
        Assert.Equal("2 mails have gone quiet", card.QuietLine);
        Assert.Equal(2, card.QuietRows.Count);
        Assert.Equal(2, MailWaiting.Find(demo, DateTimeOffset.Now).Count);

        Assert.True(demo.UndoLast());
        Assert.Equal("3 mails have gone quiet", card.QuietLine);
        Assert.Equal(3, MailWaiting.Find(demo, DateTimeOffset.Now).Count);
        myDay.Dispose();
    });

    [Fact]
    public Task Dismiss_hides_the_card_until_tomorrow_and_overview_has_a_line() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var overview = new OverviewViewModel(demo);
        Assert.StartsWith("Your morning: Sorted 76 mails", overview.MorningLine, StringComparison.Ordinal);
        var myDay = new ProjectsViewModel(demo, myDay: true);

        Card(myDay).DismissCommand.Execute(null);

        Assert.Null(myDay.Morning);
        Assert.False(overview.HasMorning);
        overview.Dispose();
        myDay.Dispose();
    });

    [Fact]
    public Task A_run_in_the_background_sorts_tells_once_and_is_not_repeated_that_day() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        // Yesterday's run, new mail with no group, and the sweep due.
        demo.Settings.MorningLastRun = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
        var inbox = Summaries.Inbox(demo, 300);
        demo.Store.SaveMailSummaries(inbox.Select(m => m with { Keywords = [] }));
        demo.Settings.MorningSweep = new MorningSweepSettings { Days = MorningSweepSchedule.Week, At = new TimeOnly(0, 0) };
        demo.Settings.Sweep = demo.Settings.Sweep with { QuietOutsideHours = false };
        var notes = new List<string>();
        demo.ShowNote = (title, _, _) => notes.Add(title);

        demo.MorningSweep.Tick(DateTimeOffset.Now);
        for (var i = 0; i < 500 && demo.MorningSweep.IsRunning; i++)
            await Task.Delay(20);

        var result = demo.Settings.Morning;
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), result.Day);
        Assert.Equal(inbox.Count, result.SortedCount);
        Assert.All(Summaries.Inbox(demo, 300), m => Assert.NotNull(Triage.Current(m)));
        Assert.Equal(["Your morning sweep is ready"], notes);

        demo.MorningSweep.Tick(DateTimeOffset.Now.AddMinutes(1));
        Assert.Single(notes);
        Assert.Equal(result.At, demo.Settings.Morning.At);
    });
}

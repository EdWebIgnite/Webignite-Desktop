using Webignite.Core.Calendar;
using Webignite.Core.Chat;
using Webignite.Core.Finance;
using Webignite.Core.Projects;
using Webignite.Data;
using Webignite.Desktop.ViewModels;
using Webignite.Services;

namespace Webignite.Desktop.Tests;

/// <summary>The Low findings for the app itself from docs/bug-review.md, as the person meets them.</summary>
public sealed class ShellLowFixesTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    [Fact]
    public Task Undo_after_replacing_a_receipt_brings_the_old_file_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var spend = new MoneyEntry { Id = "e1", Kind = EntryKind.Expense, Date = Today, Amount = 100m, Party = "Engen" };
        app.Store.SaveEntry(spend);
        MoneyEntry Now() => app.Store.GetEntry("e1")!;
        Assert.True(ReceiptKeeping.Keep(app.Services, spend, "slip.pdf", [1, 2, 3]));
        Assert.True(ReceiptKeeping.Keep(app.Services, Now(), "other.pdf", [9]));
        Assert.Equal("other.pdf", Now().Receipt!.FileName);

        Assert.True(app.Services.UndoLast());
        Assert.Equal("slip.pdf", Now().Receipt!.FileName);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(app.Services.Receipts.PathOf(Now())!));
        Assert.True(app.Services.UndoLast());
        Assert.Null(Now().Receipt);
    });

    [Fact]
    public Task A_reminder_goes_by_the_event_as_it_was_last_changed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var now = new DateTime(2026, 12, 23, 13, 45, 0);
        var main = new MainViewModel(app.Services);
        app.Store.SaveEvent(new CalendarEvent { Id = "e", Title = "Call Amos", Date = Today, Start = new TimeOnly(16, 0) });
        Assert.Empty(main.Remind(now));
        // Moved by the connector or a sync a minute later: nothing on the screen said so.
        app.Store.SaveEvent(new CalendarEvent { Id = "e", Title = "Call Amos", Date = Today, Start = new TimeOnly(13, 50) });
        Assert.Equal(ReminderKind.Event, Assert.Single(main.Remind(now.AddMinutes(1))).Kind);
    });

    [Fact]
    public Task Older_chat_messages_can_be_read_again() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SetSetting("team", new TeamSettings { Me = new Teammate { Id = "me", Name = "Thandi" }, Partner = new Teammate { Id = "p", Name = "Sipho" } });
        var first = DateTimeOffset.Now.AddDays(-3);
        for (var n = 0; n < ChatService.Shown + 20; n++)
            app.Store.SaveChatMessage(new ChatMessage { Id = $"m{n:0000}", From = "p", Text = "Message " + n, Sent = first.AddMinutes(n) });
        using var chat = new ChatViewModel(app.Services);
        chat.Refresh();
        Assert.Equal((ChatService.Shown, true), (chat.Messages.Count, chat.HasEarlier));
        Assert.Equal("m0020", chat.Messages[0].Id);
        chat.ShowEarlier();
        Assert.Equal((ChatService.Shown + 20, false), (chat.Messages.Count, chat.HasEarlier));
        Assert.Equal("m0000", chat.Messages[0].Id);
    });

    [Fact]
    public Task Ticking_a_task_off_on_the_today_list_is_undone_once() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Karoo Coffee website" }).Saved!;
        var task = app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Send the sitemap", AssignedTo = app.Services.Me().Id, Due = DateOnly.FromDateTime(DateTime.Today) }).Saved!;
        Assert.Single(TodayList.Items(app.Services, () => { }), i => i.Item.SourceId == task.Id).ClearCommand.Execute(null);
        Assert.True(app.Store.GetProjectTask(task.Id)!.Done);
        Assert.True(app.Services.UndoLast());
        Assert.False(app.Store.GetProjectTask(task.Id)!.Done);
        Assert.False(app.Services.UndoLast());
    });

    [Fact]
    public Task The_line_under_the_version_says_the_data_stays_here_until_it_syncs() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        Assert.False(main.Updates.IsOff);
        Assert.Equal("Data stays on this PC", main.DataPlace);
    });
}

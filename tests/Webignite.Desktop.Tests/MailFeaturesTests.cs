using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>
/// The four Mail picks on the demo: one mail at a time (Focus), Summarise this conversation, a task's due date read
/// from the mail, and people notes with Haven't been in touch.
/// </summary>
public sealed class MailFeaturesTests
{
    private static AppServices Demo(TestApp app, List<string>? notes = null)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        demo.ShowNote = (title, _, _) => notes?.Add(title);
        TestApp.AddsAtOnce(demo);
        return demo;
    }

    private static async Task<MailViewModel> WantsTime(AppServices demo)
    {
        var mail = new MailViewModel(demo);
        mail.FocusPart.Start(mail.Categories.Single(c => c.Name == "Wants time"));
        await Settle(mail);
        return mail;
    }

    // Lets the mail being opened finish loading (it is read from the copy on this PC).
    private static async Task Settle(MailViewModel mail)
    {
        for (var i = 0; i < 20 && mail.Reader is { IsLoading: true }; i++)
            await Task.Delay(10);
        await Task.Yield();
    }

    [Fact]
    public Task Focus_goes_through_a_group_one_mail_at_a_time() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var mail = await WantsTime(Demo(app));
        var focus = mail.FocusPart;
        var total = mail.Messages.Count;

        Assert.True(focus.IsOn);
        Assert.NotNull(focus.Showing);
        Assert.False(mail.ShowPanes);
        Assert.Equal($"{total} left in Wants time", focus.Progress);
        var first = focus.Reader!.Summary;

        Assert.True(focus.HandleKey("J"));
        await Settle(mail);
        Assert.NotEqual(MailViewModel.Key(first), MailViewModel.Key(focus.Reader!.Summary));
        Assert.Equal($"{total - 1} left in Wants time", focus.Progress);

        Assert.True(focus.HandleKey("Space"));
        await Settle(mail);
        Assert.Equal(total - 2, focus.Left);

        Assert.True(focus.HandleKey("Escape"));
        Assert.False(focus.IsOn);
        Assert.Null(focus.Showing);
        Assert.True(mail.ShowPanes);
        mail.Dispose();
    });

    [Fact]
    public Task Archive_in_Focus_shows_the_next_mail_and_Undo_puts_it_back() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var notes = new List<string>();
        var demo = Demo(app, notes);
        var mail = await WantsTime(demo);
        var focus = mail.FocusPart;
        var archived = focus.Reader!.Summary;
        var before = focus.Left;

        await focus.ArchiveCommand.ExecuteAsync(null);
        await Settle(mail);

        Assert.Equal(before - 1, focus.Left);
        Assert.NotEqual(MailViewModel.Key(archived), MailViewModel.Key(focus.Reader!.Summary));
        Assert.DoesNotContain(app.Store.ListMailSummaries(DemoLoader.MailAccountId, "INBOX"), m => m.MessageId == archived.MessageId);
        Assert.Contains(app.Store.ListMailSummaries(DemoLoader.MailAccountId, "Archive"), m => m.MessageId == archived.MessageId);
        Assert.Contains(notes, n => n.StartsWith("Archived", StringComparison.Ordinal));

        Assert.True(demo.UndoLast());
        for (var i = 0; i < 20 && !app.Store.ListMailSummaries(DemoLoader.MailAccountId, "INBOX").Any(m => m.MessageId == archived.MessageId); i++)
            await Task.Delay(10);
        Assert.Contains(app.Store.ListMailSummaries(DemoLoader.MailAccountId, "INBOX"), m => m.MessageId == archived.MessageId);
        mail.Dispose();
    });

    [Fact]
    public Task Focus_s_task_and_delegate_open_nothing_that_sends() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var mail = await WantsTime(demo);
        var focus = mail.FocusPart;
        var tasks = app.Store.ListTasks().Count;

        Assert.True(focus.HandleKey("T"));
        await Settle(mail);
        Assert.Equal(tasks + 1, app.Store.ListTasks().Count);
        Assert.True(mail.TaskPart.HasAdded);

        Assert.True(focus.HandleKey("D"));
        Assert.True(focus.DelegateOpen);
        focus.DelegateTo = focus.DelegatePeople.First(p => p.Label == "Priya Shah");
        focus.DelegateNote = "Could you send Daniel the kick-off agenda today?";
        focus.SendDelegateCommand.Execute(null);
        var forward = Assert.IsType<ComposeViewModel>(mail.Composer);
        Assert.False(focus.DelegateOpen);
        // The forward fills the page for the person to check and send; Focus waits behind it.
        Assert.Null(focus.Showing);
        Assert.Contains(app.Store.ListMailFolders(DemoLoader.MailAccountId), f => f.Role == FolderRole.Sent);
        Assert.DoesNotContain(app.Store.ListMailSummaries(DemoLoader.MailAccountId, "Sent"), m => m.Subject.Contains("Fwd", StringComparison.Ordinal));
        Assert.NotNull(forward);
        mail.Dispose();
    });

    [Fact]
    public Task A_task_from_a_mail_is_due_when_the_mail_asks_and_can_be_changed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var notes = new List<string>();
        var demo = Demo(app, notes);
        var mail = new MailViewModel(demo);
        var tom = app.Store.ListMailSummaries(DemoLoader.MailAccountId, "INBOX").Single(m => m.Subject.StartsWith("Associate rate for Q1", StringComparison.Ordinal));
        var written = DateOnly.FromDateTime(tom.Date.LocalDateTime);
        var friday = written.AddDays(((int)DayOfWeek.Friday - (int)written.DayOfWeek + 7) % 7);

        mail.MakeTodo(tom);

        var task = app.Store.ListTasks().Single(t => t.Title == tom.Subject);
        Assert.Equal(friday, task.Due);
        Assert.Contains(notes, n => n.StartsWith($"Added {tom.Subject} to My tasks, due ", StringComparison.Ordinal));
        mail.TaskPart.Due = friday.AddDays(3).ToDateTime(TimeOnly.MinValue);
        Assert.Equal(friday.AddDays(3), app.Store.ListTasks().Single(t => t.Id == task.Id).Due);
        Assert.True(demo.UndoLast());
        Assert.DoesNotContain(app.Store.ListTasks(), t => t.Id == task.Id);
        Assert.False(mail.TaskPart.HasAdded);
        mail.Dispose();
    });

    [Fact]
    public Task The_summary_shows_above_the_mail_and_its_brief_is_only_a_draft() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        OutgoingMail? opened = null;
        demo.Go.ComposeMailAction = (m, _, _, _) =>
        {
            opened = m;
            return true;
        };
        var mail = new MailViewModel(demo);
        var row = mail.Messages.Single(r => r.Thread.Count == 4);
        await mail.Select(row);
        Assert.True(mail.Reader!.CanSummarise);
        Assert.Contains(mail.MessageMenu(), i => i.Header == "Summarise this conversation");
        // In the list a drag moves the mail, so its subject is copied from the menu.
        string? copied = null;
        mail.CopyText = text => Task.FromResult(copied = text);
        mail.MessageMenu().Single(i => i.Header == "Copy the subject").Run!().GetAwaiter().GetResult();
        Assert.Equal(mail.Reader!.Summary.Subject, copied);

        await mail.SummaryPart.Summarise();

        var card = Assert.IsType<ThreadSummaryCard>(mail.SummaryPart.Card);
        Assert.StartsWith("Between Daniel Okafor, Priya Shah and Sam Mercer", card.Text, StringComparison.Ordinal);
        Assert.Contains("Still open:", card.Text, StringComparison.Ordinal);
        Assert.Equal(["Draft a brief to Sam", "Draft a brief to Alex"], card.Briefs.Select(b => b.Label));
        card.Briefs[0].DraftCommand.Execute(null);
        Assert.NotNull(opened);
        Assert.Equal("sam@mercersales.example", Assert.Single(opened!.To).Address);
        Assert.Contains("Who wants what:", opened.Body, StringComparison.Ordinal);
        Assert.Contains("Nothing goes until you click Send", card.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(app.Store.ListMailSummaries(DemoLoader.MailAccountId, "Sent"), m => m.Subject.StartsWith("Catch-up", StringComparison.Ordinal));
        mail.Dispose();
    });

    [Fact]
    public Task A_mail_from_someone_with_notes_shows_them() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var mail = new MailViewModel(Demo(app));
        var fromSam = mail.Messages.First(r => r.Summary.From?.Address == "sam@mercersales.example" && r.Thread.Count == 1);
        await mail.Select(fromSam);
        Assert.StartsWith("Notes on Sam: Takes coffee black, no sugar", mail.Reader!.NotesCard, StringComparison.Ordinal);
        mail.Dispose();
    });

    [Fact]
    public Task Contact_notes_are_edited_and_saved_on_the_person() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var contacts = new ContactsViewModel(demo);
        contacts.OpenPerson("demo-p-tom");
        await contacts.LastInTouchLoaded;
        Assert.StartsWith("Last in touch", contacts.LastInTouchText, StringComparison.Ordinal);

        contacts.EditPreferences = "Takes tea with honey\nPrefers texts to calls";
        contacts.EditAssistantName = "Jo Bell";
        contacts.EditAssistantEmail = "jo@northfieldhomes.example";
        contacts.EditBirthdayDay = 31;
        contacts.EditBirthdayMonth = "February";
        Assert.True(contacts.HoldsWork);
        contacts.SaveCommand.Execute(null);
        Assert.Contains("That birthday isn't a real day.", contacts.Problems);

        contacts.EditBirthdayDay = 14;
        contacts.EditBirthdayYear = "1985";
        contacts.EditKeepInTouch = ContactsViewModel.TouchChoices.Single(c => c.Value == 3);
        contacts.SaveCommand.Execute(null);

        var tom = demo.Contacts.Get("demo-p-tom")!;
        Assert.Equal(["Takes tea with honey", "Prefers texts to calls"], tom.Preferences);
        Assert.Equal("Jo Bell", tom.Assistant?.Name);
        Assert.Equal(new Webignite.Core.Clients.Birthday(14, 2, 1985), tom.Birthday);
        Assert.Equal(3, tom.KeepInTouchMonths);
        Assert.False(contacts.HoldsWork);
        contacts.Dispose();
    });

    [Fact]
    public Task Overview_lists_who_hasn_t_been_in_touch_with_write_and_snooze() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        OutgoingMail? opened = null;
        demo.Go.ComposeMailAction = (m, _, _, _) =>
        {
            opened = m;
            return true;
        };
        var overview = new OverviewViewModel(demo);
        await overview.TouchLook;

        var card = Assert.IsType<OverviewTouchCard>(overview.TouchCard);
        var grace = Assert.Single(card.Rows);
        Assert.Equal("Grace Whitfield", grace.Name);
        Assert.StartsWith("No mail or meeting with them yet", grace.Line, StringComparison.Ordinal);

        card.WriteCommand.Execute(grace);
        Assert.Equal("grace@whitfieldconsulting.example", Assert.Single(opened!.To).Address);

        card.SnoozeCommand.Execute(grace);
        await overview.TouchLook;
        Assert.Null(overview.TouchCard);
        Assert.True(demo.UndoLast());
        await overview.TouchLook;
        Assert.NotNull(overview.TouchCard);
        overview.Dispose();
    });

    [Fact]
    public Task The_morning_sweep_lists_who_to_keep_in_touch_with() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        demo.MorningSweep.SeedDemo(DateTimeOffset.Now);
        var result = demo.Settings.Morning;
        Assert.True(result.TouchChecked);
        Assert.Equal("Keep in touch with Grace Whitfield", Webignite.Core.Alerts.MorningLines.Touch(result));
    });

    [Fact]
    public Task My_day_shows_notes_on_someone_at_today_s_meeting() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var found = Webignite.Core.Clients.PeopleNotes.WithNotesAt(demo.Contacts.List(),
            app.Store.ListEvents(DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today)).Single(e => e.Title.StartsWith("Call with Brightwater", StringComparison.Ordinal)));
        Assert.Equal("Daniel Okafor", Assert.Single(found).Name);
    });

    [Fact]
    public Task A_mailbox_dragged_above_another_stays_there() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        app.Store.SaveMailAccount(new MailAccount { Id = "accounts", DisplayName = "Accounts", Address = "accounts@example.com", ImapHost = "i", SmtpHost = "s" });
        var mail = new MailViewModel(demo);
        string[] Shown(MailViewModel m) => [.. m.Mailboxes.Where(b => b.Account is not null).Select(b => b.Account!.Id)];
        var before = Shown(mail);
        Assert.Equal(3, before.Length);
        mail.MoveMailbox(before[2], before[0], after: false);
        string[] moved = [before[2], before[0], before[1]];
        Assert.Equal(moved, Shown(mail));
        Assert.Null(mail.Mailboxes[0].Account); // All inboxes stays on top
        mail.Dispose();
        var again = new MailViewModel(demo);
        Assert.Equal(moved, Shown(again));
        again.Dispose();
    });
}

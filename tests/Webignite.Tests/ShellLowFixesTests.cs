using System.Security.Cryptography;
using Webignite.Core;
using Webignite.Core.Backups;
using Webignite.Core.Calendar;
using Webignite.Core.Chat;
using Webignite.Core.Clients;
using Webignite.Core.Demo;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Core.Sync;
using Webignite.Core.Tools;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The Low findings for the app itself from docs/bug-review.md.</summary>
public sealed class ShellLowFixesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-tests-").FullName;
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    private readonly LocalStore store;
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 23);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    public ShellLowFixesTests() => store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(key));

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void The_change_mark_moves_for_a_change_here_and_from_the_connector_and_stays_otherwise()
    {
        var before = store.ChangeMark();
        Assert.Equal(before, store.ChangeMark());
        store.SaveEvent(new CalendarEvent { Id = "e", Title = "Kick-off", Date = Today });
        var here = store.ChangeMark();
        Assert.NotEqual(before, here);
        using (var other = new LocalStore(Path.Combine(folder, "test.db"), new Vault(key)))
            other.SaveEvent(new CalendarEvent { Id = "f", Title = "Site visit", Date = Today });
        Assert.NotEqual(here, store.ChangeMark());
    }

    [Fact]
    public void Two_programs_changing_one_setting_lose_nothing()
    {
        using var connector = new LocalStore(Path.Combine(folder, "test.db"), new Vault(key));
        LocalStore[] both = [store, connector];
        Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 4 }, n =>
            AssistantLog.Add(both[n % 2], Now.AddSeconds(n), "Claude", "task", "t" + n, "Changed " + n));
        Assert.Equal(40, AssistantLog.List(store).Select(e => e.RecordId).Distinct().Count());
    }

    [Fact]
    public void A_replaced_receipt_can_be_put_back_file_and_all()
    {
        var receipts = new ReceiptFiles(folder);
        var entry = new MoneyEntry { Id = "e1", Date = Today, Amount = 100m, Party = "Fuel", Kind = EntryKind.Expense };
        entry = entry with { Receipt = receipts.Keep(entry.Id, "slip.pdf", [1, 2, 3]) };
        var putBack = receipts.PutBack(entry);
        var replaced = entry with { Receipt = receipts.Keep(entry.Id, "other.pdf", [9]) };
        Assert.Null(receipts.PathOf(entry));

        var back = replaced with { Receipt = putBack() };
        Assert.Equal("slip.pdf", back.Receipt!.FileName);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(receipts.PathOf(back)!));
        Assert.Null(receipts.PutBack(entry with { Id = "e2", Receipt = null })());
    }

    [Fact]
    public void A_backup_that_has_never_worked_is_said_on_overview()
    {
        var failing = new BackupSettings { LastProblemAt = Now, LastProblem = "The folder isn't there." };
        Assert.True(BackupRules.NeverWorked(failing, hasPassword: true));
        Assert.False(BackupRules.NeverWorked(failing, hasPassword: false));
        Assert.False(BackupRules.NeverWorked(failing with { LastBackup = Now.AddDays(-1) }, hasPassword: true));
        Assert.False(BackupRules.NeverWorked(new BackupSettings(), hasPassword: true));
        var line = Assert.Single(MorningSummary.Build(new SummaryInput { Today = Today, BackupNeverWorked = true }));
        Assert.True(line.Problem);
        Assert.StartsWith("No backup has worked yet.", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_client_gone_quiet_again_is_said_again_after_the_first_time_was_dismissed()
    {
        SummaryLine Line(DateOnly today, params OnboardingItem[] items) => Assert.Single(MorningSummary.Build(new SummaryInput
        {
            Today = today,
            Clients = [new Client { Id = "c", Name = "Bosveld Builders", OnboardingStarted = Today.AddDays(-9), Onboarding = items }],
        }));
        var logo = new OnboardingItem { Name = "Logo" };
        var photos = new OnboardingItem { Name = "Photos" };
        var first = Line(Today, logo, photos);
        Assert.Equal(first.Key, Line(Today.AddDays(1), logo, photos).Key); // the same silence
        var later = Line(Today.AddDays(12), logo with { Received = Today.AddDays(2) }, photos);
        Assert.NotEqual(first.Key, later.Key);
    }

    [Theory]
    [InlineData("Ctrl+Num5", "Num5", 0x65u)]
    [InlineData("Ctrl+Num0", "Num0", 0x60u)]
    [InlineData("Ctrl+5", "5", 0x35u)]
    [InlineData("Ctrl+F12", "F12", 0x7Bu)]
    [InlineData("Ctrl+PrintScreen", "PrintScreen", 0x2Cu)]
    public void The_number_pad_has_keys_of_its_own(string typed, string kept, uint windows)
    {
        var hotkey = Hotkey.Parse(typed).Hotkey!;
        Assert.Equal((kept, windows), (hotkey.Key, hotkey.VirtualKey));
    }

    [Fact]
    public void What_was_opened_from_the_app_goes_as_it_closes_but_not_what_was_changed_since()
    {
        var pdf = TemporaryFiles.ForOpening(folder, pdf: true);
        File.WriteAllText(Path.Combine(pdf, "Invoice.pdf"), "x");
        var word = TemporaryFiles.ForOpening(folder, pdf: false);
        var typed = Path.Combine(word, "Brief.docx");
        File.WriteAllText(typed, "mine");
        File.SetLastWriteTimeUtc(typed, DateTime.UtcNow.AddMinutes(5));

        TemporaryFiles.ClearOpened();
        Assert.False(Directory.Exists(pdf));
        Assert.True(File.Exists(typed));
    }

    [Fact]
    public void Attachments_and_pdfs_left_behind_go_after_a_while()
    {
        var pdf = TemporaryFiles.ForOpening(folder, pdf: true);
        var attachment = TemporaryFiles.ForOpening(folder, pdf: false);
        foreach (var opened in new[] { pdf, attachment })
            File.WriteAllText(Path.Combine(opened, "file.pdf"), "x");
        TemporaryFiles.Clear(folder, DateTime.UtcNow);
        Assert.True(Directory.Exists(pdf) && Directory.Exists(attachment));
        TemporaryFiles.Clear(folder, DateTime.UtcNow.AddDays(60));
        Assert.False(Directory.Exists(pdf) || Directory.Exists(attachment));
    }

    [Fact]
    public void An_assistant_cannot_move_a_meeting_that_is_in_google()
    {
        var business = new AssistantBusiness(store, new FixedClock(Now));
        store.SaveClient(new Client { Id = "c", Name = "Karoo Coffee" });
        store.SaveEvent(new CalendarEvent { Id = "e", Title = "Call", Date = Today, Start = new TimeOnly(10, 0), GoogleId = "g1" });
        var refused = Assert.Throws<ArgumentException>(() => business.UpdateEvent("e", start: "14:00"));
        Assert.Contains("Google Calendar", refused.Message, StringComparison.Ordinal);
        Assert.Equal(new TimeOnly(10, 0), store.GetEvent("e")!.Start);
        business.UpdateEvent("e", client: "Karoo Coffee");
        Assert.Equal("Karoo Coffee", store.GetEvent("e")!.Customer);
    }

    [Fact]
    public void No_one_takes_a_task_off_the_person_it_was_given_to()
    {
        var planner = new AssistantPlanner(store, new FixedClock(Now), Path.Combine(folder, "attachments"));
        var project = planner.CreateProject("Karoo Coffee website");
        planner.AddTask(project.Project.Id, "Send the sitemap", assignee: "me");
        var task = store.ListProjectTasks().Single(t => t.Title == "Send the sitemap");
        Assert.NotNull(task.AssignedTo);
        planner.UpdateTask(task.Id, title: "Send the sitemap today");
        Assert.NotNull(store.GetProjectTask(task.Id)!.AssignedTo);
        planner.UpdateTask(task.Id, assignee: "no one");
        Assert.Null(store.GetProjectTask(task.Id)!.AssignedTo);
    }

    [Fact]
    public void A_to_dos_notes_an_assistant_replaced_can_be_put_back()
    {
        var todo = store.SaveTask(new Webignite.Core.Tasks.TaskItem { Id = "t", Title = "Phone Anna", Notes = "Ask about the logo" });
        new AssistantTasks(store).Update(todo.Id, notes: "Done");
        var entry = Assert.Single(AssistantLog.List(store), e => e.CanPutBack);
        var putBack = new AssistantPutBack(store, new ProjectService(store, () => "me"), new ClientService(store), new ContactService(store), new NoteService(store));
        Assert.Null(putBack.Apply(entry));
        Assert.Equal("Ask about the logo", store.ListTasks().Single().Notes);
    }

    [Fact]
    public void A_reply_stamped_by_a_slower_clock_still_counts_as_unread()
    {
        store.SetSetting("team", new TeamSettings { Me = new Teammate { Id = "me", Name = "Thandi" }, Partner = new Teammate { Id = "p", Name = "Sipho" } });
        // This PC's clock runs five minutes ahead of Sipho's.
        var chat = new ChatService(store, new FixedClock(Now.AddMinutes(5)));
        chat.Send("Are you there?", []);
        store.SaveChatMessage(new ChatMessage { Id = "a", From = "p", Text = "Yes", Sent = Now.AddMinutes(1) });
        Assert.Equal(1, chat.Unread);
        Assert.Equal("Yes", Assert.Single(chat.NewlyArrived()).Text);
        Assert.True(chat.MarkRead());
        Assert.Equal(0, chat.Unread);
        Assert.False(chat.MarkRead());
        // The ticks on Sipho's PC go by his own clock too: he sees that one read, and nothing after it.
        Assert.Equal(Now.AddMinutes(1), chat.Mine()!.ReadUpTo);
    }

    [Fact]
    public void A_full_workspace_turns_files_away_and_still_takes_the_rest()
    {
        var full = SyncLimits.WorkspaceBytes;
        Assert.True(SyncLimits.IsFull(1000, full, more: 1, grows: 300_000, largest: 300_000));
        Assert.False(SyncLimits.IsFull(1000, full, more: 1, grows: 2_000, largest: 2_000));
        Assert.True(SyncLimits.IsFull(1000, full + SyncLimits.WorkspaceReserve, more: 1, grows: 2_000, largest: 2_000));
        Assert.False(SyncLimits.IsFull(1000, full + SyncLimits.WorkspaceReserve, more: 0, grows: -10, largest: 300_000));
        Assert.True(SyncLimits.IsFull(SyncLimits.WorkspaceRecords, 0, more: 1, grows: 10, largest: 10));
        Assert.False(SyncLimits.IsFull(SyncLimits.WorkspaceRecords, 0, more: 0, grows: 10, largest: 10));
    }

    [Fact]
    public void A_long_list_of_tasks_locks_small_enough_to_go()
    {
        var lines = Enumerable.Range(0, MyWorkCopies.MostLines).Select(n => new MyWorkLine
        {
            Id = n.ToString("D4", System.Globalization.CultureInfo.InvariantCulture), Title = new string('t', 200), Notes = new string('n', MyWorkCopies.NotesKept), Due = Today.AddDays(n),
        }).ToList();
        var personal = PersonalLock.NewKey();
        var locked = MyWorkCopies.Lock(new MyWorkCopy("me", lines), personal);
        Assert.True((locked.Locked!.Length + 400) / 3 * 4 < SyncLimits.LargestPayload);
        var open = MyWorkCopies.Open(locked, personal)!;
        Assert.InRange(open.Lines.Count, 300, lines.Count - 1);
        Assert.Equal("0000", open.Lines[0].Id); // the soonest due stay
        Assert.Equal(locked.Locked, MyWorkCopies.Lock(new MyWorkCopy("me", lines), personal).Locked);
        Assert.Null(MyWorkCopies.Open(locked, PersonalLock.NewKey()));
    }

    [Fact]
    public void The_studio_demo_is_in_rand_and_the_other_in_its_own_money()
    {
        Assert.Equal("ZAR", StudioDemo.Build(Today, Now).Currency);
        Assert.Equal(DemoData.Currency, DemoData.Build(Today).Currency);
    }
}

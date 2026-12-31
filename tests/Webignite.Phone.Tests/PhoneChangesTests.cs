using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Webignite.Core.Calendar;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Data;
using Webignite.Phone.ViewModels;
using Webignite.Services;

namespace Webignite.Phone.Tests;

/// <summary>Tasks and calendar entries changed on the phone, done by the PC, through the real sync server in memory.</summary>
public sealed class PhoneChangesTests : IAsyncDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ignis-phone-changes-").FullName;
    private readonly WebApplicationFactory<Program> server;
    private readonly LocalStore pcStore;
    private readonly AccountClient pc;
    private readonly SyncService pcSync;
    private readonly ProjectService projects;
    private readonly StandInDiary diary;
    private readonly StandInXero xero = new();
    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);

    public PhoneChangesTests()
    {
        server = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Webignite:Database"] = Path.Combine(folder, "server.db"),
                ["Webignite:SignInPerMinute"] = "1000",
            }));
        });
        pcStore = new LocalStore(Path.Combine(folder, "pc.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        pcStore.SetSetting("team", ProjectRules.Ensure(new TeamSettings(), "Eddie"));
        pc = new AccountClient(pcStore, new MemorySecretStore(), server.Server.CreateHandler());
        Assert.Null(pc.UseServer("http://localhost"));
        pcSync = new SyncService(pcStore, pc);
        projects = new ProjectService(pcStore, () => pcStore.GetSetting<TeamSettings>("team")!.Me!.Id, null, folder);
        diary = new StandInDiary(pcStore);
        shell = new PhoneShell(new PhoneServices(phone, syncHandler: server.Server.CreateHandler()) { FetchReleases = _ => Task.FromResult("[]") })
        {
            // Nothing goes by itself: each test says when.
            Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel),
        };
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        pcSync.Dispose();
        pc.Dispose();
        pcStore.Dispose();
        await server.DisposeAsync();
        phone.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed class StandInDiary(LocalStore store) : IPhoneDiary
    {
        public bool NoSignal { get; set; }
        public bool TimesOut { get; set; }
        public bool Breaks { get; set; }
        public string? SaysNo { get; set; }
        public string? Renames { get; set; }
        public string? Diary => "eddie";

        private void Reach()
        {
            if (NoSignal)
                throw new HttpRequestException("No signal");
            if (TimesOut)
                throw new TaskCanceledException("Google didn't answer in time");
            if (Breaks)
                throw new InvalidOperationException("The diary is gone");
        }

        public Task<(CalendarEvent? Added, string? Problem)> AddAsync(CalendarEvent entry)
        {
            Reach();
            return Task.FromResult<(CalendarEvent?, string?)>((store.SaveEvent(Renames is null ? entry : entry with { Id = Renames }), null));
        }

        public Task<string?> ChangeAsync(CalendarEvent changed)
        {
            Reach();
            if (SaysNo is null)
                store.SaveEvent(changed);
            return Task.FromResult(SaysNo);
        }

        public Task<string?> DeleteAsync(CalendarEvent entry)
        {
            Reach();
            store.DeleteEvent(entry.Id);
            return Task.FromResult<string?>(null);
        }
    }

    private sealed class StandInXero : IPhoneXero
    {
        public Task<string?> ToXeroAsync(string documentId) => Task.FromResult<string?>("Not here");

        public Task<string?> EmailAsync(string documentId, string? to, string? cc, DateTimeOffset asked) => Task.FromResult<string?>("Not here");
    }

    private async Task SignIn()
    {
        Assert.True((await pc.SignUpAsync("eddie@webignite.co.za", "karoo rooibos sunrise", "Webignite", null, Cancel)).Worked);
        shell.Start();
        var code = (await pc.PairPhoneAsync(Cancel)).Value!;
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.True((await shell.Services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone.DeviceName, Cancel)).Worked);
        shell.SignInChanged();
        pcSync.SendMyWorkToPhone();
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.True((await shell.Services.SyncBusinessAsync(Cancel)).Worked);
    }

    /// <summary>The phone sends, the PC takes it in, does it and answers, and the phone hears.</summary>
    private async Task<PhoneChangesDone> ThereAndBack()
    {
        shell.Services.SendsAll = true;
        Assert.Null((await shell.Services.SyncBusinessAsync(Cancel)).Problem);
        shell.Services.SendsAll = false;
        Assert.True((await pcSync.SyncAsync(quick: true, Cancel)).Worked);
        var done = await new PhoneChangesTaker(pcStore, projects, diary, xero).ApplyAsync();
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.True((await shell.Services.SyncBusinessAsync(Cancel)).Worked);
        return done;
    }

    private async Task<MyDayViewModel> MyDay()
    {
        shell.ShowMyDayCommand.Execute(null);
        var page = Assert.IsType<MyDayViewModel>(shell.Current);
        await page.Reading;
        return page;
    }

    private static MyWorkRow Row(MyDayViewModel page, string title) => page.Groups.SelectMany(g => g.Rows).Single(r => r.Title == title);

    [Fact] // X104
    public async Task With_two_pcs_a_phone_keeps_its_own_pcs_tasks_calendar_and_answers()
    {
        pcStore.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank", Due = Today });
        await SignIn();
        var me = pcStore.GetSetting<TeamSettings>("team")!.Me!.Id;

        // My second PC, with a key of its own, sends its tasks for its own phone under the same person.
        using var store = new LocalStore(Path.Combine(folder, "pc2.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        store.SetSetting("team", ProjectRules.Ensure(new TeamSettings(), "Eddie"));
        using var second = new AccountClient(store, new MemorySecretStore(), server.Server.CreateHandler());
        Assert.Null(second.UseServer("http://localhost"));
        Assert.True((await second.SignInAsync("eddie@webignite.co.za", "karoo rooibos sunrise", null, Cancel)).Worked);
        using var secondSync = new SyncService(store, second);
        Assert.True((await secondSync.SyncAsync(Cancel)).Worked);
        Assert.Equal(me, store.GetSetting<TeamSettings>("team")!.Me!.Id);
        store.SaveTask(new TaskItem { Id = "other", Title = "Only on the second PC", Due = Today });
        var code = (await second.PairPhoneAsync(Cancel)).Value!;
        secondSync.SendMyWorkToPhone();
        Assert.True((await secondSync.SyncAsync(Cancel)).Worked);

        // The first hears of it and sends its own apart. The second sends last, and the first's phone still sees its own.
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        pcStore.SaveTask(new TaskItem { Id = "mail", Title = "Mail the printer", Due = Today });
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        store.SaveTask(new TaskItem { Id = "last", Title = "Sent last", Due = Today });
        Assert.True((await secondSync.SyncAsync(Cancel)).Worked);
        Assert.True((await shell.Services.SyncBusinessAsync(Cancel)).Worked);
        Assert.Equal(["Mail the printer", "Phone the bank"], shell.Services.MyWork()!.Lines.Select(l => l.Title).Order());
        Assert.NotNull(shell.Services.MyCalendar());

        // What is done on it is answered to it, whoever sent last.
        var page = await MyDay();
        page.TickCommand.Execute(Row(page, "Phone the bank"));
        await ThereAndBack();
        Assert.Empty(shell.Services.Queue.Waiting());

        // A phone signed in from the second PC, just after the first sent, opens the second's.
        using var phone2 = new StandInPhone();
        await using var services = new PhoneServices(phone2, syncHandler: server.Server.CreateHandler());
        var (handover, _) = PhoneSignIn.Open(code.Payload, code.Code, DateTimeOffset.UtcNow);
        Assert.True((await services.Account.SignInFromPcAsync(handover! with { ServerAddress = "http://localhost" }, phone2.DeviceName, Cancel)).Worked);
        Assert.True((await services.SyncBusinessAsync(Cancel)).Worked);
        Assert.False(services.WorkLocked || services.CalendarLocked);
        Assert.Contains("Sent last", services.MyWork()!.Lines.Select(l => l.Title));
    }

    [Fact] // X108
    public async Task While_google_cant_be_reached_ticked_tasks_still_go_through()
    {
        pcStore.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank", Due = Today });
        diary.NoSignal = true;
        PhoneChange Asked(PhoneChangeKind kind, string target) => new() { Id = PhoneChange.NewId(), At = DateTimeOffset.UtcNow, Kind = kind, Target = target, Name = target, Title = target, Day = Today };
        var inbox = new PhoneInbox(pcStore);
        inbox.Add([Asked(PhoneChangeKind.EntryAdd, "lunch"), Asked(PhoneChangeKind.TaskDone, "bank"), Asked(PhoneChangeKind.EntryAdd, "supper")]);
        var done = await new PhoneChangesTaker(pcStore, projects, diary, xero).ApplyAsync();
        Assert.Equal((true, true, false), (done.Tasks, done.Waiting, done.Calendar));
        Assert.True(pcStore.ListTasks().Single().Done);
        Assert.Equal(["lunch", "supper"], inbox.ToDo().Select(c => c.Target));

        diary.NoSignal = false;
        Assert.False((await new PhoneChangesTaker(pcStore, projects, diary, xero).ApplyAsync()).Waiting);
        Assert.Empty(inbox.ToDo());
    }

    [Fact]
    public async Task Ticking_off_adding_and_moving_tasks_on_the_phone_happens_on_the_pc()
    {
        var me = pcStore.GetSetting<TeamSettings>("team")!.Me!.Id;
        var stamp = new Stamp(me, DateTimeOffset.UtcNow);
        pcStore.SaveProject(new Project { Id = "site", Name = "Karoo website", Created = stamp, Changed = stamp });
        pcStore.SaveProjectTask(new ProjectTask { Id = "map", ProjectId = "site", Title = "Send the sitemap", Due = Today, Notes = "Long", Created = stamp, Changed = stamp });
        pcStore.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank", Due = Today });
        await SignIn();
        var page = await MyDay();
        Assert.True(page.CanAdd);

        // Ticked: gone from the list at once, back with Undo.
        page.TickCommand.Execute(Row(page, "Phone the bank"));
        await page.Reading;
        Assert.DoesNotContain(page.Groups.SelectMany(g => g.Rows), r => r.Title == "Phone the bank");
        Assert.Equal("Ticked off Phone the bank", shell.Note!.Text);
        await shell.Note.Act();
        Assert.Null(shell.Note);
        await page.Reading;
        Assert.NotNull(Row(page, "Phone the bank"));
        Assert.Empty(shell.Services.Queue.Waiting());

        page.TickCommand.Execute(Row(page, "Phone the bank"));
        await page.Reading;
        // The project's task moved to tomorrow with a note, meanwhile renamed on the PC.
        page.OpenCommand.Execute(Row(page, "Send the sitemap"));
        var task = Assert.IsType<TaskViewModel>(shell.Current);
        await task.Reading;
        task.MoveCommand.Execute("tomorrow");
        await task.Reading;
        Assert.Equal("Due tomorrow", task.Due);
        task.EditCommand.Execute(null);
        var edit = Assert.IsType<TaskEditViewModel>(shell.Current);
        edit.Note = "Thandi has it";
        edit.High = true;
        edit.SaveCommand.Execute(null);
        Assert.Same(task, shell.Current);
        await task.Reading;
        Assert.True(task.IsHigh);
        Assert.True(shell.Back());
        projects.ChangeTask("map", t => t with { Title = "Send Thandi the sitemap" });
        // A new one, with its day in its name.
        page.AddCommand.Execute(null);
        var add = Assert.IsType<TaskEditViewModel>(shell.Current);
        add.Name = "Order cartridges tomorrow 15:00";
        Assert.Equal("Due tomorrow at " + new TimeOnly(15, 0).ToString("t", System.Globalization.CultureInfo.CurrentCulture), add.Understood);
        add.SaveCommand.Execute(null);
        await page.Reading;
        Assert.NotNull(Row(page, "Order cartridges"));

        var done = await ThereAndBack();
        Assert.True(done is { Tasks: true, Calendar: false, Waiting: false });
        Assert.True(pcStore.ListTasks().Single(t => t.Id == "bank").Done);
        var onPc = pcStore.GetProjectTask("map")!;
        Assert.Equal(("Send Thandi the sitemap", Today.AddDays(1), TaskPriority.High, "Long\nThandi has it"), (onPc.Title, onPc.Due!.Value, onPc.Priority, onPc.Notes));
        var added = pcStore.ListTasks().Single(t => t.Title == "Order cartridges");
        Assert.Equal((Today.AddDays(1), new TimeOnly(15, 0)), (added.Due!.Value, added.DueTime!.Value));

        // Answered, so nothing waits any more, and the phone shows the PC's own copy.
        Assert.Empty(shell.Services.Queue.Waiting());
        Assert.Equal(["Order cartridges", "Send Thandi the sitemap"], shell.Services.MyWork()!.Lines.Select(l => l.Title).Order());

        // Sent again, or read from the start again, none of it is done twice.
        pcStore.ChangeTask("bank", t => t with { Done = false });
        pcSync.StartOver();
        Assert.True((await pcSync.SyncAsync(Cancel)).Worked);
        Assert.Empty(new PhoneInbox(pcStore).ToDo());
    }

    [Fact]
    public async Task What_google_takes_too_long_over_waits_and_what_breaks_is_said_so_the_rest_goes_on()
    {
        await SignIn();
        shell.ShowCalendarCommand.Execute(null);
        var calendar = Assert.IsType<CalendarViewModel>(shell.Current);
        await calendar.Reading;
        calendar.AddCommand.Execute(null);
        var add = Assert.IsType<EntryEditViewModel>(shell.Current);
        add.Name = "Coffee with Pieter";
        add.Start = TimeSpan.FromHours(14);
        add.SaveCommand.Execute(null);
        await calendar.Reading;
        var inbox = new PhoneInbox(pcStore);

        // No answer in time is no answer: it stays to do, as with no signal.
        diary.TimesOut = true;
        Assert.True((await ThereAndBack()).Waiting);
        Assert.Single(inbox.ToDo());
        Assert.Empty(inbox.Answers());

        // Anything else is that one's own problem: said on the phone, and not tried at every sync for ever.
        (diary.TimesOut, diary.Breaks) = (false, true);
        Assert.False((await ThereAndBack()).Waiting);
        Assert.Empty(inbox.ToDo());
        Assert.Contains("The diary is gone", Assert.Single(inbox.Answers()).Problem, StringComparison.Ordinal);
        Assert.Empty(shell.Services.Queue.Waiting());
    }

    [Fact]
    public async Task Calendar_changes_wait_for_google_and_what_it_refuses_is_said_on_the_phone()
    {
        pcStore.SaveEvent(new CalendarEvent { Id = "dentist", Title = "Dentist", Date = Today, Start = new TimeOnly(9, 0), End = new TimeOnly(9, 45), Notes = "Bring the card" });
        await SignIn();
        shell.ShowCalendarCommand.Execute(null);
        var calendar = Assert.IsType<CalendarViewModel>(shell.Current);
        await calendar.Reading;
        calendar.GoOn();
        var day = calendar.Picked;
        calendar.AddCommand.Execute(null);
        var add = Assert.IsType<EntryEditViewModel>(shell.Current);
        add.SaveCommand.Execute(null);
        Assert.True(add.MessageIsProblem);
        add.Name = "Coffee with Pieter";
        add.Start = TimeSpan.FromHours(14);
        Assert.Equal(TimeSpan.FromHours(15), add.End);
        add.SaveCommand.Execute(null);
        await calendar.Reading;
        Assert.Equal("Coffee with Pieter", Assert.Single(shell.Services.MyCalendar()!, e => e.Date == day).Title);

        // Google out of reach: it stays on the PC's list, and the phone goes on showing it as added.
        diary.NoSignal = true;
        Assert.True((await ThereAndBack()).Waiting);
        Assert.Single(shell.Services.Queue.Waiting());
        Assert.Single(new PhoneInbox(pcStore).ToDo());

        // Back again, Google gives it an id of its own; a change the phone made under the old id still finds it.
        var made = shell.Services.MyCalendar()!.Single(e => e.Title == "Coffee with Pieter");
        shell.Go(new EntryEditViewModel(shell, made.Date, made) { Place = "Truth Coffee" });
        ((EntryEditViewModel)shell.Current!).SaveCommand.Execute(null);
        diary.NoSignal = false;
        diary.Renames = "google-1";
        Assert.True((await ThereAndBack()) is { Calendar: true, Waiting: false });
        Assert.Equal("Truth Coffee", pcStore.GetEvent("google-1")!.Location);
        Assert.Empty(shell.Services.Queue.Waiting());
        Assert.Equal(["Coffee with Pieter", "Dentist"], shell.Services.MyCalendar()!.Select(e => e.Title).Order());

        // Refused: the phone goes back to what the PC has, and says why once.
        diary.SaysNo = "Only its organiser can move it.";
        shell.Go(new EventViewModel(shell, "dentist"));
        await ((EventViewModel)shell.Current!).Reading;
        ((EventViewModel)shell.Current!).EditCommand.Execute(null);
        var edit = Assert.IsType<EntryEditViewModel>(shell.Current);
        edit.Start = TimeSpan.FromHours(11);
        Assert.Equal(new TimeSpan(11, 45, 0), edit.End);
        edit.SaveCommand.Execute(null);
        Assert.Equal(new TimeOnly(11, 0), shell.Services.MyCalendar()!.Single(e => e.Id == "dentist").Start);
        await ThereAndBack();
        Assert.Equal(new TimeOnly(9, 0), shell.Services.MyCalendar()!.Single(e => e.Id == "dentist").Start);
        shell.SayNotDone();
        Assert.Contains("Only its organiser can move it.", shell.Note!.Text, StringComparison.Ordinal);
        // Another note may take its place, so it is said again after each sync until OK is tapped.
        shell.Tell("Sent.");
        shell.SayNotDone();
        Assert.Contains("Only its organiser can move it.", shell.Note!.Text, StringComparison.Ordinal);
        await shell.Note.ActCommand.ExecuteAsync(null);
        Assert.Null(shell.Note);
        Assert.Empty(shell.Services.NotDone);
        shell.SayNotDone();
        Assert.Null(shell.Note);

        // Deleted, after asking.
        var entry = Assert.IsType<EventViewModel>(shell.Current);
        await entry.Reading;
        await entry.ShownAsync();
        entry.DeleteCommand.Execute(null);
        Assert.True(entry.AskingToDelete);
        entry.ConfirmDeleteCommand.Execute(null);
        await ThereAndBack();
        Assert.Null(pcStore.GetEvent("dentist"));
    }

    [Fact]
    public async Task What_was_just_done_goes_when_ignis_is_put_away_but_not_before_its_undo_has_passed()
    {
        pcStore.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank", Due = Today });
        await SignIn();
        var page = await MyDay();
        page.TickCommand.Execute(Row(page, "Phone the bank"));
        // A sync for some other reason leaves it be while it can still be undone.
        Assert.Equal(0, (await shell.Services.SyncBusinessAsync(Cancel)).Sent);
        shell.WentAway(DateTimeOffset.Now);
        await shell.Sending;
        Assert.Null(shell.Note);
        Assert.True((await pcSync.SyncAsync(quick: true, Cancel)).Worked);
        Assert.Equal("bank", Assert.Single(new PhoneInbox(pcStore).ToDo()).Target);

        // Signed out, nothing of it stays on the phone.
        shell.Services.ForgetBusiness();
        Assert.Empty(shell.Services.Queue.Waiting());
    }

    [Fact] // B5
    public async Task An_entry_added_for_a_day_the_phone_doesnt_hold_says_it_is_on_the_pc()
    {
        await SignIn();
        shell.ShowCalendarCommand.Execute(null);
        var calendar = Assert.IsType<CalendarViewModel>(shell.Current);
        await calendar.Reading;

        // Four months on: the PC keeps it, but the phone's copy only reaches two months ahead.
        calendar.AddCommand.Execute(null);
        var add = Assert.IsType<EntryEditViewModel>(shell.Current);
        add.Name = "Dentist";
        add.Day = new DateTimeOffset(Today.AddDays(120).ToDateTime(TimeOnly.MinValue));
        add.SaveCommand.Execute(null);
        Assert.StartsWith("Added to your calendar. It's on your PC, not here: only ", shell.Note!.Text, StringComparison.Ordinal);
        Assert.EndsWith(" comes over to the phone.", shell.Note.Text, StringComparison.Ordinal);
        Assert.Equal("Undo", shell.Note.ActionText);
        await ThereAndBack();
        Assert.Equal(Today.AddDays(120), Assert.Single(pcStore.ListEvents(Today.AddDays(100), Today.AddDays(140))).Date);
        Assert.DoesNotContain(shell.Services.MyCalendar()!, e => e.Title == "Dentist");

        // One for a day it holds says only that it was added.
        await calendar.Reading;
        calendar.AddCommand.Execute(null);
        var near = Assert.IsType<EntryEditViewModel>(shell.Current);
        near.Name = "Coffee with Pieter";
        near.SaveCommand.Execute(null);
        Assert.Equal("Added to your calendar.", shell.Note!.Text);
    }

    [Fact] // B12
    public async Task An_entry_open_on_the_phone_is_still_found_once_google_gave_it_another_id()
    {
        await SignIn();
        shell.ShowCalendarCommand.Execute(null);
        var calendar = Assert.IsType<CalendarViewModel>(shell.Current);
        await calendar.Reading;
        calendar.AddCommand.Execute(null);
        var add = Assert.IsType<EntryEditViewModel>(shell.Current);
        add.Name = "Coffee with Pieter";
        add.Start = TimeSpan.FromHours(14);
        add.SaveCommand.Execute(null);
        await calendar.Reading;

        // Opened straight away, under the id the phone gave it.
        var mine = shell.Services.MyCalendar()!.Single(e => e.Title == "Coffee with Pieter").Id;
        var page = new EventViewModel(shell, mine);
        shell.Go(page);
        await page.Reading;
        Assert.Equal("Coffee with Pieter", page.Name);

        diary.Renames = "google-1";
        Assert.True((await ThereAndBack()) is { Calendar: true, Waiting: false });
        Assert.DoesNotContain(shell.Services.MyCalendar()!, e => e.Id == mine);

        // The same screen, and a reminder or widget made before the answer, still find it.
        await page.ShownAsync();
        Assert.False(page.MessageIsProblem);
        Assert.Equal(("google-1", "Coffee with Pieter"), (page.Entry!.Id, page.Name));
        shell.Open(PhonePlaces.Entry(mine));
        var opened = Assert.IsType<EventViewModel>(shell.Current);
        await opened.Reading;
        Assert.Equal("google-1", opened.Entry!.Id);
        Assert.Equal("google-1", shell.Services.EntryNow(mine));
        Assert.Equal("dentist", shell.Services.EntryNow("dentist"));
    }

    [Fact] // B9
    public async Task Move_to_next_week_is_the_coming_monday_wherever_the_week_starts()
    {
        pcStore.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank", Due = Today });
        await SignIn();
        var page = await MyDay();
        page.OpenCommand.Execute(Row(page, "Phone the bank"));
        var task = Assert.IsType<TaskViewModel>(shell.Current);
        await task.Reading;
        var was = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // Weeks start on a Sunday in the US, and in South Africa as Android has it.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("en-US");
            task.MoveCommand.Execute("week");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = was;
        }
        var moved = Assert.Single(shell.Services.Queue.Waiting()).Day!.Value;
        Assert.Equal(DayOfWeek.Monday, moved.DayOfWeek);
        Assert.InRange(moved.DayNumber - Today.DayNumber, 1, 7);
    }

    [Fact] // B6
    public async Task The_last_day_of_an_entry_over_several_days_is_not_the_next_appointment_nor_reminded_of()
    {
        // A conference from yesterday morning to tomorrow afternoon, a part for each day as Google's are kept.
        var (from, to) = (Today.AddDays(-1).ToDateTime(new TimeOnly(9, 0)), Today.AddDays(1).ToDateTime(new TimeOnly(17, 0)));
        pcStore.SaveEvent(new CalendarEvent { Id = "c1", Title = "Conference", Date = Today.AddDays(-1), Start = new TimeOnly(9, 0), End = new TimeOnly(23, 59), Span = new EventSpan(from, to, false, Today.AddDays(-1), new TimeOnly(9, 0)) });
        pcStore.SaveEvent(new CalendarEvent { Id = "c2", Title = "Conference", Date = Today, Span = new EventSpan(from, to, false, Today, null) });
        pcStore.SaveEvent(new CalendarEvent { Id = "c3", Title = "Conference", Date = Today.AddDays(1), Start = TimeOnly.MinValue, End = new TimeOnly(17, 0), Span = new EventSpan(from, to, false, Today.AddDays(1), TimeOnly.MinValue) });
        await SignIn();

        Assert.True(shell.Services.MyCalendar()!.Single(e => e.Id == "c3").Continues);
        Assert.Equal("Nothing in the week ahead", PhoneWidgets.Next(shell.Services).What);
        var midnight = Today.AddDays(1).ToDateTime(TimeOnly.MinValue);
        Assert.Empty(PhoneReminders.Between(new PhoneReminderSettings { MinutesBefore = 10, Morning = null }, shell.Services.MyCalendar()!, [],
            midnight.AddHours(-1), midnight.AddHours(1), System.Globalization.CultureInfo.InvariantCulture));
    }
}

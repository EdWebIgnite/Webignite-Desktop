using System.Globalization;
using System.Security.Cryptography;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Phone.ViewModels;
using Webignite.Services;

namespace Webignite.Phone.Tests;

/// <summary>What reaches the person, and Ignis, from outside its screens: reminders, the home screen's widgets, sharing, and mail links.</summary>
public sealed class PhoneOutsideTests : IAsyncDisposable
{
    private readonly StandInPhone phone = new();
    private readonly Clock clock = new();
    private readonly PhoneShell shell;
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private static readonly DateOnly Monday = new(2027, 1, 4);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 4, 7, 30, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    public PhoneOutsideTests() => shell = new PhoneShell(new PhoneServices(phone, clock) { FetchReleases = _ => Task.FromResult("[]") }) { Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel) };

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        phone.Dispose();
    }

    private void Fill()
    {
        var key = RandomNumberGenerator.GetBytes(PersonalLock.KeyBytes);
        phone.Secrets.Write("webignite-personal-key", Convert.ToBase64String(key));
        phone.Secrets.Write("webignite-sync-refresh", "refresh");
        phone.Secrets.Write("webignite-workspace-key", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        var store = shell.Services.Store;
        store.SetSetting("account", new { ServerAddress = "http://localhost", Email = "eddie@webignite.co.za" });
        store.SetSetting("sync", new SyncState { WorkspaceId = "w", Me = "me", LastSynced = clock.Now });
        store.SetSetting(SyncService.MyWorkName, new Dictionary<string, MyWorkCopy>
        {
            ["me"] = MyWorkCopies.Lock(new MyWorkCopy("me",
            [
                new() { Id = "bank", Title = "Phone the bank", Due = Monday, DueTime = new TimeOnly(14, 0), Todo = true },
                new() { Id = "map", Title = "Send the sitemap", Due = Monday },
                new() { Id = "late", Title = "Renew the domain", Due = Monday.AddDays(-3) },
                new() { Id = "idea", Title = "Ideas" },
            ]), key),
        });
        store.SetSetting(SyncService.MyCalendarName, new Dictionary<string, MyCalendarCopy>
        {
            ["me"] = MyCalendarCopies.Make("me",
            [
                new CalendarEvent { Id = "kendal", Title = "Kendal Coffee", Date = Monday, Start = new TimeOnly(9, 0), End = new TimeOnly(10, 0), JoinLink = "https://meet.example.com/k" },
                new CalendarEvent { Id = "leave", Title = "Hannah on leave", Date = Monday },
            ], Monday, key),
        });
        store.SaveMailAccount(new MailAccount { Id = "info", DisplayName = "Webignite", Address = "info@webignite.co.za", ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1 });
        store.SaveMailFolder(new MailFolder { AccountId = "info", Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        store.SaveMailSummaries([.. Enumerable.Range(1, 9).Select(n => new MailSummary
        {
            AccountId = "info", Folder = "INBOX", Uid = (uint)n, Date = clock.Now.AddHours(-n), Seen = n == 1, From = new MailPerson("Thandi " + n, "t@example.com"), Subject = "Mail " + n,
        })]);
        shell.Start();
    }

    [Fact]
    public async Task Each_reminder_is_said_once_and_android_is_asked_to_wake_for_the_next()
    {
        Fill();
        PhoneReminders.Plan(shell.Services);
        // What's due today comes first, at eight.
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 8, 0, 0, TimeSpan.Zero), phone.Reminds);
        Assert.Empty(PhoneReminders.Due(shell.Services));
        clock.Now = clock.Now.AddMinutes(30);
        var morning = Assert.Single(PhoneReminders.Due(shell.Services));
        Assert.Equal(("2 tasks due today", "Phone the bank, Send the sitemap. 1 overdue."), (morning.Title, morning.Text));
        Assert.Empty(PhoneReminders.Due(shell.Services));

        PhoneReminders.Plan(shell.Services);
        Assert.Equal(new TimeSpan(8, 50, 0), phone.Reminds!.Value.TimeOfDay);
        clock.Now = clock.Now.AddMinutes(51);
        var meeting = Assert.Single(PhoneReminders.Due(shell.Services));
        Assert.Equal(("Kendal Coffee", "https://meet.example.com/k", "entry:kendal"), (meeting.Title, meeting.Join, meeting.Opens));
        // The phone was off over the bank's: hours later it isn't said any more.
        clock.Now = new DateTimeOffset(2027, 1, 4, 18, 0, 0, TimeSpan.Zero);
        Assert.Empty(PhoneReminders.Due(shell.Services));

        // Ticked off on the phone, a task reminds no more, before the PC has heard.
        clock.Now = new DateTimeOffset(2027, 1, 4, 13, 0, 0, TimeSpan.Zero);
        PhoneReminders.Plan(shell.Services);
        Assert.Equal(new TimeSpan(13, 50, 0), phone.Reminds!.Value.TimeOfDay);
        shell.Change(TaskViewModel.Done(shell.Services.MyWork()!.Lines.Single(l => l.Id == "bank"), clock.Now), "Ticked off");
        await shell.Planning;
        Assert.Null(phone.Reminds);
    }

    [Fact]
    public void Reminders_can_be_earlier_or_off()
    {
        MyCalendarEntry[] entries = [new() { Id = "e", Title = "Dentist", Date = Monday, Start = new TimeOnly(9, 0) }];
        var (from, to) = (Monday.ToDateTime(TimeOnly.MinValue), Monday.ToDateTime(TimeOnly.MaxValue));
        Assert.Equal(8, Assert.Single(PhoneReminders.Between(new() { MinutesBefore = 60 }, entries, [], from, to, Culture)).When.Hour);
        Assert.Empty(PhoneReminders.Between(new() { MinutesBefore = null }, entries, [], from, to, Culture));
        MyWorkLine[] lines = [new() { Id = "a", Title = "A", Due = Monday }];
        Assert.Empty(PhoneReminders.Between(new() { Morning = null }, [], lines, from, to, Culture));
    }

    [Fact]
    public void The_widgets_show_today_the_unread_mail_and_what_is_next()
    {
        var before = PhoneWidgets.Today(shell.Services);
        Assert.Empty(before.Lines);
        Assert.Contains("Sign in from the PC", before.Empty, StringComparison.Ordinal);

        Fill();
        var today = PhoneWidgets.Today(shell.Services);
        Assert.Equal(["Hannah on leave", "Kendal Coffee", "Renew the domain", "Phone the bank", "Send the sitemap"], today.Lines.Select(l => l.Text));
        Assert.True(today.Lines[2].IsLate);
        Assert.Equal("entry:kendal", today.Lines[1].Opens);
        var mail = PhoneWidgets.Mail(shell.Services);
        Assert.Equal("8 unread", mail.Heading);
        Assert.Equal((PhoneWidgets.MostLines - 1, "and 3 more"), (mail.Lines.Count, mail.More));
        Assert.Equal(new MailTarget("info", "INBOX", 2), mail.Lines[0].Mail);
        Assert.Equal(("Kendal Coffee", "https://meet.example.com/k"), (PhoneWidgets.Next(shell.Services).What, PhoneWidgets.Next(shell.Services).Join));

        // Over by eleven, the meeting is off both.
        clock.Now = clock.Now.AddHours(4);
        Assert.DoesNotContain(PhoneWidgets.Today(shell.Services).Lines, l => l.Text == "Kendal Coffee");
        Assert.Equal("Nothing in the week ahead", PhoneWidgets.Next(shell.Services).What);
        shell.WentAway(clock.Now);
        Assert.Equal(1, phone.WidgetsDrawn);
    }

    [Fact]
    public async Task A_place_a_share_and_a_mail_link_open_the_right_screen()
    {
        Fill();
        shell.Open(PhonePlaces.Task("map"));
        var task = Assert.IsType<TaskViewModel>(shell.Current);
        await task.Reading;
        Assert.Equal("Send the sitemap", task.Name);
        Assert.True(shell.Back());
        Assert.IsType<MyDayViewModel>(shell.Current);
        shell.Open(PhonePlaces.NewEntry);
        Assert.IsType<EntryEditViewModel>(shell.Current);
        shell.Open(PhonePlaces.Write);
        Assert.IsType<ComposeViewModel>(shell.Current);
        // A quote still waits for the fingerprint.
        shell.LockNow();
        shell.Open(PhonePlaces.NewQuote);
        Assert.True(shell.IsLocked);
        shell.Open("something else");
        Assert.True(shell.OnMail);

        shell.Take(new SharedToIgnis("New hours", "Open until 18:00", [new PickedFile("menu.pdf", [1, 2, 3])]));
        var share = Assert.IsType<ShareViewModel>(shell.Current);
        Assert.True(share is { CanMail: true, CanKeep: true, Name: "New hours", Detail: "Open until 18:00" });
        share.MailCommand.Execute(null);
        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        Assert.Equal("New hours", mail.Subject);
        Assert.StartsWith("Open until 18:00", mail.Body, StringComparison.Ordinal);
        Assert.Equal("menu.pdf", Assert.Single(mail.Files).Name);

        shell.WriteFrom("mailto:thandi%40karoo.example?subject=Menu%20%26%20hours&body=Hi%20there");
        var written = Assert.IsType<ComposeViewModel>(shell.Current);
        Assert.Contains("thandi@karoo.example", written.To, StringComparison.Ordinal);
        Assert.Equal("Menu & hours", written.Subject);
        Assert.StartsWith("Hi there", written.Body, StringComparison.Ordinal);

        // Who it goes to can also stand after the question mark, and so can who gets a blind copy.
        shell.WriteFrom("mailto:?to=thandi@karoo.example&bcc=books@karoo.example&subject=Hours");
        written = Assert.IsType<ComposeViewModel>(shell.Current);
        Assert.Contains("thandi@karoo.example", written.To, StringComparison.Ordinal);
        Assert.Contains("books@karoo.example", written.Bcc, StringComparison.Ordinal);
        Assert.True(written.ShowsCc);
    }
}

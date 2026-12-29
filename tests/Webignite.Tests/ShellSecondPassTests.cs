using System.Security.Cryptography;
using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Chat;
using Webignite.Core.Clients;
using Webignite.Core.Finance;
using Webignite.Core.Layout;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Core.Projects;
using Webignite.Core.Sync;
using Webignite.Core.Tasks;
using Webignite.Core.Xero;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The shell, the assistants' tools and the phone's rules: the second pass of docs/bug-review.md.</summary>
public sealed class ShellSecondPassTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);

    private readonly string folder = Directory.CreateTempSubdirectory("webignite-").FullName;
    private readonly LocalStore store;

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = T0;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private readonly Clock clock = new();

    public ShellSecondPassTests() => store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    [Fact] // X47
    public void Closing_again_goes_through_only_for_what_was_just_said()
    {
        var closing = new ClosingAgain();
        Assert.True(closing.Leaves(null, T0));
        Assert.False(closing.Leaves("The client isn't saved.", T0));
        Assert.True(closing.Leaves("The client isn't saved.", T0.AddSeconds(5)));
        // Hours later, or with something else open, it is said again.
        Assert.False(closing.Leaves("The client isn't saved.", T0.AddHours(3)));
        Assert.False(closing.Leaves("The picture isn't saved.", T0.AddHours(3).AddMinutes(2)));
        // A message that keeps changing can't hold Ignis open.
        var changing = new ClosingAgain();
        Assert.False(changing.Leaves("1 mail", T0));
        Assert.False(changing.Leaves("2 mails", T0.AddSeconds(5)));
        Assert.True(changing.Leaves("3 mails", T0.AddSeconds(10)));
    }

    [Fact] // X65
    public void A_window_wider_than_the_screen_is_made_to_fit_and_others_stay_as_they_were()
    {
        var laptop = (X: 0, Y: 0, Width: 1536, Height: 816);
        Assert.Equal((100, 50, 1200d, 700d), WindowFitting.Into(100, 50, 1200, 700, laptop, 1, 800, 500));
        Assert.Equal((0, 0, 1536d, 816d), WindowFitting.Into(100, 50, 2400, 1300, laptop, 1, 800, 500));
        Assert.Equal((0, 50, 1024d, 500d), WindowFitting.Into(100, 50, 1200, 500, laptop, 1.5, 800, 500));
    }

    [Fact] // X50
    public void A_payment_both_pcs_took_over_from_xero_counts_once()
    {
        StoredDocument Invoice(params OwnPayment[] paid) => new()
        {
            Id = "i1", Document = Samples.Completed(Samples.NewInvoice()), Own = new OwnIssue { Number = "INV-0107", Issued = T0, Payments = paid },
        };
        var deposit = new OwnPayment(new DateOnly(2026, 12, 1), 500m, "Deposit", T0.AddDays(-6));
        var here = Invoice(deposit, new OwnPayment(new DateOnly(2026, 12, 7), 1000m, XeroSwitch.PaidInXero, T0));
        var there = Invoice(new OwnPayment(new DateOnly(2026, 12, 8), 1000m, XeroSwitch.PaidInXero, T0.AddHours(20)));
        Assert.Equal(1500m, SharedMerge.Document(here, there).Own!.Payments.Sum(p => p.Amount));
        Assert.Equal(1500m, SharedMerge.Document(there, here).Own!.Payments.Sum(p => p.Amount));
        // Two ordinary payments of the same amount both count.
        var later = Invoice(deposit, deposit with { Date = new DateOnly(2026, 12, 5), Recorded = T0.AddDays(-2) });
        Assert.Equal(1000m, SharedMerge.Document(Invoice(deposit), later).Own!.Payments.Sum(p => p.Amount));
    }

    [Fact] // X69
    public void Moving_past_an_entry_that_is_off_the_menu_steps_over_it()
    {
        string[] pages = ["Overview", "Mail", "#billing", "Quotes", "Credits", "Invoices", "#notes", "Notes", "#planning", "Todo", "#end", "Settings"];
        bool Hidden(string key) => key is "Credits" or "Notes";
        var layout = Sidebar.Move(new SidebarLayout(), pages, "Invoices", -1, Hidden);
        Assert.Equal(["Invoices", "Quotes"], Sidebar.Resolve(layout, pages).Where(k => k is "Quotes" or "Invoices"));
        // A group with nothing showing is stepped over too.
        var group = Sidebar.Move(new SidebarLayout(), pages, "#planning", -1, Hidden);
        Assert.Equal(["#planning", "#billing"], Sidebar.Resolve(group, pages).Where(k => k is "#planning" or "#billing"));
        Assert.Equal(pages.Order(), Sidebar.Resolve(group, pages).Order());
    }

    [Fact] // X78
    public void One_of_several_late_things_done_doesnt_have_the_rest_told_again()
    {
        static SweepAlert Late(string ids) => new("tasks:" + ids, default, "Late", "Late", Urgent: false);
        var told = Sweeps.Remember([Late("a,b,c")], [], [Late("a,b,c")]);
        Assert.Empty(Sweeps.ToTell([Late("a,c")], told, sweeping: true, quiet: false));
        told = Sweeps.Remember([Late("a,c")], told, []);
        Assert.Empty(Sweeps.ToTell([Late("c")], told, sweeping: true, quiet: false));
        // A new one is told, and so is one that was put right and is late again.
        Assert.Single(Sweeps.ToTell([Late("a,c,d")], told, sweeping: true, quiet: false));
        told = Sweeps.Remember([Late("c")], told, []);
        Assert.Single(Sweeps.ToTell([Late("a,c")], told, sweeping: true, quiet: false));
    }

    [Fact] // X53
    public void The_diaries_are_read_to_the_end_of_the_calls_week_whatever_today_is()
    {
        for (var day = new DateOnly(2026, 12, 7); day < new DateOnly(2026, 12, 14); day = day.AddDays(1))
        {
            var call = day.AddDays(((int)DayOfWeek.Monday - (int)day.DayOfWeek + 7) % 7 is var ahead && ahead == 0 ? 7 : ahead);
            Assert.True(call.AddDays(6) <= day.AddDays(Webignite.Core.Overview.BriefFacts.DaysAhead), day.DayOfWeek.ToString());
        }
    }

    [Fact] // X52
    public void A_pack_made_again_knows_what_it_no_longer_wants_and_what_isnt_its_own()
    {
        PackItem[] items = [new("Receipts", "a.pdf", "/r/a"), new("Bills", "b.pdf", "/r/b")];
        Assert.Equal(["Receipts/moved.pdf"], MonthEnd.NoLongerWanted(items, ["receipts/A.pdf", "Receipts/moved.pdf", "../outside.pdf", "/etc/passwd"]));
        Assert.Equal(["Receipts/mine.pdf"], MonthEnd.NotTheirs(items, ["Receipts\\a.pdf", "Receipts/mine.pdf", "Spends.csv", "Bills/b.pdf"]));
    }

    [Fact] // X83
    public void A_run_that_failed_is_tried_again_half_an_hour_on_three_times_in_all()
    {
        var tries = new RunTries();
        Assert.True(tries.MayRun(T0));
        Assert.True(tries.Failed(T0));
        Assert.False(tries.MayRun(T0.AddMinutes(1)));
        Assert.True(tries.MayRun(T0.AddMinutes(30)));
        Assert.True(tries.Failed(T0.AddMinutes(30)));
        Assert.False(tries.Failed(T0.AddMinutes(60)), "the third is the last until next time");
        Assert.True(tries.MayRun(T0.AddMinutes(61)));
    }

    [Fact] // X83
    public void Overdue_amounts_in_different_currencies_arent_added_together()
    {
        var result = new FridayResult
        {
            At = T0, MoneyChecked = true,
            Overdue = [new OverdueInvoice("1", null, "Webignite", "Karoo", "INV-1", 1000m, "ZAR", 3), new OverdueInvoice("2", null, "Webignite", "Kendal", "INV-2", 200m, "USD", 3)],
        };
        var said = FridayLines.MoneyIn(result);
        Assert.Contains(Money.Show(1000m, "ZAR"), said, StringComparison.Ordinal);
        Assert.Contains(Money.Show(200m, "USD"), said, StringComparison.Ordinal);
    }

    [Fact] // X79
    public void What_an_assistant_does_with_a_to_do_or_an_import_is_in_the_list_by_name()
    {
        var tasks = new AssistantTasks(store, clock);
        var added = tasks.Add("Phone the bank", TaskSource.ChatGpt, notes: "About the card");
        tasks.Update(added.Id, done: true, who: "Claude");
        tasks.Update(added.Id, done: false, who: "Claude");
        tasks.Update(added.Id, notes: "About the new card", who: "Claude");
        tasks.Update(added.Id, who: "Claude"); // nothing changed, so nothing to say
        new AssistantDocuments(store, clock).PrepareImport("Type,Number,Customer,Date,Description,Quantity,Price\nInvoice,INV-1,Karoo,2026-01-05,Website,1,100\n", "invoice", DocumentSource.Claude);
        var lines = AssistantLog.List(store).Select(e => (e.Who, e.What)).ToList();
        Assert.Contains(("ChatGPT", "Added the to-do Phone the bank"), lines);
        Assert.Contains(("Claude", "Ticked off the to-do Phone the bank"), lines);
        Assert.Contains(("Claude", "Opened the to-do again: Phone the bank"), lines);
        Assert.Single(lines, l => l.What == "Changed the notes on Phone the bank");
        Assert.DoesNotContain(lines, l => l.What.StartsWith("Changed the to-do", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.What.Contains("1 old quote or invoice ready for you to bring in", StringComparison.Ordinal));
    }

    [Fact] // X79
    public void A_change_made_by_id_is_listed_by_name()
    {
        var project = new Project { Id = ProjectRules.NewId(), Name = "Bosveld website" };
        store.SaveProject(project);
        var note = new CalendarEvent { Id = CalendarEvent.NewId(), Title = "Site visit", Date = new DateOnly(2026, 12, 9) };
        store.SaveEvent(note);
        AssistantLog.Add(store, T0, "Claude", "projects", project.Id, $"Added the section Launch to {project.Id}");
        AssistantLog.Add(store, T0, "Claude", "calendar", note.Id, $"Changed the event {note.Id}");
        var unknown = ProjectRules.NewId();
        AssistantLog.Add(store, T0, "Claude", "projects", unknown, $"Changed the task {unknown}");
        Assert.Equal(["Added the section Launch to Bosveld website", "Changed the event Site visit", $"Changed the task {unknown}"],
            AssistantLog.List(store).Select(e => e.What).Order(StringComparer.Ordinal));
    }

    [Fact] // X81
    public void An_appointment_moved_late_keeps_its_length_past_midnight()
    {
        var business = new AssistantBusiness(store, clock);
        var call = business.AddEvent("Launch", "2026-12-09", start: "14:00", end: "16:00");
        business.UpdateEvent(call.Id, start: "23:00");
        var parts = store.ListEvents(new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 12)).OrderBy(e => e.Date).ToList();
        Assert.Equal(2, parts.Count);
        Assert.Equal((new DateOnly(2026, 12, 9), new TimeOnly(23, 0)), (parts[0].Date, parts[0].Start));
        Assert.Equal((new DateOnly(2026, 12, 10), new TimeOnly(1, 0)), (parts[1].Date, parts[1].End));
        // An end that is given and comes first is still turned down.
        Assert.Throws<ArgumentException>(() => business.UpdateEvent(business.AddEvent("Lunch", "2026-12-11", start: "12:00").Id, start: "13:00", end: "11:00"));
    }

    [Fact] // X49
    public void A_damaged_data_file_offers_the_way_out_with_a_backup()
    {
        var root = Directory.CreateDirectory(Path.Combine(folder, "root")).FullName;
        var file = Path.Combine(root, "webignite.db");
        File.WriteAllText(file, new string('x', 8192));
        var problem = Assert.Throws<DataLockedException>(() => LocalStore.OpenChecked(root, RandomNumberGenerator.GetBytes(32)));
        Assert.Contains("damaged", problem.Message, StringComparison.Ordinal);
        // And it's let go of, so the backup can be put in its place. Windows refuses this when it isn't.
        if (OperatingSystem.IsLinux())
            Assert.DoesNotContain(file, new DirectoryInfo("/proc/self/fd").GetFiles().Select(f => f.LinkTarget));
        File.Delete(file);
    }

    [Fact] // X57
    public void What_was_done_to_a_mailbox_on_the_phone_stands()
    {
        MailboxFromPc FromPc(string address) => new() { DisplayName = "Eddie", Address = address, ImapHost = "mail", SmtpHost = "mail", Signature = "From the PC", Password = "pw" };
        var kept = new MailAccount { Id = "1", DisplayName = "Eddie", Address = "info@webignite.co.za", ImapHost = "mail", SmtpHost = "mail", SmtpPort = 465, Signature = "From the phone" };
        var plan = MyMailboxes.Plan([kept], _ => "pw", [FromPc("info@webignite.co.za"), FromPc("eddie@webignite.co.za")], ["eddie@webignite.co.za"],
            takenOff: ["Eddie@webignite.co.za"], ownSignature: ["info@webignite.co.za"]);
        Assert.True(plan.None);
        Assert.Equal("From the PC", MyMailboxes.Plan([kept], _ => "pw", [FromPc("info@webignite.co.za")], []).Change.Single().Account.Signature);
    }

    [Fact] // X84
    public void A_second_notification_keeps_what_the_first_told_about_until_it_is_read()
    {
        ArrivedMail Mail(uint uid) => new("a", "eddie@webignite.co.za", "INBOX", uid, "Leah", "Mail " + uid);
        Assert.Equal([3u, 2u], PhoneNewMail.With([Mail(3)], [Mail(3), Mail(2), Mail(1)], m => m.Uid != 1).Select(m => m.Uid));
    }

    [Fact] // X85
    public void A_mail_link_is_read_into_the_mail_it_starts()
    {
        var mail = MailLink.Start(new Uri("mailto:leah@greenway.example?subject=Site%20visit%20%26%20quote&body=Hi%20Leah%0D%0AAbout%20Friday&cc=accounts@greenway.example,sam@greenway.example"), "a")!;
        Assert.Equal(["leah@greenway.example"], mail.To.Select(p => p.Address));
        Assert.Equal(["accounts@greenway.example", "sam@greenway.example"], mail.Cc.Select(p => p.Address));
        Assert.Equal(("Site visit & quote", "Hi Leah\nAbout Friday"), (mail.Subject, mail.Body));
        Assert.Equal("Newsletter", MailLink.Start(new Uri("mailto:?subject=Newsletter"), "a")!.Subject);
        Assert.Null(MailLink.Start(new Uri("https://greenway.example"), "a"));
        Assert.Null(MailLink.Start(new Uri("mailto:"), "a"));
    }

    [Fact] // X77
    public void Two_pcs_whose_clocks_differ_still_agree_on_who_is_online()
    {
        store.SetSetting("team", new TeamSettings { Me = new Teammate { Id = "me", Name = "Eddie" } });
        // This PC is ten minutes behind the server; the partner's status is in the server's time.
        var ahead = TimeSpan.FromMinutes(10);
        var chat = new ChatService(store, clock) { ServerAhead = () => ahead, LastActive = () => clock.Now };
        Assert.Equal(T0 + ahead, chat.Mine()!.LastSeen);
    }
}

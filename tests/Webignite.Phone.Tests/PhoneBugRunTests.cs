using System.Globalization;
using Webignite.Core.Clients;
using Webignite.Core.Mail;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Tests;

/// <summary>Clients, tasks and the screens over them, from the bug run on a real phone: no sync server is needed for these.</summary>
public sealed class PhoneBugRunTests : IAsyncDisposable
{
    private readonly StandInPhone phone = new();
    private readonly PhoneShell shell;

    public PhoneBugRunTests()
    {
        shell = new PhoneShell(new PhoneServices(phone) { FetchReleases = _ => Task.FromResult("[]") }) { Wait = (_, cancel) => Task.Delay(Timeout.Infinite, cancel) };
        shell.Start();
    }

    public async ValueTask DisposeAsync()
    {
        await shell.DisposeAsync();
        phone.Dispose();
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private MailAccount Mailbox(string address, bool invoices = false) => shell.Services.Store.SaveMailAccount(new MailAccount
    {
        Id = Guid.NewGuid().ToString("N"), DisplayName = "Webignite", Address = address, ImapHost = "127.0.0.1", ImapPort = 1, SmtpHost = "127.0.0.1", SmtpPort = 1,
        SendsInvoices = invoices,
    });

    [Theory] // B7
    [InlineData("+27 (0)82 555 1234", "tel:+27825551234")]
    [InlineData("011 555 1234 x12", "tel:0115551234")]
    [InlineData("011 555 1234 / 082 555 1234", "tel:0115551234")]
    public void Call_rings_the_number_as_it_is_dialled(string written, string rung)
    {
        shell.Call(written);
        Assert.Equal(rung, Assert.Single(phone.Links).OriginalString);
    }

    [Fact] // B8
    public async Task Mail_to_a_client_with_two_addresses_goes_to_both_from_the_everyday_mailbox()
    {
        Mailbox("accounts@webignite.example", invoices: true);
        var everyday = Mailbox("eddie@webignite.example");
        shell.Services.Store.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters", ContactPerson = "Thandi Mokoena", Email = "accounts@karoo.example; thandi@karoo.example" });
        var page = new ClientViewModel(shell, "karoo");
        shell.Go(page);
        await page.Reading;

        page.MailCommand.Execute(null);

        var mail = Assert.IsType<ComposeViewModel>(shell.Current);
        var (people, bad) = Recipients.Parse(mail.To);
        Assert.Empty(bad);
        Assert.Equal(["accounts@karoo.example", "thandi@karoo.example"], people.Select(p => p.Address));
        Assert.Equal(everyday.Address, mail.From.Address);
    }

    [Fact] // B8
    public async Task Mail_to_a_client_with_one_address_carries_who_to_speak_to()
    {
        Mailbox("eddie@webignite.example");
        shell.Services.Store.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters", ContactPerson = "Thandi Mokoena", Email = "thandi@karoo.example" });
        var page = new ClientViewModel(shell, "karoo");
        shell.Go(page);
        await page.Reading;
        page.MailCommand.Execute(null);
        var to = Assert.Single(Recipients.Parse(Assert.IsType<ComposeViewModel>(shell.Current).To).People);
        Assert.Equal(("Thandi Mokoena", "thandi@karoo.example"), (to.Name, to.Address));
    }

    [Fact] // X102
    public void A_half_typed_task_or_entry_asks_before_it_goes()
    {
        var depth = shell.Depth;
        foreach (var page in new TypedPage[] { new TaskEditViewModel(shell), new EntryEditViewModel(shell, DateOnly.FromDateTime(shell.Services.Now.DateTime)) })
        {
            // Nothing typed: Back goes at once.
            shell.Go(page);
            Assert.True(shell.Back());
            Assert.Equal(depth, shell.Depth);
        }

        var task = new TaskEditViewModel(shell) { Name = "Phone the bank" };
        shell.Go(task);
        Assert.True(shell.Back());
        Assert.True(task.AskingToLeave);
        Assert.Same(task, shell.Current);
        task.StayCommand.Execute(null);
        Assert.False(task.AskingToLeave);

        // A widget tapped: it goes, and the note opens it again as it was.
        shell.Home();
        Assert.NotSame(task, shell.Current);
        Assert.Equal(("Your new task isn't saved yet.", "Open it"), (shell.Note!.Text, shell.Note.ActionText));
        shell.Note.Act();
        Assert.Same(task, shell.Current);
        Assert.Equal("Phone the bank", task.Name);

        // Back twice leaves it, and nothing is said.
        shell.Back();
        shell.Back();
        Assert.Equal(depth, shell.Depth);

        // Saved: no question.
        var entry = new EntryEditViewModel(shell, DateOnly.FromDateTime(shell.Services.Now.DateTime)) { Name = "Coffee with Pieter" };
        shell.Go(entry);
        entry.SaveCommand.Execute(null);
        Assert.Equal(depth, shell.Depth);
        Assert.Single(shell.Services.Queue.Waiting());
    }

    [Fact] // X105
    public void Write_from_all_inboxes_is_from_the_everyday_mailbox()
    {
        Mailbox("accounts@webignite.example", invoices: true);
        var everyday = Mailbox("eddie@webignite.example");
        shell.ShowAllInboxes();
        var list = Assert.IsType<MailListViewModel>(shell.Current);
        Assert.True(list.IsAllInboxes);
        list.WriteCommand.Execute(null);
        Assert.Equal(everyday.Address, Assert.IsType<ComposeViewModel>(shell.Current).From.Address);
    }

    [Fact] // X109
    public void The_unread_widget_counts_mail_further_back_than_the_newest_200()
    {
        var box = Mailbox("eddie@webignite.example");
        shell.Services.Store.SaveMailSummaries(Enumerable.Range(1, 1200).Select(n => new MailSummary
        {
            AccountId = box.Id, Folder = "INBOX", Uid = (uint)n, Subject = "Mail " + n, Date = DateTimeOffset.UtcNow.AddMinutes(-n), Seen = n > 3 && n != 1100,
        }));
        Assert.Equal("4 unread", PhoneWidgets.Mail(shell.Services).Heading);
    }

    [Fact] // B9
    public void The_next_week_chip_is_the_coming_monday_wherever_the_week_starts()
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            // Weeks start on a Sunday in the US, and in South Africa as Android has it.
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            var edit = new TaskEditViewModel(shell);
            edit.PickDayCommand.Execute("week");
            var today = DateOnly.FromDateTime(shell.Services.Now.DateTime);
            var picked = DateOnly.FromDateTime(edit.Day!.Value.Date);
            Assert.Equal(DayOfWeek.Monday, picked.DayOfWeek);
            Assert.InRange(picked.DayNumber - today.DayNumber, 1, 7);
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
    }

    [Fact]
    public void A_row_tapped_twice_opens_its_screen_once()
    {
        shell.Services.Store.SaveClient(new Client { Id = "karoo", Name = "Karoo Coffee Roasters" });
        shell.Services.Store.SaveClient(new Client { Id = "bosveld", Name = "Bosveld Lodge" });
        var depth = shell.Depth;
        shell.Go(new ClientViewModel(shell, "karoo"));
        shell.Go(new ClientViewModel(shell, "karoo"));
        Assert.Equal(depth + 1, shell.Depth);

        // Another client over this one is another screen, and so is a new task twice in a row only once.
        shell.Go(new ClientViewModel(shell, "bosveld"));
        Assert.Equal(depth + 2, shell.Depth);
        shell.Go(new TaskEditViewModel(shell));
        shell.Go(new TaskEditViewModel(shell));
        Assert.Equal(depth + 3, shell.Depth);
        Assert.True(shell.Back());
        Assert.IsType<ClientViewModel>(shell.Current);

        // Something shared as a task while a new task is open is not taken for a second tap: it opens with its words.
        shell.Go(new TaskEditViewModel(shell));
        shell.Take(new SharedToIgnis("Read this", "https://news.example/top", []));
        Assert.IsType<ShareViewModel>(shell.Current).TaskCommand.Execute(null);
        Assert.Equal("Read this", Assert.IsType<TaskEditViewModel>(shell.Current).Name);
    }

    private static readonly DateTime Noon = new(2026, 12, 10, 12, 0, 0);
    private static readonly DateOnly Day = DateOnly.FromDateTime(Noon);

    [Fact] // B6
    public void No_reminder_for_a_later_day_of_an_entry_that_carries_on_over_midnight()
    {
        Webignite.Core.Calendar.MyCalendarEntry[] entries =
        [
            new() { Id = "first", Title = "Night shift", Date = Day, Start = new TimeOnly(22, 0), End = new TimeOnly(23, 59) },
            new() { Id = "later", Title = "Night shift", Date = Day.AddDays(1), Start = TimeOnly.MinValue, End = new TimeOnly(2, 0), Continues = true },
            new() { Id = "dentist", Title = "Dentist", Date = Day.AddDays(1), Start = new TimeOnly(9, 0), End = new TimeOnly(10, 0) },
        ];
        var said = PhoneReminders.Between(new PhoneReminderSettings { MinutesBefore = 10, Morning = null }, entries, [], Noon, Noon.AddDays(2), CultureInfo.InvariantCulture);
        Assert.Equal([("Night shift", Day.ToDateTime(new TimeOnly(21, 50))), ("Dentist", Day.AddDays(1).ToDateTime(new TimeOnly(8, 50)))], said.Select(r => (r.Title, r.When)));
    }

    [Fact] // B6
    public void A_tasks_own_choice_of_reminder_on_the_pc_counts_on_the_phone()
    {
        Webignite.Core.Projects.MyWorkLine Task(string id, int hour, int? own) =>
            new() { Id = id, Title = id, Due = Day, DueTime = new TimeOnly(hour, 0), RemindBefore = own };
        Webignite.Core.Projects.MyWorkLine[] lines = [Task("usual", 14, null), Task("none", 15, Webignite.Core.Calendar.Reminders.None), Task("half an hour", 17, 30)];
        var said = PhoneReminders.Between(new PhoneReminderSettings { MinutesBefore = 10, Morning = null }, [], lines, Noon, Noon.AddDays(1), CultureInfo.InvariantCulture);
        Assert.Equal([("usual", new TimeOnly(13, 50)), ("half an hour", new TimeOnly(16, 30))], said.Select(r => (r.Title, TimeOnly.FromDateTime(r.When))));
    }

    [Fact] // B14
    public void A_new_tasks_name_keeps_its_at_and_hash_words_where_they_were_typed()
    {
        var add = new TaskEditViewModel(shell);
        shell.Go(add);
        add.Name = "Call @Pieter about #website tomorrow";
        Assert.Equal("Due tomorrow", add.Understood);
        add.SaveCommand.Execute(null);
        var change = Assert.Single(shell.Services.Queue.Waiting());
        Assert.Equal("Call @Pieter about #website", change.Title);
        Assert.Equal(DateOnly.FromDateTime(shell.Services.Now.DateTime).AddDays(1), change.Day);
    }

    [Fact] // B14
    public void A_number_after_at_is_not_read_as_a_time()
    {
        var add = new TaskEditViewModel(shell);
        shell.Go(add);
        add.Name = "Look at 5 options";
        Assert.Equal("", add.Understood);
        add.SaveCommand.Execute(null);
        var change = Assert.Single(shell.Services.Queue.Waiting());
        Assert.Equal(("Look at 5 options", null, null), (change.Title, change.Day, change.Time));
    }

    [Fact] // B14
    public void A_page_shared_as_a_task_keeps_its_title_and_gets_no_day_from_it()
    {
        Mailbox("eddie@webignite.example");
        shell.Take(new SharedToIgnis("Top things to do today", "https://news.example/top", []));
        var share = Assert.IsType<ShareViewModel>(shell.Current);
        share.TaskCommand.Execute(null);
        var add = Assert.IsType<TaskEditViewModel>(shell.Current);
        Assert.Equal("Top things to do today", add.Name);
        Assert.Equal("", add.Understood);
        add.SaveCommand.Execute(null);
        var change = Assert.Single(shell.Services.Queue.Waiting());
        Assert.Equal(("Top things to do today", null), (change.Title, change.Day));
    }

    [Fact] // B15
    public void The_time_pickers_show_the_clock_of_the_phones_region()
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            var region = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            region.DateTimeFormat.ShortTimePattern = "h:mm tt";
            CultureInfo.CurrentCulture = region;
            Assert.Equal("12HourClock", PhoneClock.Identifier);
            region = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            region.DateTimeFormat.ShortTimePattern = "HH:mm";
            CultureInfo.CurrentCulture = region;
            Assert.Equal("24HourClock", PhoneClock.Identifier);
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
        // No picker has a clock of its own written into it.
        var views = Path.Combine(Root(), "src", "Webignite.Phone", "Views");
        Assert.DoesNotContain(Directory.GetFiles(views, "*.axaml"), f => File.ReadAllText(f).Contains("HourClock\"", StringComparison.Ordinal));
        Assert.Contains(Directory.GetFiles(views, "*.axaml"), f => File.ReadAllText(f).Contains("PhoneClock.Identifier", StringComparison.Ordinal));
    }
}

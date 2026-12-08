using Webignite.Core.Calendar;
using Webignite.Core.Family;
using Webignite.Core.Finance;
using Webignite.Core.Projects;
using Webignite.Core.Travel;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The right-click menus: what each offers, and that what it does can be undone.</summary>
public sealed class RightClickMenuTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private static void Click(IEnumerable<MenuLine> lines, string path)
    {
        var parts = path.Split('/');
        var line = lines.Single(l => l.Header == parts[0]);
        if (parts.Length > 1)
            Click(line.Items, string.Join('/', parts[1..]));
        else
            line.Run!();
    }

    [Fact]
    public Task A_task_s_menu_dates_it_puts_it_in_the_diary_and_offers_a_chase_while_it_waits() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Errands" }).Saved!;
        var task = app.Services.Projects.AddTask(new ProjectTask
        {
            Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Book the venue", WaitingFor = "Hannah Lowe", WaitingSince = Today,
        }).Saved!;

        var lines = TaskMenus.For(app.Services, task);
        var headers = Menus.Headers(lines);
        Assert.Contains("Due/Tomorrow", headers);
        Assert.Contains("Draft a chase", headers);
        Assert.DoesNotContain("Send to ClickUp", headers);

        Click(lines, "Due/Tomorrow");
        Assert.Equal(Today.AddDays(1), app.Services.Projects.GetTask(task.Id)!.Due);

        Click(lines, "Put in the diary");
        var entry = Assert.Single(app.Store.ListEvents(Today, Today));
        Assert.Equal("Book the venue", entry.Title);
        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Store.ListEvents(Today, Today));
    });

    [Fact]
    public Task A_meeting_s_menu_moves_it_to_tomorrow_makes_a_task_and_removes_it_with_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var meeting = app.Store.SaveEvent(new CalendarEvent { Id = CalendarEvent.NewId(), Title = "Call the bank", Date = Today, JoinLink = "https://meet.example/abc" });
        var item = new AgendaItem(Today, AgendaKind.Event, meeting.Title, null, meeting.Id);
        var refreshed = 0;

        var lines = AgendaMenu.For(app.Services, item, () => refreshed++);
        Assert.Equal(["Open", "Join", "Move to tomorrow", "Make a task…", "Remove"], Menus.Headers(lines));

        Click(lines, "Make a task…");
        Assert.Equal("Call the bank", Assert.Single(app.Store.ListTasks()).Title);

        Click(lines, "Move to tomorrow");
        Assert.Equal(Today.AddDays(1), app.Store.GetEvent(meeting.Id)!.Date);

        AgendaMenu.Remove(app.Services, item with { Date = Today.AddDays(1) }, () => refreshed++);
        Assert.Null(app.Store.GetEvent(meeting.Id));
        Assert.True(app.Services.UndoLast());
        Assert.NotNull(app.Store.GetEvent(meeting.Id));
        Assert.True(refreshed > 0);
    });

    [Fact]
    public Task A_trip_leg_goes_in_the_diary_once_and_undo_takes_it_out() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var leg = new Leg { Id = "out", Kind = LegKind.Train, Title = "LNER 09:00", Date = Today.AddDays(3), Starts = new TimeOnly(9, 0) };
        app.Services.Settings.Trips = [new Trip { Id = "york", Name = "York", Starts = Today.AddDays(3), Ends = Today.AddDays(4), Legs = [leg] }];
        var trips = new TripsViewModel(app.Services);

        Assert.Equal(["Add to the diary", "Remove"], Menus.Headers(trips.LegMenu(leg)));
        Click(trips.LegMenu(leg), "Add to the diary");
        Assert.Equal("Train: LNER 09:00", Assert.Single(app.Store.ListEvents(Today, Today.AddDays(7))).Title);
        Click(trips.LegMenu(leg), "Add to the diary");
        Assert.Contains("already", trips.Message, StringComparison.Ordinal);
        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Store.ListEvents(Today, Today.AddDays(7)));
    });

    [Fact]
    public Task A_birthday_s_menu_makes_the_gift_to_do_once() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var birthday = new FamilyDate { Id = "b", Kind = FamilyKind.Birthday, Title = "Ella's birthday", Date = Today.AddDays(20) };
        app.Services.Settings.Family = [birthday];
        var family = new FamilyViewModel(app.Services);
        var occasion = new FamilyOccasion(birthday, Today.AddDays(20), null);

        Assert.Contains("Make a task for the gift", Menus.Headers(family.Menu(occasion, inDiary: false)));
        Click(family.Menu(occasion, false), "Make a task for the gift");
        Click(family.Menu(occasion, false), "Make a task for the gift");

        var task = Assert.Single(app.Store.ListTasks());
        Assert.Equal(Today.AddDays(6), task.Due);
    });

    [Fact]
    public Task A_mail_attachment_or_file_is_kept_as_a_card_spend_s_receipt_and_undo_takes_it_off() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var card = new Card("cot", "Capital on Tap");
        app.Services.Settings.Cards = new CardSettings { Cards = [card] };
        var spend = app.Store.SaveEntry(Cards.OnCard(new MoneyEntry
        {
            Id = "s1", Kind = EntryKind.Expense, Date = Today, Amount = 42.80m, Party = "LNER", Category = "Travel",
        }, card));
        string? noteTitle = null;
        app.Services.ShowNote = (title, _, _) => noteTitle = title;

        var menu = ReceiptKeeping.Menu(app.Services, Today, () => ("ticket.pdf", [1, 2, 3]));
        Assert.Single(menu.Items);
        menu.Items[0].Run!();

        Assert.Equal("Receipt kept", noteTitle);
        Assert.Equal("ticket.pdf", app.Store.ListEntries(Today, Today).Single().Receipt?.FileName);
        Assert.Empty(ReceiptKeeping.Near(app.Services, Today));
        Assert.True(app.Services.UndoLast());
        Assert.Null(app.Store.ListEntries(Today, Today).Single(e => e.Id == spend.Id).Receipt);
    });

    [Fact]
    public Task A_booking_made_into_a_leg_starts_a_new_trip_that_undo_takes_away() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var leg = Trips.FromBooking("Your LNER booking", "Travelling on 12 December", "LNER", Today);

        var trip = TripLegs.AddLeg(app.Services, null, leg);

        Assert.Equal(trip.Id, Assert.Single(app.Services.Settings.Trips).Id);
        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Services.Settings.Trips);
    });

    [Fact]
    public Task Paying_a_bill_can_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Documents = app.Services.Settings.Documents with { MakeInWebignite = true };
        var bill = app.Store.SaveSupplierBill(new SupplierBill { Id = "b1", Supplier = "Screwfix", Date = Today, Total = 120m, Due = Today.AddDays(5) });
        var money = new MoneyViewModel(app.Services);

        Assert.Contains("Mark paid", Menus.Headers(money.BillMenu(bill)));
        Click(money.BillMenu(bill), "Mark paid");
        Assert.NotNull(app.Store.ListSupplierBills().Single().Paid);

        Assert.True(app.Services.UndoLast());
        Assert.Null(app.Store.ListSupplierBills().Single().Paid);
        Assert.DoesNotContain(app.Store.ListEntries(Today.AddDays(-1), Today.AddDays(1)), e => e.BillId == bill.Id);
    });
}

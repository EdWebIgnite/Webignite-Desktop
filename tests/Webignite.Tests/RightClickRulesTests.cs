using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Family;
using Webignite.Core.Finance;
using Webignite.Core.People;
using Webignite.Core.Travel;

namespace Webignite.Tests;

/// <summary>The rules behind the right-click menus: receipts near a date, trip legs, diary entries, gift to-dos, moving companies.</summary>
public sealed class RightClickRulesTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private static readonly Card Studio = new("studio-cot", "Capital on Tap") { CompanyId = "studio", Holder = "Sam Mercer" };
    private static readonly CardSettings CardSet = new() { Cards = [Studio] };

    private static MoneyEntry Spend(string id, decimal amount, int daysAgo, bool receipt = false, string category = "Travel") =>
        Cards.OnCard(new MoneyEntry
        {
            Id = id, Kind = EntryKind.Expense, Date = Today.AddDays(-daysAgo), Amount = amount, Party = "Shop " + id, Category = category,
            Receipt = receipt ? new EntryReceipt("r.pdf", 10) : null,
        }, Studio);

    [Fact]
    public void Receipts_near_a_mail_are_the_spends_without_one_within_three_days_nearest_first()
    {
        var now = new DateTimeOffset(Today.ToDateTime(new TimeOnly(12, 0)));
        MoneyEntry[] spends =
        [
            Spend("far", 10m, 10), Spend("two", 20m, 2), Spend("same", 5m, 0), Spend("same-big", 50m, 0),
            Spend("kept", 30m, 1, receipt: true), Spend("mine", 9m, 1, category: Cards.Personal),
        ];

        var near = Cards.ReceiptsNear(CardSet, spends, Today, now);

        Assert.Equal(["same-big", "same", "two"], near.Select(d => d.Entry.Id));
    }

    [Fact]
    public void Receipts_near_a_date_stop_at_the_most_asked_for()
    {
        var spends = Enumerable.Range(0, 12).Select(i => Spend("s" + i, i + 1, 0)).ToList();
        Assert.Equal(8, Cards.ReceiptsNear(CardSet, spends, Today, DateTimeOffset.Now).Count);
        Assert.Equal(3, Cards.ReceiptsNear(CardSet, spends, Today, DateTimeOffset.Now, most: 3).Count);
    }

    [Fact]
    public void A_receipt_choice_names_the_shop_amount_and_day()
    {
        var due = Cards.ReceiptsDue(CardSet, [Spend("a", 42.80m, 2)], DateTimeOffset.Now)[0];
        var line = Cards.ReceiptChoice(due, CultureInfo.InvariantCulture);
        Assert.StartsWith("Shop a, ", line, StringComparison.Ordinal);
        Assert.EndsWith(", 28 Nov", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Something_moves_to_another_company_only_when_there_are_two()
    {
        var one = new CompanySettings { Companies = [new("studio", "Mercer Studio Ltd", "purple")] };
        var two = new CompanySettings { Companies = [new("studio", "Mercer Studio Ltd", "purple"), new("homes", "Northfield Homes Ltd", "orange")] };

        Assert.Empty(WhoFor.MoveTargets(one, "studio"));
        Assert.Equal(["homes"], WhoFor.MoveTargets(two, "studio").Select(c => c.Id));
        Assert.Equal(2, WhoFor.MoveTargets(two, null).Count);
    }

    private static Leg Leg(string title, DateOnly date, int? start = null, int? end = null, DateOnly? until = null) => new()
    {
        Id = title, Kind = LegKind.Train, Title = title, Date = date, EndDate = until, From = "King's Cross", To = "York", Provider = "LNER", Reference = "ABC123",
        Starts = start is { } s ? new TimeOnly(s / 100, s % 100) : null, Ends = end is { } e ? new TimeOnly(e / 100, e % 100) : null,
    };

    [Fact]
    public void Upcoming_trips_are_the_ones_not_over_soonest_first()
    {
        Trip T(string name, int from, int to) => new() { Id = name, Name = name, Starts = Today.AddDays(from), Ends = Today.AddDays(to) };
        Assert.Equal(["now", "later"], Trips.Upcoming([T("later", 10, 12), T("past", -5, -2), T("now", -1, 1)], Today).Select(t => t.Id));
    }

    [Fact]
    public void A_leg_added_outside_a_trip_stretches_its_days()
    {
        var trip = new Trip { Id = "t", Name = "York", Starts = Today.AddDays(5), Ends = Today.AddDays(6) };
        var longer = Trips.WithLeg(trip, Leg("Back", Today.AddDays(8)));
        Assert.Equal((Today.AddDays(5), Today.AddDays(8)), (longer.Starts, longer.Ends));
        Assert.Single(longer.Legs);
        Assert.Single(Trips.WithLeg(longer, Leg("Back", Today.AddDays(8))).Legs);
    }

    [Fact]
    public void A_new_trip_from_a_leg_is_named_after_it_and_spans_its_days()
    {
        var trip = Trips.FromLeg(Leg("York visit", Today, until: Today.AddDays(2)));
        Assert.Equal("York visit", trip.Name);
        Assert.Equal((Today, Today.AddDays(2)), (trip.Starts, trip.Ends));
    }

    [Fact]
    public void A_file_is_kept_with_a_leg_once()
    {
        var trip = new Trip { Id = "t", Name = "York", Starts = Today, Ends = Today, Legs = [Leg("Out", Today)] };
        var kept = Trips.WithFile(Trips.WithFile(trip, "Out", @"C:\Tickets\out.pdf"), "Out", @"C:\Tickets\out.pdf");
        Assert.Equal([@"C:\Tickets\out.pdf"], kept.Legs[0].Files);
    }

    [Fact]
    public void A_leg_in_the_diary_runs_from_its_start_to_its_end_with_where_and_the_reference()
    {
        var entry = Trips.ToEvent(Leg("LNER 09:00", Today, 900, 1112), "sam");
        Assert.Equal("Train: LNER 09:00", entry.Title);
        Assert.Equal((new TimeOnly(9, 0), new TimeOnly(11, 12)), (entry.Start!.Value, entry.End!.Value));
        Assert.Equal("King's Cross to York", entry.Location);
        Assert.Equal("LNER, ref ABC123", entry.Notes);
        Assert.Equal("sam", entry.Calendar);
        Assert.Equal(new TimeOnly(10, 0), Trips.ToEvent(Leg("No end", Today, 900), null).End);
        Assert.Null(Trips.ToEvent(Leg("All day", Today), null).Start);
    }

    [Fact]
    public void A_task_in_the_diary_goes_on_its_due_day_or_today()
    {
        var dated = CalendarEvents.ForTask("Book the venue", Today.AddDays(3), new TimeOnly(14, 0), Today, "Mercer Studio Ltd");
        Assert.Equal((Today.AddDays(3), new TimeOnly(15, 0)), (dated.Date, dated.End!.Value));
        Assert.Equal("Mercer Studio Ltd", dated.Customer);
        Assert.Equal(Today, CalendarEvents.ForTask("Late", Today.AddDays(-2), null, Today, null).Date);
        Assert.Equal(Today, CalendarEvents.ForTask("No date", null, null, Today, null).Date);
        Assert.Null(CalendarEvents.ForTask("No date", null, null, Today, null).Start);
    }

    [Fact]
    public void A_task_made_from_a_diary_entry_is_due_that_day()
    {
        var task = CalendarEvents.ToTask(new CalendarEvent { Id = "e", Title = "Call the bank", Date = Today, Start = new TimeOnly(9, 30), Customer = "Mercer" }, DateTimeOffset.UtcNow);
        Assert.Equal(("Call the bank", Today, "Mercer"), (task.Title, task.Due!.Value, task.Customer));
        Assert.Contains("09:30", task.Notes, StringComparison.Ordinal);
    }

    [Fact]
    public void A_client_s_mail_is_searched_by_their_own_domain_else_their_address()
    {
        Assert.Equal("mercerstudio.example", Webignite.Core.Mail.ClientMail.SearchFor(new Webignite.Core.Clients.Client { Id = "a", Name = "Mercer Studio", Email = "sam@mercerstudio.example" }));
        Assert.Equal("alex@gmail.com", Webignite.Core.Mail.ClientMail.SearchFor(new Webignite.Core.Clients.Client { Id = "b", Name = "Alex", Email = "alex@gmail.com" }));
        Assert.Equal("Northfield Homes", Webignite.Core.Mail.ClientMail.SearchFor(new Webignite.Core.Clients.Client { Id = "c", Name = "Northfield Homes" }));
    }

    [Fact]
    public void The_gift_to_do_is_due_two_weeks_before_the_birthday_and_for_the_family()
    {
        var birthday = new FamilyDate { Id = "b", Kind = FamilyKind.Birthday, Title = "Ella's birthday", Date = new DateOnly(2018, 12, 20), Gift = "Lego" };
        var occasion = new FamilyOccasion(birthday, new DateOnly(2026, 12, 20), null);

        var task = FamilyDates.GiftTask(occasion, Today, "family", DateTimeOffset.UtcNow);

        Assert.Equal("Get a gift for Ella's birthday", task.Title);
        Assert.Equal(new DateOnly(2026, 12, 6), task.Due);
        Assert.Equal("family", task.For);
        Assert.StartsWith("Gift: Lego.", task.Notes, StringComparison.Ordinal);
        Assert.Equal(Today, FamilyDates.GiftTask(occasion with { On = Today.AddDays(5) }, Today, null, DateTimeOffset.UtcNow).Due);
    }
}

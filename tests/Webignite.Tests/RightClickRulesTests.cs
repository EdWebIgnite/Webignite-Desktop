using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Finance;
using Webignite.Core.People;

namespace Webignite.Tests;

/// <summary>The rules behind the right-click menus: receipts near a date, diary entries, moving companies.</summary>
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
}

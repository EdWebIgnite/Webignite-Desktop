using Webignite.Core.Books;
using Webignite.Core.Finance;

namespace Webignite.Tests;

/// <summary>
/// Money a client paid more than they owed: held for them as credit, not income, then set against their next invoice
/// or paid back, with the books right at each step.
/// </summary>
public sealed class ClientCreditTests
{
    private static readonly DateOnly Start = new(2026, 9, 1);

    private static DateTimeOffset At(DateOnly day) => new(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(2));

    private static StoredDocument Issued(decimal price, DateOnly day, string client = "Karoo Coffee") =>
        OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Website care", 1, price)) with
            { Currency = "ZAR", Date = day, Customer = new Customer { Name = client } })), [], At(day))!;

    [Fact]
    public void Paid_over_is_held_as_credit_then_used_on_the_next_invoice_and_the_books_stay_right()
    {
        var chart = ChartOfAccounts.Default;
        var first = Issued(1000m, Start);

        // R1 200 paid on a R1 000 invoice: R1 000 pays it, R200 is held for the client.
        var (pays, over) = ClientCredit.Split(first, 1200m, Start.AddDays(5));
        Assert.Equal((1000m, 200m), (pays, over));
        first = OwnInvoicing.Record(first, pays, Start.AddDays(5), null, At(Start.AddDays(5)))!;
        var kept = ClientCredit.Keep("Karoo Coffee", over, Start.AddDays(5), null, "Paid more than INV-1 owed", At(Start.AddDays(5)));
        Assert.Equal(200m, ClientCredit.Held("karoo coffee ", null, [kept], [first])); // matched by name, as statements are

        // The next invoice takes the credit off; no money comes in for that part.
        var second = Issued(500m, Start.AddDays(30));
        Assert.Equal(200m, ClientCredit.ToUse(second, 200m, Start.AddDays(30)));
        second = ClientCredit.Use(second, 200m, Start.AddDays(30), At(Start.AddDays(30)))!;
        Assert.Equal(300m, OwnInvoicing.Due(second));
        Assert.True(second.Own!.Payments.Single().FromCredit);
        Assert.Equal(0m, ClientCredit.Held("Karoo Coffee", null, [kept], [first, second]));
        second = OwnInvoicing.Record(second, 300m, Start.AddDays(32), null, At(Start.AddDays(32)))!;

        var books = Postings.Books([first, second], [kept], chart);
        var asOf = Start.AddDays(60);
        Assert.All(books, e => Assert.Null(Journals.Problem(e, chart)));
        Assert.True(BookReports.Trial([.. chart], books, asOf).Balances);
        // Income is only what was invoiced; the R200 over was never income.
        Assert.Equal(1500m, BookReports.Profit([.. chart], books, TaxYears.Start(asOf), asOf).TotalIncome);
        Assert.Equal(1200m + 300m, BookReports.Balance(chart.First(a => a.Role == AccountRole.Bank), books, DateOnly.MinValue, asOf));
        Assert.Equal(0m, BookReports.Balance(chart.First(a => a.Role == AccountRole.ClientCredit), books, DateOnly.MinValue, asOf));
        Assert.Equal(0m, BookReports.Balance(chart.First(a => a.Role == AccountRole.Debtors), books, DateOnly.MinValue, asOf));
    }

    [Fact]
    public void Credit_paid_back_leaves_nothing_held_and_is_not_an_expense()
    {
        var chart = ChartOfAccounts.Default;
        var kept = ClientCredit.Keep("Karoo Coffee", 200m, Start, null, null, At(Start));
        Assert.Equal($"That's more than the {Money.Show(200m)} credit they have.", ClientCredit.CheckRefund(250m, Start, 200m, Start.AddDays(3)));
        Assert.Null(ClientCredit.CheckRefund(200m, Start.AddDays(2), 200m, Start.AddDays(3)));
        var back = ClientCredit.Refund("Karoo Coffee", 200m, Start.AddDays(2), null, At(Start.AddDays(2)));
        Assert.Equal(EntryKind.Expense, back.Kind);
        Assert.Equal(0m, ClientCredit.Held("Karoo Coffee", null, [kept, back], []));

        var books = Postings.Books([], [kept, back], chart);
        Assert.True(BookReports.Trial([.. chart], books, Start.AddDays(10)).Balances);
        var profit = BookReports.Profit([.. chart], books, TaxYears.Start(Start), Start.AddDays(10));
        Assert.Equal((0m, 0m), (profit.TotalIncome, profit.TotalExpenses));
        Assert.Equal(0m, BookReports.Balance(chart.First(a => a.Role == AccountRole.Bank), books, DateOnly.MinValue, Start.AddDays(10)));
    }

    [Fact]
    public void Credit_is_kept_apart_per_client_and_company()
    {
        MoneyEntry[] money =
        [
            ClientCredit.Keep("Karoo Coffee", 100m, Start, "studio", null, At(Start)),
            ClientCredit.Keep("Fynbos Physio", 50m, Start, "studio", null, At(Start)),
            ClientCredit.Keep("Karoo Coffee", 30m, Start, "shop", null, At(Start)),
            new() { Id = "plain", Kind = EntryKind.Received, Date = Start, Amount = 999m, Party = "Karoo Coffee" }, // ordinary money in, not credit
        ];
        Assert.Equal(100m, ClientCredit.Held("Karoo Coffee", "studio", money, []));
        Assert.Equal(130m, ClientCredit.Held("Karoo Coffee", null, money, []));
        Assert.Equal(0m, ClientCredit.Held("Nobody", null, money, []));
    }

    [Fact]
    public void Only_what_is_owed_is_used_and_nothing_on_a_paid_invoice()
    {
        var invoice = Issued(150m, Start);
        Assert.Equal(150m, ClientCredit.ToUse(invoice, 400m, Start));
        var paid = ClientCredit.Use(invoice, 400m, Start, At(Start))!;
        Assert.Equal(Settlement.Paid, paid.Settled?.As);
        Assert.Equal(0m, ClientCredit.ToUse(paid, 250m, Start));
        Assert.Null(ClientCredit.Use(paid, 250m, Start, At(Start)));
    }

    [Fact]
    public void A_statement_mentions_credit_held()
    {
        Assert.Equal("- INV-1", Statements.WithCredit("- INV-1", 0m));
        Assert.EndsWith($"You also have {Money.Show(200m)} credit with us from paying more than was owed. It will be taken off your next invoice.",
            Statements.WithCredit("- INV-1", 200m), StringComparison.Ordinal);
    }

    [Fact]
    public void Old_payments_and_entries_read_as_not_credit()
    {
        var entry = System.Text.Json.JsonSerializer.Deserialize<MoneyEntry>("""{"id":"x","kind":"received","date":"2026-11-03","amount":9.6}""", Webignite.Data.StoredJson.Options)!;
        Assert.False(entry.ClientCredit);
        Assert.False(new OwnPayment(Start, 10m).FromCredit);
    }
}

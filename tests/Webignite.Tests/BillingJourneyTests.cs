using Webignite.Core.Books;
using Webignite.Core.Finance;

namespace Webignite.Tests;

/// <summary>
/// A whole job billed in Webignite with no Xero, start to finish, checking at each step what the lists, statements
/// and books would show: quote, accepted, deposit paid, final invoice, part paid, credit note, paid off.
/// </summary>
public sealed class BillingJourneyTests
{
    private static readonly DateOnly Start = new(2026, 9, 1);

    private static DateTimeOffset At(DateOnly day) => new(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(2));

    [Fact]
    public void A_job_from_quote_to_paid_adds_up_everywhere()
    {
        var chart = ChartOfAccounts.Default;

        // The quote: R12 000, made final and accepted.
        var quoteDraft = Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Website build", 1, 12000m)) with
            { Kind = DocumentKind.Quote, Currency = "ZAR", Date = Start, Customer = new Customer { Name = "Karoo Coffee" } }));
        var quote = OwnInvoicing.Issue(quoteDraft, [], At(Start), quoteExpiryDays: 30)!;
        Assert.Equal(Start.AddDays(30), quote.Document.DueOrExpiryDate);
        Assert.True(OwnInvoicing.CanDecide(quote));
        quote = QuoteOutcomes.Decided(quote, accepted: true, At(Start.AddDays(3)));

        // A 50% deposit, made final and paid.
        var deposit = OwnInvoicing.Issue(Deposits.Make(quote, 50m, Samples.Settings, Start.AddDays(4)), [quote], At(Start.AddDays(4)))!;
        Assert.Equal(6000m, OwnInvoicing.Due(deposit));
        deposit = OwnInvoicing.Record(deposit, 6000m, Start.AddDays(6), null, At(Start.AddDays(6)))!;
        Assert.Equal(Settlement.Paid, deposit.Settled?.As);

        // The final invoice from the quote takes the deposit off.
        var draft = DocumentCopies.Copy(quote, DocumentKind.Invoice, Samples.Settings, Start.AddDays(30));
        var final = OwnInvoicing.Issue(Deposits.Take(draft, quote, [quote, deposit]), [quote, deposit], At(Start.AddDays(30)))!;
        Assert.NotEqual(deposit.Own!.Number, final.Own!.Number);
        Assert.Equal(6000m, OwnInvoicing.Due(final));
        Assert.NotNull(Deposits.Locked(deposit, [deposit, final]));
        quote = OwnInvoicing.MarkInvoiced(quote, At(Start.AddDays(30))) ?? quote;

        // Part paid, then R500 credited for a page left out, then the rest paid.
        final = OwnInvoicing.Record(final, 3000m, Start.AddDays(35), null, At(Start.AddDays(35)))!;
        Assert.Equal("Part paid", OwnInvoicing.Status(final));
        Assert.Single(Statements.OwnLines("Karoo Coffee", [quote, deposit, final]));
        final = OwnInvoicing.Credit(final, 500m, "Contact page left out", Start.AddDays(36), [quote, deposit, final], At(Start.AddDays(36)))!;
        Assert.Equal(2500m, OwnInvoicing.Due(final));
        final = OwnInvoicing.Record(final, 2500m, Start.AddDays(40), null, At(Start.AddDays(40)))!;
        Assert.Equal(Settlement.Paid, final.Settled?.As);
        Assert.Empty(Statements.OwnLines("Karoo Coffee", [quote, deposit, final]));
        Assert.Equal(0m, Receivables.Outstanding(final));

        // A R1 000 hosting bill paid from the bank.
        var expense = new MoneyEntry { Id = "e", Kind = EntryKind.Expense, Date = Start.AddDays(20), Amount = 1000m, Party = "Hetzner", Category = "Hosting" };

        // The books: everything balances, the job earned R11 500, the bank holds what came in less what went out.
        var books = Postings.Books([quote, deposit, final], [expense], chart);
        var asOf = Start.AddDays(60);
        Assert.All(books, e => Assert.Null(Journals.Problem(e, chart)));
        Assert.True(BookReports.Trial([.. chart], books, asOf).Balances);
        var sheet = BookReports.Balances([.. chart], books, asOf);
        Assert.True(sheet.Balances);
        var profit = BookReports.Profit([.. chart], books, TaxYears.Start(asOf), asOf);
        Assert.Equal(11500m, profit.TotalIncome);
        Assert.Equal(1000m, profit.TotalExpenses);
        var bank = chart.First(a => a.Role == AccountRole.Bank);
        Assert.Equal(6000m + 3000m + 2500m - 1000m, BookReports.Balance(bank, books, DateOnly.MinValue, asOf));
        Assert.Equal(0m, BookReports.Balance(chart.First(a => a.Role == AccountRole.Debtors), books, DateOnly.MinValue, asOf));
        Assert.Equal(0m, BookReports.Balance(chart.First(a => a.Role == AccountRole.DepositsReceived), books, DateOnly.MinValue, asOf));
    }
}

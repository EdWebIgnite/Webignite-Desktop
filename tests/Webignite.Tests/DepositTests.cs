namespace Webignite.Tests;

/// <summary>
/// A deposit on a quote, then the final invoice: R10 000 less 10% is R9 000; half of that, R4 500, is the deposit; the
/// final invoice is for R9 000 less the deposit, R4 500 owed, or R5 500 if the discount lapses.
/// </summary>
public sealed class DepositTests
{
    private static readonly DateOnly Due = Samples.Today;

    private static DateTimeOffset On(DateOnly day) => new(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(2));

    private static StoredDocument Quote()
    {
        var doc = Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, 10000m)) with
            { Kind = DocumentKind.Quote, Currency = "ZAR", DocumentDiscountPercent = 10m, Reference = "Website build" });
        return OwnInvoicing.Issue(Samples.Stored(doc), [], On(Due.AddDays(-60)))!;
    }

    private static (StoredDocument Quote, StoredDocument Deposit, StoredDocument Final) Billed()
    {
        var quote = Quote();
        var deposit = OwnInvoicing.Issue(Deposits.Make(quote, 50m, Samples.Settings, Due.AddDays(-50)), [quote], On(Due.AddDays(-50)))!;
        var draft = DocumentCopies.Copy(quote, DocumentKind.Invoice, Samples.Settings, Due.AddDays(-14));
        draft = draft with { Document = draft.Document with { DueOrExpiryDate = Due } };
        var final = OwnInvoicing.Issue(Deposits.Take(draft, quote, [quote, deposit]), [quote, deposit], On(Due.AddDays(-14)))!;
        return (quote, deposit, final);
    }

    [Fact]
    public void A_deposit_credited_in_full_isnt_taken_off_the_final_invoice()
    {
        var quote = Quote();
        var deposit = OwnInvoicing.Issue(Deposits.Make(quote, 50m, Samples.Settings, Due.AddDays(-50)), [quote], On(Due.AddDays(-50)))!;
        deposit = OwnInvoicing.Credit(deposit, null, "Client changed their mind", Due.AddDays(-40), [quote, deposit], On(Due.AddDays(-40)))!;
        var draft = DocumentCopies.Copy(quote, DocumentKind.Invoice, Samples.Settings, Due.AddDays(-14));
        var final = OwnInvoicing.Issue(Deposits.Take(draft, quote, [quote, deposit]), [quote, deposit], On(Due.AddDays(-14)))!;
        Assert.Empty(final.DepositsTaken);
        Assert.Equal(9000m, OwnInvoicing.Due(final));
        Assert.Equal(100m, Deposits.Left(quote, [quote, deposit]));
    }

    [Fact]
    public void Deposits_never_add_up_to_more_than_the_quote()
    {
        var quote = Quote();
        var deposit = OwnInvoicing.Issue(Deposits.Make(quote, 70m, Samples.Settings, Due.AddDays(-50)), [quote], On(Due.AddDays(-50)))!;
        var left = Deposits.Left(quote, [quote, deposit]);
        Assert.Equal(30m, left);
        Assert.NotNull(Deposits.Check(70m, left));
        Assert.Null(Deposits.Check(30m, left));
        Assert.Null(Deposits.Check(70m));
    }

    [Fact]
    public void A_final_invoice_cut_below_the_deposits_takes_off_no_more_than_its_total()
    {
        var quote = Quote();
        var deposit = OwnInvoicing.Issue(Deposits.Make(quote, 50m, Samples.Settings, Due.AddDays(-50)), [quote], On(Due.AddDays(-50)))!;
        var draft = DocumentCopies.Copy(quote, DocumentKind.Invoice, Samples.Settings, Due.AddDays(-14));
        draft = draft with { Document = DocumentDefaults.Complete(draft.Document with { Lines = [Samples.Priced("Website, cut down", 1, 3000m)], DocumentDiscountPercent = null, Total = null, Subtotal = null }, Samples.Settings, Due.AddDays(-14)) };
        var taken = Deposits.Take(draft, quote, [quote, deposit]);
        Assert.Equal(3000m, Deposits.Taken(taken));
    }

    [Fact]
    public void Credited_for_the_rest_after_its_deposit_it_is_paid_as_settling_says()
    {
        var (quote, deposit, final) = Billed();
        var credited = OwnInvoicing.Credit(final, null, "Rest of the job dropped", Due, [quote, deposit, final], On(Due))!;
        Assert.Equal(Settlement.Paid, credited.Settled!.As);
        Assert.Equal(Settlement.Paid, OwnInvoicing.Settle(credited).Settled!.As);
    }

    [Fact]
    public void The_deposit_is_a_share_of_the_discounted_price_and_carries_no_discount_clause()
    {
        var (quote, deposit, _) = Billed();
        Assert.Equal(4500m, deposit.Document.Total);
        Assert.Equal(quote.Id, deposit.DepositFor);
        Assert.Contains("Deposit of 50% on quote", deposit.Document.Lines[0].Description, StringComparison.Ordinal);
        Assert.Null(DiscountTerms.For(deposit.Document));
    }

    [Fact]
    public void The_final_invoice_takes_the_deposit_off_what_is_owed()
    {
        var (_, deposit, final) = Billed();
        Assert.Equal(9000m, final.Document.Total);
        Assert.Equal(4500m, OwnInvoicing.Due(final));
        var sheet = DocumentSheets.Build(final, new MailBrand(), null);
        Assert.Contains(sheet.Totals, t => t.Label == "Less deposit, " + deposit.Own!.Number && t.Value == Money.Show(-4500m, "ZAR"));
        Assert.Contains(sheet.Totals, t => t.Label == "Amount due" && t.Value == Money.Show(4500m, "ZAR"));
        Assert.Equal((Due, 5500m), ConditionalDiscount.IfLate(final));
    }

    [Fact]
    public void Paid_late_the_full_price_less_the_deposit_is_owed()
    {
        var (_, _, final) = Billed();
        Assert.Equal(5500m, OwnInvoicing.Due(ConditionalDiscount.Check(final, Due.AddDays(4))));
    }

    [Fact]
    public void Paid_in_time_the_balance_settles_it()
    {
        var (_, _, final) = Billed();
        var paid = OwnInvoicing.Record(final, 4500m, Due, null, On(Due))!;
        Assert.Equal(Settlement.Paid, paid.Settled!.As);
        Assert.Same(paid, ConditionalDiscount.Check(paid, Due.AddDays(30)));
    }

    [Fact]
    public void The_books_hold_the_deposit_until_the_final_invoice_and_count_the_job_once()
    {
        var (_, deposit, final) = Billed();
        var chart = Webignite.Core.Books.ChartOfAccounts.Default;
        var entries = Webignite.Core.Books.Postings.All([deposit, final], chart);
        Assert.All(entries, e => Assert.Equal(e.Lines.Sum(l => l.Debit), e.Lines.Sum(l => l.Credit)));
        var income = entries.SelectMany(e => e.Lines).Where(l => chart.First(a => a.Code == l.Account).Type == Webignite.Core.Books.AccountType.Income).Sum(l => l.Credit - l.Debit);
        Assert.Equal(9000m, income);
        var held = entries.SelectMany(e => e.Lines).Where(l => l.Account == "2400").Sum(l => l.Credit - l.Debit);
        Assert.Equal(0m, held);
    }

    [Fact]
    public void Voiding_the_final_invoice_leaves_nothing_owed_and_the_deposit_held_again()
    {
        var (_, deposit, final) = Billed();
        var voided = OwnInvoicing.Void(final, On(Due.AddDays(-7)))!;
        var chart = Webignite.Core.Books.ChartOfAccounts.Default;
        var onFinal = Webignite.Core.Books.Postings.For(voided, chart).SelectMany(e => e.Lines).ToList();
        Assert.Equal(0m, onFinal.Where(l => l.Account == "1100").Sum(l => l.Debit - l.Credit));
        var both = Webignite.Core.Books.Postings.All([deposit, voided], chart).SelectMany(e => e.Lines);
        Assert.Equal(4500m, both.Where(l => l.Account == "2400").Sum(l => l.Credit - l.Debit));
    }

    [Fact]
    public void Voiding_an_invoice_whose_discount_lapsed_clears_the_lapse()
    {
        var (_, _, final) = Billed();
        var lapsed = ConditionalDiscount.Check(final, Due.AddDays(4));
        Assert.NotNull(lapsed.Own!.DiscountLapsed);
        var voided = OwnInvoicing.Void(lapsed, On(Due.AddDays(5)))!;
        Assert.Null(voided.Own!.DiscountLapsed);
        var debtors = Webignite.Core.Books.Postings.For(voided, Webignite.Core.Books.ChartOfAccounts.Default)
            .SelectMany(e => e.Lines).Where(l => l.Account == "1100").Sum(l => l.Debit - l.Credit);
        Assert.Equal(0m, debtors);
    }

    [Fact]
    public void A_voided_deposit_is_not_taken_off_and_the_share_must_make_sense()
    {
        var quote = Quote();
        var voided = OwnInvoicing.Void(OwnInvoicing.Issue(Deposits.Make(quote, 50m, Samples.Settings, Due), [quote], On(Due))!, On(Due))!;
        Assert.Empty(Deposits.On(quote, [voided]));
        Assert.NotNull(Deposits.Check(0m));
        Assert.NotNull(Deposits.Check(120m));
        Assert.Null(Deposits.Check(50m));
    }
}

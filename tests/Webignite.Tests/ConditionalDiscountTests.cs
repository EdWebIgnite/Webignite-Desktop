namespace Webignite.Tests;

/// <summary>
/// A discount that holds only if the invoice is paid in full by its due date, with three days' grace. R10 000 less 10%
/// is R9 000, due on <see cref="Samples.Today"/>.
/// </summary>
public sealed class ConditionalDiscountTests
{
    private static readonly DateOnly Due = Samples.Today;

    private static DateTimeOffset On(DateOnly day) => new(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(2));

    private static StoredDocument Issued(decimal? discountPercent = 10m)
    {
        var doc = Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, 10000m)) with
            { Currency = "ZAR", DocumentDiscountPercent = discountPercent, DueOrExpiryDate = Due });
        return OwnInvoicing.Issue(Samples.Stored(doc), [], On(Due.AddDays(-14)))!;
    }

    [Fact]
    public void While_it_holds_the_invoice_also_says_what_is_owed_after_the_due_date()
    {
        var invoice = Issued();
        Assert.Equal(9000m, invoice.Document.Total);
        Assert.Equal((Due, 10000m), ConditionalDiscount.IfLate(invoice));
        var sheet = DocumentSheets.Build(invoice, new MailBrand(), null);
        Assert.Contains(sheet.Totals, t => t.Label == ConditionalDiscount.IfLateLabel(Due) && t.Value == Money.Show(10000m, "ZAR"));
    }

    [Fact]
    public void Three_days_grace_then_the_full_price_is_owed()
    {
        var invoice = Issued();
        Assert.Same(invoice, ConditionalDiscount.Check(invoice, Due.AddDays(3)));
        var late = ConditionalDiscount.Check(invoice, Due.AddDays(4));
        Assert.Equal(Due.AddDays(4), late.Own!.DiscountLapsed);
        Assert.Equal(10000m, OwnInvoicing.Due(late));
        Assert.Null(ConditionalDiscount.IfLate(late));
        var sheet = DocumentSheets.Build(late, new MailBrand(), null);
        Assert.Contains(sheet.Totals, t => t.Label == "Discount withdrawn" && t.Value == Money.Show(1000m, "ZAR"));
        Assert.Contains(sheet.Totals, t => t.Label == "Amount due" && t.Value == Money.Show(10000m, "ZAR"));
    }

    [Fact]
    public void Paid_in_full_within_the_grace_keeps_the_discount()
    {
        var paid = OwnInvoicing.Record(Issued(), 9000m, Due.AddDays(2), null, On(Due.AddDays(2)))!;
        Assert.Equal(Settlement.Paid, paid.Settled!.As);
        Assert.Same(paid, ConditionalDiscount.Check(paid, Due.AddDays(30)));
    }

    [Fact]
    public void A_part_paid_in_time_keeps_none_of_it()
    {
        var part = OwnInvoicing.Record(Issued(), 4000m, Due, null, On(Due))!;
        var late = ConditionalDiscount.Check(part, Due.AddDays(10));
        Assert.Equal(6000m, OwnInvoicing.Due(late));
    }

    [Fact]
    public void Paying_the_discounted_amount_late_leaves_the_discount_owing()
    {
        var late = OwnInvoicing.Record(Issued(), 9000m, Due.AddDays(10), null, On(Due.AddDays(10)))!;
        Assert.Equal(1000m, OwnInvoicing.Due(late));
        Assert.Null(late.Settled);
    }

    [Fact]
    public void Paid_in_full_in_time_but_recorded_after_it_lapsed_brings_the_discount_back()
    {
        var lapsed = ConditionalDiscount.Check(Issued(), Due.AddDays(10));
        Assert.Null(OwnInvoicing.Check(lapsed, 9000m, Due.AddDays(1), Due.AddDays(10)));
        var paid = OwnInvoicing.Record(lapsed, 9000m, Due.AddDays(1), null, On(Due.AddDays(10)))!;
        Assert.Null(paid.Own!.DiscountLapsed);
        Assert.Equal(Settlement.Paid, paid.Settled!.As);
        // More than that, dated in time, is more than it owes with the discount: the rest is the client's credit.
        Assert.Contains("as the discount holds", OwnInvoicing.Check(lapsed, 10000m, Due.AddDays(1), Due.AddDays(10)), StringComparison.Ordinal);
        Assert.Equal((9000m, 1000m), ClientCredit.Split(lapsed, 10000m, Due.AddDays(1)));
    }

    [Fact]
    public void A_part_dated_in_time_recorded_after_a_late_payment_is_taken_as_the_discount_stays_lapsed()
    {
        // R5 000 paid a week late is recorded first; then the R4 500 the client had paid before the due date turns up.
        var late = OwnInvoicing.Record(ConditionalDiscount.Check(Issued(), Due.AddDays(10)), 5000m, Due.AddDays(7), null, On(Due.AddDays(10)))!;
        Assert.Equal(5000m, OwnInvoicing.Due(late));

        Assert.Null(OwnInvoicing.Check(late, 4500m, Due.AddDays(-1), Due.AddDays(10)));
        var both = OwnInvoicing.Record(late, 4500m, Due.AddDays(-1), null, On(Due.AddDays(10)))!;

        // R9 500 of the full R10 000, as recording them in date order gives: the part paid in time keeps none of the discount.
        Assert.NotNull(both.Own!.DiscountLapsed);
        Assert.Equal(500m, OwnInvoicing.Due(both));
        Assert.Equal((5000m, 0m), ClientCredit.Split(late, 5000m, Due.AddDays(-1)));
        Assert.Equal(Settlement.Paid, OwnInvoicing.Record(late, 5000m, Due.AddDays(-1), null, On(Due.AddDays(10)))!.Settled!.As);
    }

    [Fact]
    public void Without_a_discount_nothing_changes()
    {
        var plain = Issued(null);
        Assert.False(ConditionalDiscount.Applies(plain));
        Assert.Same(plain, ConditionalDiscount.Check(plain, Due.AddDays(30)));
        Assert.Null(ConditionalDiscount.IfLate(plain));
    }

    [Fact]
    public void The_quote_speaks_of_the_final_invoice_only_so_a_late_deposit_does_not_cost_the_discount() =>
        Assert.Contains("the final invoice under this quotation", DiscountTerms.Quote, StringComparison.Ordinal);

    [Fact]
    public void The_books_take_the_withdrawn_discount_as_owed_and_earned_and_still_balance()
    {
        var late = OwnInvoicing.Record(ConditionalDiscount.Check(Issued(), Due.AddDays(4)), 10000m, Due.AddDays(9), null, On(Due.AddDays(9)))!;
        Assert.Equal(Settlement.Paid, late.Settled!.As);
        var chart = Webignite.Core.Books.ChartOfAccounts.Default;
        var entries = Webignite.Core.Books.Postings.For(late, chart);
        var withdrawn = Assert.Single(entries, e => e.Id.StartsWith("discount-lapsed-", StringComparison.Ordinal));
        Assert.Equal(1000m, withdrawn.Lines.Sum(l => l.Debit));
        Assert.All(entries, e => Assert.Equal(e.Lines.Sum(l => l.Debit), e.Lines.Sum(l => l.Credit)));
    }
}

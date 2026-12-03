namespace Webignite.Tests;

/// <summary>Billing made here without Xero: the rules found wrong in the review before moving off Xero.</summary>
public sealed class OwnBillingFixesTests
{
    private static readonly DateOnly Due = Samples.Today;

    private static DateTimeOffset On(DateOnly day) => new(day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(2));

    private static StoredDocument Quote() =>
        OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, 10000m)) with { Kind = DocumentKind.Quote, Currency = "ZAR" })),
            [], On(Due.AddDays(-60)))!;

    private static (StoredDocument Quote, StoredDocument Deposit, StoredDocument Final) Billed(decimal percent = 50m)
    {
        var quote = Quote();
        var deposit = OwnInvoicing.Issue(Deposits.Make(quote, percent, Samples.Settings, Due.AddDays(-50)), [quote], On(Due.AddDays(-50)))!;
        var draft = DocumentCopies.Copy(quote, DocumentKind.Invoice, Samples.Settings, Due.AddDays(-14));
        var final = OwnInvoicing.Issue(Deposits.Take(draft, quote, [quote, deposit]), [quote, deposit], On(Due.AddDays(-14)))!;
        return (quote, deposit, final);
    }

    [Fact]
    public void A_deposit_already_taken_off_the_final_invoice_is_locked()
    {
        var (_, deposit, final) = Billed();
        Assert.Equal(final.Id, Deposits.TakenBy(deposit, [deposit, final])?.Id);
        Assert.Contains(final.Own!.Number!, Deposits.Locked(deposit, [deposit, final]), StringComparison.Ordinal);
        // Once that final invoice is voided, the deposit is free again.
        var voided = OwnInvoicing.Void(final, On(Due))!;
        Assert.Null(Deposits.Locked(deposit, [deposit, voided]));
    }

    [Fact]
    public void A_second_invoice_from_the_quote_does_not_take_the_same_deposit_again()
    {
        var (quote, deposit, final) = Billed();
        var second = DocumentCopies.Copy(quote, DocumentKind.Invoice, Samples.Settings, Due);
        Assert.Empty(Deposits.Take(second, quote, [quote, deposit, final]).DepositsTaken);
    }

    [Fact]
    public void A_final_invoice_the_deposit_covers_is_paid_when_made_final()
    {
        var (_, _, final) = Billed(100m);
        Assert.Equal(0m, OwnInvoicing.Due(final));
        Assert.Equal(Settlement.Paid, final.Settled?.As);
    }

    [Fact]
    public void A_quote_made_final_is_valid_from_that_day()
    {
        var made = Due.AddDays(-40);
        var draft = Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Logo", 1, 2000m)) with
            { Kind = DocumentKind.Quote, Date = made, DueOrExpiryDate = made.AddDays(30) }));
        var issued = OwnInvoicing.Issue(draft, [], On(Due), quoteExpiryDays: 30)!;
        Assert.Equal(Due.AddDays(30), issued.Document.DueOrExpiryDate);
    }

    [Fact]
    public void A_draft_with_a_typed_number_prints_as_a_draft_with_no_pay_link()
    {
        var draft = Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Hosting", 1, 500m)) with { Number = "INV-0050", Currency = "ZAR" }));
        var sheet = DocumentSheets.Build(draft, new MailBrand { PayFastMerchantId = "10012345" }, null);
        Assert.True(sheet.IsDraft);
        Assert.Null(sheet.PayLink);
    }

    [Fact]
    public void The_pdf_prints_the_number_it_was_made_final_with()
    {
        var issued = OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Hosting", 1, 500m)))), [], On(Due))!;
        // The other PC's copy of the document field, put together with ours.
        var merged = issued with { Document = issued.Document with { Number = "INV-9999" } };
        Assert.Equal(issued.Own!.Number, DocumentSheets.Build(merged, new MailBrand(), null).Number);
    }

    [Fact]
    public void A_statement_lists_only_its_own_companys_invoices()
    {
        StoredDocument For(string? company) => OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Hosting", 1, 500m)) with
            { CompanyId = company, Customer = new Customer { Name = "Karoo Coffee" } })), [], On(Due))!;
        var docs = new[] { For("a"), For("b"), For(null) };
        Assert.Equal(2, Statements.OwnLines("Karoo Coffee", docs, "a").Count);
        Assert.Equal(3, Statements.OwnLines("Karoo Coffee", docs).Count);
    }

    [Fact]
    public void Expected_money_in_leaves_out_the_deposit_already_billed()
    {
        var (_, _, final) = Billed();
        var due = final.Document.DueOrExpiryDate ?? final.Document.Date!.Value;
        var items = Webignite.Core.Finance.Projection.ExpectedIn(due, [final], [], [], new HashSet<string>());
        Assert.Equal(5000m, Assert.Single(items).Amount);
    }
}

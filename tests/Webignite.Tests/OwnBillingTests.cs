namespace Webignite.Tests;

/// <summary>Invoices made final in Webignite: the PDF says what was paid, credited or voided here, and a made-final one stays.</summary>
public sealed class OwnBillingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(2));
    private static readonly MailBrand Brand = new() { CompanyName = "Webignite (Pty) Ltd", PayFastMerchantId = "10012345" };

    private static StoredDocument Issued(decimal total = 1000m)
    {
        var draft = Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, total))) with { Currency = "ZAR" });
        return OwnInvoicing.Issue(draft, [], Now)!;
    }

    [Fact]
    public void After_a_part_payment_the_pdf_asks_only_for_the_rest()
    {
        var part = OwnInvoicing.Record(Issued(), 400m, Samples.Today, null, Now)!;
        var sheet = DocumentSheets.Build(part, Brand, null);

        Assert.Contains(sheet.Totals, t => t.Label == "Paid" && t.Value == Money.Show(-400m, "ZAR"));
        Assert.Contains(sheet.Totals, t => t.Label == "Amount due" && t.Value == Money.Show(600m, "ZAR"));
        Assert.EndsWith("&amount=600.00", sheet.PayLink);
        Assert.Null(sheet.Stamp);
    }

    [Fact]
    public void A_credit_note_lowers_what_is_due_on_the_pdf()
    {
        var credited = OwnInvoicing.Credit(Issued(), 250m, "Discount agreed", Samples.Today, [], Now)!;
        var sheet = DocumentSheets.Build(credited, Brand, null);
        Assert.Contains(sheet.Totals, t => t.Label == "Credit notes" && t.Value == Money.Show(-250m, "ZAR"));
        Assert.Contains(sheet.Totals, t => t.Label == "Amount due" && t.Value == Money.Show(750m, "ZAR"));
    }

    [Fact]
    public void A_paid_or_void_invoice_says_so_and_has_no_pay_link()
    {
        var paid = OwnInvoicing.Record(Issued(), 1000m, Samples.Today, null, Now)!;
        var paidSheet = DocumentSheets.Build(paid, Brand, null);
        Assert.Equal("PAID", paidSheet.Stamp);
        Assert.Null(paidSheet.PayLink);

        var voided = OwnInvoicing.Void(Issued(), Now)!;
        var voidSheet = DocumentSheets.Build(voided, Brand, null);
        Assert.Equal("VOID", voidSheet.Stamp);
        Assert.Null(voidSheet.PayLink);
    }

    [Fact]
    public void A_made_final_invoice_cant_be_deleted_or_changed_by_an_assistant_even_before_it_is_emailed()
    {
        var issued = Issued();
        Assert.Null(issued.Delivery.Emailed);
        Assert.False(Approvals.CanDelete(issued));
        Assert.False(Approvals.AssistantMayChangeHere(issued));
    }

    private static StoredDocument Overdue(StoredDocument issued) =>
        issued with { Document = issued.Document with { DueOrExpiryDate = Samples.Today.AddDays(-10) } };

    [Fact]
    public void An_overdue_invoice_made_here_gets_a_reminder_until_it_is_paid_or_voided()
    {
        var overdue = Overdue(Issued());
        var item = Assert.Single(Chasers.Find([overdue], Samples.Today));
        Assert.Equal(ChaseKind.Reminder, item.Kind);
        Assert.Equal(10, item.Days);

        Assert.Empty(Chasers.Find([OwnInvoicing.Record(overdue, 1000m, Samples.Today, null, Now)!], Samples.Today));
        Assert.Empty(Chasers.Find([OwnInvoicing.Void(overdue, Now)!], Samples.Today));
    }

    [Fact]
    public void A_statement_lists_what_is_still_due_on_invoices_made_here()
    {
        var part = OwnInvoicing.Record(Overdue(Issued()), 400m, Samples.Today, null, Now)!;
        var customer = part.Document.Customer.Name;
        var paid = OwnInvoicing.Record(Issued(), 1000m, Samples.Today, null, Now)! with { Id = "paid" };

        var line = Assert.Single(Statements.OwnLines(customer, [part, paid]));
        Assert.Equal(OwnInvoicing.NumberOf(part), line.Number);
        Assert.Equal(600m, line.AmountDue);
        Assert.Empty(Statements.OwnLines("Someone else", [part]));
        Assert.Contains(customer, Statements.Due([part], new Dictionary<string, DateOnly>(), Samples.Today).Select(d => d.Customer));
    }

    [Fact]
    public void A_quote_made_here_is_marked_invoiced_once_its_invoice_is_made_final()
    {
        var draft = Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, 1000m))) with { Kind = DocumentKind.Quote, Currency = "ZAR" });
        var quote = OwnInvoicing.Issue(draft, [], Now)!;
        var invoiced = OwnInvoicing.MarkInvoiced(quote, Now)!;
        Assert.Equal(Settlement.Invoiced, invoiced.Settled!.As);
        Assert.Null(OwnInvoicing.MarkInvoiced(invoiced, Now));
        Assert.Null(OwnInvoicing.MarkInvoiced(quote with { Settled = new SettledState { On = Now, As = Settlement.Declined } }, Now));
        Assert.Null(OwnInvoicing.MarkInvoiced(Issued(), Now));
    }

    [Fact]
    public void A_credit_note_and_a_void_from_the_other_pc_are_kept_when_they_sync()
    {
        var issued = Issued();
        var credited = OwnInvoicing.Credit(issued, 1000m, "Cancelled", Samples.Today, [], Now)!;
        var merged = Webignite.Core.Sync.SharedMerge.Document(credited, issued with { Updated = Now.AddMinutes(5) });
        Assert.Single(merged.Own!.Credits);
        Assert.Equal(Settlement.Credited, merged.Settled!.As);

        var voided = OwnInvoicing.Void(issued, Now)!;
        var afterVoid = Webignite.Core.Sync.SharedMerge.Document(voided, issued with { Updated = Now.AddMinutes(5) });
        Assert.NotNull(afterVoid.Own!.Voided);
        Assert.Equal(Settlement.Voided, afterVoid.Settled!.As);
    }

    [Fact]
    public void Paid_on_one_pc_and_part_paid_on_the_other_comes_out_paid()
    {
        var issued = Issued();
        var here = OwnInvoicing.Record(issued, 600m, Samples.Today, null, Now)!;
        var there = OwnInvoicing.Record(issued, 400m, Samples.Today, null, Now.AddMinutes(1))!;
        var merged = Webignite.Core.Sync.SharedMerge.Document(here, there);
        Assert.Equal(0m, OwnInvoicing.Due(merged));
        Assert.Equal(Settlement.Paid, merged.Settled!.As);
    }

    [Fact]
    public void The_same_number_made_final_on_both_pcs_is_found()
    {
        var a = Issued() with { Id = "a" };
        var b = Issued() with { Id = "b" };
        Assert.Equal([a.Own!.Number], OwnInvoicing.Clashes([a, b]));
        Assert.Empty(OwnInvoicing.Clashes([a, OwnInvoicing.Void(b, Now)!]));
    }
}

namespace Webignite.Tests;

/// <summary>The condition on a discount, printed only when a discount has been given.</summary>
public sealed class DiscountTermsTests
{
    private static Document Invoice(decimal? percent = null, Line? line = null) =>
        Samples.Completed(Samples.NewInvoice(line ?? Samples.Priced("Website", 1, 10000m)) with { DocumentDiscountPercent = percent });

    [Fact]
    public void No_discount_no_clause()
    {
        Assert.Null(DiscountTerms.For(Invoice()));
        Assert.Equal("Payment by EFT.", DiscountTerms.Terms(Invoice(), "Payment by EFT."));
    }

    [Fact]
    public void A_discount_on_the_whole_or_on_a_line_brings_the_clause_first()
    {
        Assert.Equal(DiscountTerms.Invoice + "\n\nPayment by EFT.", DiscountTerms.Terms(Invoice(10m), "Payment by EFT."));
        var lineOff = Invoice(line: Samples.Priced("Website", 1, 10000m) with { DiscountPercent = 10m });
        Assert.Equal(DiscountTerms.Invoice, DiscountTerms.Terms(lineOff, null));
    }

    [Fact]
    public void A_quote_speaks_of_each_invoice_s_due_date_and_the_clause_is_never_doubled()
    {
        var quote = Invoice(10m) with { Kind = DocumentKind.Quote };
        Assert.Equal(DiscountTerms.Quote, DiscountTerms.Terms(quote, null));
        Assert.Equal(DiscountTerms.Quote, DiscountTerms.Terms(quote, DiscountTerms.Quote));
    }

    [Fact]
    public void The_pdf_carries_it()
    {
        var stored = Samples.Stored(Invoice(10m));
        Assert.StartsWith(DiscountTerms.Invoice, DocumentSheets.Build(stored, new MailBrand(), null).Terms);
    }
}

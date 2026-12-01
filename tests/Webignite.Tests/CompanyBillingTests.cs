using Webignite.Core.People;

namespace Webignite.Tests;

/// <summary>Each company billing its own way: currency, VAT, numbering, and the company switch.</summary>
public sealed class CompanyBillingTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 31, 9, 0, 0, TimeSpan.Zero);

    private static readonly Company Studio = new("studio", "Mercer Studio Ltd", "purple");

    private static readonly Company Homes = new("homes", "Northfield Homes Ltd", "orange")
    {
        Currency = "EUR", VatRegistered = true, VatRate = 20m, QuotePrefix = "NHQ-", InvoicePrefix = "NH-",
    };

    private static Document Invoice(Company? company, params Line[] lines) =>
        DocumentDefaults.Complete(Samples.NewInvoice(lines), Samples.Settings, Samples.Today, company);

    [Fact]
    public void A_company_that_is_not_vat_registered_bills_without_vat_in_the_usual_currency()
    {
        var doc = Invoice(Studio, Samples.Priced("Design", 1, 1000m));
        Assert.Equal(("studio", Samples.Settings.Currency, (decimal?)null, 0m, 1000m), (doc.CompanyId, doc.Currency, doc.VatRate, doc.TaxTotal, doc.Total));
        Assert.Empty(DocumentValidator.Validate(doc));
        Assert.Equal("NONE", CompanyBilling.XeroTaxType(Studio));
    }

    [Fact]
    public void A_vat_registered_company_adds_vat_at_its_rate_in_its_own_currency()
    {
        var doc = Invoice(Homes, Samples.Priced("Groundworks", 1, 1750m));
        Assert.Equal(("homes", "EUR", (decimal?)20m, 350m, 2100m), (doc.CompanyId, doc.Currency, doc.VatRate, doc.TaxTotal, doc.Total));
        Assert.Empty(DocumentValidator.Validate(doc));
        Assert.Equal("OUTPUT2", CompanyBilling.XeroTaxType(Homes));
    }

    [Fact]
    public void Vat_is_rounded_line_by_line_as_xero_does()
    {
        // 0.126 VAT on each line rounds to 0.13 twice; on the 1.26 total it would be 0.25.
        var doc = Invoice(Homes, Samples.Priced("Fixings", 1, 0.63m), Samples.Priced("Fixings", 1, 0.63m));
        Assert.Equal(0.26m, doc.TaxTotal);
        Assert.Equal(1.52m, doc.Total);
    }

    [Fact]
    public void A_whole_document_discount_takes_its_vat_off_too()
    {
        var doc = Invoice(Homes, Samples.Priced("Roof", 1, 1000m)) with { DocumentDiscountPercent = 10m, Subtotal = null, Total = null, TaxTotal = null };
        doc = DocumentDefaults.Complete(doc, Samples.Settings, Samples.Today);
        Assert.Equal((180m, 1080m), (doc.TaxTotal!.Value, doc.Total!.Value));
        Assert.Empty(DocumentValidator.Validate(doc));
    }

    [Fact]
    public void Vat_on_a_document_from_a_company_without_vat_is_refused()
    {
        var doc = Invoice(Studio, Samples.Priced("Design", 1, 1000m)) with { TaxTotal = 200m, Total = 1200m };
        Assert.Contains(DocumentValidator.Validate(doc), p => p.Contains("isn't VAT registered", StringComparison.Ordinal));
    }

    [Fact]
    public void Vat_that_does_not_match_the_rate_is_refused()
    {
        var doc = Invoice(Homes, Samples.Priced("Groundworks", 1, 1000m)) with { TaxTotal = 150m, Total = 1150m };
        Assert.Contains(DocumentValidator.Validate(doc), p => p.Contains("doesn't match", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_company_counts_its_own_numbers()
    {
        StoredDocument Numbered(string id, string companyId, string number) =>
            Samples.InXero(id).WithXero(x => x with { Number = number }) is var d ? d with { Document = d.Document with { CompanyId = companyId } } : d;
        StoredDocument[] all = [Numbered("a", "studio", "INV-0412"), Numbered("b", "homes", "NH-0007")];

        Assert.Equal("INV-0413", CompanyBilling.NextNumber(DocumentKind.Invoice, all, Studio, null));
        Assert.Equal("NH-0008", CompanyBilling.NextNumber(DocumentKind.Invoice, all, Homes, null));
        Assert.Equal("NHQ-0001", CompanyBilling.NextNumber(DocumentKind.Quote, all, Homes, null));
    }

    [Fact]
    public void Invoices_from_before_companies_count_in_the_run_so_no_number_is_used_twice()
    {
        var fromXero = Samples.InXero("old").WithXero(x => x with { Number = "INV-1055" });
        Assert.Equal("INV-1056", CompanyBilling.NextNumber(DocumentKind.Invoice, [fromXero], Studio, null));
        var draft = Samples.Stored(Invoice(Studio, Samples.Priced("Design", 1, 500m)));
        Assert.Equal("INV-1056", CompanyBilling.Issue(draft, [fromXero, draft], Now, Studio, null)!.Own!.Number);
    }

    [Fact]
    public void Issuing_numbers_a_draft_in_its_company_s_run()
    {
        var earlier = Samples.InXero("x").WithXero(x => x with { Number = "INV-0107" });
        var draft = Samples.Stored(Invoice(Homes, Samples.Priced("Groundworks", 1, 500m)));
        var issued = CompanyBilling.Issue(draft, [earlier, draft], Now, Homes, null)!;
        Assert.Equal("NH-0001", issued.Own!.Number);
    }

    [Fact]
    public void A_new_document_with_no_company_works_as_before()
    {
        var doc = Invoice(null, Samples.Priced("Design", 1, 1000m));
        Assert.Equal(((string?)null, (decimal?)null, 1000m), (doc.CompanyId, doc.VatRate, doc.Total));
    }

    [Fact]
    public void The_company_switch_shows_all_or_one()
    {
        Assert.True(CompanyBilling.Passes("homes", null));
        Assert.True(CompanyBilling.Passes("homes", "homes"));
        Assert.False(CompanyBilling.Passes("studio", "homes"));
        Assert.False(CompanyBilling.Passes(null, "homes"));
    }

    [Fact]
    public void A_company_s_currency_falls_back_to_the_one_in_settings()
    {
        Assert.Equal("GBP", CompanyBilling.Currency(Studio, "GBP"));
        Assert.Equal("EUR", CompanyBilling.Currency(Homes, "GBP"));
        Assert.Null(CompanyBilling.VatRate(Studio));
        Assert.Null(CompanyBilling.VatRate(Homes with { VatRate = 0 }));
    }

    [Fact]
    public void The_sheet_shows_vat_and_the_vat_number_in_the_company_s_currency()
    {
        var stored = Samples.Stored(Invoice(Homes, Samples.Priced("Groundworks", 1, 1750m)));
        var sheet = DocumentSheets.Build(stored, new MailBrand { CompanyName = "Northfield Homes Ltd" }, null, "GB 987 6543 21");
        Assert.Contains(sheet.Totals, t => t.Label == "VAT (20%)" && t.Value.Contains("350.00", StringComparison.Ordinal));
        Assert.Contains(sheet.Totals, t => t.Label == "Total" && t.Value.Contains('€'));
        Assert.Contains("VAT number GB 987 6543 21", sheet.From);
    }
}

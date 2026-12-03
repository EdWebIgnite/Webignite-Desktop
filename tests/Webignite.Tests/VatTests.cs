using Webignite.Core.Clients;
using Webignite.Core.People;

namespace Webignite.Tests;

public class VatTests
{
    private static readonly DocumentSettings Registered = new() { Vat = new VatRegistration { From = new DateOnly(2026, 11, 1), Number = "4123456789" } };

    private static Document Invoice(DateOnly date, Customer? customer = null) =>
        Samples.NewInvoice(Samples.Priced("Hosting", 1, 1000m)) with { Date = date, Customer = customer ?? new Customer { Name = "Acme" } };

    [Fact]
    public void Not_registered_means_no_vat()
    {
        var doc = DocumentDefaults.Complete(Invoice(Samples.Today), Samples.Settings, Samples.Today);
        Assert.Equal((null, 0m, 1000m), (doc.VatRate, doc.TaxTotal!.Value, doc.Total!.Value));
    }

    [Fact]
    public void A_document_dated_before_the_registration_carries_no_vat()
    {
        var doc = DocumentDefaults.Complete(Invoice(new DateOnly(2026, 10, 31)), Registered, Samples.Today);
        Assert.Null(doc.VatRate);
        Assert.Equal(1000m, doc.Total);
    }

    [Fact]
    public void From_the_registration_date_vat_is_added_at_15_percent()
    {
        var doc = DocumentDefaults.Complete(Invoice(new DateOnly(2026, 11, 1)), Registered, Samples.Today);
        Assert.Equal((15m, 150m, 1150m), (doc.VatRate, doc.TaxTotal!.Value, doc.Total!.Value));
        Assert.Empty(DocumentValidator.Validate(doc));
    }

    [Fact]
    public void A_zero_rated_customer_gets_vat_at_0_percent()
    {
        var doc = DocumentDefaults.Complete(Invoice(new DateOnly(2026, 12, 1), new Customer { Name = "Overseas Ltd", ZeroRated = true }), Registered, Samples.Today);
        Assert.Equal((0m, 0m, 1000m), (doc.VatRate, doc.TaxTotal!.Value, doc.Total!.Value));
        Assert.Empty(DocumentValidator.Validate(doc));
    }

    [Fact]
    public void Zero_rating_means_nothing_before_registration() =>
        Assert.Null(DocumentDefaults.Complete(Invoice(Samples.Today, new Customer { Name = "Overseas Ltd", ZeroRated = true }), Samples.Settings, Samples.Today).VatRate);

    [Fact]
    public void A_company_registered_later_charges_vat_only_from_its_date()
    {
        var company = new Company("homes", "Northfield Homes", "blue") { VatRegistered = true, VatFrom = new DateOnly(2026, 11, 1) };
        var before = DocumentDefaults.Complete(Invoice(new DateOnly(2026, 10, 1)), Samples.Settings, Samples.Today, company);
        var after = DocumentDefaults.Complete(Invoice(new DateOnly(2026, 11, 2)), Samples.Settings, Samples.Today, company);
        Assert.Equal((null, 15m), (before.VatRate, after.VatRate));
    }

    [Fact]
    public void A_drafted_invoice_takes_the_clients_vat_details_and_zero_rating()
    {
        var client = new Client { Id = "c", Name = "Overseas Ltd", VatNumber = " GB123 ", ZeroRated = true };
        var drafted = DocumentDefaults.Complete(Invoice(new DateOnly(2026, 12, 1), new Customer { Name = "Overseas Ltd" }), Registered, Samples.Today);
        var doc = VatRules.ForClient(drafted, client);
        Assert.Equal(("GB123", true), (doc.Customer.VatNumber, doc.Customer.ZeroRated));
        Assert.Equal((0m, 0m, 1000m), (doc.VatRate, doc.TaxTotal!.Value, doc.Total!.Value));
        Assert.Empty(DocumentValidator.Validate(doc));
    }

    [Fact]
    public void A_local_client_keeps_the_standard_rate()
    {
        var drafted = DocumentDefaults.Complete(Invoice(new DateOnly(2026, 12, 1)), Registered, Samples.Today);
        var doc = VatRules.ForClient(drafted, new Client { Id = "c", Name = "Acme", VatNumber = "4987654321" });
        Assert.Equal((15m, 1150m, "4987654321"), (doc.VatRate, doc.Total!.Value, doc.Customer.VatNumber));
    }

    [Theory]
    [InlineData("4123456789", true)]
    [InlineData("412 345 6789", true)]
    [InlineData("", true)]
    [InlineData("5123456789", false)]
    [InlineData("412345678", false)]
    public void A_sars_vat_number_is_ten_digits_starting_with_4(string number, bool fine) =>
        Assert.Equal(fine, VatRules.CheckNumber(number) is null);
}

public class ClientVatFactsTests
{
    [Fact]
    public void A_zero_rated_client_says_so_with_their_vat_number()
    {
        var facts = ClientFacts.Of(new Client { Id = "c", Name = "Overseas Ltd", VatNumber = "GB123", ZeroRated = true });
        Assert.Contains(new ClientFact("VAT number", "GB123"), facts);
        Assert.Contains(new ClientFact("VAT", "Zero-rated, outside South Africa"), facts);
    }
}

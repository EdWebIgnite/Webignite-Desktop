namespace Webignite.Core.Documents;

public static class DocumentDefaults
{
    /// <summary>
    /// A draft brought in from a spreadsheet, once it is changed here: a draft like any other from then on, with its
    /// totals worked out from the lines rather than kept as they came in. Anything else is returned as it is.
    /// </summary>
    public static Document TakenInHand(Document document) => document.Origin != DocumentOrigin.Import ? document : document with
    {
        Origin = DocumentOrigin.New,
        Lines = [.. document.Lines.Select(l => l with { SourceLineTotal = null })],
        Subtotal = null, TaxTotal = null, Total = null, AmountPaid = null, BalanceDue = null,
    };

    /// <summary>Days typed for "due after" or "expires after": a whole number from 0 to 365, else null.</summary>
    public static int? ParseDays(string? text) =>
        int.TryParse(text?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var days)
        && days is >= 0 and <= 365 ? days : null;

    /// <summary>
    /// When a quote stays valid until, as it goes to the client: <paramref name="days"/> from the day it's sent, unless
    /// someone picked another date by hand (one that isn't the default worked out from the quote's own date).
    /// </summary>
    public static DateOnly QuoteExpiryOnSending(DateOnly? expiry, DateOnly? quoteDate, DateOnly sent, int days) =>
        expiry is { } picked && quoteDate is { } made && picked != made.AddDays(days) && picked > sent ? picked : sent.AddDays(days);

    /// <summary>
    /// Fills in what nobody should have to type on a new quote or invoice: today's date, the currency,
    /// the due or expiry date from settings, and the totals from the lines. Imported documents are
    /// returned unchanged, because their figures must match the source exactly.
    /// </summary>
    public static Document Complete(Document document, DocumentSettings settings, DateOnly today) =>
        Complete(document, settings, today, null);

    /// <summary>
    /// The same for a company's document: its currency and, when it is VAT registered, VAT at its rate
    /// (<see cref="CompanyBilling"/>). A document with no company, or one not found, carries Webignite's own VAT from
    /// the date in Settings (<see cref="VatRules"/>). A zero-rated customer gets 0%.
    /// </summary>
    public static Document Complete(Document document, DocumentSettings settings, DateOnly today, People.Company? company)
    {
        if (document.Origin != DocumentOrigin.New)
            return document;

        var date = document.Date ?? today;
        if (company is not null)
            document = CompanyBilling.Apply(document, company);
        // A company's document completed without the company to hand keeps the VAT it was given.
        var rate = company is not null ? CompanyBilling.VatRate(company, date)
            : document.CompanyId is not null ? document.VatRate
            : VatRules.RateOn(settings.Vat, date);
        rate = VatRules.ForCustomer(rate, document.Customer);
        document = document with { VatRate = rate };

        var days = document.Kind == DocumentKind.Quote ? settings.QuoteExpiryDays : settings.InvoiceDueDays;
        var subtotal = document.Subtotal ?? Money.Cents(document.LinesTotal());
        var withSubtotal = document with { Subtotal = subtotal };
        // Tax on a document without VAT is kept, so the validator refuses it rather than it quietly going.
        var tax = rate is not null ? CompanyBilling.Vat(withSubtotal) : document.TaxTotal ?? 0m;

        return withSubtotal with
        {
            Date = date,
            DueOrExpiryDate = document.DueOrExpiryDate ?? date.AddDays(days),
            Currency = string.IsNullOrWhiteSpace(document.Currency) ? settings.Currency : document.Currency,
            TaxTotal = tax,
            Total = rate is not null || document.Total is null ? Money.Cents(subtotal - withSubtotal.Discount() + tax) : document.Total,
        };
    }
}

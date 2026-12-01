namespace Webignite.Core.Documents;

public static class DocumentDefaults
{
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
    /// (<see cref="CompanyBilling"/>). A document with no company, or one not found, is completed as above.
    /// </summary>
    public static Document Complete(Document document, DocumentSettings settings, DateOnly today, People.Company? company)
    {
        if (document.Origin != DocumentOrigin.New)
            return document;
        if (company is not null)
            document = CompanyBilling.Apply(document with { CompanyId = company.Id }, company);

        var date = document.Date ?? today;
        var days = document.Kind == DocumentKind.Quote ? settings.QuoteExpiryDays : settings.InvoiceDueDays;
        var subtotal = document.Subtotal ?? Money.Cents(document.LinesTotal());
        var withSubtotal = document with { Subtotal = subtotal };
        var tax = document.VatRate is not null ? CompanyBilling.Vat(withSubtotal) : document.TaxTotal ?? 0m;

        return withSubtotal with
        {
            Date = date,
            DueOrExpiryDate = document.DueOrExpiryDate ?? date.AddDays(days),
            Currency = string.IsNullOrWhiteSpace(document.Currency) ? settings.Currency : document.Currency,
            TaxTotal = tax,
            Total = document.VatRate is not null || document.Total is null ? Money.Cents(subtotal - withSubtotal.Discount() + tax) : document.Total,
        };
    }
}

using Webignite.Core.Clients;

namespace Webignite.Core.Documents;

/// <summary>
/// How often SARS wants a VAT return. Category A files every two months for periods ending in odd months (January,
/// March and so on), B every two months for periods ending in even months, and C every month.
/// </summary>
public enum VatCategory
{
    A,
    B,
    C,
}

/// <summary>Webignite's own VAT registration, set in Settings, Quotes and invoices. Not registered until a date is set.</summary>
public sealed record VatRegistration
{
    /// <summary>The day the registration took effect; null when not VAT registered.</summary>
    public DateOnly? From { get; init; }

    /// <summary>The VAT number SARS issued, printed on tax invoices.</summary>
    public string? Number { get; init; }

    /// <summary>The standard rate in percent: 15 unless SARS changes it.</summary>
    public decimal Rate { get; init; } = 15m;

    public VatCategory Category { get; init; } = VatCategory.A;
}

/// <summary>
/// Which VAT a new quote or invoice carries. Before the registration date, none. From it, the standard rate, or 0%
/// for a client marked zero-rated (one outside South Africa, whose services are exported). A document's
/// <see cref="Document.VatRate"/> of 0 means zero-rated, which still counts on the VAT return; null means no VAT at all.
/// </summary>
public static class VatRules
{
    /// <summary>The standard rate in South Africa, in percent.</summary>
    public const decimal SouthAfrica = 15m;

    /// <summary>A rate SARS could set: above 0 and up to 100.</summary>
    public static bool IsRate(decimal rate) => rate is > 0 and <= 100;

    /// <summary>The standard rate on <paramref name="date"/>, or null before the registration (or with none).</summary>
    public static decimal? RateOn(VatRegistration? registration, DateOnly date) =>
        registration is { From: { } from, Rate: var rate } && date >= from && IsRate(rate) ? rate : null;

    /// <summary>The rate for this customer: 0 when they are zero-rated and there is VAT at all.</summary>
    public static decimal? ForCustomer(decimal? rate, Customer customer) => rate is not null && customer.ZeroRated ? 0m : rate;

    /// <summary>The customer with the VAT details saved on their client, if the client is known.</summary>
    public static Customer Stamp(Customer customer, Client? client) =>
        client is null ? customer : customer with { VatNumber = Blank(client.VatNumber), ZeroRated = client.ZeroRated };

    /// <summary>
    /// A finished new document with its client's VAT details on it, zero-rated when the client is, with the totals
    /// worked out again. For drafts made without the client to hand, such as retainer and renewal invoices.
    /// </summary>
    public static Document ForClient(Document document, Client? client)
    {
        if (client is null || document.Origin != DocumentOrigin.New)
            return document;
        var stamped = document with { Customer = Stamp(document.Customer, client) };
        if (!client.ZeroRated || document.VatRate is not > 0)
            return stamped;
        var subtotal = stamped.Subtotal ?? Money.Cents(stamped.LinesTotal());
        return stamped with { VatRate = 0m, TaxTotal = 0m, Subtotal = subtotal, Total = Money.Cents(subtotal - stamped.Discount()) };
    }

    /// <summary>
    /// What is still missing or wrong before a VAT registration can be used, or null when it is complete: the day it
    /// took effect, a rate, and the number, which goes on every tax invoice. The same for the business and for a company.
    /// </summary>
    public static string? RegistrationProblem(DateOnly? from, decimal? rate, string? number) =>
        from is null ? "Pick the date the registration took effect, as on the SARS registration letter."
        : rate is not { } percent || !IsRate(percent) ? "Type the VAT rate as a number above 0 and up to 100, such as 15."
        : string.IsNullOrWhiteSpace(number) ? "Type the VAT number SARS issued: it goes on every tax invoice."
        : CheckNumber(number);

    /// <summary>Checks a VAT number as typed: SARS numbers are ten digits starting with 4. Null when it's fine or empty.</summary>
    public static string? CheckNumber(string? number) =>
        string.IsNullOrWhiteSpace(number) || IsSarsNumber(number) ? null : "A South African VAT number is ten digits starting with 4.";

    private static bool IsSarsNumber(string number)
    {
        var digits = number.Replace(" ", "", StringComparison.Ordinal);
        return digits.Length == 10 && digits[0] == '4' && digits.All(char.IsAsciiDigit);
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

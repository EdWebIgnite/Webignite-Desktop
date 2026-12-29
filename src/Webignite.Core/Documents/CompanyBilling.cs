using Webignite.Core.People;

namespace Webignite.Core.Documents;

/// <summary>
/// How each company bills: the currency its documents are in, whether they carry VAT and at what rate, its Xero tax
/// rate, and its own run of quote and invoice numbers. Whatever a company leaves empty comes from the app-wide setting,
/// so with no companies set up everything works as one business, as before.
/// </summary>
public static class CompanyBilling
{
    /// <summary>The company a document, bill or entry is from, if it names one that is set up.</summary>
    public static Company? Of(CompanySettings companies, string? id) => WhoFor.Of(companies, id);

    /// <summary>
    /// The company something for <paramref name="customer"/> belongs to when nobody picked one: <paramref name="known"/>
    /// when it names one, else the one that billed them last, else the only one set up. Null when it can't be told.
    /// </summary>
    public static Company? For(CompanySettings companies, IEnumerable<StoredDocument> documents, string? customer, string? known = null) =>
        For(companies, documents, [customer ?? ""], known);

    /// <summary>The same for a client who goes by several names (<see cref="Clients.ClientNames.All"/>).</summary>
    public static Company? For(CompanySettings companies, IEnumerable<StoredDocument> documents, IEnumerable<string> names, string? known = null) =>
        companies.Companies.Count == 0 ? null
        : Of(companies, known) ?? Of(companies, ForCustomer(documents, names)) ?? Only(companies);

    /// <summary>The company when just one is set up; null with none or several.</summary>
    public static Company? Only(CompanySettings companies) => companies.Companies is [{ } only] ? only : null;

    /// <summary>
    /// The company whose quotes and invoices are in a Xero organisation: the one set to it, else the one left on the
    /// organisation connected in Settings, when only one is. Null when it can't be told.
    /// </summary>
    public static Company? ForOrganisation(CompanySettings companies, string? tenantId)
    {
        var set = companies.Companies.Where(c => c.XeroTenantId is { } id && id == tenantId).ToList();
        var usual = companies.Companies.Where(c => c.XeroTenantId is null).ToList();
        return set is [{ } one] ? one : set.Count == 0 && usual is [{ } left] ? left : null;
    }

    /// <summary>
    /// Whose books hold what has no company, from before companies were set up: the first one's. So everything is
    /// counted once, not in each company's books and not in none.
    /// </summary>
    public static bool HoldsTheRest(CompanySettings companies, string? companyId) =>
        companies.Companies.Count == 0 || companies.Companies[0].Id == companyId;

    /// <summary>The currency a company bills in: its own, else the one in Settings.</summary>
    public static string Currency(Company? company, string fallback) =>
        company?.Currency is { Length: 3 } own ? own : fallback;

    /// <summary>The VAT number printed on a document that carries VAT: its company's, else the one in Settings.</summary>
    public static string? VatNumber(CompanySettings companies, string? companyId, DocumentSettings settings) =>
        Of(companies, companyId) is { } company ? company.VatNumber : settings.Vat.Number;

    /// <summary>The VAT rate its documents carry: its rate when VAT registered, else none.</summary>
    public static decimal? VatRate(Company? company) =>
        company is { VatRegistered: true } c && VatRules.IsRate(c.VatRate) ? c.VatRate : null;

    /// <summary>The VAT rate on a document of its dated <paramref name="date"/>: none before its registration took effect.</summary>
    public static decimal? VatRate(Company? company, DateOnly date) =>
        company?.VatFrom is { } from && date < from ? null : VatRate(company);

    /// <summary>The Xero tax rate on its lines: its sales rate when VAT registered, else NONE.</summary>
    public static string XeroTaxType(Company? company) =>
        VatRate(company) is not null && company!.XeroTaxType is { Length: > 0 } type ? type : "NONE";

    /// <summary>Xero's name for sales at 0%, to a client marked zero-rated.</summary>
    public const string XeroZeroRated = "ZERORATEDOUTPUT";

    /// <summary>
    /// The Xero tax rate for one document's lines, so Xero works out the VAT Ignis shows: none when it carries no VAT
    /// (dated before the registration), zero-rated at 0%, else the company's sales rate.
    /// </summary>
    public static string XeroTaxType(Company? company, Document document) =>
        document.VatRate switch { null => "NONE", 0 => VatRate(company) is null ? "NONE" : XeroZeroRated, _ => XeroTaxType(company) };

    /// <summary>
    /// Puts a company's currency and VAT on a new document, so a company switch changes both. One already from this
    /// company keeps the currency it was made in.
    /// </summary>
    public static Document Apply(Document doc, Company company) => doc with
    {
        CompanyId = company.Id,
        Currency = doc.CompanyId == company.Id && doc.Currency is { Length: 3 } ? doc.Currency
            : company.Currency is { Length: 3 } own ? own
            // Moved from another company, the currency was that one's: the usual one is filled in.
            : doc.CompanyId is null ? doc.Currency : null,
        VatRate = VatRate(company),
        TaxTotal = null,
    };

    /// <summary>
    /// The VAT on a document at its rate, worked out as Xero does with prices before VAT: each priced line and the
    /// whole-document discount rounded to the penny on its own, then added up. Nothing when it carries no VAT.
    /// </summary>
    public static decimal Vat(Document doc)
    {
        if (doc.VatRate is not { } rate)
            return 0m;
        var tax = doc.Lines.Where(l => l.IsPriced).Sum(l => Money.Cents(l.Amount() * rate / 100m));
        var discount = doc.Discount();
        if (discount != 0)
            tax -= Money.Cents(discount * rate / 100m);
        return Money.Cents(tax);
    }

    /// <summary>The company a customer is billed by: the one on their latest quote or invoice that has one, or null.</summary>
    public static string? ForCustomer(IEnumerable<StoredDocument> documents, string? customer) => ForCustomer(documents, [customer ?? ""]);

    /// <summary>The same for a client who goes by several names (<see cref="Clients.ClientNames.All"/>).</summary>
    public static string? ForCustomer(IEnumerable<StoredDocument> documents, IEnumerable<string> names)
    {
        var keys = names.Select(Clients.ClientDirectory.Key).Where(k => k.Length > 0).ToHashSet(StringComparer.Ordinal);
        return keys.Count == 0 ? null
            : documents.Where(d => d.Document.CompanyId is not null && keys.Contains(Clients.ClientDirectory.Key(d.Document.Customer.Name))).MaxBy(d => d.Updated)?.Document.CompanyId;
    }

    /// <summary>The start a company's numbers of this kind have, if it set one.</summary>
    public static string? Prefix(DocumentKind kind, Company? company) =>
        (kind == DocumentKind.Quote ? company?.QuotePrefix : company?.InvoicePrefix) is { Length: > 0 } p ? p.Trim() : null;

    /// <summary>
    /// The next number for a company's quote or invoice. Each company counts its own documents only, so Mercer Studio
    /// and Northfield Homes each have their own run. A company with its own prefix starts that run at 0001; otherwise
    /// the number set in Settings, or the one after the highest it has used. Documents with no company (from before
    /// companies were set up, or read in from Xero) count in every company's run, so a number is never used twice.
    /// </summary>
    public static string NextNumber(DocumentKind kind, IEnumerable<StoredDocument> all, Company? company, string? fromSettings)
    {
        var id = company?.Id;
        var mine = all.Where(s => s.Document.CompanyId == id || s.Document.CompanyId is null);
        var from = Prefix(kind, company) is { } prefix ? prefix + "0001" : fromSettings;
        return OwnInvoicing.NextNumber(kind, mine, from);
    }

    /// <summary>Makes a company's draft final here, numbered in that company's own run (<see cref="OwnInvoicing.Issue"/>).</summary>
    public static StoredDocument? Issue(StoredDocument s, IReadOnlyCollection<StoredDocument> all, DateTimeOffset now, Company? company, string? fromSettings, int? quoteExpiryDays = null,
        string? given = null)
    {
        var id = company?.Id;
        var mine = all.Where(o => o.Document.CompanyId == id || o.Document.CompanyId is null || o.Id == s.Id).ToList();
        return OwnInvoicing.Issue(s, mine, now, Prefix(s.Document.Kind, company) is { } prefix ? prefix + "0001" : fromSettings, quoteExpiryDays, given);
    }

    /// <summary>Whether something from <paramref name="companyId"/> passes the company switch: null shows all.</summary>
    public static bool Passes(string? companyId, string? filter) => WhoFor.Passes(null, companyId, null, filter);
}

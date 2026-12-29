using Webignite.Core.Documents;
using Webignite.Core.People;

namespace Webignite.Core.Finance;

/// <summary>
/// Which currency money on the Money page is in. Amounts in different currencies can't be added up, so the totals, the
/// reports and the books count one currency, that of the company picked (or the app's), and say what they leave out.
/// </summary>
public static class MoneyCurrency
{
    /// <summary>A company's own currency, else the app's.</summary>
    public static string OfCompany(CompanySettings companies, string? companyId) => Money.CurrencyOf(WhoFor.Of(companies, companyId)?.Currency);

    /// <summary>
    /// The currency a page's totals are in: the picked company's, or with all of them showing the one they share, else
    /// the app's.
    /// </summary>
    public static string Page(CompanySettings companies, string? companyId)
    {
        var used = companyId is null ? companies.Companies.Select(c => OfCompany(companies, c.Id)).Distinct().ToList() : [];
        return used.Count == 1 ? used[0] : OfCompany(companies, companyId);
    }

    /// <summary>The entries of every company together in <see cref="Page"/>'s currency, and that currency, for a figure outside the Money page.</summary>
    public static (IReadOnlyList<MoneyEntry> Entries, string Currency) Together(IEnumerable<MoneyEntry> entries, CompanySettings companies) =>
        (In(entries, companies, Page(companies, null)), Page(companies, null));

    /// <summary>An entry's currency: its own when it was made from an invoice, else its company's, else the app's.</summary>
    public static string Of(MoneyEntry entry, CompanySettings companies) =>
        entry.Currency is { Length: 3 } own ? Money.CurrencyOf(own) : OfCompany(companies, entry.CompanyId);

    /// <summary>The entries in this currency.</summary>
    public static IReadOnlyList<MoneyEntry> In(IEnumerable<MoneyEntry> entries, CompanySettings companies, string currency) =>
        [.. entries.Where(e => Of(e, companies) == currency)];

    /// <summary>The quotes and invoices in this currency.</summary>
    public static IReadOnlyList<StoredDocument> In(IEnumerable<StoredDocument> documents, string currency) =>
        [.. documents.Where(d => Money.CurrencyOf(d.Document.Currency) == currency)];

    /// <summary>"$200.00 in and €20.00 out in other currencies isn't counted." Empty when it is all in this currency.</summary>
    public static string OtherLine(IEnumerable<MoneyEntry> entries, CompanySettings companies, string currency)
    {
        var other = entries.Where(e => !Ledger.IsPersonal(e) && !e.ClientCredit).Select(e => (Entry: e, Currency: Of(e, companies))).Where(e => e.Currency != currency).ToList();
        string? Sum(EntryKind kind, string way) => other.Where(e => e.Entry.Kind == kind).ToList() is { Count: > 0 } some
            ? $"{Money.ShowSum(some.Select(e => (e.Entry.Amount, (string?)e.Currency)))} {way}" : null;
        var parts = new[] { Sum(EntryKind.Received, "in"), Sum(EntryKind.Expense, "out") }.OfType<string>().ToList();
        return parts.Count == 0 ? "" : $"{string.Join(" and ", parts)}, in another currency, isn't counted.";
    }
}

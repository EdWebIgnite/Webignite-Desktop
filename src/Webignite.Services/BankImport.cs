using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// Bringing in a bank statement: the lines not brought in before, each with what it most likely is, and then what
/// the person confirmed, recorded where it belongs. Nothing is recorded without their yes.
/// </summary>
public sealed class BankImport(LocalStore store, DocumentService documents)
{
    /// <summary>The statement's new lines, newest first, each with its suggested match.</summary>
    /// <remarks>
    /// Only what is in the bank account's currency can match, once it is known which: <paramref name="companyId"/>'s, the
    /// company whose statement it is, or the app's with no companies.
    /// </remarks>
    public IReadOnlyList<(BankLine Line, BankMatch Match)> Prepare(BankStatement statement, BankSettings settings,
        Webignite.Core.People.CompanySettings? companies = null, string? companyId = null)
    {
        var fresh = BankStatements.New(statement.Lines, settings.Seen.ToHashSet(StringComparer.Ordinal));
        if (fresh.Count == 0)
            return [];
        var from = fresh.Min(l => l.Date).AddDays(-BankMatching.DaysApart);
        var to = fresh.Max(l => l.Date).AddDays(BankMatching.DaysApart);
        var entries = store.ListEntries(from, to);
        var invoices = documents.List().Where(d => d.Document.Kind == DocumentKind.Invoice).ToList();
        var bills = store.ListSupplierBills();
        companies ??= new Webignite.Core.People.CompanySettings();
        if (companyId is not null || companies.Companies.Count == 0)
        {
            var currency = MoneyCurrency.OfCompany(companies, companyId);
            entries = MoneyCurrency.In(entries, companies, currency);
            invoices = [.. MoneyCurrency.In(invoices, currency)];
            bills = [.. bills.Where(b => MoneyCurrency.OfCompany(companies, b.CompanyId) == currency)];
        }
        return [.. BankMatching.SuggestAll(fresh, invoices, bills, entries, settings.Rules).OrderByDescending(m => m.Line.Date)];
    }

    /// <summary>
    /// Records one confirmed line: an invoice paid (its payment on the invoice when it was made here, else money
    /// received naming it), a bill paid, or new money in or out. Returns what was done, in a few words. The statement's
    /// own text is kept on the entry (<see cref="MoneyEntry.Original"/>) whenever it is given another name, by a bank
    /// rule, the person or the invoice's client; with no name given, the statement's text is the name.
    /// New money in or out belongs to <paramref name="companyId"/>, the company whose statement it is.
    /// </summary>
    public string Apply(BankLine line, BankMatch match, string? category, string? party, DateTimeOffset now, string? companyId = null)
    {
        var amount = Math.Abs(line.Amount);
        switch (match.Kind)
        {
            case BankMatchKind.Invoice when match.Id is { } id && documents.Get(id) is { } invoice:
            {
                var number = OwnInvoicing.NumberOf(invoice);
                string? documentId = null;
                var paying = amount;
                if (invoice.Status == DocumentStatus.Issued)
                {
                    // What it pays goes by the day on the statement: a discount that lapsed before the statement was
                    // brought in comes back for a payment made in time, and the rest is credit, not a payment turned away.
                    paying = ClientCredit.Split(invoice, amount, line.Date).Pays;
                    // Linked only when the payment went on: Change hands the invoice back unchanged when it was turned away
                    // (voided or paid meanwhile, or a statement dated ahead of today).
                    StoredDocument? recorded = null;
                    if (paying > 0)
                        documents.Change(id, s => recorded = OwnInvoicing.Record(s, paying, line.Date, "Bank", now));
                    if (recorded is not null)
                        documentId = id;
                }
                // Linked to the invoice, the entry is only what paid it: the books take that from the invoice. More than was
                // owed is held as credit for the client, to set against their next invoice or pay back, not lost or taken as income.
                var linked = documentId is null ? amount : paying;
                store.SaveEntry(new MoneyEntry
                {
                    Id = MoneyEntry.NewId(), Kind = EntryKind.Received, Date = line.Date, Amount = linked, Party = invoice.Document.Customer.Name,
                    Original = MoneyEntry.OriginalFor(line.Description, invoice.Document.Customer.Name), Note = number, DocumentId = documentId, CompanyId = invoice.Document.CompanyId,
                    Currency = invoice.Document.Currency, Created = now,
                });
                if (documentId is not null && amount > paying)
                {
                    store.SaveEntry(ClientCredit.Keep(invoice.Document.Customer.Name, amount - paying, line.Date, invoice.Document.CompanyId,
                        $"Paid more than {number} owed", now, line.Description, invoice.Document.Currency));
                    return $"{number} paid, with {Money.Show(amount - paying, invoice.Document.Currency)} more than it owed held as credit for {invoice.Document.Customer.Name}";
                }
                // Made here but the payment didn't go on: it is money received naming the invoice, not a payment on it.
                return invoice.Status == DocumentStatus.Issued && documentId is null ? $"Money received, not put on {number}"
                    : documentId is null ? $"Money received for {number}. Xero isn't told" : $"{number} paid";
            }
            case BankMatchKind.Bill when match.Id is { } id && store.GetSupplierBill(id) is { } bill && SupplierBills.Pay(bill, line.Date, now) is { } paid:
                store.SavePaidBill(paid.Bill, paid.Expense with { Original = MoneyEntry.OriginalFor(line.Description, paid.Expense.Party) });
                return $"Bill from {bill.Supplier} paid";
            case BankMatchKind.AlreadyEntered:
                return "Already in";
            default:
                var name = string.IsNullOrWhiteSpace(party) ? (line.Description.Length > 0 ? line.Description.Trim() : null) : party.Trim();
                store.SaveEntry(new MoneyEntry
                {
                    Id = MoneyEntry.NewId(), Kind = line.IsIn ? EntryKind.Received : EntryKind.Expense, Date = line.Date, Amount = amount,
                    Party = name, Original = MoneyEntry.OriginalFor(line.Description, name), Category = line.IsIn ? null : category ?? "Other", CompanyId = companyId, Created = now,
                });
                return line.IsIn ? "Money in added" : "Expense added";
        }
    }
}

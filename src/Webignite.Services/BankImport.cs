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
    public IReadOnlyList<(BankLine Line, BankMatch Match)> Prepare(BankStatement statement, BankSettings settings)
    {
        var fresh = BankStatements.New(statement.Lines, settings.Seen.ToHashSet(StringComparer.Ordinal));
        if (fresh.Count == 0)
            return [];
        var from = fresh.Min(l => l.Date).AddDays(-BankMatching.DaysApart);
        var to = fresh.Max(l => l.Date).AddDays(BankMatching.DaysApart);
        var entries = store.ListEntries(from, to);
        var invoices = documents.List().Where(d => d.Document.Kind == DocumentKind.Invoice).ToList();
        var bills = store.ListSupplierBills();
        return [.. fresh.OrderByDescending(l => l.Date).Select(l => (l, BankMatching.Suggest(l, invoices, bills, entries, settings.Rules)))];
    }

    /// <summary>
    /// Records one confirmed line: an invoice paid (its payment on the invoice when it was made here, else money
    /// received naming it), a bill paid, or new money in or out. Returns what was done, in a few words. The statement's
    /// own text is kept on the entry (<see cref="MoneyEntry.Original"/>) whenever it is given another name, by a bank
    /// rule, the person or the invoice's client; with no name given, the statement's text is the name.
    /// </summary>
    public string Apply(BankLine line, BankMatch match, string? category, string? party, DateTimeOffset now)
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
                    paying = Math.Min(amount, OwnInvoicing.Due(invoice));
                    if (paying > 0 && documents.Change(id, s => OwnInvoicing.Record(s, paying, line.Date, "Bank", now)) is not null)
                        documentId = id;
                }
                // Linked to the invoice, the entry is only what paid it: the books take that from the invoice. More than was
                // owed is kept as an entry of its own, so it is in the bank and the books, not lost.
                var linked = documentId is null ? amount : paying;
                store.SaveEntry(new MoneyEntry
                {
                    Id = MoneyEntry.NewId(), Kind = EntryKind.Received, Date = line.Date, Amount = linked, Party = invoice.Document.Customer.Name,
                    Original = MoneyEntry.OriginalFor(line.Description, invoice.Document.Customer.Name), Note = number, DocumentId = documentId, CompanyId = invoice.Document.CompanyId, Created = now,
                });
                if (documentId is not null && amount > paying)
                {
                    store.SaveEntry(new MoneyEntry
                    {
                        Id = MoneyEntry.NewId(), Kind = EntryKind.Received, Date = line.Date, Amount = Money.Cents(amount - paying), Party = invoice.Document.Customer.Name,
                        Original = MoneyEntry.OriginalFor(line.Description, invoice.Document.Customer.Name), Note = $"Paid more than {number} owed",
                        CompanyId = invoice.Document.CompanyId, Created = now,
                    });
                    return $"{number} paid, with {Money.Show(amount - paying, invoice.Document.Currency)} more than it owed kept as money received";
                }
                return $"{number} paid";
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
                    Party = name, Original = MoneyEntry.OriginalFor(line.Description, name), Category = line.IsIn ? null : category ?? "Other", Created = now,
                });
                return line.IsIn ? "Money in added" : "Expense added";
        }
    }
}

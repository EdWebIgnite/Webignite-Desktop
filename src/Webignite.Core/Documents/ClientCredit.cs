using Webignite.Core.Finance;

namespace Webignite.Core.Documents;

/// <summary>
/// Money a client paid more than they owed, held for them instead of booked as income: it is owed back to them until
/// it is set against their next invoice made here or paid back. Kept as money entries marked
/// <see cref="MoneyEntry.ClientCredit"/> (in when kept, out when refunded) and as invoice payments marked
/// <see cref="OwnPayment.FromCredit"/> when used. Clients are matched by name, as statements match them.
/// </summary>
public static class ClientCredit
{
    /// <summary>The category a refund of credit is filed under on the money page.</summary>
    public const string RefundCategory = "Refund to client";

    /// <summary>
    /// How much credit the client has with the company: kept, less refunded, less used on invoices. With
    /// <paramref name="companyId"/> null, everything for the client; otherwise that company's and what has none.
    /// </summary>
    public static decimal Held(string client, string? companyId, IEnumerable<MoneyEntry> money, IEnumerable<StoredDocument> documents) =>
        Held([client], companyId, money, documents);

    /// <summary>The same for a client who was renamed: credit kept or used under any of the names is theirs.</summary>
    public static decimal Held(IEnumerable<string> names, string? companyId, IEnumerable<MoneyEntry> money, IEnumerable<StoredDocument> documents)
    {
        var keys = names.Select(Statements.Key).Where(k => k.Length > 0).ToHashSet(StringComparer.Ordinal);
        if (keys.Count == 0)
            return 0;
        bool Mine(string? id) => companyId is null || id is null || id == companyId;
        var credits = money.Where(m => m.ClientCredit && Mine(m.CompanyId) && keys.Contains(Statements.Key(m.Party ?? ""))).ToList();
        var kept = credits.Where(m => m.Kind == EntryKind.Received).Sum(m => m.Amount);
        var refunded = credits.Where(m => m.Kind == EntryKind.Expense).Sum(m => m.Amount);
        var used = documents.Where(d => d.Own is not null && Mine(d.Document.CompanyId) && keys.Contains(Statements.Key(d.Document.Customer.Name)))
            .SelectMany(d => d.Own!.Payments).Where(p => p.FromCredit).Sum(p => p.Amount);
        return Math.Max(0, Money.Cents(kept - refunded - used));
    }

    /// <summary>The money entry that keeps an amount as credit for the client, e.g. what they paid over an invoice.</summary>
    public static MoneyEntry Keep(string client, decimal amount, DateOnly date, string? companyId, string? note, DateTimeOffset now, string? original = null) => new()
    {
        Id = MoneyEntry.NewId(), Kind = EntryKind.Received, Date = date, Amount = Money.Cents(amount), Party = client,
        Original = MoneyEntry.OriginalFor(original, client), Note = note, ClientCredit = true, CompanyId = companyId, Created = now,
    };

    /// <summary>Why a refund can't be made as typed, or null when it can.</summary>
    public static string? CheckRefund(decimal? amount, DateOnly? date, decimal held, DateOnly today, string? currency = null) =>
        amount is null ? "Type the amount paid back, like 500 or 1 250.50."
        : amount <= 0 ? $"Type an amount above {Money.Show(0, currency)}."
        : amount > held ? $"That's more than the {Money.Show(held, currency)} credit they have."
        : date is null ? "Pick the day it was paid back."
        : date > today ? "The day it was paid back can't be in the future."
        : null;

    /// <summary>The money entry for credit paid back to the client.</summary>
    public static MoneyEntry Refund(string client, decimal amount, DateOnly date, string? companyId, DateTimeOffset now) => new()
    {
        Id = MoneyEntry.NewId(), Kind = EntryKind.Expense, Date = date, Amount = Money.Cents(amount), Party = client,
        Category = RefundCategory, Note = "Credit paid back", ClientCredit = true, CompanyId = companyId, Created = now,
    };

    /// <summary>How much of the credit would go on the invoice paid on the day: all of it, or just what is owed.</summary>
    public static decimal ToUse(StoredDocument invoice, decimal held, DateOnly date) =>
        OwnInvoicing.CanRecord(invoice) ? Math.Max(0, Math.Min(held, OwnInvoicing.OwedOn(invoice, date, held))) : 0;

    /// <summary>The invoice with the client's credit set against it, as a payment from credit. Null when none can be used.</summary>
    public static StoredDocument? Use(StoredDocument invoice, decimal held, DateOnly date, DateTimeOffset now) =>
        ToUse(invoice, held, date) is > 0 and var amount ? OwnInvoicing.Record(invoice, amount, date, "From credit held", now, fromCredit: true) : null;

    /// <summary>
    /// A payment of more than the invoice owes, split: what pays it, and what is over, to keep as credit. The day
    /// decides what is owed, as a discount for paying on time may hold.
    /// </summary>
    public static (decimal Pays, decimal Over) Split(StoredDocument invoice, decimal amount, DateOnly date)
    {
        var owed = Math.Max(0, OwnInvoicing.OwedOn(invoice, date, amount));
        return amount > owed ? (owed, Money.Cents(amount - owed)) : (amount, 0);
    }
}

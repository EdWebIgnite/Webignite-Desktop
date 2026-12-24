using Webignite.Core.Documents;

namespace Webignite.Core.Books;

/// <summary>
/// The books for quotes and invoices made in Webignite, worked out from them so they can never disagree: an invoice
/// is owed by the client and earned (split across income accounts by what each line was for), a payment moves it
/// into the bank, a credit note takes it back off, and a void undoes the invoice on the day it was voided. Quotes
/// don't touch the books. Nothing here is typed or stored; change the invoice and the books follow.
/// </summary>
public static class Postings
{
    /// <summary>The income account a line goes to: hosting and domains, retainers and maintenance, else design and development.</summary>
    public static string IncomeFor(Line line)
    {
        var words = $"{line.Product} {line.Description}".ToLowerInvariant();
        if (words.Contains("hosting", StringComparison.Ordinal) || words.Contains("domain", StringComparison.Ordinal) || words.Contains("ssl", StringComparison.Ordinal))
            return "4100";
        if (words.Contains("retainer", StringComparison.Ordinal) || words.Contains("maintenance", StringComparison.Ordinal)
            || words.Contains("care plan", StringComparison.Ordinal) || words.Contains("monthly", StringComparison.Ordinal) || words.Contains("seo", StringComparison.Ordinal))
            return "4200";
        return "4000";
    }

    /// <summary>The journal entries one quote or invoice makes. Empty for quotes, drafts and ones in Xero.</summary>
    public static IReadOnlyList<JournalEntry> For(StoredDocument s, IReadOnlyCollection<Account> chart)
    {
        if (s.Status != DocumentStatus.Issued || s.Own is not { } own || s.Document.Kind != DocumentKind.Invoice)
            return [];
        var debtors = ChartOfAccounts.WithRole(chart, AccountRole.Debtors)!.Code;
        var bank = ChartOfAccounts.WithRole(chart, AccountRole.Bank)!.Code;
        var client = s.Document.Customer.Name;
        var number = own.Number;
        var date = s.Document.Date ?? DateOnly.FromDateTime(own.Issued.LocalDateTime);
        // A deposit is money held for the client until the work is invoiced, not income yet.
        var held = ChartOfAccounts.WithRole(chart, AccountRole.DepositsReceived)?.Code ?? "2400";
        var clientCredit = ChartOfAccounts.WithRole(chart, AccountRole.ClientCredit)?.Code ?? "2450";
        var income = s.DepositFor is null ? Income(s.Document) : [.. Income(s.Document).Select(i => (Account: held, i.Amount)).GroupBy(i => i.Account).Select(g => (g.Key, g.Sum(i => i.Amount)))];
        var total = income.Sum(i => i.Amount);
        var entries = new List<JournalEntry>();
        if (total > 0)
        {
            entries.Add(new JournalEntry
            {
                Id = $"invoice-{s.Id}", Date = date, Memo = $"Invoice {number}, {client}", Source = JournalSource.Invoice, SourceId = s.Id,
                Lines = [JournalLine.Dr(debtors, total, client), .. income.Select(i => Earned(i.Account, i.Amount, client))],
            });
        }
        // The final invoice takes its deposits off what the client owes: the money held is now set against it.
        if (Deposits.Taken(s) is > 0 and var taken)
            entries.Add(new JournalEntry
            {
                Id = $"deposits-taken-{s.Id}", Date = date, Memo = $"Deposits taken off {number}, {client}", Source = JournalSource.Invoice, SourceId = s.Id,
                Lines = [JournalLine.Dr(held, taken, client), JournalLine.Cr(debtors, taken, client)],
            });
        // Its discount lapsed, not being paid by the due date: the discount is owed and earned on the day it lapsed.
        if (own.DiscountLapsed is { } lapsed && ConditionalDiscount.Added(s) is > 0 and var withdrawn)
        {
            var shares = Share(income, total, withdrawn);
            entries.Add(new JournalEntry
            {
                Id = $"discount-lapsed-{s.Id}", Date = lapsed, Memo = $"Discount withdrawn on {number}, paid late, {client}", Source = JournalSource.Invoice, SourceId = s.Id,
                Lines = [JournalLine.Dr(debtors, withdrawn, client), .. shares.Select(x => Earned(x.Account, x.Amount, client))],
            });
        }
        foreach (var (payment, at) in own.Payments.Select((p, i) => (p, i)))
            entries.Add(new JournalEntry
            {
                Id = $"payment-{s.Id}-{at}", Date = payment.Date, Memo = $"Payment for {number}, {client}" + (payment.Note is { } note ? $" ({note})" : ""),
                Source = JournalSource.Payment, SourceId = s.Id,
                // Paid from credit held for the client, no money came in: the credit owed to them goes down instead.
                Lines = [JournalLine.Dr(payment.FromCredit ? clientCredit : bank, payment.Amount, client), JournalLine.Cr(debtors, payment.Amount, client)],
            });
        foreach (var credit in own.Credits)
        {
            // A credit note takes its share off each income account, in proportion to the invoice.
            var shares = Share(income, total, credit.Amount);
            entries.Add(new JournalEntry
            {
                Id = $"credit-{s.Id}-{credit.Number}", Date = credit.Date, Memo = $"Credit note {credit.Number} on {number}, {client}",
                Source = JournalSource.CreditNote, SourceId = s.Id,
                Lines = [.. shares.Select(x => TakenBack(x.Account, x.Amount, client)), JournalLine.Cr(debtors, credit.Amount, client)],
            });
        }
        if (own.Voided is { } voided)
        {
            var day = DateOnly.FromDateTime(voided.LocalDateTime);
            if (total > 0)
                entries.Add(new JournalEntry
                {
                    Id = $"void-{s.Id}", Date = day, Memo = $"Invoice {number} voided, {client}", Source = JournalSource.Invoice, SourceId = s.Id,
                    Lines = [.. income.Select(i => TakenBack(i.Account, i.Amount, client)), JournalLine.Cr(debtors, total, client)],
                });
            // The deposits it took off go back to being held for the client, ready for the invoice that replaces it.
            if (Deposits.Taken(s) is > 0 and var returned)
                entries.Add(new JournalEntry
                {
                    Id = $"void-deposits-{s.Id}", Date = day, Memo = $"Deposits held again, {number} voided, {client}", Source = JournalSource.Invoice, SourceId = s.Id,
                    Lines = [JournalLine.Dr(debtors, returned, client), JournalLine.Cr(held, returned, client)],
                });
        }
        return entries;
    }

    /// <summary>Every entry the quotes and invoices make, oldest first.</summary>
    public static IReadOnlyList<JournalEntry> All(IEnumerable<StoredDocument> documents, IReadOnlyCollection<Account> chart) =>
        [.. documents.SelectMany(d => For(d, chart)).OrderBy(e => e.Date).ThenBy(e => e.Id, StringComparer.Ordinal)];

    /// <summary>
    /// The whole books: what the invoices made here make, and the money typed in or added on the money page, leaving
    /// out money entries that are payments of those invoices (the invoice already has them).
    /// </summary>
    public static IReadOnlyList<JournalEntry> Books(IEnumerable<StoredDocument> documents, IEnumerable<Webignite.Core.Finance.MoneyEntry> money, IReadOnlyCollection<Account> chart) =>
        Books(documents, money, [], chart);

    /// <summary>The same, with the supplier's bills kept in Webignite: each bill and its payment, and not the expense paying it again.</summary>
    public static IReadOnlyList<JournalEntry> Books(IEnumerable<StoredDocument> documents, IEnumerable<Webignite.Core.Finance.MoneyEntry> money,
        IEnumerable<Webignite.Core.Finance.SupplierBill> bills, IReadOnlyCollection<Account> chart) =>
        [.. All(documents, chart)
            .Concat(money.Where(m => m.DocumentId is null && m.BillId is null).Select(m => Journals.FromMoneyEntry(m, chart)))
            .Concat(bills.SelectMany(b => Webignite.Core.Finance.SupplierBills.Postings(b, chart)))
            .OrderBy(e => e.Date).ThenBy(e => e.Id, StringComparer.Ordinal)];

    // Income earned on an account, a credit. An account can come out below nothing when a line is a give-back, such as
    // "Hosting, first year free" at minus its price: that is a debit to the account, never a credit of less than nothing.
    private static JournalLine Earned(string account, decimal amount, string? party) =>
        amount >= 0 ? JournalLine.Cr(account, amount, party) : JournalLine.Dr(account, -amount, party);

    // Income taken back off an account (a credit note or a void): the other way round from Earned.
    private static JournalLine TakenBack(string account, decimal amount, string? party) =>
        amount >= 0 ? JournalLine.Dr(account, amount, party) : JournalLine.Cr(account, -amount, party);

    // The invoice's income by account, after its discount, and any VAT on it, summing to its total.
    private static List<(string Account, decimal Amount)> Income(Document doc)
    {
        var lines = doc.Lines.Where(l => l.IsPriced).GroupBy(IncomeFor).Select(g => (Account: g.Key, Amount: g.Sum(l => l.Amount()))).ToList();
        var gross = lines.Sum(l => l.Amount);
        var net = doc.Total ?? doc.NetSubtotal();
        // VAT charged is owed to SARS, never income.
        var vat = Math.Clamp(Money.Cents(doc.TaxTotal ?? 0), 0, Math.Max(0, net));
        net -= vat;
        List<(string Account, decimal Amount)> charged = vat > 0 ? [("2350", vat)] : [];
        if (gross == 0 || lines.Count == 0)
            return net > 0 ? [("4000", Money.Cents(net)), .. charged] : charged;
        return [.. Share(lines, gross, net), .. charged];
    }

    // An amount split across accounts in proportion, the cents left over going to the largest so it adds up exactly.
    private static List<(string Account, decimal Amount)> Share(List<(string Account, decimal Amount)> parts, decimal whole, decimal amount)
    {
        if (whole == 0)
            return [];
        var shares = parts.Select(p => (p.Account, Amount: Money.Cents(amount * p.Amount / whole))).ToList();
        var left = Money.Cents(amount - shares.Sum(x => x.Amount));
        if (left != 0)
        {
            var biggest = shares.FindIndex(x => x.Amount == shares.Max(y => y.Amount));
            shares[biggest] = (shares[biggest].Account, shares[biggest].Amount + left);
        }
        return [.. shares.Where(x => x.Amount != 0)];
    }
}

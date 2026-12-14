using System.Globalization;

namespace Webignite.Core.Documents;

/// <summary>
/// The discount on an invoice made in Webignite holds only if the invoice is paid in full by its due date
/// (<see cref="DiscountTerms"/>). Three days' grace are allowed for a payment that clears late. After that, unless it
/// was paid in full in time, the discount lapses: the full price falls due, less what has been paid. A part paid in
/// time doesn't keep any of it. Invoices in Xero carry only the words, as Xero can't change an amount by itself.
/// </summary>
public static class ConditionalDiscount
{
    public const int GraceDays = 3;

    /// <summary>The price before any discount, with VAT on it at the document's rate, line by line as Xero works it out.</summary>
    public static decimal FullPrice(Document doc)
    {
        var priced = doc.Lines.Where(l => l.IsPriced && l.UnitPrice is not null).Select(l => Money.Cents(l.Quantity!.Value * l.UnitPrice!.Value)).ToList();
        var tax = doc.VatRate is { } rate ? priced.Sum(a => Money.Cents(a * rate / 100m)) : 0m;
        return Money.Cents(priced.Sum() + tax);
    }

    /// <summary>The discount at stake: the full price less the invoice's total.</summary>
    public static decimal AtStake(Document doc) => Math.Max(0, Money.Cents(FullPrice(doc) - (doc.Total ?? 0)));

    /// <summary>An invoice made here, with a discount and a due date: the condition applies to it.</summary>
    public static bool Applies(StoredDocument s) =>
        s.Own is { Voided: null } && s.Status == DocumentStatus.Issued && s.Document.Kind == DocumentKind.Invoice
        && s.Document.DueOrExpiryDate is not null && DiscountTerms.HasDiscount(s.Document) && AtStake(s.Document) > 0;

    /// <summary>The last day a payment keeps the discount: the due date and the days of grace.</summary>
    public static DateOnly? Deadline(Document doc) => doc.DueOrExpiryDate?.AddDays(GraceDays);

    /// <summary>Paid in full, payments and credit notes together, by the deadline.</summary>
    public static bool PaidInTime(StoredDocument s) => Deadline(s.Document) is not null && s.Own is not null && ShortInTime(s) <= 0;

    /// <summary>
    /// How much more had to be paid by the deadline for the discount to hold: the total less the deposits, payments
    /// and credit notes dated by then. Nothing or less once it was paid in full in time.
    /// </summary>
    public static decimal ShortInTime(StoredDocument s) =>
        Deadline(s.Document) is { } last && s.Own is { } own
            ? Money.Cents((s.Document.Total ?? 0) - Deposits.Taken(s) - own.Payments.Where(p => p.Date <= last).Sum(p => p.Amount) - own.Credits.Where(c => c.Date <= last).Sum(c => c.Amount))
            : 0;

    /// <summary>The discount has lapsed by <paramref name="today"/>: past the deadline and not paid in full by it.</summary>
    public static bool Lapses(StoredDocument s, DateOnly today) =>
        Applies(s) && Deadline(s.Document) is { } last && today > last && !PaidInTime(s);

    /// <summary>
    /// The invoice with the discount marked lapsed, or no longer lapsed (a payment dated in time recorded later), and
    /// settled to match. Run each day and whenever a payment is recorded.
    /// </summary>
    public static StoredDocument Check(StoredDocument s, DateOnly today)
    {
        if (s.Own is not { } own)
            return s;
        var lapses = Lapses(s, today);
        if (lapses == own.DiscountLapsed is not null)
            return s;
        return OwnInvoicing.Settle(s with { Own = own with { DiscountLapsed = lapses ? Deadline(s.Document)!.Value.AddDays(1) : null } });
    }

    /// <summary>What lapsing adds to the invoice: the discount, once lapsed; nothing otherwise.</summary>
    public static decimal Added(StoredDocument s) => s.Own?.DiscountLapsed is not null ? AtStake(s.Document) : 0;

    /// <summary>
    /// For the PDF while the discount still holds: the due date and what would be owed after it, the full price less
    /// payments and credit notes. Null when the condition doesn't apply or it has lapsed.
    /// </summary>
    public static (DateOnly Due, decimal Owed)? IfLate(StoredDocument s) =>
        Applies(s) && s.Own!.DiscountLapsed is null && OwnInvoicing.Due(s) > 0
            ? (s.Document.DueOrExpiryDate!.Value, Math.Max(0, Money.Cents(FullPrice(s.Document) - Deposits.Taken(s) - OwnInvoicing.Paid(s) - OwnInvoicing.Credited(s))))
            : null;

    /// <summary>"If paid after 15 Jan 2027", for the line on the PDF.</summary>
    public static string IfLateLabel(DateOnly due) => "If paid after " + due.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}

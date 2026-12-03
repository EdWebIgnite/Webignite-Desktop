using System.Globalization;

namespace Webignite.Core.Documents;

/// <summary>
/// Deposits on a quote, for quotes and invoices made in Webignite. Bill a deposit makes a deposit invoice for a share of
/// the quote's price, discount and all; it is money held for the client until the work is invoiced, so the books keep it
/// as deposits received, not income. The final invoice, made from the quote, is for the full price and takes the deposits
/// off what's owed, so nothing is counted twice. A late deposit doesn't touch the discount: only the final invoice counts
/// (<see cref="ConditionalDiscount"/>), and if that is late the full price is owed less the deposits.
/// </summary>
public static class Deposits
{
    /// <summary>A quote a deposit can be billed on: not declined, invoiced or deleted, and with a price.</summary>
    public static bool CanBill(StoredDocument quote) =>
        quote.Document.Kind == DocumentKind.Quote && (quote.Document.Total ?? 0) > 0
        && quote.Settled?.As is null or Settlement.Accepted;

    /// <summary>Why the percentage typed can't be used, or null when it can.</summary>
    public static string? Check(decimal? percent) =>
        percent is not > 0 or > 100 ? "Type a percentage above 0 and up to 100." : null;

    /// <summary>
    /// The deposit invoice: one line for the share of the quote's price, VAT as the quote has it, the quote's customer,
    /// company and currency. A draft, to check and make final like any other.
    /// </summary>
    public static StoredDocument Make(StoredDocument quote, decimal percent, DocumentSettings settings, DateOnly today)
    {
        var from = quote.Document;
        var number = OwnInvoicing.NumberOf(quote);
        var share = percent.ToString("0.##", CultureInfo.InvariantCulture);
        var description = $"Deposit of {share}% on {(number is null ? "the quote" : "quote " + number)}" + (string.IsNullOrWhiteSpace(from.Reference) ? "" : $", {from.Reference.Trim()}");
        var document = DocumentDefaults.Complete(new Document
        {
            Kind = DocumentKind.Invoice,
            Origin = DocumentOrigin.New,
            Customer = from.Customer,
            Reference = number ?? from.Reference,
            Currency = from.Currency,
            CompanyId = from.CompanyId,
            VatRate = from.VatRate,
            Fields = from.Fields,
            Lines = [new Line { Description = description, Quantity = 1, UnitPrice = Money.Cents(from.NetSubtotal() * percent / 100m) }],
        }, settings, today);
        return new StoredDocument
        {
            Id = StoredDocument.NewId(),
            Document = document,
            Status = DocumentStatus.Draft,
            Source = DocumentSource.App,
            Xero = new() { ContactId = quote.Xero.ContactId },
            DepositFor = quote.Id,
        };
    }

    /// <summary>The deposit invoices on a quote that count: made final (not voided) or in Xero.</summary>
    public static IReadOnlyList<StoredDocument> On(StoredDocument quote, IEnumerable<StoredDocument> all) =>
        [.. all.Where(d => d.DepositFor == quote.Id && d.Document.Kind == DocumentKind.Invoice
            && (d.Own is { Voided: null } && d.Status == DocumentStatus.Issued || d.Xero.Id is not null && d.Settled?.As is not (Settlement.Voided or Settlement.Deleted)))
            .OrderBy(d => d.Created)];

    /// <summary>
    /// The live invoice (not voided or deleted) that already takes this deposit off, or null. Such a deposit can't be
    /// voided or credited, or nobody would be billed for it; and a second invoice from the quote doesn't take it again.
    /// </summary>
    public static StoredDocument? TakenBy(StoredDocument deposit, IEnumerable<StoredDocument> all) =>
        all.FirstOrDefault(i => i.Id != deposit.Id && i.Settled?.As is not (Settlement.Voided or Settlement.Deleted)
            && i.DepositsTaken.Any(t => t.InvoiceId == deposit.Id));

    /// <summary>Why a deposit invoice can't be voided or credited, or null when nothing stops it.</summary>
    public static string? Locked(StoredDocument deposit, IEnumerable<StoredDocument> all) =>
        TakenBy(deposit, all) is { } final
            ? $"{OwnInvoicing.NumberOf(final) ?? "The final invoice"} already takes this deposit off. Void or credit that invoice first, or nobody is billed for it."
            : null;

    /// <summary>A final invoice from the quote, with the quote's deposits to take off: those no other live invoice takes already.</summary>
    public static StoredDocument Take(StoredDocument invoice, StoredDocument quote, IEnumerable<StoredDocument> all)
    {
        var everything = all as IReadOnlyCollection<StoredDocument> ?? [.. all];
        return invoice with
        {
            DepositsTaken = [.. On(quote, everything).Where(d => TakenBy(d, everything.Where(o => o.Id != invoice.Id)) is null).Select(d => new DepositTaken(d.Id, OwnInvoicing.NumberOf(d) ?? "the deposit", d.Document.Total ?? 0))],
        };
    }

    /// <summary>What the deposits taken off come to.</summary>
    public static decimal Taken(StoredDocument s) => s.DepositsTaken.Sum(d => d.Amount);

    /// <summary>"Less deposit, INV-0120", for the line on the PDF.</summary>
    public static string Label(DepositTaken deposit) => "Less deposit, " + deposit.Number;
}

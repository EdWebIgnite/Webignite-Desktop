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

    /// <summary>
    /// Why the percentage typed can't be used, or null when it can. <paramref name="left"/> is the share of the quote
    /// not billed as deposits yet (<see cref="Left"/>): deposits never add up to more than the quote.
    /// </summary>
    public static string? Check(decimal? percent, decimal left = 100) =>
        left <= 0 ? "The deposits billed already come to the whole quote."
        : percent is not > 0 || percent > left
            ? left < 100 ? $"Deposits billed already come to {Share(100 - left)}% of the quote. Type a percentage above 0 and up to {Share(left)}."
            : "Type a percentage above 0 and up to 100."
        : null;

    /// <summary>The share of the quote, in percent, not billed as deposits yet.</summary>
    public static decimal Left(StoredDocument quote, IEnumerable<StoredDocument> all) =>
        quote.Document.Total is > 0 and var total ? Math.Max(0, Math.Round(100 - On(quote, all).Sum(Counts) * 100 / total, 2)) : 0;

    /// <summary>
    /// What a deposit invoice stands for: its total less what was credited on it. A deposit credited in full stands for
    /// nothing, so a final invoice doesn't take it off. In Xero only the settlement is known: credited, it is nothing.
    /// </summary>
    public static decimal Counts(StoredDocument deposit) =>
        deposit.Xero.Id is not null && deposit.Own is null
            ? deposit.Settled?.As == Settlement.Credited ? 0 : deposit.Document.Total ?? 0
            : Math.Max(0, (deposit.Document.Total ?? 0) - OwnInvoicing.Credited(deposit));

    private static string Share(decimal percent) => percent.ToString("0.##", CultureInfo.InvariantCulture);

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

    /// <summary>The deposit invoices on a quote that count: made final (not voided) or in Xero, and not credited in full.</summary>
    public static IReadOnlyList<StoredDocument> On(StoredDocument quote, IEnumerable<StoredDocument> all) => On(quote.Id, all);

    /// <summary>The same by the quote's id, so they are found when the quote itself has been deleted.</summary>
    public static IReadOnlyList<StoredDocument> On(string quoteId, IEnumerable<StoredDocument> all) =>
        [.. all.Where(d => d.DepositFor == quoteId && d.Document.Kind == DocumentKind.Invoice
            && (d.Own is { Voided: null } && d.Status == DocumentStatus.Issued || d.Xero.Id is not null && d.Settled?.As is not (Settlement.Voided or Settlement.Deleted))
            && Counts(d) > 0)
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

    /// <summary>
    /// Why a quote can't be deleted, or null when nothing stops it: a deposit billed on it comes off the invoice made
    /// from the quote, and with the quote gone the full price would be asked.
    /// </summary>
    public static string? HoldsQuote(StoredDocument quote, IEnumerable<StoredDocument> all)
    {
        if (quote.Document.Kind != DocumentKind.Quote)
            return null;
        var everything = all as IReadOnlyCollection<StoredDocument> ?? [.. all];
        return On(quote, everything).FirstOrDefault(d => TakenBy(d, everything) is null) is { } open
            ? $"{OwnInvoicing.NumberOf(open) ?? "An invoice"} is a deposit on this quote. Make the final invoice from the quote first, which takes the deposit off, or void or credit the deposit."
            : null;
    }

    /// <summary>
    /// A final invoice from the quote, with the quote's deposits to take off: those no other live invoice takes already,
    /// each for what it stands for (<see cref="Counts"/>), and never more in all than the invoice's total.
    /// </summary>
    public static StoredDocument Take(StoredDocument invoice, StoredDocument quote, IEnumerable<StoredDocument> all) => Take(invoice, quote.Id, all);

    /// <summary>The same for the quote the invoice was made from, whether or not that is still here.</summary>
    public static StoredDocument Take(StoredDocument invoice, IEnumerable<StoredDocument> all) => invoice.FromQuote is { } quoteId ? Take(invoice, quoteId, all) : invoice;

    private static StoredDocument Take(StoredDocument invoice, string quoteId, IEnumerable<StoredDocument> all)
    {
        var everything = all as IReadOnlyCollection<StoredDocument> ?? [.. all];
        var room = Math.Max(0, invoice.Document.Total ?? 0);
        var taken = new List<DepositTaken>();
        foreach (var d in On(quoteId, everything).Where(d => TakenBy(d, everything.Where(o => o.Id != invoice.Id)) is null))
        {
            var amount = Math.Min(Counts(d), room);
            if (amount <= 0)
                break;
            taken.Add(new DepositTaken(d.Id, OwnInvoicing.NumberOf(d) ?? "the deposit", amount));
            room -= amount;
        }
        return invoice with { DepositsTaken = taken };
    }

    /// <summary>What the deposits taken off come to.</summary>
    public static decimal Taken(StoredDocument s) => s.DepositsTaken.Sum(d => d.Amount);

    /// <summary>"Less deposit, INV-0120", for the line on the PDF.</summary>
    public static string Label(DepositTaken deposit) => "Less deposit, " + deposit.Number;
}

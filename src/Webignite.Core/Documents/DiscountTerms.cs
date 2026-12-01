namespace Webignite.Core.Documents;

/// <summary>
/// The condition on a discount: it holds only if payment is made in full by the due date. Printed with the terms of any
/// quote or invoice that carries a discount (on the whole of it or on a line), and on no other. A quote can't name a
/// date, as the due date is set only when the work is invoiced, so it speaks of each invoice's own due date.
/// </summary>
public static class DiscountTerms
{
    public const string Quote = "Discounts apply only if each invoice under this quotation, including any deposit, is paid in full by its due date. "
        + "Otherwise the discount lapses and the full price is payable, less payments received.";

    public const string Invoice = "Any discount applies only if this invoice is paid in full by the due date. "
        + "Otherwise the discount lapses and the full price is payable, less payments received.";

    /// <summary>Whether a discount has been given: on the whole document, or on any line.</summary>
    public static bool HasDiscount(Document doc) =>
        doc.Discount() != 0 || doc.Lines.Any(l => l.DiscountPercent is > 0 || l.DiscountAmount is > 0);

    /// <summary>The clause for this kind of document, or null without a discount.</summary>
    public static string? For(Document doc) =>
        !HasDiscount(doc) ? null : doc.Kind == DocumentKind.Quote ? Quote : Invoice;

    /// <summary>The terms to print: the clause first when there's a discount, then the document's own terms.</summary>
    public static string? Terms(Document doc, string? own)
    {
        var clause = For(doc);
        var mine = string.IsNullOrWhiteSpace(own) ? null : own.Trim();
        if (clause is null || mine?.Contains(clause, StringComparison.Ordinal) == true)
            return mine;
        return mine is null ? clause : clause + "\n\n" + mine;
    }
}

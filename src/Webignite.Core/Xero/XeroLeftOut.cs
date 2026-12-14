using Webignite.Core.Documents;

namespace Webignite.Core.Xero;

/// <summary>A quote or invoice in Xero that was deleted in Ignis only: Xero still has it, and Ignis doesn't bring it back.</summary>
public sealed record XeroLeftOut
{
    public required string XeroId { get; init; }
    public DocumentKind Kind { get; init; }

    /// <summary>Its number and who it was for, to know it again in Settings.</summary>
    public string? Number { get; init; }
    public string? Customer { get; init; }
    public decimal? Total { get; init; }
    public DateTimeOffset Deleted { get; init; }
}

/// <summary>
/// The quotes and invoices deleted in Ignis that Xero still has. Deleting never touches Xero; this list, shared by
/// both PCs, keeps Ignis's read of Xero from bringing them back, until one is brought back from Settings, Xero.
/// </summary>
public static class XeroLeftOuts
{
    public const string SettingName = "xero-left-out";

    /// <summary>The Xero ids a document carries: its own copy in Xero, and the one it was taken over from.</summary>
    public static IReadOnlyList<string> IdsOf(StoredDocument s) =>
        new[] { s.Xero.Id, s.FromXero?.Id }.OfType<string>().Where(id => id.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The list with a deleted document's Xero copies added. The same list when it was never in Xero.</summary>
    public static IReadOnlyList<XeroLeftOut> Add(IReadOnlyList<XeroLeftOut> list, StoredDocument s, DateTimeOffset now)
    {
        var ids = IdsOf(s).Where(id => !list.Any(l => l.XeroId.Equals(id, StringComparison.OrdinalIgnoreCase))).ToList();
        return ids.Count == 0 ? list : [.. list, .. ids.Select(id => new XeroLeftOut
        {
            XeroId = id,
            Kind = s.Document.Kind,
            Number = s.Xero.Number ?? s.FromXero?.Number ?? OwnInvoicing.NumberOf(s) ?? s.Document.Number,
            Customer = s.Document.Customer.Name,
            Total = s.Document.Total,
            Deleted = now,
        })];
    }

    /// <summary>The list without these Xero ids: brought back (Undo, or Settings).</summary>
    public static IReadOnlyList<XeroLeftOut> Without(IReadOnlyList<XeroLeftOut> list, IEnumerable<string> ids)
    {
        var gone = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return list.Where(l => !gone.Contains(l.XeroId)).ToList();
    }

    /// <summary>
    /// Whether a document is one that was deleted here, e.g. brought in again on the other PC before the list reached
    /// it. Undo takes it off the list before putting it back, so what Undo puts back isn't.
    /// </summary>
    public static bool IsLeftOut(StoredDocument s, IReadOnlyList<XeroLeftOut> list) =>
        list.Any(l => IdsOf(s).Contains(l.XeroId, StringComparer.OrdinalIgnoreCase));

    /// <summary>A line for Settings: "Invoice INV-0042, Karoo Coffee Roasters".</summary>
    public static string Line(XeroLeftOut l) =>
        $"{(l.Kind == DocumentKind.Quote ? "Quote" : "Invoice")} {l.Number ?? "with no number"}{(string.IsNullOrWhiteSpace(l.Customer) ? "" : $", {l.Customer.Trim()}")}";
}

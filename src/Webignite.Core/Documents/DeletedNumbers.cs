namespace Webignite.Core.Documents;

/// <summary>The number of a quote or invoice that was made final here and then deleted.</summary>
public sealed record DeletedNumber(DocumentKind Kind, string? CompanyId, string Number);

/// <summary>
/// Numbers of deleted quotes and invoices, kept (setting <c>deleted-numbers</c>) so the next one doesn't get a number a
/// client may already have on paper. Typed on a document by hand, such a number can still be used again.
/// </summary>
public static class DeletedNumbers
{
    public const string SettingName = "deleted-numbers";

    private const string Marker = "deleted-number:";

    /// <summary>The number to remember for a document being deleted, or null when it never had one of its own.</summary>
    public static DeletedNumber? Of(StoredDocument deleted) =>
        deleted.Own is { Number: { Length: > 0 } number } ? new DeletedNumber(deleted.Document.Kind, deleted.Document.CompanyId, number) : null;

    public static IReadOnlyList<DeletedNumber> Add(IReadOnlyList<DeletedNumber> list, StoredDocument deleted) =>
        Of(deleted) is { } number && !list.Contains(number) ? [.. list, number] : list;

    /// <summary>Without a document's number, once it is put back by Undo.</summary>
    public static IReadOnlyList<DeletedNumber> Without(IReadOnlyList<DeletedNumber> list, StoredDocument back) =>
        [.. list.Where(n => n != Of(back))];

    /// <summary>The documents to count numbers from: the ones here, and a stand-in for each deleted one of the kind.</summary>
    public static IReadOnlyList<StoredDocument> Counted(IEnumerable<StoredDocument> here, IEnumerable<DeletedNumber> deleted, DocumentKind kind) =>
        [.. here, .. deleted.Where(n => n.Kind == kind).Select(n => new StoredDocument
        {
            Id = Marker + n.Number,
            Document = new Document { Origin = DocumentOrigin.New, Kind = n.Kind, CompanyId = n.CompanyId, Number = n.Number, Customer = new Customer { Name = "" }, Lines = [] },
            Status = DocumentStatus.Issued,
            Own = new OwnIssue { Number = n.Number, Issued = default },
        })];

    public static bool IsStandIn(StoredDocument document) => document.Id.StartsWith(Marker, StringComparison.Ordinal);
}

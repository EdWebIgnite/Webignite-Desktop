using Webignite.Core.Documents;

namespace Webignite.Core.Xero;

/// <summary>A quote or sales invoice as Xero has it, for bringing in ones made in Xero itself.</summary>
public sealed record XeroSalesDocument
{
    public required string Id { get; init; }
    public required DocumentKind Kind { get; init; }
    public string? Number { get; init; }
    public required string ContactId { get; init; }
    public required string ContactName { get; init; }
    public DateOnly? Date { get; init; }
    public DateOnly? DueOrExpiry { get; init; }
    public string? Reference { get; init; }
    public string? Currency { get; init; }
    public IReadOnlyList<Line> Lines { get; init; } = [];
    public decimal? Subtotal { get; init; }
    public decimal? Tax { get; init; }
    public decimal? Total { get; init; }

    /// <summary>A quote's summary (its notes) and terms.</summary>
    public string? Summary { get; init; }
    public string? Terms { get; init; }

    public required string Status { get; init; }
    public decimal? AmountDue { get; init; }
    public decimal? AmountPaid { get; init; }
    public DateOnly? PaidOn { get; init; }

    /// <summary>An invoice Xero marked as sent to the customer.</summary>
    public bool SentToContact { get; init; }
}

/// <summary>What bringing in Xero's quotes and invoices found.</summary>
public sealed record XeroDocumentsPlan(IReadOnlyList<StoredDocument> ToAdd, IReadOnlyList<StoredDocument> ToRefresh)
{
    /// <summary>Webignite's own documents deleted or voided in Xero since, by id, with how: they're settled here so they drop off To approve.</summary>
    public IReadOnlyList<(string Id, Settlement As)> Gone { get; init; } = [];
}

/// <summary>
/// Quotes and invoices made in Xero itself, brought in so lists, Money, Reports and reminders see everything, not
/// only what Webignite made. They're kept as they are in Xero and changed there only; Webignite's own documents are
/// never touched here (the payment check keeps their status current).
/// </summary>
public static class XeroDocuments
{
    /// <summary>How far back the first look goes: invoices two years, quotes one. Anything still owed comes in whatever its age.</summary>
    public static readonly int InvoiceMonths = 24;
    public static readonly int QuoteMonths = 12;

    /// <summary>
    /// The new ones to add, and those brought in before that Xero has changed since. Deleted or voided ones are
    /// only brought in when they were here already, so old mistakes in Xero don't fill the lists.
    /// <paramref name="companyId"/> is the company whose organisation this is, when known: what comes in is from it.
    /// </summary>
    public static XeroDocumentsPlan Plan(IEnumerable<StoredDocument> existing, IEnumerable<XeroSalesDocument> fromXero, DateTimeOffset now,
        IReadOnlyCollection<string>? leftOut = null, string? companyId = null)
    {
        // Deleted in Ignis only (XeroLeftOuts): never brought in again.
        var skip = (leftOut ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byXeroId = existing.Where(d => d.Xero.Id is not null)
            .GroupBy(d => d.Xero.Id!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        // Webignite's own whose write to Xero broke before Xero's id came back: Check Xero links those, so a row
        // that may be one of them waits rather than coming in twice.
        var unsure = existing.Where(d => d.Xero.Id is null && d.Xero.State is XeroWriteState.Writing or XeroWriteState.Uncertain).ToList();
        // Made final here or brought in from a spreadsheet with the number Xero has: the same document, so not brought in twice.
        var numberedHere = existing.Where(d => d.Xero.Id is null && d.Own?.Number is not null).ToList();
        // Taken over from Xero when it was switched off: run here now, whatever Xero still has.
        var takenOver = existing.Select(d => d.FromXero?.Id).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var add = new List<StoredDocument>();
        var refresh = new List<StoredDocument>();
        var gone = new List<(string, Settlement)>();
        foreach (var row in fromXero.DistinctBy(r => r.Id, StringComparer.OrdinalIgnoreCase))
        {
            if (byXeroId.TryGetValue(row.Id, out var known))
            {
                if (known.Document.Origin == DocumentOrigin.Xero && ToStored(row, now, known, companyId) is var fresh && !Same(fresh, known))
                    refresh.Add(fresh);
                else if (known.Document.Origin != DocumentOrigin.Xero && known.Settled is null && row.Status is XeroStatuses.Deleted or XeroStatuses.Voided)
                    gone.Add((known.Id, row.Status == XeroStatuses.Voided ? Settlement.Voided : Settlement.Deleted));
                continue;
            }
            if (skip.Contains(row.Id) || takenOver.Contains(row.Id) || row.Status is XeroStatuses.Deleted or XeroStatuses.Voided || unsure.Any(d => MaybeSame(d, row))
                || numberedHere.Any(d => d.Document.Kind == row.Kind && Same(d.Own!.Number, row.Number)))
                continue;
            add.Add(ToStored(row, now, null, companyId));
        }
        return new XeroDocumentsPlan(add, refresh) { Gone = gone };
    }

    private static bool MaybeSame(StoredDocument ours, XeroSalesDocument row) =>
        ours.Document.Kind == row.Kind
        && (Same(ours.Xero.Number ?? ours.Document.Number, row.Number)
            || (Same(ours.Document.Customer.Name, row.ContactName) && ours.Document.Total == row.Total));

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && string.Equals(a.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    // Compared as JSON: the lines are lists, which records compare by reference.
    private static bool Same(StoredDocument a, StoredDocument b) =>
        System.Text.Json.JsonSerializer.Serialize(a with { Updated = b.Updated, Xero = a.Xero with { Checked = b.Xero.Checked } }, DocumentJson.Options)
        == System.Text.Json.JsonSerializer.Serialize(b, DocumentJson.Options);

    /// <summary>
    /// The document to draw a PDF from, saying what Xero has: its lines, dates and amounts as they are there now, with
    /// the client, company and design it has here. Only for drawing: what is kept here stays as it is.
    /// </summary>
    public static StoredDocument AsInXero(StoredDocument stored, XeroSalesDocument row) => stored with
    {
        Document = stored.Document with
        {
            Customer = string.IsNullOrWhiteSpace(row.ContactName) ? stored.Document.Customer : stored.Document.Customer with { Name = row.ContactName },
            Date = row.Date ?? stored.Document.Date,
            DueOrExpiryDate = row.DueOrExpiry ?? stored.Document.DueOrExpiryDate,
            Reference = row.Reference,
            Currency = row.Currency ?? stored.Document.Currency,
            Lines = row.Lines,
            // Xero has a discount on the whole document, an invoice's notes and its terms as lines, and the printed
            // fields behind the reference, so none of them is said twice.
            DocumentDiscountAmount = null,
            DocumentDiscountPercent = null,
            Fields = [],
            Notes = row.Kind == DocumentKind.Quote ? row.Summary : null,
            Terms = row.Kind == DocumentKind.Quote ? row.Terms : null,
            Subtotal = row.Subtotal,
            TaxTotal = row.Tax,
            Total = row.Total,
            AmountPaid = row.AmountPaid,
            BalanceDue = row.AmountDue,
        },
        Xero = WithAmounts(stored.Xero, row),
    };

    /// <summary>The same document, with only what is paid and owed as Xero has it now.</summary>
    public static StoredDocument WithAmounts(StoredDocument stored, XeroSalesDocument row) => stored with { Xero = WithAmounts(stored.Xero, row) };

    private static XeroLink WithAmounts(XeroLink link, XeroSalesDocument row) =>
        link with { Number = row.Number ?? link.Number, AmountDue = row.AmountDue ?? link.AmountDue, AmountPaid = row.AmountPaid ?? link.AmountPaid };

    /// <summary>The document as kept here, from Xero's copy; one brought in before keeps its id, company, chasing and when it was added.</summary>
    public static StoredDocument ToStored(XeroSalesDocument row, DateTimeOffset now, StoredDocument? before, string? companyId = null)
    {
        var document = new Document
        {
            Kind = row.Kind,
            Origin = DocumentOrigin.Xero,
            Number = row.Number,
            Reference = string.IsNullOrWhiteSpace(row.Reference) ? null : row.Reference,
            Customer = new Customer { Name = row.ContactName },
            Date = row.Date,
            DueOrExpiryDate = row.DueOrExpiry,
            Currency = row.Currency,
            CompanyId = before?.Document.CompanyId ?? companyId,
            Lines = row.Lines,
            Subtotal = row.Subtotal,
            TaxTotal = row.Tax,
            Total = row.Total,
            Notes = string.IsNullOrWhiteSpace(row.Summary) ? null : row.Summary,
            Terms = string.IsNullOrWhiteSpace(row.Terms) ? null : row.Terms,
            OriginalStatus = row.Status,
            AmountPaid = row.AmountPaid,
            BalanceDue = row.AmountDue,
        };
        var draft = XeroStatuses.IsDraft(row.Status);
        var settled = draft ? null : Chasers.SettledBy(row.Kind, row.Status, row.AmountDue);
        var dated = row.Date is { } d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : now;
        // Out to the customer: an approved invoice Xero marked sent, or a quote past draft.
        var wentOut = !draft && (row.Kind == DocumentKind.Quote ? row.Status != XeroStatuses.Draft : row.SentToContact);
        return new StoredDocument
        {
            // Made from Xero's id, so both PCs bringing in the same one keep it as one when they sync.
            Id = before?.Id ?? "xd-" + row.Id.ToLowerInvariant(),
            Document = document,
            Status = DocumentStatus.InXero,
            Source = DocumentSource.App,
            Xero = new XeroLink
            {
                Id = row.Id,
                Number = row.Number,
                State = XeroWriteState.Verified,
                ContactId = row.ContactId,
                Status = row.Status,
                AmountDue = row.AmountDue,
                AmountPaid = row.AmountPaid,
                PaidOn = row.PaidOn,
                Checked = now,
            },
            Delivery = (before?.Delivery ?? new Delivery()) with
            {
                Approved = before?.Delivery.Approved ?? (row.Kind == DocumentKind.Invoice && !draft ? dated : null),
                Emailed = before?.Delivery.Emailed ?? (wentOut ? dated : null),
            },
            Settled = settled is null ? null : before?.Settled is { } was ? was with { As = settled } : new SettledState { On = now, As = settled },
            Created = before?.Created ?? dated,
            // What was done here stays: credit notes drafted, files attached, the quote it came from.
            CreditNotes = before?.CreditNotes ?? [],
            Attachments = before?.Attachments ?? [],
            FromQuote = before?.FromQuote,
            Updated = now,
        };
    }
}

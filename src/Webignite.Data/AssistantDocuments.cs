using System.Globalization;
using Webignite.Core.Documents;
using Webignite.Core.Xero;

namespace Webignite.Data;

/// <summary>
/// What Claude and ChatGPT can do with quotes and invoices: look them up, prepare new ones that wait under
/// To approve, and change one that has not reached Xero yet. Nothing here talks to Xero; only Eddie's click in
/// the app does that.
/// </summary>
public sealed class AssistantDocuments(LocalStore store, TimeProvider? clock = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    /// <param name="Item">The short item name, shown in Xero's Item column, e.g. WordPress setup.</param>
    public sealed record DraftLine(string Description, decimal? Quantity = null, decimal? UnitPrice = null, string? Item = null);

    public sealed record Prepared(string Id, string Kind, string Customer, string Date, string DueOrExpiry, string Total,
        IReadOnlyList<string> StillNeeded, string Message);

    /// <param name="CanChange">Whether change_document may change it: while it has not reached Xero, or is a draft there nobody has approved or emailed.</param>
    public sealed record Listed(string Id, string Kind, string? Number, string Customer, string? Reference, string Date, string Total,
        string Status, IReadOnlyList<ListedLine> Lines, bool CanChange = false, string? Notes = null, string? Discount = null, string? Project = null,
        string? DueOrExpiry = null, string? AmountDue = null);

    /// <summary>A line as change_document takes it back: item, description, quantity and unit price as they are, unrounded.</summary>
    public sealed record ListedLine(string? Item, string Description, decimal? Quantity, decimal? UnitPrice, string? LineDiscount = null);

    public Prepared Draft(string kind, string customer, IReadOnlyList<DraftLine> lines, DocumentSource source,
        string? customerEmail = null, string? reference = null, string? notes = null, decimal? discountPercent = null, decimal? discountAmount = null,
        string? project = null, string? company = null, string? dueOrExpiry = null)
    {
        var due = Due(dueOrExpiry);
        if (discountPercent is not null && discountAmount is not null)
            throw new ArgumentException("Give the discount as a percentage or an amount, not both.");
        if (discountPercent is <= 0 or > 100 || discountAmount is <= 0)
            throw new ArgumentException("A discount is a percentage up to 100 or an amount above nothing.");
        var parsed = kind.Trim().ToLowerInvariant() switch
        {
            "quote" => DocumentKind.Quote,
            "invoice" => DocumentKind.Invoice,
            _ => throw new ArgumentException("kind must be quote or invoice."),
        };
        if (string.IsNullOrWhiteSpace(customer))
            throw new ArgumentException("Say who it's for: customer is empty.");
        if (lines.Count == 0 || lines.All(l => string.IsNullOrWhiteSpace(l.Description)))
            throw new ArgumentException("Add at least one line with a description.");
        if (lines.Any(l => l.UnitPrice is < 0 || l.Quantity is < 0))
            throw new ArgumentException("Quantities and prices can't be negative. A refund is a credit note, which the user makes on the invoice.");

        var name = customer.Trim();
        // The client as the other tools find one: the exact name, else the one whose name holds what was typed. Two
        // that fit come back as a question, rather than starting a new customer under a shortened name.
        var allClients = store.ListClients();
        var client = Webignite.Core.Clients.ClientDirectory.Find(allClients, name);
        if (client is null)
        {
            var (found, problem) = Webignite.Core.Assistants.AssistantLookup.Find(allClients, name, c => c.Id, c => c.Name, "client");
            if (found is null && problem.StartsWith("More than one", StringComparison.Ordinal))
                throw new ArgumentException(problem + " Or give the full name to start a new customer.");
            client = found;
        }
        // A client already in Webignite keeps the address saved on them: an assistant (perhaps tricked by a mail)
        // can't send the invoice somewhere else. An address it gives is used for someone not saved yet, or a client
        // with none saved; Eddie sees it under To approve before anything goes.
        var saved = Webignite.Core.Mail.ClientMail.First(client?.Email);
        var given = string.IsNullOrWhiteSpace(customerEmail) ? null : customerEmail.Trim();
        var email = saved ?? given;
        var notes2 = new List<string>();
        if (client is null)
            notes2.Add($"{name} isn't a client in Ignis yet, so it's for a new customer.");
        else if (!string.Equals(client.Name, name, StringComparison.OrdinalIgnoreCase))
            notes2.Add($"It's for the client {client.Name}.");
        if (saved is not null && given is not null && !string.Equals(saved, given, StringComparison.OrdinalIgnoreCase))
            notes2.Add($"The address saved on {client!.Name}, {saved}, is used, not {given}; the user can change it on the client.");

        var settings = store.GetSetting<DocumentSettings>("documents") ?? new DocumentSettings();
        var companies = store.GetSetting<Webignite.Core.People.CompanySettings>("companies") ?? new Webignite.Core.People.CompanySettings();
        var from = company is { Length: > 0 } wanted
            ? companies.Companies.FirstOrDefault(c => string.Equals(c.Name, wanted.Trim(), StringComparison.OrdinalIgnoreCase) || c.Id == wanted.Trim())
                ?? throw new ArgumentException($"No company called {wanted.Trim()} is set up. Use one of: {string.Join(", ", companies.Companies.Select(c => c.Name))}.")
            : companies.Companies.Count == 1 ? companies.Companies[0] : null;
        if (from is null && companies.Companies.Count > 1)
            throw new ArgumentException($"Say which company it is from: {string.Join(" or ", companies.Companies.Select(c => c.Name))}.");
        var document = DocumentDefaults.Complete(new Document
        {
            Kind = parsed,
            Origin = DocumentOrigin.New,
            Customer = VatRules.Stamp(new Customer { Name = client?.Name ?? name, Email = email }, client),
            Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(),
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            DocumentDiscountPercent = discountPercent,
            DocumentDiscountAmount = discountAmount is { } off ? Money.Cents(off) : null,
            Lines = Lines(lines),
        }, settings, DateOnly.FromDateTime(clock.GetLocalNow().DateTime), from);
        if (!string.IsNullOrWhiteSpace(project))
            document = DocumentFields.With(document, DocumentFields.Project, project);
        if (due is { } picked)
            document = document with { DueOrExpiryDate = picked };

        var stored = store.Save(new StoredDocument
        {
            Id = StoredDocument.NewId(),
            Document = document,
            Status = DocumentStatus.AwaitingApproval,
            Source = source,
        });
        var problems = DocumentValidator.Validate(document);
        AssistantLog.Add(store, clock.GetUtcNow(), Who(source), "documents", stored.Id, $"Prepared a {kind.Trim().ToLowerInvariant()} for {document.Customer.Name}");
        AssistantSignal.Touch(store, "documents", clock);
        return new Prepared(stored.Id, kind.Trim().ToLowerInvariant(), document.Customer.Name, document.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            document.DueOrExpiryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", Money.Show(document.Total ?? 0, document.Currency), problems,
            "Saved in Ignis under To approve for the user to check. Nothing has gone to Xero, and it is not sent to the customer."
            + (notes2.Count > 0 ? " " + string.Join(" ", notes2) : "")
            + (problems.Count > 0 ? " It still needs: " + string.Join(" ", problems) : ""));
    }

    /// <summary>
    /// Changes a quote or invoice that has not reached Xero, or is a draft there that Webignite made and nobody has
    /// approved or emailed: its lines (all of them, when given), reference, notes or discount. What is left out stays
    /// as it is. The customer and their address are never changed here. It waits under To approve afterwards, marked
    /// as changed. A draft in Xero keeps Xero's copy until Eddie clicks Update draft in Xero; nothing goes to Xero here.
    /// </summary>
    public Prepared Change(string id, DocumentSource source, IReadOnlyList<DraftLine>? lines = null, string? reference = null, string? notes = null,
        decimal? discountPercent = null, decimal? discountAmount = null, string? project = null, string? dueOrExpiry = null)
    {
        var due = Due(dueOrExpiry);
        if (discountPercent is not null && discountAmount is not null)
            throw new ArgumentException("Give the discount as a percentage or an amount, not both.");
        if (discountPercent is < 0 or > 100 || discountAmount is < 0)
            throw new ArgumentException("A discount is a percentage up to 100 or an amount; 0 takes the discount off.");
        if (lines is not null && (lines.Count == 0 || lines.All(l => string.IsNullOrWhiteSpace(l.Description))))
            throw new ArgumentException("Give every line the document should have, at least one with a description. Leave lines out to keep them as they are.");
        if (lines?.Any(l => l.UnitPrice is < 0 || l.Quantity is < 0) == true)
            throw new ArgumentException("Quantities and prices can't be negative. A refund is a credit note, which the user makes on the invoice.");
        if (lines is null && reference is null && notes is null && discountPercent is null && discountAmount is null && project is null && due is null)
            throw new ArgumentException("Say what to change: lines, reference, project, notes, a discount or the due or expiry date.");
        if (store.Get((id ?? "").Trim()) is not { } found)
            throw new ArgumentException("No quote or invoice has that id. Use list_documents to find it.");
        if (found.Own is not null)
            throw new ArgumentException($"That {Word(found)} has been made final in Ignis ({found.Own.Number}), so it can't be changed: it is voided or credited instead. Tell the user what should change; a copy can be prepared with prepare_document.");
        if (found.Waiting is not null)
            throw new ArgumentException($"The user has made that {Word(found)} final and it's waiting for signal to get its number, so it can't be changed. Tell the user what should change.");
        if (!Approvals.AssistantMayChange(found))
            throw new ArgumentException(found.Xero.State == XeroWriteState.Editing
                ? $"The user is changing that {Word(found)} in Ignis right now, so it wasn't changed. Tell the user what should change."
                : $"That {Word(found)} is already in Xero ({StatusText(found)}), so it can't be changed: once approved or emailed, Xero keeps it as it is. Tell the user what should change; a copy can be prepared with prepare_document.");
        var xeroDraft = !Approvals.AssistantMayChangeHere(found);

        string? problem = null;
        var saved = store.Update(found.Id, current =>
        {
            // Read again inside the save: it may have gone to Xero in the moment between.
            if (!Approvals.AssistantMayChange(current) || Approvals.AssistantMayChangeHere(current) == xeroDraft)
            {
                problem = $"That {Word(current)} has just moved on (gone to Xero, or been approved or emailed), so it wasn't changed.";
                return null;
            }
            // A draft in Xero: the change is kept here beside Xero's copy (BeforeChange), as when Eddie changes it, and
            // goes to Xero only when he clicks Update draft in Xero.
            if (xeroDraft && current.Xero.State != XeroWriteState.Editing)
                current = XeroEdits.StartChanging(current)!;
            var document = DocumentDefaults.TakenInHand(current.Document);
            if (lines is not null)
                document = document with { Lines = KeepExtras(document.Lines, Lines(lines)) };
            if (reference is not null)
                document = document with { Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim() };
            if (notes is not null)
                document = document with { Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim() };
            if (project is not null)
                document = DocumentFields.With(document, DocumentFields.Project, project);
            if (discountPercent is not null || discountAmount is not null)
                document = document with
                {
                    DocumentDiscountPercent = discountPercent is > 0 ? discountPercent : null,
                    DocumentDiscountAmount = discountAmount is > 0 and var off ? Money.Cents(off) : null,
                };
            if (due is { } picked)
                document = document with { DueOrExpiryDate = picked };
            // The totals are kept on the document, so they are worked out again from the lines and the discount.
            document = DocumentDefaults.Complete(document with { Subtotal = null, Total = null },
                store.GetSetting<DocumentSettings>("documents") ?? new DocumentSettings(), DateOnly.FromDateTime(clock.GetLocalNow().DateTime),
                store.CompanyFor(document.Customer.Name, document.CompanyId));
            return xeroDraft
                ? current with { Document = document, Source = source, OffApprovals = null, ChangedByAssistant = clock.GetUtcNow() }
                : current with
                {
                    Document = document, Status = DocumentStatus.AwaitingApproval, Source = source, OffApprovals = null,
                    ChangedByAssistant = clock.GetUtcNow(),
                };
        });
        if (problem is not null || saved is null)
            throw new ArgumentException(problem ?? "It couldn't be changed. Use list_documents to see where it stands.");

        var problems = DocumentValidator.Validate(saved.Document);
        AssistantLog.Add(store, clock.GetUtcNow(), Who(source), "documents", saved.Id,
            $"Changed the {Word(saved)} for {saved.Document.Customer.Name}" + (saved.Xero.Number is { } n ? $" ({n})" : ""));
        AssistantSignal.Touch(store, "documents", clock);
        return new Prepared(saved.Id, Word(saved), saved.Document.Customer.Name, saved.Document.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            saved.Document.DueOrExpiryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", Money.Show(saved, saved.Document.Total ?? 0), problems,
            (xeroDraft
                ? $"Changed in Ignis. Xero still has the old copy of draft {saved.Xero.Number}: it waits under To approve for the user to check, then they click Update draft in Xero (or Discard changes to keep Xero's). It is not sent to the customer."
                : "Changed in Ignis. It waits under To approve for the user to check, marked as changed. Nothing has gone to Xero, and it is not sent to the customer.")
            + (problems.Count > 0 ? " It still needs: " + string.Join(" ", problems) : ""));
    }

    // A due or expiry date as assistants send it, yyyy-MM-dd; null when left out.
    private DateOnly? Due(string? typed)
    {
        var (given, date, problem) = Webignite.Core.Assistants.AssistantLookup.Date(typed, "the due or expiry date");
        if (problem.Length > 0)
            throw new ArgumentException(problem);
        if (given && date is { } d && d < DateOnly.FromDateTime(clock.GetLocalNow().DateTime))
            throw new ArgumentException("The due or expiry date can't be in the past.");
        return given ? date : null;
    }

    /// <summary>
    /// A new draft from an existing quote or invoice, waiting under To approve: a copy of the same kind (last month's
    /// invoice again), or an invoice from a quote. Today's date, no number; nothing goes anywhere from here.
    /// </summary>
    public Prepared Copy(string id, string? kind, DocumentSource source)
    {
        if (store.Get((id ?? "").Trim()) is not { } found)
            throw new ArgumentException("No quote or invoice has that id. Use list_documents to find it.");
        var to = kind?.Trim().ToLowerInvariant() switch
        {
            null or "" => found.Document.Kind,
            "quote" => DocumentKind.Quote,
            "invoice" => DocumentKind.Invoice,
            _ => throw new ArgumentException("kind must be quote or invoice, or left out for the same kind."),
        };
        if (found.Document.Kind == DocumentKind.Invoice && to == DocumentKind.Quote)
            throw new ArgumentException("An invoice can be copied to another invoice, not to a quote.");
        var settings = store.GetSetting<DocumentSettings>("documents") ?? new DocumentSettings();
        var copy = DocumentCopies.Copy(found, to, settings, DateOnly.FromDateTime(clock.GetLocalNow().DateTime), store.CompanyFor(found.Document.Customer.Name, found.Document.CompanyId));
        var stored = store.Save(copy with { Status = DocumentStatus.AwaitingApproval, Source = source });
        var problems = DocumentValidator.Validate(stored.Document);
        var what = to == DocumentKind.Quote ? "quote" : "invoice";
        AssistantLog.Add(store, clock.GetUtcNow(), Who(source), "documents", stored.Id,
            $"Made a {what} for {stored.Document.Customer.Name} from {OwnInvoicing.NumberOf(found) ?? "an earlier " + Word(found)}");
        AssistantSignal.Touch(store, "documents", clock);
        return new Prepared(stored.Id, what, stored.Document.Customer.Name, stored.Document.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            stored.Document.DueOrExpiryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", Money.Show(stored.Document.Total ?? 0, stored.Document.Currency), problems,
            "Copied in Ignis under To approve for the user to check, with today's date. Change it with change_document if anything differs. "
            + "Nothing has gone to Xero, and it is not sent to the customer."
            + (problems.Count > 0 ? " It still needs: " + string.Join(" ", problems) : ""));
    }

    private static string Who(DocumentSource source) => source == DocumentSource.ChatGpt ? "ChatGPT" : "Claude";

    private static string Word(StoredDocument s) => s.Document.Kind == DocumentKind.Quote ? "quote" : "invoice";

    private static List<Line> Lines(IReadOnlyList<DraftLine> lines) =>
        [.. lines.Where(l => !string.IsNullOrWhiteSpace(l.Description))
            .Select(l => new Line
            {
                Product = string.IsNullOrWhiteSpace(l.Item) ? null : l.Item.Trim(),
                Description = l.Description.Trim(),
                Quantity = l.UnitPrice is null && l.Quantity is null ? null : l.Quantity ?? 1,
                UnitPrice = l.UnitPrice,
            })];

    /// <summary>
    /// Lines sent back by an assistant, keeping what it can't see or send on the line it was: a discount on the line and
    /// Xero's item code. A line is the same one when it has the same words, or else the same item: in the same place first,
    /// then anywhere, as a line taken out or put in moves the rest.
    /// </summary>
    private static List<Line> KeepExtras(IReadOnlyList<Line> before, List<Line> after)
    {
        var was = new Line?[after.Count];
        var left = before.Select((line, at) => (line, at)).ToList();
        bool Words(Line a, Line b) => string.Equals(a.Description, b.Description, StringComparison.OrdinalIgnoreCase);
        bool Item(Line a, Line b) => a.Product is { Length: > 0 } item && string.Equals(item, b.Product, StringComparison.OrdinalIgnoreCase);
        Func<(Line Line, int At), Line, int, bool>[] tries =
        [
            (b, line, i) => b.At == i && Words(b.Line, line),
            (b, line, _) => Words(b.Line, line) && Item(b.Line, line),
            (b, line, _) => Words(b.Line, line),
            (b, line, i) => b.At == i && Item(b.Line, line),
            (b, line, _) => Item(b.Line, line),
        ];
        foreach (var same in tries)
            for (var i = 0; i < after.Count; i++)
                if (was[i] is null && left.FindIndex(b => same(b, after[i], i)) is >= 0 and var found)
                {
                    was[i] = left[found].line;
                    left.RemoveAt(found);
                }
        return [.. after.Select((line, i) => was[i] is { } old
            ? line with { DiscountPercent = old.DiscountPercent, DiscountAmount = old.DiscountAmount, ItemCode = old.ItemCode } : line)];
    }

    /// <summary>
    /// Old quotes and invoices from CSV text, kept for Eddie to look at on the Quotes or Invoices page and bring in or
    /// throw away. Nothing is added from here. Returns what it would bring in, so the assistant can say so.
    /// </summary>
    public object PrepareImport(string csv, string? kind, DocumentSource source)
    {
        if (string.IsNullOrWhiteSpace(csv))
            throw new ArgumentException("csv is empty. Send the rows with a heading line first.");
        if (csv.Length > PendingImport.Largest)
            throw new ArgumentException("That's too much at once. Send it in parts of a few thousand rows.");
        DocumentKind? parsed = kind?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "quote" or "quotes" => DocumentKind.Quote,
            "invoice" or "invoices" => DocumentKind.Invoice,
            _ => throw new ArgumentException("kind must be quote or invoice, or left out when the rows say."),
        };
        var plan = DocumentImport.Plan(csv, parsed, store.List(), clock.GetUtcNow());
        if (plan.Documents.Count == 0)
            return new { brought_in = 0, summary = DocumentImport.Summary(plan), skipped = plan.Skipped.Take(20), problems = plan.Problems.Take(20), waiting = false };
        var who = source == DocumentSource.ChatGpt ? "ChatGPT" : "Claude";
        store.SetSetting(PendingImport.SettingName, new PendingImport(csv, parsed, who, clock.GetUtcNow()));
        AssistantLog.Add(store, clock.GetUtcNow(), who, "documents", "", $"Got {Webignite.Core.Wording.Count(plan.Documents.Count, "old quote or invoice", "old quotes and invoices")} ready for you to bring in");
        return new
        {
            would_bring_in = plan.Documents.Count,
            summary = DocumentImport.Summary(plan),
            skipped = plan.Skipped.Take(20),
            problems = plan.Problems.Take(20),
            waiting = true,
            message = $"Nothing is added yet. The user sees this on the Quotes and Invoices pages and brings them in or throws them away. "
                + "A new import replaces one still waiting.",
        };
    }

    public IReadOnlyList<PriceEntry> Prices() => store.GetSetting<List<PriceEntry>>("price-list") ?? [];

    /// <summary>Quotes and invoices kept in Webignite, newest first.</summary>
    public IReadOnlyList<Listed> List(string? kind = null, string? customer = null, int limit = 20)
    {
        DocumentKind? only = kind?.Trim().ToLowerInvariant() switch
        {
            "quote" or "quotes" => DocumentKind.Quote,
            "invoice" or "invoices" => DocumentKind.Invoice,
            _ => null,
        };
        var wanted = Webignite.Core.Clients.ClientDirectory.Key(customer);
        return store.List(only)
            .Where(s => wanted.Length == 0 || Webignite.Core.Clients.ClientDirectory.Key(s.Document.Customer.Name).Contains(wanted, StringComparison.Ordinal))
            .Take(Math.Clamp(limit <= 0 ? 20 : limit, 1, 100))
            .Select(s => new Listed(s.Id, s.Document.Kind.ToString().ToLowerInvariant(), OwnInvoicing.NumberOf(s), s.Document.Customer.Name, s.Document.Reference,
                s.Document.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", Money.Show(s.Document.Total ?? 0, s.Document.Currency), StatusText(s),
                s.Document.Lines.Select(l => new ListedLine(string.IsNullOrWhiteSpace(l.Product) ? null : l.Product, l.Description, l.Quantity, l.UnitPrice,
                    l.DiscountPercent is > 0 and var lp ? $"{lp.ToString("0.##", CultureInfo.InvariantCulture)}% (kept when the line is sent back)"
                    : l.DiscountAmount is > 0 and var la ? Money.Show(la, s.Document.Currency) + " (kept when the line is sent back)" : null)).ToList(),
                Approvals.AssistantMayChange(s) && s.Own is null, s.Document.Notes,
                s.Document.DocumentDiscountPercent is { } percent ? $"{percent:0.##}%" : s.Document.DocumentDiscountAmount is { } amount ? Money.Show(amount, s.Document.Currency) : null,
                DocumentFields.Value(s.Document, DocumentFields.Project) is { Length: > 0 } project ? project : null,
                s.Document.DueOrExpiryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                s.Document.Kind == DocumentKind.Invoice && Receivables.IsOpenInvoice(s) ? Money.Show(Receivables.Outstanding(s), s.Document.Currency) : null))
            .ToList();
    }

    private static string StatusText(StoredDocument s) => s switch
    {
        { Settled.As: Settlement.Voided } => "void",
        { Settled.As: Settlement.Deleted } => "deleted",
        { Settled.As: { } how } => Settlements.Label(how).ToLowerInvariant(),
        { Status: DocumentStatus.Issued, Delivery.Emailed: not null } => s.Document.Kind == DocumentKind.Invoice && OwnInvoicing.Due(s) > 0
            ? $"made final in Ignis and emailed, {Money.Show(OwnInvoicing.Due(s), s.Document.Currency)} still owed" : "made final in Ignis and emailed",
        { Status: DocumentStatus.Issued } => "made final in Ignis, not emailed yet",
        { Delivery.Emailed: not null } => "emailed to the customer",
        { Delivery.Approved: not null } => "approved in Xero, not emailed",
        { Xero.State: XeroWriteState.Verified } => "draft in Xero",
        { Xero.State: XeroWriteState.Editing, ChangedByAssistant: not null } => "draft in Xero, changed here and waiting for the user to update Xero",
        { Xero.State: XeroWriteState.Editing } => "draft in Xero, being changed by the user",
        { Waiting: not null } => "made final by the user, waiting for signal to get its number" + (s.Waiting.Email ? " and be emailed" : ""),
        { Status: DocumentStatus.AwaitingApproval } => "waiting for the user under To approve, not in Xero yet",
        { Xero.Id: not null } => "in Xero",
        _ => "draft on the user's PC, not in Xero yet",
    };
}

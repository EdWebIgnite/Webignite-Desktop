using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Xero;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// Reading and saving quotes and invoices, for every page. Every change is made to the document as it is
/// stored now (<see cref="LocalStore.Update"/>), so an editor, the payment check and emailing can't undo each
/// other's work, and nothing that has gone to Xero is changed here by mistake.
/// </summary>
public sealed class DocumentService(LocalStore store)
{
    public StoredDocument? Get(string id) => store.Get(id);

    /// <summary>The document as stored now, or the copy given when it's gone.</summary>
    public StoredDocument Latest(StoredDocument stored) => store.Get(stored.Id) ?? stored;

    /// <summary>Newest first, optionally only quotes or only invoices.</summary>
    public IReadOnlyList<StoredDocument> List(DocumentKind? kind = null) => store.List(kind);

    /// <summary>A new draft on this PC.</summary>
    public StoredDocument Create(Document document) =>
        store.Save(new StoredDocument { Id = StoredDocument.NewId(), Document = document });

    /// <summary>
    /// Saves what was typed in the editor, but only while the document is still just on this PC, or is a Xero draft
    /// being changed here. Otherwise Xero holds the real copy: the stored document is returned unchanged, and the caller says so.
    /// A document that was deleted meanwhile is saved again, so the typing isn't lost. One waiting for signal is left as
    /// it is, as it's about to be numbered and sent as it stands.
    /// </summary>
    public StoredDocument SaveDraft(string id, Document document) =>
        store.Update(id, current => current.Status != DocumentStatus.Issued && current.Waiting is null && current.Xero.State is XeroWriteState.None or XeroWriteState.Editing ? current with { Document = document } : null)
        ?? store.Save(new StoredDocument { Id = id, Document = document });

    /// <summary>
    /// Once one of Webignite's own is linked to its Xero copy, a copy of that same Xero document brought in from Xero
    /// meanwhile (before the link was known) is removed, so it isn't listed and counted twice. Returns how many went.
    /// </summary>
    public int DropImportedCopies(StoredDocument ours)
    {
        if (ours.Xero.Id is not { } xeroId || ours.Document.Origin == DocumentOrigin.Xero)
            return 0;
        var copies = store.List(ours.Document.Kind)
            .Where(d => d.Id != ours.Id && d.Document.Origin == DocumentOrigin.Xero && string.Equals(d.Xero.Id, xeroId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var copy in copies)
            store.DeleteDocument(copy.Id);
        return copies.Count;
    }

    /// <summary>A new draft copied from another: the same customer, lines and notes, with fresh dates.</summary>
    public StoredDocument Copy(StoredDocument source, DocumentKind kind, DocumentSettings settings, DateOnly today) =>
        store.Save(DocumentCopies.Copy(source, kind, settings, today, store.CompanyFor(source.Document.Customer.Name, source.Document.CompanyId)));

    /// <summary>Changes a document as stored now. Null when it was deleted.</summary>
    public StoredDocument? Change(string id, Func<StoredDocument, StoredDocument?> change) => store.Update(id, change);

    /// <summary>
    /// Throws away something Claude or ChatGPT prepared, as long as it never reached Xero. Returns what was
    /// thrown away, for Undo, or null when it can't be.
    /// </summary>
    public StoredDocument? Reject(WaitingItem item)
    {
        if (!Approvals.CanReject(item))
            return null;
        var gone = Latest(item.Stored);
        if (gone.Xero.Id is not null)
            return null;
        store.DeleteDocument(gone.Id);
        return gone;
    }

    /// <summary>
    /// Deletes a quote or invoice that has never been in Xero (<see cref="Approvals.CanDeleteHere"/>), as it is stored
    /// now, on the other PC too. The lines its payments left under Money received go with it, so nothing points at an
    /// invoice that isn't there. Returns what was deleted, for Undo (<see cref="Restore(DeletedDocument)"/>), or null
    /// with why when it can't be: it went to Xero meanwhile, is gone already, is a deposit a final invoice takes off, or is a quote with a deposit no invoice takes off yet.
    /// </summary>
    public DeletedDocument? Delete(string id, out string? problem)
    {
        problem = null;
        if (store.Get(id) is not { } gone)
            return null;
        if (!Approvals.CanDeleteHere(gone))
        {
            problem = "It is being written to Xero right now. Try again once that's done.";
            return null;
        }
        if (gone.DepositFor is not null && Deposits.TakenBy(gone, store.List(DocumentKind.Invoice)) is { } final)
        {
            problem = $"{OwnInvoicing.NumberOf(final) ?? "The final invoice"} takes this deposit off. Delete that invoice first.";
            return null;
        }
        if (Deposits.HoldsQuote(gone, store.List(DocumentKind.Invoice)) is { } holds)
        {
            problem = holds;
            return null;
        }
        var payments = store.ListAllEntries().Where(e => e.DocumentId == gone.Id).ToList();
        foreach (var payment in payments)
            store.DeleteEntry(payment.Id);
        // Xero keeps its copy; the list keeps Ignis from bringing it back.
        if (XeroLeftOuts.IdsOf(gone).Count > 0)
            SaveLeftOut(XeroLeftOuts.Add(LeftOut(), gone, DateTimeOffset.UtcNow));
        SaveDeletedNumbers(DeletedNumbers.Add(GoneNumbers, gone));
        store.DeleteDocument(gone.Id);
        FreeQuoteOf(gone);
        return new DeletedDocument(gone, payments);
    }

    /// <summary>
    /// Voids an invoice made final here. The quote it was made from is accepted again, so it can be invoiced once more.
    /// Null when it was deleted; as it was when it can't be voided.
    /// </summary>
    public StoredDocument? Void(string id, DateTimeOffset now)
    {
        StoredDocument? made = null;
        var saved = store.Update(id, s => made = OwnInvoicing.Void(s, now));
        if (made is not null)
            FreeQuoteOf(made);
        return saved;
    }

    /// <summary>What follows once an invoice was voided another way: its quote is accepted again.</summary>
    public void Voided(StoredDocument invoice) => FreeQuoteOf(invoice);

    private void FreeQuoteOf(StoredDocument invoice)
    {
        if (invoice.FromQuote is { } quoteId && store.List(DocumentKind.Invoice) is var invoices)
            store.Update(quoteId, q => OwnInvoicing.FreeQuote(q, invoices));
    }

    /// <summary>What the next number of a kind is counted from: the documents here, and the numbers of deleted ones.</summary>
    public IReadOnlyList<StoredDocument> Numbered(DocumentKind kind) => DeletedNumbers.Counted(store.List(kind), GoneNumbers, kind);

    private List<DeletedNumber> GoneNumbers => store.GetSetting<List<DeletedNumber>>(DeletedNumbers.SettingName) ?? [];

    private void SaveDeletedNumbers(IReadOnlyList<DeletedNumber> list)
    {
        if (list.Count != GoneNumbers.Count)
            store.SetSetting(DeletedNumbers.SettingName, list.ToList());
    }

    /// <summary>Quotes and invoices deleted here that Xero still has (<see cref="XeroLeftOuts"/>), on both PCs.</summary>
    public IReadOnlyList<XeroLeftOut> LeftOut() => store.GetSetting<List<XeroLeftOut>>(XeroLeftOuts.SettingName) ?? [];

    /// <summary>Lets Ignis bring one in from Xero again, the next time it reads Xero.</summary>
    public void BringBack(string xeroId) => SaveLeftOut(XeroLeftOuts.Without(LeftOut(), [xeroId]));

    private void SaveLeftOut(IReadOnlyList<XeroLeftOut> list) => store.SetSetting(XeroLeftOuts.SettingName, list.ToList());

    /// <summary>Puts back a deleted quote or invoice and the money lines that went with it, for Undo.</summary>
    public StoredDocument Restore(DeletedDocument deleted)
    {
        if (XeroLeftOuts.IdsOf(deleted.Document) is { Count: > 0 } ids)
            SaveLeftOut(XeroLeftOuts.Without(LeftOut(), ids));
        SaveDeletedNumbers(DeletedNumbers.Without(GoneNumbers, deleted.Document));
        foreach (var payment in deleted.Payments)
            store.SaveEntry(payment);
        // Its quote is invoiced again.
        if (deleted.Document is { Own.Voided: null, FromQuote: { } quoteId })
            store.Update(quoteId, q => OwnInvoicing.MarkInvoiced(q, DateTimeOffset.Now));
        return Restore(deleted.Document);
    }

    /// <summary>
    /// Brings in old quotes and invoices from a spreadsheet (<see cref="DocumentImport"/>). Any whose number is here by
    /// now is left out. Returns the ids brought in, for Undo (<see cref="Unimport"/>).
    /// </summary>
    public IReadOnlyList<string> Import(IEnumerable<StoredDocument> documents)
    {
        var here = store.List().Select(d => (d.Document.Kind, Number: (OwnInvoicing.NumberOf(d) ?? d.Document.Number)?.Trim().ToUpperInvariant())).ToHashSet();
        var saved = new List<string>();
        foreach (var document in documents.Where(d => d.Document.Origin == DocumentOrigin.Import))
        {
            if (here.Add((document.Document.Kind, document.Document.Number?.Trim().ToUpperInvariant())))
                saved.Add(store.Save(document).Id);
        }
        return saved;
    }

    /// <summary>Takes out what one import brought in, for Undo. Only ones still as they came in from the spreadsheet.</summary>
    public int Unimport(IEnumerable<string> ids)
    {
        var gone = 0;
        foreach (var id in ids)
        {
            if (store.Get(id) is { Document.Origin: DocumentOrigin.Import } brought)
            {
                store.DeleteDocument(brought.Id);
                gone++;
            }
        }
        return gone;
    }

    /// <summary>
    /// Saves this exact record. Only for the Xero write steps, which hold the document (and keep the editor busy)
    /// from the first step to the last, saving each one before the next.
    /// </summary>
    public StoredDocument Put(StoredDocument stored) => store.Save(stored);

    /// <summary>Takes something in Xero off To approve by hand; it stays in its list and Xero isn't changed. Null when it can't be.</summary>
    public StoredDocument? TakeOffApprovals(WaitingItem item, DateTimeOffset now) =>
        Approvals.CanRemove(item) ? store.Update(item.Stored.Id, s => s with { OffApprovals = now }) : null;

    /// <summary>Puts it back on To approve, for Undo.</summary>
    public StoredDocument? PutBackOnApprovals(string id) => store.Update(id, s => s with { OffApprovals = null });

    /// <summary>Puts a rejected document back, for Undo.</summary>
    public StoredDocument Restore(StoredDocument stored) => store.Save(stored);

    /// <summary>Records that a reminder or follow-up went now, so it isn't offered again until the next one is due.</summary>
    public StoredDocument? MarkChased(string id, DateTimeOffset now) =>
        store.Update(id, s => s with { Delivery = s.Delivery with { Chased = now, ChaseCount = s.Delivery.ChaseCount + 1 } });

    /// <summary>Ticks off a document's open follow-up and reminder to-dos, once the mail went or it's settled.</summary>
    /// <remarks>Returns the to-dos that were open, so Undo can open them again.</remarks>
    public IReadOnlyList<Webignite.Core.Tasks.TaskItem> TickOffChasing(string id, DateTimeOffset now) => store.TickOffChasing(id, now);

    // Taking money off again (OwnInvoicing.TakeOff, SupplierBills.Unpay)

    /// <summary>
    /// Removes a line of money, and with it what it did: a payment comes off the invoice it was recorded against, which
    /// is owed again, and a supplier's bill it paid is owed again. Returns what went, for Undo (<see cref="PutBackMoney"/>).
    /// </summary>
    public RemovedMoney RemoveMoney(MoneyEntry entry)
    {
        StoredDocument? invoice = null;
        OwnPayment? payment = null;
        if (entry.DocumentId is { } id)
        {
            var changed = store.Update(id, s => (payment = OwnInvoicing.PaymentFor(s, entry)) is null ? null : OwnInvoicing.TakeOff(s, payment));
            invoice = payment is null ? null : changed;
        }
        SupplierBill? bill = null;
        if (entry.BillId is { } billId && store.GetSupplierBill(billId) is { } paid && SupplierBills.Unpay(paid, entry) is { } owed)
        {
            store.SaveSupplierBill(owed);
            bill = paid;
        }
        store.DeleteEntry(entry.Id);
        return new RemovedMoney(entry, invoice, payment, bill);
    }

    /// <summary>
    /// Takes a payment off an invoice made here, with its line under Money received when it has one. Null when it is off
    /// already. For Undo, <see cref="PutBackMoney"/>.
    /// </summary>
    public RemovedMoney? TakeOffPayment(string id, OwnPayment payment)
    {
        var line = payment.FromCredit ? null : store.ListAllEntries()
            .Where(e => e.DocumentId == id && e.Date == payment.Date && e.Amount == payment.Amount)
            .MinBy(e => (e.Created - payment.Recorded).Duration());
        StoredDocument? made = null;
        store.Update(id, s => made = OwnInvoicing.TakeOff(s, payment));
        if (made is null)
            return null;
        if (line is not null)
            store.DeleteEntry(line.Id);
        return new RemovedMoney(line, made, payment, null);
    }

    /// <summary>Puts back money taken off, and what it paid, for Undo.</summary>
    public void PutBackMoney(RemovedMoney removed, DateTimeOffset now)
    {
        if (removed.Entry is { } entry)
            store.SaveEntry(entry);
        if (removed is { Invoice: { } invoice, Payment: { } payment })
            store.Update(invoice.Id, s => OwnInvoicing.PutBack(s, payment, now));
        // Only while it is still owed: it may have been paid again meanwhile.
        if (removed.Bill is { } bill && store.GetSupplierBill(bill.Id) is { } today && SupplierBills.IsOwed(today))
            store.SaveSupplierBill(today with { Paid = bill.Paid, PaidEntryId = bill.PaidEntryId });
    }

    // Credit held for clients (ClientCredit)

    /// <summary>How much credit the client has with the company: paid over invoices and not yet used or paid back.</summary>
    /// <param name="currency">Only credit in this currency; any when left out.</param>
    public decimal CreditHeld(string client, string? companyId, string? currency = null) =>
        ClientCredit.Held(ClientNames.All(store.ListClients(), client), companyId, store.ListEntries(DateOnly.MinValue, DateOnly.MaxValue), store.List(DocumentKind.Invoice), currency);

    /// <summary>The client's credit with each company and in each currency on its own, the most first.</summary>
    public IReadOnlyList<HeldCredit> CreditByCompany(string client) =>
        ClientCredit.ByCompany(ClientNames.All(store.ListClients(), client), store.ListEntries(DateOnly.MinValue, DateOnly.MaxValue), store.List(DocumentKind.Invoice));

    /// <summary>
    /// Sets the client's credit against the invoice made here, as a payment from credit. No money entry is added, as no
    /// money came in. Null when there was no credit to use or nothing owed.
    /// </summary>
    public StoredDocument? UseCredit(string id, DateOnly date, DateTimeOffset now)
    {
        if (store.Get(id) is not { } invoice)
            return null;
        var held = CreditHeld(invoice.Document.Customer.Name, invoice.Document.CompanyId, Money.CurrencyOf(invoice.Document.Currency));
        return held > 0 ? store.Update(id, s => ClientCredit.Use(s, held, date, now)) : null;
    }

    /// <summary>Keeps an amount as credit for the client, e.g. what they paid over an invoice.</summary>
    public Webignite.Core.Finance.MoneyEntry KeepCredit(string client, decimal amount, DateOnly date, string? companyId, string? note, DateTimeOffset now, string? currency = null) =>
        store.SaveEntry(ClientCredit.Keep(client, amount, date, companyId, note, now, currency: currency));

    /// <summary>Records credit paid back to the client. Null, with the reason, when it can't be.</summary>
    public (Webignite.Core.Finance.MoneyEntry? Entry, string? Problem) RefundCredit(string client, decimal? amount, DateOnly? date, string? companyId, DateTimeOffset now, string? currency = null)
    {
        if (ClientCredit.CheckRefund(amount, date, CreditHeld(client, companyId, currency), DateOnly.FromDateTime(now.LocalDateTime), currency) is { } problem)
            return (null, problem);
        return (store.SaveEntry(ClientCredit.Refund(client, amount!.Value, date!.Value, companyId, now, currency)), null);
    }
}

/// <summary>A quote or invoice that was deleted, and the money lines its payments had left, kept for Undo.</summary>
public sealed record DeletedDocument(StoredDocument Document, IReadOnlyList<Webignite.Core.Finance.MoneyEntry> Payments);

/// <summary>A line of money removed, with the invoice payment it stood for or the bill it paid (as it was), for Undo.</summary>
public sealed record RemovedMoney(MoneyEntry? Entry, StoredDocument? Invoice, OwnPayment? Payment, SupplierBill? Bill);

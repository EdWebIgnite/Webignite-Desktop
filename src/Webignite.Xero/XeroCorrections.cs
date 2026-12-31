using System.Text.Json.Nodes;
using Webignite.Core.Documents;
using Webignite.Core.Xero;

namespace Webignite.Xero;

/// <summary>
/// Puts an invoice right in Xero: voids it (or deletes it while it's still a draft), drafts credit notes against
/// it and records payments. Voiding and payments happen only when Eddie clicked; credit notes go in as DRAFT for him to approve and
/// allocate in Xero. Each change goes through <c>update</c>, applied to the document as it is stored now.
/// </summary>
public sealed class XeroCorrections(XeroApi api, Func<StoredDocument, Func<StoredDocument, StoredDocument>, StoredDocument> update)
{
    /// <summary>
    /// Voids an approved invoice without payments, or deletes a draft, after reading where it stands in Xero.
    /// <paramref name="agreedToDelete"/> is what the person said yes to (delete the draft, or void it): when Xero has
    /// moved on since (the draft approved in Xero, say), nothing is done and the question is asked again.
    /// </summary>
    public async Task<StoredDocument> VoidAsync(StoredDocument stored, bool agreedToDelete, CancellationToken cancel = default)
    {
        if (!InvoiceCorrections.CanVoid(stored))
            throw new XeroException("Only an unpaid invoice in Xero can be voided.");
        var record = await ReadAsync(stored, cancel);
        var status = XeroApi.Str(record["Status"]);
        if (status is XeroStatuses.Voided or XeroStatuses.Deleted)
            return Settle(stored, status);
        if (status == XeroStatuses.Paid || Amount(record["AmountPaid"]) > 0 || Amount(record["AmountCredited"]) > 0)
            throw new XeroException("It has a payment or credit in Xero, so Xero won't void it. Remove that in Xero first, or draft a credit note instead.");

        if (XeroStatuses.IsDraft(status) != agreedToDelete)
        {
            update(stored, s => s with { Xero = s.Xero with { Status = status } });
            throw new XeroException(agreedToDelete
                ? "It was approved in Xero since, so it would be voided, not deleted. Nothing was changed; look again and void it if you still want to."
                : "It is a draft in Xero, so it would be deleted, not voided. Nothing was changed; look again and delete it if you still want to.");
        }
        var wanted = agreedToDelete ? XeroStatuses.Deleted : XeroStatuses.Voided;
        try
        {
            await api.PostAsync($"Invoices/{stored.Xero.Id}", new JsonObject { ["InvoiceID"] = stored.Xero.Id, ["Status"] = wanted },
                stored.Id + "-" + wanted.ToLowerInvariant(), cancel);
        }
        catch (XeroUncertainException)
        {
            // Reading it back says whether it landed.
        }
        if (XeroApi.Str((await ReadAsync(stored, cancel))["Status"]) != wanted)
            throw new XeroException("Couldn't tell whether Xero did it. Look at the invoice in Xero, then try again.");
        return Settle(stored, wanted);
    }

    /// <summary>
    /// Drafts a credit note in Xero against an approved invoice: for all of it when <paramref name="amount"/> is null,
    /// else for the amount, with the reason as its line. A second try after a dropped line won't make a second one.
    /// </summary>
    public async Task<StoredDocument> DraftCreditNoteAsync(StoredDocument stored, decimal? amount, string? reason, XeroTarget target, CancellationToken cancel = default)
    {
        if (!InvoiceCorrections.CanCredit(stored))
            throw new XeroException("Only an approved invoice in Xero, with something left to credit, can have a credit note.");
        if (InvoiceCorrections.CheckAmount(stored, amount) is { } problem)
            throw new XeroException(problem);
        if (InvoiceCorrections.IsFull(stored, amount))
            amount = null;
        else
            amount ??= InvoiceCorrections.Creditable(stored);

        var contactId = stored.Xero.ContactId is { Length: > 0 } known ? known : XeroApi.Str((await ReadAsync(stored, cancel))["Contact"]?["ContactID"]);
        var number = stored.Xero.Number ?? "the invoice";
        var payload = XeroPayload.CreditNote(stored.Document, number, contactId, target.AccountCode, target.TaxType,
            DateOnly.FromDateTime(DateTime.Today), amount, reason, target.BrandingThemeId);
        JsonObject made;
        try
        {
            var reply = await api.PutAsync("CreditNotes", new JsonObject { ["CreditNotes"] = new JsonArray(payload) },
                CreditKey(stored, amount, reason), cancel);
            made = reply["CreditNotes"]?[0] as JsonObject ?? throw new XeroUncertainException("Xero's reply had no credit note in it.");
        }
        catch (XeroUncertainException e)
        {
            throw new XeroException(e.Message + " Try again: Xero won't make it twice.", e);
        }
        var link = new CreditNoteLink
        {
            Id = XeroApi.Str(made["CreditNoteID"]),
            Number = XeroApi.Str(made["CreditNoteNumber"]) is { Length: > 0 } n ? n : null,
            Amount = Amount(made["Total"]) ?? amount ?? InvoiceCorrections.Creditable(stored),
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            Drafted = DateTimeOffset.UtcNow,
        };
        return update(stored, s => s with { CreditNotes = [.. s.CreditNotes, link] });
    }

    /// <summary>
    /// Records a payment against an approved invoice, only when Eddie clicked to. Xero is read first so an invoice
    /// paid or changed meanwhile isn't paid twice, and again after, so what's owed here is what Xero now says.
    /// </summary>
    public async Task<StoredDocument> RecordPaymentAsync(StoredDocument stored, decimal amount, DateOnly date, string bankAccountId, CancellationToken cancel = default)
    {
        if (!InvoicePayments.CanRecord(stored))
            throw new XeroException("Only an approved invoice with something still owed can have a payment recorded.");
        var before = XeroStandings.ToStanding(await ReadAsync(stored, cancel));
        if (before.Status != XeroStatuses.Authorised)
        {
            stored = update(stored, s => Receivables.Apply(s, before, DateTimeOffset.UtcNow).Changed ?? s);
            throw new XeroException($"It's {before.Status.ToLowerInvariant()} in Xero now, so no payment was recorded.");
        }
        if (before.AmountDue is { } due && amount > due)
        {
            stored = update(stored, s => Receivables.Apply(s, before, DateTimeOffset.UtcNow).Changed ?? s);
            throw new XeroException($"Xero says only {Money.Show(stored, due)} is still owed now, so nothing was recorded. Check the amount.");
        }

        var key = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{stored.Id}-payment-{date:yyyyMMdd}-{amount:0.00}-{before.AmountPaid ?? 0:0.00}");
        try
        {
            await api.PutAsync("Payments", new JsonObject
            {
                ["Payments"] = new JsonArray(new JsonObject
                {
                    ["Invoice"] = new JsonObject { ["InvoiceID"] = stored.Xero.Id },
                    ["Account"] = new JsonObject { ["AccountID"] = bankAccountId },
                    ["Date"] = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    ["Amount"] = amount,
                }),
            }, key, cancel);
        }
        catch (XeroUncertainException)
        {
            // Reading it back says whether it landed.
        }
        var after = XeroStandings.ToStanding(await ReadAsync(stored, cancel));
        stored = update(stored, s => Receivables.Apply(s, after, DateTimeOffset.UtcNow).Changed ?? s);
        if ((after.AmountPaid ?? 0) <= (before.AmountPaid ?? 0))
            throw new XeroException("Couldn't tell whether Xero recorded it. Look at the invoice in Xero before trying again.");
        return stored;
    }

    /// <summary>
    /// Attaches a file to the quote or invoice in Xero. With <paramref name="online"/> (invoices only), the client sees
    /// it on the online invoice too.
    /// </summary>
    public async Task<StoredDocument> AttachAsync(StoredDocument stored, string name, byte[] content, bool online, CancellationToken cancel = default)
    {
        if (!DocumentAttachments.CanAttach(stored))
            throw new XeroException("Create it in Xero first, then attach files to it.");
        if (DocumentAttachments.Check(name, content.LongLength) is { } problem)
            throw new XeroException(problem);
        var quote = stored.Document.Kind == DocumentKind.Quote;
        await api.AttachAsync($"{(quote ? "Quotes" : "Invoices")}/{stored.Xero.Id}", name, content, DocumentAttachments.MediaType(name),
            includeOnline: online && !quote, cancel);
        var attached = new XeroAttachment { Name = name, Bytes = content.LongLength, Online = online && !quote, Added = DateTimeOffset.UtcNow };
        return update(stored, s => s with { Attachments = [.. s.Attachments.Where(a => !string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)), attached] });
    }

    /// <summary>
    /// The same for a second try of the same credit note (so Xero won't make it twice) and different for another one:
    /// what's been credited already, the amount and the reason.
    /// </summary>
    private static string CreditKey(StoredDocument stored, decimal? amount, string? reason)
    {
        var text = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{stored.CreditNotes.Count}|{stored.CreditNotes.Sum(c => c.Amount):0.00}|{amount:0.00}|{reason?.Trim()}");
        return $"{stored.Id}-credit-{stored.CreditNotes.Count + 1}-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..12];
    }

    private StoredDocument Settle(StoredDocument stored, string status) =>
        update(stored, s => s with
        {
            Xero = s.Xero with { Status = status, AmountDue = 0 },
            Settled = new SettledState { On = DateTimeOffset.UtcNow, As = status == XeroStatuses.Voided ? Settlement.Voided : Settlement.Deleted },
        });

    private async Task<JsonObject> ReadAsync(StoredDocument stored, CancellationToken cancel) =>
        (await api.GetAsync($"Invoices/{stored.Xero.Id}", cancel))["Invoices"]?[0] as JsonObject
        ?? throw new XeroException("Xero didn't send it back. It may have been deleted in Xero.");

    private static decimal? Amount(JsonNode? node) => node is JsonValue v && v.TryGetValue<decimal>(out var d) ? d : null;
}

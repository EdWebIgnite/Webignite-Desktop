using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Data;
using Webignite.Xero;

namespace Webignite.Desktop;

/// <summary>Drafts a reminder for an overdue invoice, or a follow-up for a quote, from the invoices mailbox.</summary>
public static class Chasing
{
    /// <summary>
    /// Checks Xero, then opens the drafted mail in Mail for Eddie to read and send. Returns what to tell Eddie:
    /// a problem, that Xero says it's settled, or null when the mail is open.
    /// </summary>
    public static async Task<(string? Message, bool Problem)> DraftAsync(AppServices services, StoredDocument stored)
    {
        if (stored.Own is not null && stored.Xero.Id is null)
            return await DraftOwnAsync(services, services.Documents.Get(stored.Id) ?? stored);
        if (services.XeroSendingFor(stored.Document.CompanyId) is not { } sending)
            return ("Connect Xero in Settings first.", true);
        if (services.Drafts.InvoiceMailboxFor(stored.Document.CompanyId) is not { } mailbox)
            return (MailDrafts.NoInvoiceMailbox, true);
        try
        {
            var (ready, settled) = await sending.PrepareChaserAsync(stored, services.SenderName(stored.Document.CompanyId));
            if (ready is null)
                return ($"Xero says {stored.Xero.Number ?? "it"} is {(settled is { } how ? Settlements.Word(how) : "settled")}, so there's nothing to chase.", false);

            var pdf = await services.Drafts.AttachAsync(ready.PdfName, await services.PdfForXero(ready.InXero, ready.Pdf, ready.Values.OnlineLink));
            var filled = DocumentEmail.Fill(services.Settings.EmailTemplates.ChaserFor(stored.Document.Kind), ready.Values);
            var (to, cc) = services.Contacts.SendTo(stored.Document.Customer.Name, stored.Document.Kind == DocumentKind.Quote ? MailFor.Quotes : MailFor.Statements);
            var opened = services.Drafts.Open(new MailDraft(mailbox, to ?? ready.ContactEmail, filled.Subject, filled.Body)
            {
                Cc = cc,
                Attachments = [pdf],
                NoAddress = $"Xero has no email address for {ready.Values.ContactName}. Type it in To.",
                Unfilled = filled.Unfilled,
                Note = services.Drafts.WithMailboxNote(stored.Document.CompanyId, ViewModels.DocumentEditorViewModel.BrandedNote),
                Layout = () => DocumentMailLayout.Build(ready.Values, services.Settings.BrandFor(stored.Document.CompanyId),
                    services.Settings.BrandFor(stored.Document.CompanyId).Email is { Length: > 0 } email && email.Contains('@', StringComparison.Ordinal) ? email.Trim() : mailbox.Address),
                AfterSent = _ =>
                {
                    sending.MarkChased(services.Documents.Get(stored.Id) ?? ready.Stored);
                    services.Documents.TickOffChasing(stored.Id, DateTimeOffset.Now);
                    return Task.CompletedTask;
                },
            });
            return opened ? (null, false) : (MailDrafts.AnotherOpen, true);
        }
        catch (Exception e) when (e is XeroException or HttpRequestException or IOException or TaskCanceledException or InvalidOperationException)
        {
            return ("Couldn't get it ready: " + e.Message, true);
        }
    }

    /// <summary>
    /// A reminder or follow-up for one made final in Webignite: its own PDF (what is still due after payments and
    /// credit notes recorded here), the reminder or follow-up wording from Settings, from the invoices mailbox.
    /// </summary>
    private static async Task<(string? Message, bool Problem)> DraftOwnAsync(AppServices services, StoredDocument stored)
    {
        var companyId = stored.Document.CompanyId;
        if (stored.Settled is { } settled)
            return ($"{OwnInvoicing.NumberOf(stored) ?? "It"} is {(settled.As is { } how ? Settlements.Word(how) : "settled")}, so there's nothing to chase.", false);
        if (services.Drafts.InvoiceMailboxFor(companyId) is not { } mailbox)
            return (MailDrafts.NoInvoiceMailbox, true);
        try
        {
            var kind = stored.Document.Kind;
            var client = services.Clients.Find(stored.Document.Customer.Name);
            var brand = services.Settings.BrandFor(companyId);
            var sheet = services.SheetOf(stored);
            var bytes = await Task.Run(() => Webignite.Tools.DocumentPdfMaker.Make(sheet));
            var pdf = await services.Drafts.AttachAsync(sheet.FileName, bytes);
            var values = new DocumentEmailValues
            {
                Currency = stored.Document.Currency,
                Kind = kind,
                ContactName = client?.Called ?? stored.Document.Customer.Name,
                FirstName = client?.ContactPerson is { Length: > 0 } person ? PlannerPicks.FirstName(person) : null,
                Number = OwnInvoicing.NumberOf(stored) ?? "",
                Total = stored.Document.Total ?? 0,
                AmountDue = kind == DocumentKind.Invoice ? OwnInvoicing.Due(stored) : null,
                DueOrExpiryDate = stored.Document.DueOrExpiryDate,
                DaysOverdue = DocumentEmail.DaysOverdue(kind, stored.Document.DueOrExpiryDate, DateOnly.FromDateTime(DateTime.Today)),
                Reference = stored.Document.Reference,
                OnlineLink = sheet.PayLink,
                TradingName = services.SenderName(companyId),
            };
            var filled = DocumentEmail.FillOwn(services.Settings.EmailTemplates.ChaserFor(kind), values);
            var id = stored.Id;
            var (to, cc) = services.Contacts.SendTo(stored.Document.Customer.Name, kind == DocumentKind.Quote ? MailFor.Quotes : MailFor.Statements);
            var opened = services.Drafts.Open(new MailDraft(mailbox, to ?? ClientMail.First(client?.Email) ?? stored.Document.Customer.Email, filled.Subject, filled.Body)
            {
                Cc = cc,
                Attachments = [pdf],
                NoAddress = $"No email address is saved for {values.ContactName}. Type it in To.",
                Unfilled = filled.Unfilled,
                Note = services.Drafts.WithMailboxNote(companyId, ViewModels.DocumentEditorViewModel.BrandedNote),
                Layout = () => DocumentMailLayout.Build(values, brand, brand.Email is { Length: > 0 } email && email.Contains('@', StringComparison.Ordinal) ? email.Trim() : mailbox.Address),
                AfterSent = _ =>
                {
                    services.Documents.MarkChased(id, DateTimeOffset.UtcNow);
                    services.Documents.TickOffChasing(id, DateTimeOffset.Now);
                    return Task.CompletedTask;
                },
            });
            return opened ? (null, false) : (MailDrafts.AnotherOpen, true);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Webignite.Data.AppLog.Write("Getting a reminder ready for a quote or invoice made here", e);
            return ("Couldn't get it ready: " + e.Message, true);
        }
    }
}

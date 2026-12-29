using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;

namespace Webignite.Desktop;

/// <summary>A quote or invoice mail made here, ready to open in Mail or to send as it is.</summary>
internal sealed record OwnMail(MailAccount Mailbox, string? To, string? Cc, string ContactName, FilledEmail Filled, OutgoingAttachment Pdf, Func<MailLayout> Layout);

/// <summary>
/// The mail for a quote or invoice made final in Ignis: Ignis's own PDF of it, the wording from Settings, Email
/// wording, and the branded layout. The editor opens it in Mail; the waiting-for-signal queue sends it as it is.
/// </summary>
internal static class OwnDocumentMail
{
    /// <summary>
    /// Who a quote or invoice mail goes to: the client's people for quotes or invoices (the contact person in To,
    /// the rest in Cc), else their first email.
    /// </summary>
    public static (string? To, string? Cc) AddressFor(AppServices services, StoredDocument stored)
    {
        var client = services.Clients.Find(stored.Document.Customer.Name);
        return OwnDocumentEmail.AddressFor(stored, client, services.Store.GetContact);
    }

    /// <summary>Builds the PDF and the words. Null with why when there's no mailbox to send it from.</summary>
    public static async Task<(OwnMail? Mail, string? Problem)> PrepareAsync(AppServices services, StoredDocument stored)
    {
        var companyId = stored.Document.CompanyId;
        if (services.Drafts.InvoiceMailboxFor(companyId) is not { } mailbox)
            return (null, MailDrafts.NoInvoiceMailbox);
        var kind = stored.Document.Kind;
        var client = services.Clients.Find(stored.Document.Customer.Name);
        var brand = services.Settings.BrandFor(companyId);
        var sheet = services.SheetOf(stored);
        var bytes = await Task.Run(() => Webignite.Tools.DocumentPdfMaker.Make(sheet));
        var pdf = await services.Drafts.AttachAsync(sheet.FileName, bytes);
        var values = OwnDocumentEmail.Values(stored, client, brand, sheet.PayLink);
        var filled = DocumentEmail.FillOwn(services.Settings.EmailTemplates.For(kind), values);
        var acceptTo = OwnDocumentEmail.AcceptTo(brand, mailbox.Address);
        var (to, cc) = AddressFor(services, stored);
        return (new OwnMail(mailbox, to, cc, values.ContactName, filled, pdf, () => DocumentMailLayout.Build(values, brand, acceptTo)), null);
    }
}

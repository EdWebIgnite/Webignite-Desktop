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
        var (to, cc) = services.Contacts.SendTo(client, stored.Document.Kind == DocumentKind.Quote ? MailFor.Quotes : MailFor.Invoices);
        var address = to ?? ClientMail.First(client?.Email) ?? stored.Document.Customer.Email;
        return (string.IsNullOrWhiteSpace(address) ? null : address.Trim(), to is null ? null : cc);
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
        var sheet = DocumentSheets.Build(stored, brand, client, services.CompanyOf(companyId)?.VatNumber);
        var bytes = await Task.Run(() => Webignite.Tools.DocumentPdfMaker.Make(sheet));
        var pdf = await services.Drafts.AttachAsync(sheet.FileName, bytes);
        var values = new DocumentEmailValues
        {
            Currency = stored.Document.Currency,
            Kind = kind,
            ContactName = client?.Called ?? stored.Document.Customer.Name,
            FirstName = FirstName(client?.ContactPerson),
            Number = OwnInvoicing.NumberOf(stored) ?? "",
            Total = stored.Document.Total ?? 0,
            AmountDue = kind == DocumentKind.Invoice ? OwnInvoicing.Due(stored) : null,
            DueOrExpiryDate = stored.Document.DueOrExpiryDate,
            Reference = stored.Document.Reference,
            OnlineLink = sheet.PayLink,
            TradingName = string.IsNullOrWhiteSpace(brand.CompanyName) ? "Webignite" : brand.CompanyName.Trim(),
        };
        var filled = DocumentEmail.FillOwn(services.Settings.EmailTemplates.For(kind), values);
        // A quote's Accept this quote button replies to the email in the layout's footer, else this mailbox.
        var acceptTo = brand.Email is { Length: > 0 } email && email.Contains('@', StringComparison.Ordinal) ? email.Trim() : mailbox.Address;
        var (to, cc) = AddressFor(services, stored);
        return (new OwnMail(mailbox, to, cc, values.ContactName, filled, pdf, () => DocumentMailLayout.Build(values, brand, acceptTo)), null);
    }

    private static string? FirstName(string? person) =>
        string.IsNullOrWhiteSpace(person) ? null : person.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
}

using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.People;
using Webignite.Core.Xero;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;
using Webignite.Tools;

namespace Webignite.Phone;

/// <summary>
/// Quotes and invoices made on the phone, by the PC's rules and with its settings, which come over with the rest. Made
/// final in Ignis, the phone does it all: the number from the workspace's one list, the PDF, and the mail. With Xero,
/// the phone only makes the draft; putting it in Xero and emailing it from there is asked of my PC, which is signed in to Xero.
/// </summary>
public sealed class PhoneBilling(LocalStore store, SyncService sync, AccountClient account, TimeProvider clock)
{
    private readonly NumberGiver numbers = new(store, () => account, () => account.IsSignedIn);

    public DocumentSettings Settings => store.GetSetting<DocumentSettings>("documents") ?? new DocumentSettings();

    public IReadOnlyList<Company> Companies => (store.GetSetting<CompanySettings>("companies") ?? new CompanySettings()).Companies;

    public Company? CompanyOf(string? id) => CompanyBilling.Of(store.GetSetting<CompanySettings>("companies") ?? new CompanySettings(), id);

    public IReadOnlyList<PriceEntry> PriceList => store.GetSetting<List<PriceEntry>>("price-list") ?? [];

    public MailBrand BrandFor(string? companyId) =>
        companyId is { Length: > 0 } id && (store.GetSetting<Dictionary<string, MailBrand>>("company-brands") ?? []).TryGetValue(id, out var own) ? own
        : store.GetSetting<MailBrand>("mail-brand") ?? new MailBrand();

    /// <summary>Quotes and invoices are numbered and sent in Ignis rather than Xero, as set on the PC.</summary>
    public bool Own
    {
        get
        {
            var settings = Settings;
            var xero = store.GetSetting<XeroSet>("xero");
            return settings.MakeInWebignite || !XeroSwitch.IsOn(settings.UseXero, xero?.ClientId is { Length: > 0 } || xero?.TenantId is { Length: > 0 });
        }
    }

    // Only whether Xero was set up, of the PC's own Xero settings.
    private sealed record XeroSet(string? ClientId = null, string? TenantId = null);

    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    /// <summary>A quote or invoice that can still be changed: nobody but us has it.</summary>
    public static bool CanChange(StoredDocument stored) => OwnInvoicing.CanIssue(stored) && stored.Waiting is null;

    public StoredDocument? Get(string id) => store.Get(id);

    public Client? ClientOf(StoredDocument stored) => ClientDirectory.Find(store.ListClients(), stored.Document.Customer.Name);

    /// <summary>The document with its dates, currency, VAT and totals worked out, as the PC does.</summary>
    /// <param name="picked">Another company picked for it; null while it stays with the one it has.</param>
    public Document Complete(Document document, Company? picked = null)
    {
        var done = DocumentDefaults.Complete(document, Settings, Today, picked ?? CompanyOf(document.CompanyId));
        // One whose figures are kept as they came still says which company it is from.
        return picked is not null && done.CompanyId != picked.Id ? done with { CompanyId = picked.Id } : done;
    }

    public StoredDocument Save(StoredDocument stored)
    {
        var saved = store.Update(stored.Id, now => CanChange(now) ? now with { Document = stored.Document } : null)
            ?? (store.Get(stored.Id) is { } locked ? locked : store.Save(stored));
        sync.SendDocument(saved.Id);
        return saved;
    }

    public StoredDocument? Change(string id, Func<StoredDocument, StoredDocument?> change)
    {
        var changed = store.Update(id, change);
        if (changed is not null)
            sync.SendDocument(id);
        return changed;
    }

    /// <summary>Deletes a draft; hands it back for Undo, or null when it is a draft no longer.</summary>
    public StoredDocument? Delete(string id)
    {
        if (store.Get(id) is not { } stored || !CanChange(stored))
            return null;
        store.DeleteDocument(id);
        sync.SendDocument(id);
        return stored;
    }

    public void PutBack(StoredDocument stored)
    {
        store.Save(stored);
        sync.SendDocument(stored.Id);
    }

    /// <summary>A new invoice from a quote, or a copy, as the PC makes one; not kept until it's saved.</summary>
    public StoredDocument Copy(StoredDocument source, DocumentKind kind) => DocumentCopies.Copy(source, kind, Settings, Today);

    /// <summary>
    /// Makes a draft final: its number from the workspace's one list, so no PC or phone can give the same, and it can't
    /// be changed after. Null with why when it can't be, no signal included.
    /// </summary>
    public async Task<(StoredDocument? Issued, string? Problem)> IssueAsync(string id, CancellationToken cancel = default)
    {
        if (store.Get(id) is not { } draft || !CanChange(draft))
            return (null, "It can't be made final here any more: it was changed on the PC meanwhile.");
        if (DocumentValidator.Validate(draft.Document) is { Count: > 0 } problems)
            return (null, string.Join(" ", problems));
        if (ClientOf(draft) is { Check: { } check } client)
            return (null, $"{check.What} Open {client.Name}'s page on the PC and click It's right first, so nothing goes to the wrong address.");
        var kind = draft.Document.Kind;
        var (settings, company) = (Settings, CompanyOf(draft.Document.CompanyId));
        var all = store.List(kind);
        var next = CompanyBilling.NextNumber(kind, all.Where(d => d.Id != id), company, settings.NextNumberFor(kind));
        var given = await numbers.AskAsync(SharedNumbers.ListOf(kind), company?.Id, next, id, cancel);
        // A PC may number on its own when nobody else can; a phone never does, as its copy may be behind the PC's.
        if (given.Number is null)
            return (null, given.Problem ?? "It gets its number from the sync server, which needs an update first. Make it final on the PC.");
        var issued = Change(id, s => CompanyBilling.Issue(
            s.FromQuote is { } quoteId && store.Get(quoteId) is { } quote ? Deposits.Take(s, quote, store.List()) : s,
            all, clock.GetLocalNow(), company, settings.NextNumberFor(kind), settings.QuoteExpiryDays, given.Number));
        if (issued is not { Status: DocumentStatus.Issued })
            return (null, "It couldn't be made final: it was changed on the PC meanwhile.");
        if (issued.FromQuote is { } from)
            Change(from, q => OwnInvoicing.MarkInvoiced(q, clock.GetLocalNow()));
        return (issued, null);
    }

    /// <summary>The PDF as the PC makes it, in the layout picked there.</summary>
    public (string Name, byte[] Data) Pdf(StoredDocument stored)
    {
        var sheet = SheetOf(stored);
        return (sheet.FileName, DocumentPdfMaker.Make(sheet));
    }

    private DocumentSheet SheetOf(StoredDocument stored) =>
        DocumentSheets.Build(stored, BrandFor(stored.Document.CompanyId), ClientOf(stored), CompanyOf(stored.Document.CompanyId)?.VatNumber,
            (store.GetSetting<DocumentDesigns>("document-designs") ?? new DocumentDesigns()).For(stored.Document.Kind, stored.Document.CompanyId));

    public (string? To, string? Cc) AddressFor(StoredDocument stored) => OwnDocumentEmail.AddressFor(stored, ClientOf(stored), store.GetContact);

    /// <summary>The mail for one made final: who to, the wording from Settings on the PC, and the branded layout it goes out in.</summary>
    public OutgoingMail MailFor(StoredDocument stored, MailAccount mailbox)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        var brand = BrandFor(stored.Document.CompanyId);
        var values = OwnDocumentEmail.Values(stored, ClientOf(stored), brand, SheetOf(stored).PayLink);
        var filled = DocumentEmail.FillOwn((store.GetSetting<EmailTemplates>("email-templates") ?? new EmailTemplates()).For(stored.Document.Kind), values);
        var (to, cc) = AddressFor(stored);
        return new OutgoingMail
        {
            AccountId = mailbox.Id,
            To = Recipients.Parse(to ?? "").People,
            Cc = Recipients.Parse(cc ?? "").People,
            Subject = filled.Subject,
            Body = filled.Body,
            Layout = DocumentMailLayout.Build(values, brand, OwnDocumentEmail.AcceptTo(brand, mailbox.Address)),
        };
    }

    /// <summary>The mailbox quotes and invoices go from: the PC's one for invoices, else the first on the phone.</summary>
    public MailAccount? Mailbox => MailAccounts.ForInvoices(store.ListMailAccounts()) ?? store.ListMailAccounts().FirstOrDefault();

    /// <summary>
    /// The quote or invoice a mail kept in Drafts was written for, when it is still one this phone mails: made final in
    /// Ignis and not voided. Null for any other draft.
    /// </summary>
    public string? MailedBy(byte[] draft) =>
        MailComposer.DocumentOf(draft) is { } id && store.Get(id) is { Status: DocumentStatus.Issued, Own.Voided: null } ? id : null;

    /// <summary>Its mail went: who to and when, so the PC knows it's with the client.</summary>
    public void Emailed(string id, IReadOnlyList<MailPerson> to) => Change(id, s => s with
    {
        Delivery = s.Delivery with { Approved = s.Delivery.Approved ?? clock.GetLocalNow(), Emailed = clock.GetLocalNow(), EmailedTo = Recipients.Short(to) },
    });
}

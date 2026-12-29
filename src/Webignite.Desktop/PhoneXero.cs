using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Writing;
using Webignite.Core.Xero;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;
using Webignite.Xero;

namespace Webignite.Desktop;

/// <summary>
/// What the phone asks of Xero for a quote or invoice made on it (<see cref="PhoneChangesTaker"/>), as this PC is the one
/// signed in there. The person clicked for it on the phone, the same buttons as in the editor: put in Xero as a draft, or
/// email it, an invoice approved first. Each step is the editor's own; anything it would ask a person there is a no here,
/// said on the phone, so nothing is guessed.
/// </summary>
internal sealed class PhoneXero(AppServices services) : IPhoneXero
{
    private const string NotConnected = "Xero isn't connected on the PC. Connect it in Settings there first.";

    public async Task<string?> ToXeroAsync(string documentId)
    {
        if (services.Documents.Get(documentId) is not { } stored)
            return "It's no longer on the PC.";
        // There already, from the phone asking twice or somebody at the PC.
        if (stored.Xero.State == XeroWriteState.Verified)
            return null;
        if (stored.Status == DocumentStatus.Issued)
            return "It was made final in Ignis, so it doesn't go to Xero.";
        var companyId = stored.Document.CompanyId;
        if (services.XeroDraftsFor(companyId) is not { } drafts)
            return NotConnected;
        if (services.Settings.Xero.AccountCode is not { } account)
            return "Pick the sales account on the PC first, in Settings, Xero.";
        if (ToCheck(stored) is { } check)
            return check;
        var problems = DocumentValidator.Validate(stored.Document);
        if (problems.Count > 0)
            return string.Join(" ", problems);
        try
        {
            var target = new XeroTarget(account, CompanyBilling.XeroTaxType(services.CompanyOf(companyId), stored.Document), BrandingThemeId: services.Settings.Xero.BrandingThemeId);
            // One left half done is looked up in Xero, never sent a second time.
            var result = stored.Xero.State == XeroWriteState.None
                ? await drafts.CreateAsync(stored, target, customerEmail: ClientMail.First(ClientOf(stored)?.Email))
                : await drafts.CheckAsync(stored);
            services.Documents.DropImportedCopies(result.Stored);
            return result switch
            {
                XeroDrafts.Result.Done => null,
                XeroDrafts.Result.Stopped stopped => stopped.Reason,
                _ => $"{stored.Document.Customer.Name} doesn't match one contact in Xero. Open it on the PC and choose Create in Xero, to pick who it is.",
            };
        }
        // Xero out of reach or too slow is tried again after the next sync rather than given up on; one left half done
        // is looked up there first, never sent a second time.
        catch (XeroException e) when (e.InnerException is HttpRequestException or TaskCanceledException)
        {
            throw new HttpRequestException(e.Message, e);
        }
        catch (XeroException e)
        {
            AppLog.Write("Putting a quote or invoice from the phone in Xero", e);
            return e.Message;
        }
        catch (TaskCanceledException e)
        {
            throw new HttpRequestException("Xero didn't answer in time.", e);
        }
    }

    public async Task<string?> EmailAsync(string documentId, string? to, string? cc, DateTimeOffset asked)
    {
        if (services.Documents.Get(documentId) is not { } stored)
            return "It's no longer on the PC.";
        if (stored.Delivery.Emailed >= asked)
            return null;
        var people = Recipients.Parse(to ?? "");
        if (people.People.Count == 0)
            return $"\"{to}\" isn't an email address Ignis can send to.";
        if (ToCheck(stored) is { } check)
            return check;
        if (stored.Xero.State != XeroWriteState.Verified && await ToXeroAsync(documentId) is { } problem)
            return problem;
        var companyId = stored.Document.CompanyId;
        if (services.XeroSendingFor(companyId) is not { } sending)
            return NotConnected;
        if (services.Drafts.InvoiceMailboxFor(companyId) is not { } mailbox)
            return MailDrafts.NoInvoiceMailbox;
        stored = services.Documents.Get(documentId) ?? stored;
        try
        {
            var ready = await sending.PrepareAsync(stored, services.SenderName(companyId), brandingThemeId: services.Settings.Xero.BrandingThemeId);
            stored = ready.Stored;
            var quote = stored.Document.Kind == DocumentKind.Quote;
            var expiryDays = services.Settings.Documents.QuoteExpiryDays;
            // A quote is marked sent as its mail goes, so the PDF in it says QUOTE.
            var xeros = quote ? await sending.QuoteSentPdfAsync(stored, expiryDays) : ready.Pdf;
            // Read again: marking it sent can move how long it's valid.
            var pdf = await services.PdfForXero(services.Documents.Get(documentId) ?? stored, xeros, ready.Values.OnlineLink);
            var filled = DocumentEmail.Fill(services.Settings.EmailTemplates.For(stored.Document.Kind), ready.Values);
            var brand = services.Settings.BrandFor(companyId);
            var values = ready.Values with { DueOrExpiryDate = services.Documents.Get(documentId)?.Document.DueOrExpiryDate ?? ready.Values.DueOrExpiryDate };
            var note = await services.Mail.SendAsync(mailbox, await BuildAsync(services, mailbox, people.People, Recipients.Parse(cc ?? "").People, filled,
                await services.Drafts.AttachAsync(ready.PdfName, pdf), DocumentMailLayout.Build(values, brand, OwnDocumentEmail.AcceptTo(brand, mailbox.Address))));
            if (note is not null)
                AppLog.Write("Emailing a quote or invoice from the phone", new InvalidOperationException(note));
            try
            {
                await sending.MarkSentAsync(stored, people.People, expiryDays);
            }
            catch (Exception e) when (e is XeroException or HttpRequestException or TaskCanceledException)
            {
                // The mail has gone and it's marked so here; only Xero's own mark is missing, as after the editor's Send.
                AppLog.Write("Telling Xero a quote or invoice was sent", e);
            }
            services.Notify($"{ready.Values.Number} emailed to {Recipients.Short(people.People)}", "As asked on your phone. Click here to open it.",
                () => services.Go.Document(services.Documents.Get(documentId) ?? stored));
            return null;
        }
        catch (MailMayHaveGoneException e)
        {
            // Never sent again on its own, or the client could get it twice.
            AppLog.Write("Emailing a quote or invoice from the phone", e);
            NotEmailed(documentId, "Its mail may not have gone. Check Sent before emailing it again.");
            return $"Its mail may not have gone: {e.Message} Check Sent before emailing it again.";
        }
        // Xero out of reach before the mail was made: tried again after the next sync. Nothing has gone to the client yet,
        // and telling Xero it was sent has its own catch further up.
        catch (XeroException e) when (e.InnerException is HttpRequestException or TaskCanceledException)
        {
            throw new HttpRequestException(e.Message, e);
        }
        catch (Exception e) when (e is XeroException or MailException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write("Emailing a quote or invoice from the phone", e);
            NotEmailed(documentId, e.Message);
            return "Its mail didn't go. " + e.Message;
        }
        catch (TaskCanceledException e)
        {
            throw new HttpRequestException("Xero didn't answer in time.", e);
        }
    }

    /// <summary>
    /// A quote or invoice mail as Mail would send it: the words with the mailbox's signature after them, its pictures
    /// carried in the mail, inside the branded layout.
    /// </summary>
    internal static async Task<MimeKit.MimeMessage> BuildAsync(AppServices services, MailAccount mailbox, IReadOnlyList<MailPerson> to, IReadOnlyList<MailPerson> cc,
        FilledEmail filled, OutgoingAttachment pdf, MailLayout layout)
    {
        ArgumentNullException.ThrowIfNull(services);
        // Nobody reads it before it goes, so a line with a placeholder that couldn't be filled is left out.
        var words = filled.WithoutUnfilled();
        var writing = RichText.Starting(words.Body, RichText.Signature(mailbox.Signature, mailbox.SignatureImage, mailbox.SignatureImageType));
        var ids = new Dictionary<byte[], string>(ReferenceEqualityComparer.Instance);
        string PictureId(PictureBlock p) => ids.TryGetValue(p.Data, out var id) ? id : ids[p.Data] = $"cid:picture{Guid.NewGuid():N}@webignite";
        var pictures = writing.Blocks.OfType<PictureBlock>().GroupBy(PictureId).Select(g => g.First()).ToList();
        var outgoing = new OutgoingMail
        {
            AccountId = mailbox.Id,
            To = to,
            Cc = cc,
            Subject = words.Subject,
            Body = RichText.ToText(writing),
            Html = RichHtml.Write(writing, PictureId),
            Images = pictures.Select(p => new InlineImage(PictureId(p)[4..], p.Data, p.ContentType)).ToList(),
            Attachments = [pdf],
            Layout = layout,
        };
        return await Task.Run(() => MailComposer.Build(outgoing, mailbox));
    }

    // Said at the PC too: the phone says it as well, but whoever is at the PC may be the one who can put it right.
    private void NotEmailed(string documentId, string why)
    {
        if (services.Documents.Get(documentId) is { } stored)
            services.Notify($"{OwnInvoicing.NumberOf(stored) ?? "A quote or invoice"} wasn't emailed", "Asked on your phone. " + why + " Click here to open it.",
                () => services.Go.Document(services.Documents.Get(documentId) ?? stored));
    }

    private Client? ClientOf(StoredDocument stored) => services.Clients.Find(stored.Document.Customer.Name);

    // Claude or ChatGPT changed this client's address and nobody has said it's right yet, as in the editor.
    private string? ToCheck(StoredDocument stored) => ClientOf(stored) is { Check: { } check } client
        ? $"{check.What} Open {client.Name}'s page on the PC and click It's right first, so nothing goes to the wrong address." : null;
}

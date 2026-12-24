using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Writing;
using Webignite.Data;
using Webignite.Mail;
using Webignite.Services;

namespace Webignite.Desktop;

/// <summary>
/// Quotes and invoices made final on this PC with no signal (<see cref="WaitingForSignal"/>): once a minute it asks the
/// sync server for each one's number, makes it final, and, when that was asked, emails it as Approve and email would
/// have, from the invoice mailbox with Ignis's own PDF. A note says when each one has gone.
/// </summary>
public sealed class SignalQueue(AppServices services)
{
    private bool running;

    /// <summary>This PC's name, as kept on what it set waiting.</summary>
    public static string Device => Environment.MachineName;

    /// <summary>Runs after one has been numbered (and mailed), so the open lists and editor show it.</summary>
    public Action? Changed { get; set; }

    /// <summary>Whether anything here is waiting, so the minute's look costs nothing when nothing is.</summary>
    public bool Any() => WaitingForSignal.MineToSend(services.Documents.List(), Device).Count > 0;

    /// <summary>Tries each one whose time has come. One run at a time.</summary>
    public async Task RunAsync()
    {
        if (running || services.IsDemo)
            return;
        running = true;
        try
        {
            var now = DateTimeOffset.Now;
            foreach (var waiting in WaitingForSignal.MineToSend(services.Documents.List(), Device))
            {
                if (!WaitingForSignal.Due(waiting.Waiting!, now))
                    continue;
                if (!await TryOne(waiting))
                    break; // no signal for one is no signal for the rest
            }
        }
        finally
        {
            running = false;
        }
    }

    // False when the server still can't be reached.
    private async Task<bool> TryOne(StoredDocument waiting)
    {
        var kind = waiting.Document.Kind;
        var company = services.CompanyOf(waiting.Document.CompanyId);
        var settings = services.Settings.Documents;
        var next = CompanyBilling.NextNumber(kind, services.Documents.Numbered(kind).Where(d => d.Id != waiting.Id), company, settings.NextNumberFor(kind));
        var given = await services.AskNumber(SharedNumbers.ListOf(kind), company?.Id, next, waiting.Id);
        if (given.From == NumberSource.NoSignal)
        {
            services.Documents.Change(waiting.Id, s => WaitingForSignal.Tried(s, DateTimeOffset.Now));
            return false;
        }
        if (!given.NumberHere && given.Number is null)
        {
            // The server said no: it goes back to a draft, so it's never left waiting for good.
            services.Documents.Change(waiting.Id, s => WaitingForSignal.Stop(s, DateTimeOffset.Now));
            services.ShowNote?.Invoke($"A {(kind == DocumentKind.Quote ? "quote" : "invoice")} for {waiting.Document.Customer.Name} wasn't made final",
                $"{given.Problem} It's a draft again. Click here to open it.", () => Open(waiting.Id));
            Changed?.Invoke();
            return true;
        }
        var all = services.Documents.Numbered(kind);
        var wait = waiting.Waiting!;
        // What the queue itself made final: one that stopped waiting and was made final by hand meanwhile comes back from
        // Change as final too, and must not be mailed by itself.
        StoredDocument? made = null;
        var issued = services.Documents.Change(waiting.Id, s => made = s.Waiting is null ? null
            : CompanyBilling.Issue(WithDeposits(s) with { Waiting = null }, all, DateTimeOffset.Now, company, settings.NextNumberFor(kind), settings.QuoteExpiryDays, given.Number));
        if (made is null || issued is not { Status: DocumentStatus.Issued, Own: not null })
        {
            Changed?.Invoke(); // stopped waiting or deleted meanwhile
            return true;
        }
        if (issued.FromQuote is { } quoteId)
            services.Documents.Change(quoteId, q => OwnInvoicing.MarkInvoiced(q, DateTimeOffset.Now));
        var number = issued.Own.Number;
        if (!wait.Email || wait.To is null)
        {
            Tell(WaitingForSignal.MadeFinal(number, null), issued.Id);
            return true;
        }
        await Send(issued, wait);
        return true;
    }

    private async Task Send(StoredDocument issued, SignalWait wait)
    {
        var number = issued.Own!.Number;
        try
        {
            var (mail, problem) = await OwnDocumentMail.PrepareAsync(services, issued);
            if (mail is null)
            {
                Tell(WaitingForSignal.MadeFinal(number, $"its mail couldn't go: {problem}"), issued.Id);
                return;
            }
            var to = Recipients.Parse(wait.To);
            if (to.People.Count == 0)
            {
                Tell(WaitingForSignal.MadeFinal(number, $"\"{wait.To}\" isn't an email address Ignis can send to."), issued.Id);
                return;
            }
            // As Mail would have it: the words with the mailbox's signature after them, its picture carried in the mail.
            var writing = RichText.Starting(mail.Filled.Body, RichText.Signature(mail.Mailbox.Signature, mail.Mailbox.SignatureImage, mail.Mailbox.SignatureImageType));
            var ids = new Dictionary<byte[], string>(ReferenceEqualityComparer.Instance);
            string PictureId(PictureBlock p) => ids.TryGetValue(p.Data, out var id) ? id : ids[p.Data] = $"cid:picture{Guid.NewGuid():N}@webignite";
            var pictures = writing.Blocks.OfType<PictureBlock>().GroupBy(PictureId).Select(g => g.First()).ToList();
            var outgoing = new OutgoingMail
            {
                AccountId = mail.Mailbox.Id,
                To = to.People,
                Cc = Recipients.Parse(wait.Cc).People,
                Subject = mail.Filled.Subject,
                Body = RichText.ToText(writing),
                Html = RichHtml.Write(writing, PictureId),
                Images = pictures.Select(p => new InlineImage(PictureId(p)[4..], p.Data, p.ContentType)).ToList(),
                Attachments = [mail.Pdf],
                Layout = mail.Layout(),
            };
            var message = MailComposer.Build(outgoing, mail.Mailbox);
            var note = await services.Mail.SendAsync(mail.Mailbox, message);
            if (note is not null)
                AppLog.Write("Sending a quote or invoice that waited for signal", new InvalidOperationException(note));
            var now = DateTimeOffset.Now;
            services.Documents.Change(issued.Id, s => s with
            {
                Delivery = s.Delivery with { Approved = s.Delivery.Approved ?? now, Emailed = now, EmailedTo = Recipients.Short(to.People) },
            });
            var (title, text) = WaitingForSignal.Went(number, Recipients.Short(to.People), wait.Since, now);
            Tell((title, text), issued.Id);
        }
        catch (MailMayHaveGoneException e)
        {
            // It may have gone: never sent again on its own, or the client could get it twice.
            AppLog.Write("Sending a quote or invoice that waited for signal", e);
            Tell(WaitingForSignal.MadeFinal(number, $"its mail may not have gone: {e.Message} Check Sent before emailing it again."), issued.Id);
        }
        catch (Exception e) when (e is MailException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write("Sending a quote or invoice that waited for signal", e);
            Tell(WaitingForSignal.MadeFinal(number, $"its mail couldn't go: {e.Message}"), issued.Id);
        }
    }

    // A final invoice from a quote takes the quote's deposits off, as they stand when it is made final.
    private StoredDocument WithDeposits(StoredDocument invoice) =>
        invoice.FromQuote is { } quoteId && services.Documents.Get(quoteId) is { } quote ? Deposits.Take(invoice, quote, services.Documents.List()) : invoice;

    private void Tell((string Title, string Text) note, string id)
    {
        services.Notify(note.Title, note.Text, () => Open(id));
        Changed?.Invoke();
    }

    private void Open(string id)
    {
        if (services.Documents.Get(id) is { } stored)
            services.Go.Document(stored);
    }
}

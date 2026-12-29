using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>A mail prepared for the person to read, change and send.</summary>
public sealed record MailDraft(MailAccount From, string? To, string Subject, string Body)
{
    public IReadOnlyList<OutgoingAttachment> Attachments { get; init; } = [];

    /// <summary>Who gets a copy, e.g. the others at a client who get its invoices.</summary>
    public string? Cc { get; init; }

    /// <summary>What to say when there's nobody to send it to, e.g. "Xero has no email address for Karoo. Type it in To."</summary>
    public string NoAddress { get; init; } = "Type who it goes to in To.";

    /// <summary>Placeholders the template left unfilled, named in the note.</summary>
    public IReadOnlyList<string> Unfilled { get; init; } = [];

    /// <summary>Anything else worth saying above the mail.</summary>
    public string? Note { get; init; }

    /// <summary>The note warns of something to put right or think about before sending.</summary>
    public bool NoteWarns { get; init; }

    /// <summary>Claude or ChatGPT, when one of them drafted it: said above the mail.</summary>
    public string? DraftedBy { get; init; }

    /// <summary>The Message-ID of the mail this answers or follows up, so it joins that conversation (a chase).</summary>
    public string? InReplyTo { get; init; }

    /// <summary>The calendar part of an answer to an invite (<see cref="Webignite.Core.Calendar.InviteAnswers"/>).</summary>
    public string? CalendarAnswer { get; init; }

    /// <summary>Runs once the mail has gone, given who it went to, e.g. to tell Xero.</summary>
    public Func<IReadOnlyList<MailPerson>, Task>? AfterSent { get; init; }

    /// <summary>
    /// Runs as the mail goes, once Undo has passed and just before it's handed to the server, and gives the mail to
    /// send (e.g. with a fresh PDF). A quote is marked sent in Xero here, so its PDF says QUOTE rather than DRAFT
    /// QUOTE. When it fails, nothing is sent and the mail comes back.
    /// </summary>
    public Func<OutgoingMail, Task<OutgoingMail>>? BeforeSend { get; init; }

    /// <summary>
    /// The designed layout put around the words as the mail goes (quote and invoice mails), made then, after
    /// <see cref="BeforeSend"/>, so it shows what's true at that moment, such as a quote's new expiry date.
    /// </summary>
    public Func<MailLayout>? Layout { get; init; }
}

/// <summary>
/// The one way a mail is prepared and opened in Mail: which mailbox it goes from, attachments saved where Mail
/// can read them, the signature added, and a note about anything still missing. Used for invoices and quotes,
/// reminders, statements, onboarding reminders and mark-ups.
/// </summary>
public sealed class MailDrafts(AppServices services)
{
    public const string NoInvoiceMailbox = "No mailbox is set up to send invoices. In Mail, Manage mailboxes, tick \"Invoices are sent from this mailbox\" on accounts@.";
    public const string NoMailbox = "Add a mailbox under Mail first.";
    public const string AnotherOpen = "Another mail is being written. Send or close it first, then try again.";

    /// <summary>The mailbox invoices, quotes, reminders and statements go from.</summary>
    public MailAccount? InvoiceMailbox => MailAccounts.ForInvoices(services.Store.ListMailAccounts());

    /// <summary>The mailbox a company's quotes and invoices go from: its own when set and still there, else the invoices one.</summary>
    public MailAccount? InvoiceMailboxFor(string? companyId)
    {
        var accounts = services.Store.ListMailAccounts();
        return services.CompanyOf(companyId)?.MailboxAmong(accounts) ?? MailAccounts.ForInvoices(accounts);
    }

    /// <summary>A mail's note, with a line first when the company's own mailbox isn't on this PC and it goes from the usual one.</summary>
    public string? WithMailboxNote(string? companyId, string? note) =>
        MailboxNote(companyId) is not { } missing ? note : note is null ? missing : missing + " " + note;

    private string? MailboxNote(string? companyId) =>
        services.CompanyOf(companyId) is { MailboxId: not null } company && company.MailboxAmong(services.Store.ListMailAccounts()) is null
            ? $"{company.Name}'s own mailbox{(company.MailboxAddress is { } address ? $" ({address})" : "")} isn't on this PC, so this goes from the usual one." : null;

    /// <summary>The mailbox everyday mail goes from.</summary>
    public MailAccount? EverydayMailbox => MailAccounts.ForEveryday(services.Store.ListMailAccounts());

    /// <summary>
    /// Saves a file to attach in the outgoing folder, with a name Windows accepts, in a folder of its own: two mails
    /// with a "report.pdf" each (or two companies' INV-0001) each keep their own file until they go. Ones older
    /// than a month are cleared away as they come.
    /// </summary>
    public async Task<OutgoingAttachment> AttachAsync(string fileName, byte[] data)
    {
        var outgoing = Path.Combine(DataPaths.Root(), "outgoing");
        ClearOld(outgoing);
        var folder = Path.Combine(outgoing, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, string.Join("_", fileName.Split(Path.GetInvalidFileNameChars())));
        await File.WriteAllBytesAsync(path, data);
        return new OutgoingAttachment(fileName, data.Length, FilePath: path);
    }

    private static void ClearOld(string outgoing)
    {
        if (!Directory.Exists(outgoing))
            return;
        var before = DateTime.UtcNow.AddDays(-30);
        foreach (var entry in new DirectoryInfo(outgoing).EnumerateFileSystemInfos().Where(e => e.LastWriteTimeUtc < before))
        {
            try
            {
                if (entry is DirectoryInfo dir)
                    dir.Delete(recursive: true);
                else
                    entry.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Write("Clearing an old attachment", e);
            }
        }
    }

    /// <summary>
    /// Opens the draft in Mail and presses Send for the person, who already said yes to sending it (Send now on a
    /// recurring invoice). The usual Undo wait follows. A mail with something to put right first stays open instead.
    /// </summary>
    public (bool Opened, bool Going) OpenAndSend(MailDraft draft)
    {
        if (!Open(draft))
            return (false, false);
        var ready = Recipients.Parse(draft.To).People.Count > 0 && draft.Unfilled.Count == 0;
        return (true, ready && services.Go.SendWriting());
    }

    /// <summary>Opens the draft in Mail. False when another mail with changes is still open there.</summary>
    public bool Open(MailDraft draft)
    {
        var to = Recipients.Parse(draft.To);
        var mail = new OutgoingMail
        {
            AccountId = draft.From.Id,
            To = to.People,
            Cc = Recipients.Parse(draft.Cc).People.Where(p => !to.People.Any(t => t.Address.Equals(p.Address, StringComparison.OrdinalIgnoreCase))).ToList(),
            Subject = draft.Subject,
            Body = draft.Body,
            Attachments = draft.Attachments,
            InReplyTo = draft.InReplyTo,
            References = draft.InReplyTo is { Length: > 0 } answered ? [answered] : [],
            DraftedBy = draft.DraftedBy,
            CalendarAnswer = draft.CalendarAnswer,
        };
        // Only a step given in BeforeSend tells Xero anything; putting on the branded layout doesn't.
        Func<OutgoingMail, Task<OutgoingMail>>? beforeSend = draft.Layout is null && draft.BeforeSend is null ? null : async m =>
        {
            var ready = draft.BeforeSend is { } before ? await before(m) with { ToldXeroSent = true } : m;
            return draft.Layout is { } layout ? ready with { Layout = layout() } : ready;
        };
        var note = DraftNotes.For(to.People.Count, draft.NoAddress, draft.Unfilled, draft.Note) is { } text
            ? new DraftNote(text, draft.NoteWarns || DraftNotes.IsProblem(to.People.Count, draft.Unfilled)) : null;
        return services.Go.ComposeMail(mail, note, draft.AfterSent, beforeSend);
    }
}

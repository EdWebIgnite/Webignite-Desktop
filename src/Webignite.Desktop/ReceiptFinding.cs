using System.Runtime.CompilerServices;
using Webignite.Core.Alerts;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// Receipts in mail for card spends (<see cref="ReceiptMatching"/>), shared by the morning sweep and the Friday
/// reconcile: the mail since a time that came in with attachments, fetched when not yet on this PC, read for its
/// receipt-like file and words (a PDF's too, through <c>Webignite.Tools</c>, only when asked), and matched to the
/// spends still wanting one. The reading runs off the screen's thread; keeping a receipt happens on it.
/// </summary>
public static class ReceiptFinding
{
    /// <summary>Receipt mail not yet on this PC is fetched first, a few at most, so the words and file can be read.</summary>
    public static async Task FetchAsync(AppServices services, DateTimeOffset since)
    {
        if (services.IsDemo)
            return;
        var fetched = 0;
        // A mailbox that can't be reached is left for next time; the others are still looked through.
        var away = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (account, mail) in Mail(services, since))
        {
            if (fetched >= 20)
                break;
            if (away.Contains(account.Id) || services.Store.GetMailBody(account.Id, mail.Folder, mail.Uid) is not null
                || !(ReceiptMatching.HasReceiptWords(mail.Subject, mail.Preview) || mail.From is null))
                continue;
            try
            {
                await services.Mail.GetMessageAsync(account, mail.Folder, mail.Uid);
                fetched++;
            }
            catch (Webignite.Mail.MailException e)
            {
                AppLog.Write("Fetching mail to look for receipts", e);
                away.Add(account.Id);
            }
        }
    }

    /// <summary>Mail since a time that came in with attachments, from someone other than the mailboxes themselves.</summary>
    public static IEnumerable<(MailAccount Account, MailSummary Mail)> Mail(AppServices services, DateTimeOffset since)
    {
        var accounts = services.Store.ListMailAccounts();
        var own = accounts.Select(a => a.Address.Trim().ToLowerInvariant()).ToHashSet();
        foreach (var account in accounts)
            foreach (var folder in services.Store.ListMailFolders(account.Id).Where(f => f.Role is FolderRole.Inbox or FolderRole.Archive or FolderRole.Other))
                foreach (var mail in services.Store.ListMailSummaries(account.Id, folder.Path, 300))
                    if (mail.Date >= since && mail.HasAttachments && mail.From is { } from && !own.Contains(from.Address.Trim().ToLowerInvariant()))
                        yield return (account, mail);
    }

    /// <summary>
    /// The matches between mail since a time and the spends waiting for a receipt, each with what the card lists and,
    /// for a sure one, the file to keep. Reads the store only, so it can run off the screen's thread.
    /// </summary>
    public static List<(ReceiptMatch Match, ReceiptFound Found, byte[]? File)> Find(AppServices services, IReadOnlyList<MoneyEntry> waiting, DateTimeOffset since, bool readPdf)
    {
        if (waiting.Count == 0)
            return [];
        var candidates = new List<(ReceiptCandidate Candidate, MailSummary Mail, int Index, byte[] Mime)>();
        foreach (var (account, mail) in Mail(services, since))
        {
            if (services.Store.GetMailBody(account.Id, mail.Folder, mail.Uid) is not { } mime)
                continue;
            try
            {
                var message = Webignite.Mail.MailReader.Parse(mime);
                var file = Webignite.Mail.MailReader.Attachments(message).FirstOrDefault(a => ReceiptMatching.IsReceiptFile(a.FileName, a.ContentType));
                if (file is null)
                    continue;
                var text = Webignite.Mail.MailReader.Text(message);
                if (readPdf && file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                    text += "\n" + PdfWords(mime, file.Index);
                var key = mail.MessageId is { Length: > 0 } id ? id.Trim() : $"{account.Id}|{mail.Folder}|{mail.Uid}";
                candidates.Add((new ReceiptCandidate(key, mail.From!.Name, mail.From.Address, mail.Subject, text, DateOnly.FromDateTime(mail.Date.LocalDateTime), file.FileName),
                    mail, file.Index, mime));
            }
            catch (Webignite.Mail.MailException e)
            {
                AppLog.Write("Reading a mail for a receipt", e);
            }
        }
        var matches = ReceiptMatching.Match(candidates.Select(c => c.Candidate), waiting, services.Settings.ReceiptMatches.NotThis, services.Settings.Shops);
        var list = new List<(ReceiptMatch, ReceiptFound, byte[]?)>();
        foreach (var match in matches)
        {
            var (_, mail, index, mime) = candidates.First(c => c.Candidate.Key == match.Mail.Key);
            var found = new ReceiptFound
            {
                EntryId = match.Spend.Id, EntryDate = match.Spend.Date, Party = match.Spend.Party, Original = match.Spend.Original, Amount = match.Spend.Amount,
                AccountId = mail.AccountId, Folder = mail.Folder, Uid = mail.Uid, Attachment = index, FileName = match.Mail.FileName,
                MailKey = match.Mail.Key, From = mail.From?.Display ?? "", Why = match.Why,
            };
            list.Add((match, found, match.Confident ? Attachment(mime, index) : null));
        }
        return list;
    }

    /// <summary>Keeps the sure matches' files as receipts (no note: the card undoes them together); the rest are to check.</summary>
    public static (List<ReceiptFound> Kept, List<ReceiptFound> ToCheck) Keep(AppServices services, IEnumerable<(ReceiptMatch Match, ReceiptFound Found, byte[]? File)> receipts)
    {
        var kept = new List<ReceiptFound>();
        var check = new List<ReceiptFound>();
        foreach (var (match, found, file) in receipts)
        {
            if (match.Confident && file is not null
                && ReceiptKeeping.KeepQuietly(services, found.EntryId, found.EntryDate, found.FileName, file) is { } receipt)
                kept.Add(found with { FileName = receipt.FileName });
            else
                check.Add(found);
        }
        return (kept, check);
    }

    /// <summary>Use this: the mail's file becomes the spend's receipt, with its own note and Undo. False when it couldn't.</summary>
    public static bool UseThis(AppServices services, ReceiptFound found)
    {
        var mailbox = services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == found.AccountId);
        var mime = services.Store.GetMailBody(found.AccountId, found.Folder, found.Uid);
        var entry = services.Store.ListEntries(found.EntryDate, found.EntryDate).FirstOrDefault(e => e.Id == found.EntryId);
        if (mailbox is null || mime is null || entry is null || Attachment(mime, found.Attachment) is not { } file)
        {
            services.ShowNote?.Invoke("Couldn't keep the receipt", "The mail or the spend isn't there any more.", null);
            return false;
        }
        return ReceiptKeeping.Keep(services, entry, found.FileName, file);
    }

    public static byte[]? Attachment(byte[] mime, int index)
    {
        using var buffer = new MemoryStream();
        Webignite.Mail.MailReader.SaveAttachment(mime, index, buffer);
        return buffer.Length > 0 ? buffer.ToArray() : null;
    }

    // The words in the first pages of an attached PDF. Webignite.Tools is only read from disk when this runs.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string PdfWords(byte[] mime, int index)
    {
        if (Attachment(mime, index) is not { } pdf)
            return "";
        try
        {
            return Webignite.Tools.PdfText.Read(pdf, maxPages: 2);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Write("Reading a PDF for a receipt", e);
            return "";
        }
    }
}

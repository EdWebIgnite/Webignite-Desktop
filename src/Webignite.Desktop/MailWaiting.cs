using Webignite.Core.Mail;

namespace Webignite.Desktop;

/// <summary>
/// Waiting for a reply, for the app: the sent mail kept on this PC from every mailbox, the mail that came in since,
/// and <see cref="Unanswered"/> over them. Used by the morning sweep, Mail's Waiting for a reply and its chase.
/// Reads the store only, so it can run off the screen's thread.
/// </summary>
public static class MailWaiting
{
    /// <summary>The sent mail gone quiet, longest waited first.</summary>
    public static IReadOnlyList<UnansweredMail> Find(AppServices services, DateTimeOffset now, int afterDays = Unanswered.DefaultDays)
    {
        var accounts = services.Store.ListMailAccounts();
        var since = now.AddDays(-Unanswered.LookBackDays);
        var sent = new List<MailSummary>();
        var received = new List<MailSummary>();
        foreach (var account in accounts)
            foreach (var folder in services.Store.ListMailFolders(account.Id))
            {
                // Trash too, when it has been read here: an answer deleted once read is still an answer.
                if (folder.Role is FolderRole.Drafts or FolderRole.Junk)
                    continue;
                var mail = services.Store.ListMailSummaries(account.Id, folder.Path, 500).Where(m => m.Date >= since);
                (folder.Role == FolderRole.Sent ? sent : received).AddRange(mail);
            }
        var own = accounts.Select(a => a.Address).ToList();
        return Unanswered.Find(sent, received, own, services.Settings.Waiting, now, afterDays, m => Text(services, m));
    }

    // The sent mail's own words when kept on this PC, else its preview: a question further down still counts.
    private static string? Text(AppServices services, MailSummary mail)
    {
        if (services.Store.GetMailBody(mail.AccountId, mail.Folder, mail.Uid) is not { } mime)
            return null;
        try
        {
            var text = Webignite.Mail.MailReader.Text(Webignite.Mail.MailReader.Parse(mime));
            // The words above the quoted mail only, so a question someone else asked isn't taken for ours.
            var quoted = text.IndexOf("\n>", StringComparison.Ordinal);
            return quoted > 0 ? text[..quoted] : text;
        }
        catch (Webignite.Mail.MailException)
        {
            return null;
        }
    }

    /// <summary>
    /// Opens a short chase in Mail, as a reply in the conversation, from the mailbox it was sent from. Nothing is sent
    /// until the person clicks Send. Returns a problem to show, or null.
    /// </summary>
    public static string? DraftChase(AppServices services, UnansweredMail mail)
    {
        var account = services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == mail.Mail.AccountId) ?? services.Drafts.EverydayMailbox;
        if (account is null)
            return MailDrafts.NoMailbox;
        var (subject, body) = Unanswered.Chase(mail, services.Me().Name);
        var opened = services.Drafts.Open(new MailDraft(account, string.Join(", ", mail.Mail.To.Select(p => p.ToString())), subject, body)
        {
            InReplyTo = mail.Mail.MessageId,
            Note = $"A chase for your mail of {mail.Mail.Date.ToLocalTime():d MMM}, which has had no answer. Read it through before you send it.",
        });
        return opened ? null : MailDrafts.AnotherOpen;
    }

    /// <summary>Stops waiting for a mail (kept by its Message-ID), with Undo.</summary>
    public static void StopWaiting(AppServices services, MailSummary mail, Action? changed = null)
    {
        services.Settings.Waiting = Unanswered.Stop(services.Settings.Waiting, mail);
        changed?.Invoke();
        services.OfferUndo($"Stopped waiting for a reply to {(mail.Subject.Length > 0 ? mail.Subject : "that mail")}", () =>
        {
            services.Settings.Waiting = Unanswered.Resume(services.Settings.Waiting, mail);
            changed?.Invoke();
        });
    }
}

using Webignite.Core.Documents;

namespace Webignite.Desktop.ViewModels;

// Send now on a recurring invoice: the person has said yes to approving and sending it, so the steps they would click
// here run one after the other. It stops at the first that needs them, with the reason showing.
public partial class DocumentEditorViewModel
{
    private bool sendsAtOnce, mailGoing;

    /// <summary>
    /// Makes the invoice final (or puts it in Xero and approves it), then mails it. Returns what happened once the mail
    /// is on its way or waits for signal, or null when it stopped here or in Mail for the person to finish.
    /// </summary>
    internal async Task<string?> SendNowAsync()
    {
        sendsAtOnce = true;
        mailGoing = false;
        try
        {
            if (ClientToCheck() is { } check)
            {
                ShowXero(check, problem: true);
                return null;
            }
            if (ShowIssue)
                await IssueThen(email: true);
            else
            {
                if (ShowCreate)
                {
                    if (!CanCreate)
                    {
                        ShowXero("It can't go into Xero yet. " + XeroHint, problem: true);
                        return null;
                    }
                    await Create(null, createContact: false);
                }
                if (IsVerified)
                    await PrepareEmail();
            }
            if (stored?.Waiting is { Email: true })
                return WaitingForSignal.Started(stored, true, stored.Waiting.To);
            return mailGoing ? $"{OwnInvoicing.NumberOf(stored!) ?? stored!.Xero.Number ?? "The invoice"} is on its way to {CustomerName.Trim()}." : null;
        }
        finally
        {
            sendsAtOnce = false;
        }
    }

    // Opens the mail to read and send, or, for Send now, sends it straight away. False when another mail is being written.
    private bool OpenMail(MailDraft mail)
    {
        if (!sendsAtOnce)
            return services.Drafts.Open(mail);
        (var opened, mailGoing) = services.Drafts.OpenAndSend(mail);
        return opened;
    }
}

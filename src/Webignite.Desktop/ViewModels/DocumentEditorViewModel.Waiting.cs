using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;

namespace Webignite.Desktop.ViewModels;

// Made final with no signal: it waits for its number from the sync server, and SignalQueue numbers it (and mails it)
// once the server can be reached. While it waits nothing on it can change; Stop waiting makes it a draft again.
public partial class DocumentEditorViewModel
{
    /// <summary>Waiting for signal to get its number (<see cref="WaitingForSignal"/>).</summary>
    public bool IsWaiting => stored is not null && WaitingForSignal.IsWaiting(stored);

    public string WaitingLine => stored is not null && IsWaiting ? WaitingForSignal.Line(stored, SignalQueue.Device, DateTimeOffset.Now) : "";

    /// <summary>Starts it waiting, to be mailed once numbered when <paramref name="email"/> and there's somewhere to send it.</summary>
    private void Wait(bool email)
    {
        if (stored is null)
            return;
        var (to, cc) = email ? OwnDocumentMail.AddressFor(services, stored) : (null, null);
        var why = !email ? null
            : services.Drafts.InvoiceMailboxFor(CompanyIdNow) is null ? MailDrafts.NoInvoiceMailbox
            : to is null ? $"No email address is saved for {stored.Document.Customer.Name}, so it can't be emailed by itself."
            : null;
        var mail = email && why is null;
        // Change hands back the document as stored even when nothing was changed, so what Start made says whether it waits.
        StoredDocument? started = null;
        var waiting = services.Documents.Change(stored.Id, s => started = WaitingForSignal.Start(s, SignalQueue.Device, mail, to, DateTimeOffset.Now, cc));
        if (started is null || waiting is null)
        {
            ShowXero("It couldn't be set to wait: it changed on another page meanwhile.", problem: true);
            return;
        }
        stored = waiting;
        changed = false;
        AfterOwnChange();
        ShowXero(WaitingForSignal.Started(waiting, mail, to) + (why is null ? "" : $" {why} Email it once it has its number."), problem: false);
    }

    /// <summary>Takes it off the wait: a draft again, nothing numbered or sent.</summary>
    [RelayCommand]
    private void StopWaiting()
    {
        if (stored is null || !IsWaiting)
            return;
        var back = services.Documents.Change(stored.Id, s => WaitingForSignal.Stop(s, DateTimeOffset.Now));
        if (back is null)
        {
            HeardChange();
            return;
        }
        stored = back;
        AfterOwnChange();
        ShowXero("It's a draft again. Nothing was numbered or sent.", problem: false);
    }

    /// <summary>
    /// The list was told something changed in the background: one that was waiting and has since been numbered (or
    /// put back to a draft) shows that, with its number and dates.
    /// </summary>
    public void HeardChange()
    {
        if (stored?.Waiting is null || services.Documents.Get(stored.Id) is not { } latest || latest.Waiting is not null)
            return;
        stored = latest;
        NumberText = latest.Own?.Number ?? "";
        ShowDates(latest.Document);
        DueText = latest.Document.DueOrExpiryDate?.ToString("d MMM yyyy") ?? "";
        AfterOwnChange();
        ShowXero(latest.Status == DocumentStatus.Issued
            ? latest.Delivery.Emailed is not null ? $"{latest.Own!.Number} got its number and was emailed to {latest.Delivery.EmailedTo}." : $"{latest.Own!.Number} got its number and is made final."
            : "It's a draft again.", problem: false);
    }
}

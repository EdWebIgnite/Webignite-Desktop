using Webignite.Core.Documents;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

// Opened from outside: a reminder or a widget tapped, the icon held, something shared from another app, or a mail link.
public sealed partial class PhoneShell
{
    /// <summary>Opens a screen by its place (<see cref="PhonePlaces"/>), over the tab it belongs to, so Back leads there.</summary>
    public void Open(string place)
    {
        ArgumentNullException.ThrowIfNull(place);
        var signedIn = Services.Account.IsSignedIn;
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        switch (place)
        {
            case PhonePlaces.Write when Services.Store.ListMailAccounts() is { Count: > 0 } accounts && MailAccounts.ForEveryday(accounts) is { } account:
                Home();
                Go(new ComposeViewModel(this, account, new OutgoingMail { AccountId = account.Id }));
                break;
            case PhonePlaces.MyDay when signedIn:
                ShowMyDay();
                break;
            case PhonePlaces.Calendar when signedIn:
                ShowCalendar();
                break;
            case PhonePlaces.NewTask when signedIn && Services.CanChange:
                ShowMyDay();
                Go(new TaskEditViewModel(this));
                break;
            case PhonePlaces.NewEntry when signedIn && Services.CanChange:
                ShowCalendar();
                Go(new EntryEditViewModel(this, today));
                break;
            case PhonePlaces.NewQuote or PhonePlaces.NewInvoice when signedIn:
                ShowBilling();
                Go(DocumentEditViewModel.New(this, place == PhonePlaces.NewQuote ? DocumentKind.Quote : DocumentKind.Invoice));
                break;
            case var _ when signedIn && place.StartsWith("task:", StringComparison.Ordinal):
                ShowMyDay();
                Go(new TaskViewModel(this, place["task:".Length..]));
                break;
            case var _ when signedIn && place.StartsWith("entry:", StringComparison.Ordinal):
                ShowCalendar();
                Go(new EventViewModel(this, place["entry:".Length..]));
                break;
            default:
                Home();
                break;
        }
    }

    /// <summary>Another app shared something to Ignis: what to do with it is asked over whatever was open.</summary>
    public void Take(SharedToIgnis shared) => Go(new ShareViewModel(this, shared));

    /// <summary>
    /// A mail link tapped in another app: a mail to that address, with its subject and words. As text, as .NET's own
    /// Uri turns away links that Android and web pages use all the time.
    /// </summary>
    public void WriteFrom(string link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (!link.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return;
        if (MailAccounts.ForEveryday(Services.Store.ListMailAccounts()) is not { } account)
        {
            Tell("Put a mailbox on this phone first.", problem: true);
            return;
        }
        var written = link["mailto:".Length..].Split('?', 2);
        var parts = (written.Length > 1 ? written[1] : "").Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2).GroupBy(p => p[0].ToUpperInvariant()).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]), StringComparer.Ordinal);
        Go(new ComposeViewModel(this, account, new OutgoingMail
        {
            AccountId = account.Id,
            To = Recipients.Parse(Uri.UnescapeDataString(written[0])).People,
            Cc = Recipients.Parse(parts.GetValueOrDefault("CC") ?? "").People,
            Subject = parts.GetValueOrDefault("SUBJECT") ?? "",
            Body = (parts.GetValueOrDefault("BODY") ?? "").Replace("\r", "", StringComparison.Ordinal),
        }));
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// A mailbox from the PC (<see cref="MailboxTransfer"/>): the PC shows a QR code in Settings, Mail, Put on a phone;
/// the phone scans it and the person types the 8-letter code shown beside it.
/// </summary>
public sealed partial class ScanMailboxViewModel(PhoneShell shell) : PhonePage(shell)
{
    internal Func<MailAccount, string, Task<MailChecked>>? Test { get; init; }

    public override string Title => "Scan a mailbox";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScanned))]
    public partial string? Scanned { get; set; }

    [ObservableProperty] public partial string Code { get; set; } = "";

    public bool HasScanned => Scanned is not null;

    [RelayCommand]
    public async Task Scan()
    {
        var text = await Services.Phone.ScanQrAsync();
        if (text is null)
            return;
        if (!MailboxTransfer.IsMailboxCode(text))
        {
            Say("That QR code isn't a mailbox from Ignis. On the PC, open the mailbox in Mail's settings and pick Put on a phone.", problem: true);
            return;
        }
        Scanned = text;
        Say("");
    }

    [RelayCommand]
    public async Task Add()
    {
        if (Scanned is not { } scanned || IsBusy)
            return;
        var (code, now) = (Code, Services.Now);
        IsBusy = true;
        Say("Checking the code…");
        MailboxHandover? mailbox;
        string? problem;
        try
        {
            // Turning the 8 letters into the key takes a second or more on a phone: away from the thread that draws the
            // screen, so the screen says it is busy rather than standing still.
            (mailbox, problem) = await Task.Run(() => MailboxTransfer.Open(scanned, code, now, () => Guid.NewGuid().ToString("N")));
            if (mailbox is not null)
            {
                Say("Checking " + mailbox.Account.Address + " with its mail server…");
                problem = await MailboxAdding.AddAsync(Services, mailbox.Account, mailbox.Password, Test);
            }
        }
        finally
        {
            IsBusy = false;
        }
        if (mailbox is null || problem is not null)
        {
            Say(problem!, problem: true);
            return;
        }
        var kept = Services.Store.ListMailAccounts().First(a => a.Address == mailbox.Account.Address);
        Shell.ShowFolder(kept, Shell.InboxOf(kept));
    }
}

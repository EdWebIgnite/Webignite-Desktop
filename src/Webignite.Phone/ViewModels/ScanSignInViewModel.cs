using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Phone;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// Signing the phone in to the sync server from the PC (<see cref="PhoneSignIn"/>): the PC shows a QR code in
/// Settings, Account and sync, Put Ignis on a phone; the phone scans it and the person types the 8 letters beside it.
/// No password is typed on the phone.
/// </summary>
public sealed partial class ScanSignInViewModel(PhoneShell shell) : PhonePage(shell)
{
    public override string Title => "Sign in from the PC";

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
        if (!PhoneSignIn.IsSignInCode(text))
        {
            Say("That QR code isn't a sign-in from Ignis. On the PC, open Settings, Account and sync and pick Put Ignis on a phone.", problem: true);
            return;
        }
        Scanned = text;
        Say("");
    }

    [RelayCommand]
    public async Task SignIn()
    {
        if (Scanned is null || IsBusy)
            return;
        var (handover, problem) = PhoneSignIn.Open(Scanned, Code, Services.Now);
        if (handover is null)
        {
            Say(problem!, problem: true);
            return;
        }
        IsBusy = true;
        Say("Signing in as " + handover.Email + "…");
        try
        {
            var reply = await Services.Account.SignInFromPcAsync(handover, Services.Phone.DeviceName);
            if (!reply.Worked)
            {
                Say(reply.Problem!, problem: true);
                return;
            }
            // What was kept from a sign-in the server ended belongs to that workspace only.
            Services.SignedInTo(reply.Value!.Workspace.Id);
            Shell.Back();
            Shell.SignInChanged();
            Shell.Tell("Signed in as " + reply.Value!.Email + ". Your mailboxes, clients, quotes and invoices are on their way.");
            BringOverAsync().Forget("Bringing mailboxes, clients, quotes and invoices over");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Brings the PC's things over; signed in from the welcome screen, the inbox shows once its mailboxes are here.</summary>
    private async Task BringOverAsync()
    {
        await Services.SyncBusinessAsync();
        if (Shell.Current is WelcomeViewModel && Services.Store.ListMailAccounts().Count > 0)
            Shell.Home();
    }
}

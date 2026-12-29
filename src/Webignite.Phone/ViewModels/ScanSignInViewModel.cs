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
        if (Scanned is not { } scanned || IsBusy)
            return;
        var (code, now) = (Code, Services.Now);
        IsBusy = true;
        Say("Checking the code…");
        try
        {
            // Turning the 8 letters into the key takes a second or more on a phone: away from the thread that draws the
            // screen, so the screen says it is busy rather than standing still.
            var (handover, problem) = await Task.Run(() => PhoneSignIn.Open(scanned, code, now));
            if (handover is null)
            {
                Say(problem!, problem: true);
                return;
            }
            Say("Signing in as " + handover.Email + "…");
            var reply = await Services.Account.SignInFromPcAsync(handover, Services.Phone.DeviceName);
            if (!reply.Worked)
            {
                Say(reply.Problem!, problem: true);
                return;
            }
            // What was kept from a sign-in the server ended belongs to that workspace only.
            Services.SignedInTo(reply.Value!.Workspace.Id);
            Shell.Done(this);
            Shell.SignInChanged();
            Shell.Tell("Signed in as " + reply.Value!.Email + ". Your mailboxes, clients, quotes and invoices are on their way.");
            Shell.BringOverAsync().Forget("Bringing mailboxes, clients, quotes and invoices over");
        }
        finally
        {
            IsBusy = false;
        }
    }
}

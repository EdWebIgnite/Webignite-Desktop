using CommunityToolkit.Mvvm.Input;

namespace Webignite.Phone.ViewModels;

/// <summary>No mailbox on the phone yet: sign in from the PC and its mailboxes come over, bring one by its QR code, or type it in.</summary>
public sealed partial class WelcomeViewModel(PhoneShell shell) : PhonePage(shell)
{
    public override string Title => Services.Store.ListMailAccounts().Count == 0 ? "Welcome to Ignis" : "Add a mailbox";

    /// <summary>Signed in from the PC already: its mailboxes come over with the next sync, so signing in isn't offered again.</summary>
    public bool IsSignedIn => Services.Account.IsSignedIn;

    [RelayCommand]
    private void SignIn() => Shell.Go(new ScanSignInViewModel(Shell));

    [RelayCommand]
    private void Scan() => Shell.Go(new ScanMailboxViewModel(Shell));

    [RelayCommand]
    private void Type() => Shell.Go(new TypeMailboxViewModel(Shell));
}

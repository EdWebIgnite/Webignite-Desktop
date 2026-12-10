using CommunityToolkit.Mvvm.Input;

namespace Webignite.Phone.ViewModels;

/// <summary>No mailbox on the phone yet: bring one from the PC, or type it in.</summary>
public sealed partial class WelcomeViewModel(PhoneShell shell) : PhonePage(shell)
{
    public override string Title => Services.Store.ListMailAccounts().Count == 0 ? "Welcome to Ignis" : "Add a mailbox";

    [RelayCommand]
    private void Scan() => Shell.Go(new ScanMailboxViewModel(Shell));

    [RelayCommand]
    private void Type() => Shell.Go(new TypeMailboxViewModel(Shell));
}

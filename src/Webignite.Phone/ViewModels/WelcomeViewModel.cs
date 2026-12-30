using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Webignite.Phone.ViewModels;

/// <summary>No mailbox on the phone yet: sign in from the PC and its mailboxes come over, bring one by its QR code, or type it in.</summary>
public sealed partial class WelcomeViewModel : PhonePage
{
    public WelcomeViewModel(PhoneShell shell) : base(shell) => shell.PropertyChanged += ShellChanged;

    public override string Title => Services.Store.ListMailAccounts().Count == 0 ? "Welcome to Ignis" : "Add a mailbox";

    /// <summary>Signed in from the PC already: its mailboxes come over with the next sync, so signing in isn't offered again.</summary>
    public bool IsSignedIn => Services.Account.IsSignedIn;

    /// <summary>Signed in, and the PC's things are being brought over right now.</summary>
    public bool IsBringing => IsSignedIn && Shell.BringingOver;

    /// <summary>The last bringing over didn't work: said in the card, as a problem.</summary>
    public bool BringFailed => IsSignedIn && !Shell.BringingOver && Shell.BringOverProblem.Length > 0;

    /// <summary>Where the mailboxes from the PC have got to, once signed in from it.</summary>
    public string SignedInText => !IsSignedIn ? ""
        : Shell.BringingOver ? "Bringing your mailboxes, clients, quotes and invoices over from the PC…"
        : Shell.BringOverProblem.Length > 0 ? Shell.BringOverProblem + " Nothing has come over from the PC yet."
        : "The mailboxes on your PC come over by themselves, with their passwords. If none has come yet, open Ignis on the PC, pick Sync now there, then look again here.";

    /// <summary>Try again after a problem; otherwise a plain look for what the PC has sent since.</summary>
    public string LookText => BringFailed ? "Try again" : "Look again";

    public bool CanLook => IsSignedIn && !Shell.BringingOver;

    [RelayCommand]
    private Task Look() => Shell.BringOverAsync();

    // Signing in happens on another screen, and the bringing over belongs to the shell: this one is kept as it is drawn,
    // so it has to say when either changed.
    public override Task ShownAsync()
    {
        Changed();
        return Task.CompletedTask;
    }

    private void ShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PhoneShell.BringingOver) or nameof(PhoneShell.BringOverProblem) or nameof(PhoneShell.ShowsTabs))
            Changed();
    }

    private void Changed()
    {
        foreach (var name in (string[])[nameof(IsSignedIn), nameof(IsBringing), nameof(BringFailed), nameof(SignedInText), nameof(LookText), nameof(CanLook), nameof(Title)])
            OnPropertyChanged(name);
    }

    public override void Closed() => Shell.PropertyChanged -= ShellChanged;

    [RelayCommand]
    private void SignIn() => Shell.Go(new ScanSignInViewModel(Shell));

    [RelayCommand]
    private void Scan() => Shell.Go(new ScanMailboxViewModel(Shell));

    [RelayCommand]
    private void Type() => Shell.Go(new TypeMailboxViewModel(Shell));
}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// The phone's Settings, from Mailboxes: for each mailbox, whether new mail in it is told about, its signature, and
/// taking it off the phone; then signing in to the sync server from the PC; then light or dark; then which Ignis this
/// is, with a look for a newer one.
/// </summary>
public sealed partial class SettingsViewModel(PhoneShell shell) : PhonePage(shell)
{
    public override string Title => "Settings";

    public IReadOnlyList<MailboxSettings> Mailboxes { get; private set; } = [];

    public override Task ShownAsync()
    {
        Mailboxes = [.. Services.Store.ListMailAccounts().Select(a => new MailboxSettings(this, a))];
        OnPropertyChanged(nameof(Mailboxes));
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(SignedInAs));
        return Task.CompletedTask;
    }

    /// <summary>Whether the phone is signed in to the sync server, for clients, quotes and invoices, tasks and the calendar.</summary>
    public bool IsSignedIn => Services.Account.IsSignedIn;

    public string SignedInAs => "Signed in as " + (Services.Account.Settings.Email ?? "you") + ".";

    [RelayCommand]
    private void SignInFromPc() => Shell.Go(new ScanSignInViewModel(Shell));

    /// <summary>Sign out was tapped once: the second tap, on Yes, signs the phone out.</summary>
    [ObservableProperty] public partial bool AskingToSignOut { get; private set; }

    [RelayCommand]
    private void SignOut() => AskingToSignOut = true;

    [RelayCommand]
    private void StaySignedIn() => AskingToSignOut = false;

    [RelayCommand]
    private async Task ConfirmSignOut()
    {
        AskingToSignOut = false;
        await Services.Account.SignOutAsync();
        await Services.SettleAsync();
        Services.ForgetBusiness();
        OnPropertyChanged(nameof(IsSignedIn));
        Shell.SignInChanged();
        Shell.Tell("Signed out on this phone. Clients, billing, your tasks and calendar are off it; mail stays as it is.");
    }

    /// <summary>Light or dark: as the phone is set (the first time), or always one of them.</summary>
    public PhoneLook Look
    {
        get => PhoneLooks.Get(Services);
        set
        {
            if (value == Look)
                return;
            PhoneLooks.Set(Services, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(LooksAsThePhone));
            OnPropertyChanged(nameof(LooksLight));
            OnPropertyChanged(nameof(LooksDark));
        }
    }

    public bool LooksAsThePhone
    {
        get => Look == PhoneLook.AsThePhone;
        set
        {
            if (value)
                Look = PhoneLook.AsThePhone;
        }
    }

    public bool LooksLight
    {
        get => Look == PhoneLook.Light;
        set
        {
            if (value)
                Look = PhoneLook.Light;
        }
    }

    public bool LooksDark
    {
        get => Look == PhoneLook.Dark;
        set
        {
            if (value)
                Look = PhoneLook.Dark;
        }
    }

    /// <summary>Which Ignis this is.</summary>
    public string Version => "Ignis " + Services.Phone.VersionName;

    [ObservableProperty] public partial string UpdateNote { get; private set; } = "";

    public bool HasUpdate => Shell.HasUpdate;

    [RelayCommand]
    private async Task CheckForUpdates()
    {
        UpdateNote = "Looking…";
        IsBusy = true;
        bool reached;
        try
        {
            reached = await Shell.CheckForUpdateAsync(now: true);
        }
        finally
        {
            IsBusy = false;
        }
        UpdateNote = !reached ? "Couldn't reach GitHub to look. Check the phone's connection and try again."
            : Shell.HasUpdate ? Shell.UpdateText : "This is the newest Ignis.";
        OnPropertyChanged(nameof(HasUpdate));
    }

    [RelayCommand]
    private void GetUpdate() => Shell.GetUpdateCommand.Execute(null);

    internal PhoneShell App => Shell;
    internal PhoneServices Phone => Services;

    internal async Task RemoveAsync(MailAccount account)
    {
        await Services.RemoveMailboxAsync(account);
        Services.MailboxTakenOff(account.Address);
        Shell.Tell(account.Address + " is off this phone. Its mail stays on the server.");
        if (Services.Store.ListMailAccounts().Count == 0)
        {
            Shell.Home();
            return;
        }
        await ShownAsync();
    }
}

/// <summary>One mailbox in Settings.</summary>
public sealed partial class MailboxSettings : ObservableObject
{
    private readonly SettingsViewModel settings;
    private MailAccount account;

    public MailboxSettings(SettingsViewModel settings, MailAccount account)
    {
        this.settings = settings;
        this.account = account;
        tells = PhoneMailCheck.Tells(settings.Phone, account.Id);
        Signature = account.Signature ?? "";
    }

    public string Address => account.Address;

    private bool tells;

    /// <summary>Tell me about new mail in this mailbox.</summary>
    public bool Tells
    {
        get => tells;
        set
        {
            if (!SetProperty(ref tells, value))
                return;
            PhoneMailCheck.SetTells(settings.Phone, account.Id, value);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SignatureChanged))]
    public partial string Signature { get; set; }

    public bool SignatureChanged => Signature.Trim() != (account.Signature ?? "").Trim();

    [RelayCommand]
    private void SaveSignature()
    {
        var text = Signature.Replace("\r", "", StringComparison.Ordinal).Trim();
        account = settings.Phone.Store.SaveMailAccount(account with { Signature = text.Length > 0 ? text : null });
        settings.Phone.SignatureWritten(account.Address);
        Signature = text;
        OnPropertyChanged(nameof(SignatureChanged));
        settings.App.Tell("Signature saved for " + account.Address + ".");
    }

    /// <summary>Remove was tapped once: the second tap, on Yes, takes it off the phone.</summary>
    [ObservableProperty] public partial bool AskingToRemove { get; private set; }

    [RelayCommand]
    private void Remove() => AskingToRemove = true;

    [RelayCommand]
    private void KeepIt() => AskingToRemove = false;

    [RelayCommand]
    private Task ConfirmRemove() => settings.RemoveAsync(account);
}

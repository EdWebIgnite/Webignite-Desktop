using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Accounts;

namespace Webignite.Desktop.ViewModels;

// Settings, Account and sync: the sync server, signing in or creating an account (or joining with an invite),
// two-factor, and inviting your partner. Passwords are cleared from the screen as soon as they're used.
public sealed partial class SettingsAccountViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices services;

    public SettingsAccountViewModel(AppServices services)
    {
        this.services = services;
        ServerBox = new("the sync server's address", () => SyncServer);
        TeamBoxes = new("your name and your partner's", () => string.Join('\n', MyName, PartnerName, PartnerEmail));
        services.PresenceChanged += ShowPresence;
    }

    internal TypedBoxes ServerBox { get; }
    internal TypedBoxes TeamBoxes { get; }

    /// <summary>Settings was let go: the picture drawn here is freed.</summary>
    public void Dispose()
    {
        services.PresenceChanged -= ShowPresence;
        var qr = TwoFactorQr;
        TwoFactorQr = null;
        qr?.Dispose();
        HidePhoneCode();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoneCode))]
    public partial Bitmap? PhoneQr { get; private set; }

    [ObservableProperty] public partial string PhoneCode { get; private set; } = "";
    [ObservableProperty] public partial string PhoneCodeNote { get; private set; } = "";
    public bool HasPhoneCode => PhoneQr is not null;

    /// <summary>
    /// Shows the QR code and its 8 letters that sign Ignis on the phone in as you (<see cref="Webignite.Core.Phone.PhoneSignIn"/>),
    /// with no password typed on the phone.
    /// </summary>
    [RelayCommand]
    private Task ShowPhoneCode() => Busy(async () =>
    {
        var made = await services.Account.PairPhoneAsync();
        if (made.Value is not { } code)
        {
            SaySync(made.Problem ?? "Couldn't make the code.", problem: true);
            return;
        }
        HidePhoneCode();
        // Your tasks and calendar go with each full sync from now on, for the phone only, and go up now so the phone
        // has them at once.
        services.Sync.SendMyWorkToPhone();
        services.SyncNowAsync(full: true).Forget("Sending your tasks and calendar for the phone");
        using (var stream = new MemoryStream(Webignite.Tools.QrCodes.Png(code.Payload, 6)))
            PhoneQr = new Bitmap(stream);
        PhoneCode = code.Code;
        PhoneCodeNote = $"Works once, until {code.Expires.ToLocalTime():t}.";
    });

    [RelayCommand]
    private void HidePhoneCode()
    {
        var qr = PhoneQr;
        PhoneQr = null;
        qr?.Dispose();
        PhoneCode = PhoneCodeNote = "";
    }

    [ObservableProperty] public partial string SyncServer { get; set; } = "";

    /// <summary>Whether the sync server's address can be typed: only when asked for, or when it isn't ours.</summary>
    [ObservableProperty] public partial bool ChangingSyncServer { get; set; }
    public bool ShowSyncServerBox => ChangingSyncServer || SyncAddress.Normal(SyncServer) != SyncAddress.Ours;
    public string SyncServerShown => "Sync server: " + SyncAddress.Normal(SyncServer).Replace("https://", "", StringComparison.Ordinal);

    partial void OnSyncServerChanged(string value)
    {
        OnPropertyChanged(nameof(ShowSyncServerBox));
        OnPropertyChanged(nameof(SyncServerShown));
    }

    partial void OnChangingSyncServerChanged(bool value) => OnPropertyChanged(nameof(ShowSyncServerBox));

    [RelayCommand]
    private void ChangeSyncServer() => ChangingSyncServer = true;
    [ObservableProperty] public partial string AccountEmail { get; set; } = "";
    [ObservableProperty] public partial string AccountPassword { get; set; } = "";
    [ObservableProperty] public partial string AccountPasswordAgain { get; set; } = "";
    [ObservableProperty] public partial string NewWorkspaceName { get; set; } = "";
    [ObservableProperty] public partial string JoinCode { get; set; } = "";
    [ObservableProperty] public partial string SignInCode { get; set; } = "";

    /// <summary>What the form is for: signing in, a new account with its own workspace, or joining with an invite.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignInForm), nameof(IsNewAccountForm), nameof(IsJoinForm), nameof(IsCreating), nameof(IsRecoverForm), nameof(NeedsNewPassword))]
    public partial string AccountForm { get; set; } = "sign-in";

    public bool IsSignInForm => AccountForm == "sign-in";
    public bool IsNewAccountForm => AccountForm == "new";
    public bool IsJoinForm => AccountForm == "join";
    public bool IsRecoverForm => AccountForm == "recover";
    public bool IsCreating => IsNewAccountForm || IsJoinForm;

    /// <summary>The second password box: for a new account, joining, or a new password after recovery.</summary>
    public bool NeedsNewPassword => !IsSignInForm;

    [ObservableProperty] public partial string RecoveryKeyTyped { get; set; } = "";

    /// <summary>The recovery key of a new account, shown once until it's been kept.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewRecoveryKey))]
    public partial string NewRecoveryKey { get; internal set; } = "";

    public bool HasNewRecoveryKey => NewRecoveryKey.Length > 0;

    [ObservableProperty] public partial bool HasWorkspaceKey { get; private set; }

    [ObservableProperty] public partial bool NeedsSignInCode { get; private set; }
    [ObservableProperty] public partial bool AccountBusy { get; private set; }
    [ObservableProperty] public partial string SyncMessage { get; private set; } = "";
    [ObservableProperty] public partial bool SyncProblem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut))]
    public partial bool IsSignedIn { get; private set; }

    public bool IsSignedOut => !IsSignedIn;

    [ObservableProperty] public partial string SignedInAs { get; private set; } = "";
    [ObservableProperty] public partial bool IsWorkspaceOwner { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TwoFactorOff))]
    public partial bool TwoFactorOn { get; private set; }

    public bool TwoFactorOff => !TwoFactorOn;

    // Setting up two-factor: the secret, its QR code for the phone, and the code typed back.
    [ObservableProperty] public partial string TwoFactorSecret { get; private set; } = "";
    [ObservableProperty] public partial Bitmap? TwoFactorQr { get; private set; }
    [ObservableProperty] public partial bool SettingUpTwoFactor { get; private set; }
    [ObservableProperty] public partial string TwoFactorCode { get; set; } = "";
    [ObservableProperty] public partial string RecoveryCodesText { get; internal set; } = "";
    public bool HasRecoveryCodes => RecoveryCodesText.Length > 0;

    [ObservableProperty] public partial string InviteText { get; private set; } = "";

    /// <summary>Where this workspace's licence stands: the trial's days left, paid until, or run out.</summary>
    [ObservableProperty] public partial string LicenceText { get; private set; } = "";
    [ObservableProperty] public partial bool LicenceProblem { get; private set; }

    /// <summary>Settings says where the licence stands only while licences are checked; for now they aren't, so it says nothing.</summary>
    public bool ShowsLicence => services.Account.ChecksLicences;

    private void ShowLicence()
    {
        if (!services.Account.ChecksLicences)
        {
            LicenceText = "Licences aren't set up in this copy of Ignis yet.";
            LicenceProblem = false;
            return;
        }
        var standing = Licences.Standing(services.Account.Licence, DateTimeOffset.UtcNow);
        LicenceText = standing.Text;
        LicenceProblem = standing.State is LicenceState.Grace or LicenceState.Locked;
    }

    /// <summary>When shared projects last synced on this PC, in the PC's own way of writing dates.</summary>
    [ObservableProperty] public partial string LastSyncedText { get; private set; } = "";
    public bool HasInvite => InviteText.Length > 0;

    partial void OnRecoveryCodesTextChanged(string value) => OnPropertyChanged(nameof(HasRecoveryCodes));
    partial void OnInviteTextChanged(string value) => OnPropertyChanged(nameof(HasInvite));

    public void LoadAccount()
    {
        var account = services.Account;
        ServerBox.Read(() => SyncServer = SyncAddress.OrOurs(account.Settings.ServerAddress));
        if (AccountEmail.Length == 0)
            AccountEmail = account.Settings.Email;
        IsSignedIn = account.IsSignedIn;
        HasWorkspaceKey = account.HasWorkspaceKey;
        ShowAccountInfo(account.Account);
        ShowLastSynced();
        ShowLicence();
        if (IsSignedIn && account.Account is null)
            RefreshAccountAsync().Forget("Reading the account from the sync server");
    }

    private async Task RefreshAccountAsync()
    {
        var reply = await services.Account.RefreshAccountAsync();
        IsSignedIn = services.Account.IsSignedIn;
        ShowAccountInfo(reply.Value);
        if (!reply.Worked)
            SaySync(reply.Problem!, problem: true);
    }

    private void ShowAccountInfo(AccountInfo? account)
    {
        if (account is null)
        {
            if (!IsSignedIn)
                ShowMembers(null);
            return;
        }
        LoadTeam(); // names may have come from the workspace's emails just now
        SignedInAs = $"Signed in as {account.Email}, in the workspace {account.Workspace.Name}.";
        IsWorkspaceOwner = account.Workspace.Role == AccountRoles.Owner;
        TwoFactorOn = account.TwoFactor;
        ShowMembers(account);
    }

    /// <summary>Syncing waits since a backup was restored; said above Sync now.</summary>
    public bool SyncHeld => IsSignedIn && services.SyncHeld;

    private void ShowLastSynced()
    {
        OnPropertyChanged(nameof(SyncHeld));
        LastSyncedText = IsSignedIn && services.Sync.State.LastSynced is { } at
            ? $"Last synced {at.ToLocalTime():g}."
            : "Not synced on this PC yet.";
    }

    [RelayCommand]
    private Task SyncNow() => Busy(async () =>
    {
        var result = await services.SyncNowAsync(byHand: true);
        // The server may have said the sign-in is no longer good: then this shows the way to sign in, not the signed-in page.
        IsSignedIn = services.Account.IsSignedIn;
        HasWorkspaceKey = services.Account.HasWorkspaceKey;
        SaySync(result.Summary(), problem: result.Problem is not null || result.Unreadable > 0);
        ShowLastSynced();
        ShowLicence();
    });

    private void SaySync(string message, bool problem = false)
    {
        SyncMessage = message;
        SyncProblem = problem;
    }

    /// <summary>Starts the setup guide again (Xero, ChatGPT and a look round), from Account and sync.</summary>
    [RelayCommand]
    private void RunSetupGuide() => services.Go.SetupGuide();

    [RelayCommand]
    private void ShowAccountForm(string form)
    {
        AccountForm = form;
        NeedsSignInCode = false;
        SaySync("");
    }

    // Runs one account step at a time, with the server's address checked first.
    private async Task Busy(Func<Task> step)
    {
        if (AccountBusy)
            return;
        if (services.Account.UseServer(SyncServer) is { } problem)
        {
            SaySync(problem, problem: true);
            return;
        }
        ServerBox.Kept();
        AccountBusy = true;
        SaySync("");
        try
        {
            await step();
        }
        finally
        {
            AccountBusy = false;
        }
    }

    [RelayCommand]
    private Task SignIn() => Busy(async () =>
    {
        var reply = await services.Account.SignInAsync(AccountEmail, AccountPassword, NeedsSignInCode ? SignInCode : null);
        if (reply.Need == Needs.Code)
        {
            NeedsSignInCode = true;
            SaySync(reply.Problem!, problem: SignInCode.Length > 0);
            return;
        }
        Signed(reply.Value, reply.Problem);
    });

    [RelayCommand]
    private Task CreateAccount() => Busy(async () =>
    {
        if (AccountPassword != AccountPasswordAgain)
        {
            SaySync("The two passwords aren't the same.", problem: true);
            return;
        }
        var reply = await services.Account.SignUpAsync(AccountEmail, AccountPassword, IsNewAccountForm ? NewWorkspaceName : null, IsJoinForm ? JoinCode : null);
        Signed(reply.Value?.Account, reply.Problem);
        if (reply.Value is { } signedUp)
        {
            NewRecoveryKey = signedUp.RecoveryKey;
            SaySync("Your account is ready. Write down or print your recovery key below and keep it somewhere safe: it's the only way back in if you forget your password. It won't be shown again.");
        }
    });

    [RelayCommand]
    private Task Recover() => Busy(async () =>
    {
        if (AccountPassword != AccountPasswordAgain)
        {
            SaySync("The two passwords aren't the same.", problem: true);
            return;
        }
        var reply = await services.Account.RecoverAsync(AccountEmail, RecoveryKeyTyped, AccountPassword, SignInCode);
        if (reply.Need == Needs.Code)
        {
            NeedsSignInCode = true;
            SaySync(reply.Problem ?? "Type the code from your authenticator app.", problem: true);
            return;
        }
        Signed(reply.Value?.Account, reply.Problem);
        if (reply.Value is { } recovered)
        {
            RecoveryKeyTyped = "";
            NewRecoveryKey = recovered.RecoveryKey;
            SaySync("Your new password is set and you're signed in. Your other PCs were signed out; sign in there with the new password. "
                + "Your old recovery key no longer works: write down or print the new one below.");
        }
    });

    /// <summary>The recovery key has been written down: it goes from the screen.</summary>
    [RelayCommand]
    private void RecoveryKeyKept() => NewRecoveryKey = "";

    /// <summary>The two-factor recovery codes have been kept: they go from the screen.</summary>
    [RelayCommand]
    private void RecoveryCodesKept() => RecoveryCodesText = "";

    [RelayCommand]
    private Task CopyRecoveryKey(Avalonia.Controls.TopLevel? top) => Copy(top, NewRecoveryKey, "The recovery key is copied. Paste it somewhere safe that isn't only on this PC, such as a password manager.");

    [RelayCommand]
    private Task CopyRecoveryCodes(Avalonia.Controls.TopLevel? top) => Copy(top, RecoveryCodesText, "The codes are copied. Paste them somewhere safe that isn't only on this PC, such as a password manager.");

    private async Task Copy(Avalonia.Controls.TopLevel? top, string text, string say)
    {
        if (text.Length == 0 || top?.Clipboard is not { } clipboard)
            return;
        await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
        SaySync(say);
    }

    private void Signed(AccountInfo? account, string? problem)
    {
        if (account is null)
        {
            SaySync(problem ?? "That didn't work.", problem: true);
            return;
        }
        AccountPassword = AccountPasswordAgain = SignInCode = JoinCode = "";
        NeedsSignInCode = false;
        IsSignedIn = true;
        HasWorkspaceKey = services.Account.HasWorkspaceKey;
        ShowAccountInfo(account);
        SaySync(account.TwoFactor ? "Signed in." : "Signed in. Turn on two-factor below, so your password alone isn't enough to get in.");
    }

    [RelayCommand]
    private Task SignOut() => Busy(async () =>
    {
        await services.Account.SignOutAsync();
        IsSignedIn = false;
        HasWorkspaceKey = false;
        NewRecoveryKey = "";
        SignedInAs = InviteText = InviteMessage = RecoveryCodesText = "";
        ShowMembers(null);
        MemberToRemove = null;
        ChangingAccountPassword = false;
        ClearTwoFactorSetup();
        SaySync("Signed out on this PC.");
    });

    [RelayCommand]
    private Task StartTwoFactor() => Busy(async () =>
    {
        var reply = await services.Account.StartTwoFactorAsync();
        if (reply.Value is not { } setup)
        {
            SaySync(reply.Problem!, problem: true);
            return;
        }
        ClearTwoFactorSetup();
        TwoFactorSecret = setup.Secret;
        using (var stream = new MemoryStream(Webignite.Tools.QrCodes.Png(setup.Uri, 6)))
            TwoFactorQr = new Bitmap(stream);
        SettingUpTwoFactor = true;
        SaySync("Scan the code with your authenticator app (or type the key into it), then type the six digits it shows.");
    });

    [RelayCommand]
    private Task ConfirmTwoFactor() => Busy(async () =>
    {
        var reply = await services.Account.ConfirmTwoFactorAsync(TwoFactorCode);
        if (reply.Value is not { } codes)
        {
            SaySync(reply.Problem!, problem: true);
            return;
        }
        ClearTwoFactorSetup();
        RecoveryCodesText = string.Join(Environment.NewLine, codes.Codes);
        ShowAccountInfo(services.Account.Account);
        SaySync("Two-factor is on. Keep the recovery codes below somewhere safe: each one gets you in once if you lose your phone. They won't be shown again.");
    });

    [RelayCommand]
    private Task StopTwoFactor() => Busy(async () =>
    {
        var reply = await services.Account.StopTwoFactorAsync(TwoFactorCode);
        if (!reply.Worked)
        {
            SaySync(reply.Problem!, problem: true);
            return;
        }
        TwoFactorCode = "";
        ShowAccountInfo(services.Account.Account);
        SaySync("Two-factor is off.");
    });

    private void ClearTwoFactorSetup()
    {
        var old = TwoFactorQr;
        TwoFactorQr = null;
        old?.Dispose();
        TwoFactorSecret = TwoFactorCode = "";
        SettingUpTwoFactor = false;
    }

    [RelayCommand]
    private Task InvitePartner() => Busy(async () =>
    {
        var reply = await services.Account.InviteAsync();
        if (reply.Value is not { } invite)
        {
            SaySync(reply.Problem!, problem: true);
            return;
        }
        InviteText = invite.Code;
        InviteMessage = InvitePackage.Message(invite.Code, invite.Expires, services.Team().Me?.Name, System.Globalization.CultureInfo.CurrentCulture, services.UsesXero);
        SaySync($"Send your partner the message below, by mail or WhatsApp, only to them: the code also unlocks your shared work. It works once, until {invite.Expires.ToLocalTime():d MMMM}.");
    });

    /// <summary>The whole invite: install link, code and steps, to copy or send.</summary>
    [ObservableProperty] public partial string InviteMessage { get; private set; } = "";

    [RelayCommand]
    private async Task CopyInvite(Avalonia.Controls.TopLevel? top)
    {
        if (InviteMessage.Length == 0 || top?.Clipboard is not { } clipboard)
            return;
        await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, InviteMessage);
        SaySync("Copied. Paste it into a mail or WhatsApp to your partner.");
    }

    [RelayCommand]
    private async Task CopyInstallLink(Avalonia.Controls.TopLevel? top)
    {
        if (top?.Clipboard is not { } clipboard)
            return;
        await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, InvitePackage.InstallLink);
        SaySync("The install link is copied. It always gives the newest Ignis.");
    }

    /// <summary>Opens the invite as a new mail in Mail, from your first mailbox; you add your partner's address.</summary>
    [RelayCommand]
    private void MailInvite()
    {
        if (services.Store.ListMailAccounts() is not [var from, ..])
        {
            SaySync("Add a mailbox in Mail first, or copy the message and send it another way.", problem: true);
            return;
        }
        var mail = new Webignite.Core.Mail.OutgoingMail { AccountId = from.Id, Subject = InvitePackage.Subject, Body = InviteMessage };
        if (!services.Go.ComposeMail(mail, new DraftNote("Add your partner's address, then send. Only they should get this.", true), null))
            SaySync("Close the mail you're writing first, then try again.", problem: true);
    }
}

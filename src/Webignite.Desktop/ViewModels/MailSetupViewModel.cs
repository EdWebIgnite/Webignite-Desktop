using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Adding and changing mailboxes. The password is typed here, checked against the server, and kept in
/// Windows Credential Manager. It is never written to the database or shown again. The servers are filled in from the
/// mail service picked, or worked out from the address: a known service by what follows the @, and an own domain by
/// who takes in its mail (its MX records), so only the address and a password are typed (<see cref="MailProviders"/>).
/// </summary>
public partial class MailSetupViewModel(AppServices services, Action<bool> done) : ViewModelBase
{
    private MailAccount? editing;

    public ObservableCollection<MailAccount> Existing { get; } = [];
    public bool HasExisting => Existing.Count > 0;
    public bool IsOpen { get; private set; }

    [ObservableProperty] public partial string Heading { get; set; } = "";
    [ObservableProperty] public partial string Address { get; set; } = "";
    [ObservableProperty] public partial string DisplayName { get; set; } = "";
    [ObservableProperty] public partial string Password { get; set; } = "";
    [ObservableProperty] public partial string ImapHost { get; set; } = "";
    [ObservableProperty] public partial string ImapPort { get; set; } = "993";
    [ObservableProperty] public partial string SmtpHost { get; set; } = "";
    [ObservableProperty] public partial string SmtpPort { get; set; } = "465";

    /// <summary>The sign-in name for incoming mail, when it isn't the address. Empty: the address.</summary>
    [ObservableProperty] public partial string UserName { get; set; } = "";

    /// <summary>The sign-in name for sending, when it isn't the one for incoming mail. Empty: the same.</summary>
    [ObservableProperty] public partial string SmtpUserName { get; set; } = "";
    [ObservableProperty] public partial string Signature { get; set; } = "";
    [ObservableProperty] public partial bool SendsInvoices { get; set; }
    [ObservableProperty] public partial bool AssistantsMayRead { get; set; } = true;
    [ObservableProperty] public partial bool ShowServers { get; set; }
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsProblem { get; set; }
    [ObservableProperty] public partial bool IsChecking { get; set; }

    /// <summary>The signature picture, if one is chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSignatureImage), nameof(SignaturePreview))]
    public partial byte[]? SignatureImage { get; set; }

    private string? signatureImageType;
    public bool HasSignatureImage => SignatureImage is not null;

    public Avalonia.Media.Imaging.Bitmap? SignaturePreview
    {
        get
        {
            if (SignatureImage is null)
                return null;
            try
            {
                using var stream = new MemoryStream(SignatureImage);
                return new Avalonia.Media.Imaging.Bitmap(stream);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException)
            {
                return null;
            }
        }
    }

    /// <summary>Takes a picture file chosen in the file picker.</summary>
    public void SetSignatureImage(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say("Couldn't read that picture: " + e.Message, true);
            return;
        }
        var (type, problem) = SignatureImages.Check(bytes);
        if (problem is not null)
        {
            Say(problem, true);
            return;
        }
        signatureImageType = type;
        SignatureImage = bytes;
        Say("", false);
    }

    [RelayCommand]
    private void RemoveSignatureImage()
    {
        SignatureImage = null;
        signatureImageType = null;
    }

    public bool IsEditing => editing is not null;

    /// <summary>Whether Microsoft's own sign-in can be offered: Ignis's registration with Microsoft is there. Set in tests and for screenshots.</summary>
    public bool MicrosoftReady
    {
        get;
        set
        {
            field = value;
            ShowSignIn();
        }
    } = MicrosoftMail.Ready;

    /// <summary>The mailbox signs in on Microsoft's page, so there is no password box.</summary>
    public bool UsesMicrosoft => MicrosoftReady && Picked?.SignIn == MailSignIn.OwnWindow;
    public bool AsksPassword => !UsesMicrosoft;

    /// <summary>Whether saving opens Microsoft's sign-in: a new mailbox, one that had a password, another address, or none kept.</summary>
    private bool SignsInOnSave => UsesMicrosoft && (editing is null || editing.SignInWith != MicrosoftMail.Name
        || !editing.Address.Equals(Address.Trim(), StringComparison.OrdinalIgnoreCase) || !services.Mail.HasPassword(editing));

    public string SaveLabel => SignsInOnSave ? "Sign in with Microsoft" : "Save";

    /// <summary>A mailbox already signed in with Microsoft can be signed in again, say after its password changed.</summary>
    public bool CanSignInAgain => UsesMicrosoft && !SignsInOnSave;

    /// <summary>Waiting for the person to finish on Microsoft's page.</summary>
    [ObservableProperty] public partial bool IsSigningIn { get; set; }

    // Ends the wait for Microsoft's page, when the person gives up on it.
    private Action? stopSigningIn;

    // Counts the times the form was put away or showed another mailbox, so a check still running for the one before is dropped.
    private int left;

    /// <summary>Opens Microsoft's sign-in for an address and waits for the tokens. Stood in for in tests.</summary>
    internal Func<string, CancellationToken, Task<MicrosoftTokens>> SignInWithMicrosoft { get; set; } =
        (address, cancel) => new Webignite.Services.MicrosoftMailSignIn(services.WebHttp).SignInAsync(address, AppServices.OpenInBrowser, cancel);

    private void ShowSignIn()
    {
        OnPropertyChanged(nameof(UsesMicrosoft));
        OnPropertyChanged(nameof(AsksPassword));
        OnPropertyChanged(nameof(SaveLabel));
        OnPropertyChanged(nameof(CanSignInAgain));
        OnPropertyChanged(nameof(ProviderHelp));
        OnPropertyChanged(nameof(HasProviderHelp));
    }

    [RelayCommand]
    private void StopSigningIn() => stopSigningIn?.Invoke();

    // The form is put away or shows another mailbox: a sign-in still waited on is dropped without a word.
    private void LeaveSignIn()
    {
        left++;
        var stop = stopSigningIn;
        stopSigningIn = null;
        stop?.Invoke();
    }

    [RelayCommand]
    private Task SignInAgain() => SaveAsync(signInAgain: true);
    public string PasswordLabel => MailProviders.PasswordLabel(Picked);
    public string PasswordHint => editing is not null ? "Leave empty to keep the saved password" : MailProviders.PasswordHint(Picked);
    public bool CanCancel => services.Store.ListMailAccounts().Count > 0;

    /// <summary>The mail services to pick from: the person's own domain or anything else first, then the ones Ignis knows.</summary>
    public IReadOnlyList<MailProviderChoice> Providers { get; } =
        [MailProviderChoice.Other, .. MailProviders.All.Select(p => new MailProviderChoice(p, p.Name))];

    /// <summary>The mail service picked, or worked out from the address.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProviderHelp), nameof(HasProviderHelp), nameof(ProviderLinkText), nameof(HasProviderLink), nameof(PasswordLabel), nameof(PasswordHint))]
    public partial MailProviderChoice Provider { get; set; } = MailProviderChoice.Other;

    // A list that is being put away can hand back no pick at all: that is the same as none known.
    private MailProvider? Picked => Provider?.Provider;

    /// <summary>Said under the pick when it came from looking up the domain: "karoocoffee.co.za's mail is with Gmail or Google Workspace."</summary>
    [ObservableProperty] public partial string ProviderNote { get; set; } = "";

    /// <summary>What the service wants in the password box, e.g. an app password, and where to make one.</summary>
    public string ProviderHelp => MailProviders.HelpFor(Picked, Address, MicrosoftReady);
    public bool HasProviderHelp => ProviderHelp.Length > 0;
    public string ProviderLinkText => Picked?.HelpLinkText ?? "";
    public bool HasProviderLink => Picked?.HelpLink is not null;

    [RelayCommand]
    private Task OpenProviderLink() => Picked?.HelpLink is { } link ? AppServices.OpenInBrowser(link) : Task.CompletedTask;

    // The person picked the service themselves, so the address no longer changes it.
    private bool pickedByHand;
    // Set while the pick is changed from here, which is not the person picking.
    private bool settingProvider;
    // Counts the lookups started, so one that comes back after the address moved on is dropped.
    private int looking;

    /// <summary>How long after the last letter of the address its domain is looked up.</summary>
    internal TimeSpan LooksUpAfter { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>The lookup of the address's domain, if one is running; done when it has been used or dropped.</summary>
    internal Task LookedUp { get; private set; } = Task.CompletedTask;

    /// <summary>Starts watching the saved mailboxes' inboxes for new mail. Stood in for in tests, which have no mail server to wait on.</summary>
    internal Action<IReadOnlyList<MailAccount>> Watch { get; set; } = accounts => services.MailWatch.Keep(accounts);

    /// <summary>Checks a mailbox with its servers. Stood in for in tests.</summary>
    internal Func<MailAccount, string, Task<MailChecked>> Check { get; set; } = (account, password) => MailService.CheckAsync(account, password);

    partial void OnAddressChanged(string value)
    {
        ShowSignIn();
        if (editing is not null || !value.Contains('@'))
            return;
        StopLooking();
        var known = MailProviders.ForAddress(value);
        if (!pickedByHand)
            Show(known);
        FillServers();
        SendsInvoices = MailAccounts.Suggest(value, DisplayName).SendsInvoices;
        if (!pickedByHand && known is null)
            (LookedUp = LookUpAsync(value.Trim())).Forget("Finding out who has a domain's mail");
    }

    partial void OnProviderChanged(MailProviderChoice value)
    {
        ShowSignIn();
        if (settingProvider || value is null)
            return;
        // Picked by the person: it stays as the address is typed, and its servers go in at once.
        pickedByHand = true;
        StopLooking();
        ProviderNote = "";
        FillServers();
    }

    // Shows a service as the pick without treating it as the person's own choice.
    private void Show(MailProvider? provider)
    {
        settingProvider = true;
        Provider = Providers.FirstOrDefault(c => c.Provider == provider) ?? MailProviderChoice.Other;
        settingProvider = false;
        ProviderNote = "";
    }

    private void FillServers()
    {
        // With no address yet and no service picked there is nothing to fill in, and what an earlier pick put there goes.
        var suggested = MailAccounts.Suggest(Address, DisplayName, Picked);
        ImapHost = suggested.ImapHost;
        ImapPort = suggested.ImapPort.ToString(CultureInfo.InvariantCulture);
        SmtpHost = suggested.SmtpHost;
        SmtpPort = suggested.SmtpPort.ToString(CultureInfo.InvariantCulture);
    }

    private void StopLooking() => looking++;

    // An own domain's mail is often with Google or Microsoft: who takes in its mail (MX) says so. Only the domain is asked about.
    private async Task LookUpAsync(string address)
    {
        if (!Addresses.LooksValid(address))
            return;
        var run = ++looking;
        var domain = MailProviders.DomainOf(address);
        try
        {
            await Task.Delay(LooksUpAfter);
            if (run != looking)
                return;
            var answer = await services.Dns.LookupAsync(domain, Webignite.Core.Web.DnsType.MX);
            if (run != looking || editing is not null || pickedByHand || Address.Trim() != address)
                return;
            if (MailProviders.ForMailExchangers(answer.Values(Webignite.Core.Web.DnsType.MX)) is not { } provider)
                return;
            Show(provider);
            FillServers();
            ProviderNote = $"{domain}'s mail is with {provider.Name}.";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or FormatException or ArgumentException)
        {
            // Offline, or the address changed meanwhile: the servers guessed from the address stay.
        }
    }

    /// <summary>Something is typed for a new mailbox and not saved yet.</summary>
    public bool HasTyped => IsOpen && !IsEditing && (Address.Length > 0 || Password.Length > 0 || DisplayName.Length > 0 || Signature.Length > 0);

    public void StartNew()
    {
        LeaveSignIn();
        HidePhoneCode();
        StopLooking();
        pickedByHand = false;
        Show(null);
        editing = null;
        IsOpen = true;
        Heading = services.Store.ListMailAccounts().Count == 0 ? "Add your first mailbox" : "Add a mailbox";
        Address = DisplayName = Password = Signature = Message = "";
        SignatureImage = null;
        signatureImageType = null;
        ImapHost = SmtpHost = UserName = SmtpUserName = "";
        ImapPort = "993";
        SmtpPort = "465";
        SendsInvoices = false;
        AssistantsMayRead = true;
        ShowServers = false;
        Refresh();
    }

    public void Edit(MailAccount account)
    {
        LeaveSignIn();
        HidePhoneCode();
        StopLooking();
        pickedByHand = false;
        editing = account;
        IsOpen = true;
        Heading = account.Address;
        Address = account.Address;
        DisplayName = account.DisplayName;
        Password = "";
        ImapHost = account.ImapHost;
        ImapPort = account.ImapPort.ToString();
        SmtpHost = account.SmtpHost;
        SmtpPort = account.SmtpPort.ToString();
        UserName = account.UserName ?? "";
        SmtpUserName = account.SmtpUserName ?? "";
        Show(MailProviders.ForServers(account.ImapHost, account.SmtpHost));
        Signature = account.Signature ?? "";
        SignatureImage = account.SignatureImage;
        signatureImageType = account.SignatureImageType;
        SendsInvoices = account.SendsInvoices;
        AssistantsMayRead = account.AssistantsMayRead;
        ShowServers = false;
        Message = services.Mail.HasPassword(account) ? ""
            : MailAccounts.UsesToken(account) ? "This mailbox isn't signed in on this PC yet. Click Sign in with Microsoft."
            : "The password isn't saved on this PC yet.";
        MessageIsProblem = Message.Length > 0;
        Refresh();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoneCode))]
    public partial Avalonia.Media.Imaging.Bitmap? PhoneQr { get; set; }

    [ObservableProperty] public partial string PhoneCode { get; set; } = "";
    [ObservableProperty] public partial string PhoneCodeNote { get; set; } = "";
    public bool HasPhoneCode => PhoneQr is not null;

    /// <summary>Shows the QR code and its code that put this mailbox on the phone (<see cref="MailboxTransfer"/>).</summary>
    [RelayCommand]
    private void ShowPhoneCode()
    {
        if (editing is null)
            return;
        if (MailAccounts.UsesToken(editing))
        {
            Say("A mailbox signed in with Microsoft is too much for a code. A phone signed in from this PC (Settings, Account and sync, Put Ignis on a phone) gets it by itself.", false);
            return;
        }
        var password = services.Secrets.Read(MailService.SecretName(editing));
        if (string.IsNullOrEmpty(password))
        {
            Say("Save the password on this PC first, then put the mailbox on your phone.", true);
            return;
        }
        MailboxCode made;
        try
        {
            made = MailboxTransfer.Make(editing, password, DateTimeOffset.Now);
        }
        catch (InvalidOperationException e)
        {
            Say(e.Message, true);
            return;
        }
        HidePhoneCode();
        using (var stream = new MemoryStream(Webignite.Tools.QrCodes.Png(made.Payload, 6)))
            PhoneQr = new Avalonia.Media.Imaging.Bitmap(stream);
        PhoneCode = made.Code;
        PhoneCodeNote = $"Works until {made.Expires.ToLocalTime():t}. A signature picture stays on this PC.";
    }

    [RelayCommand]
    private void HidePhoneCode()
    {
        PhoneQr?.Dispose();
        PhoneQr = null;
        PhoneCode = PhoneCodeNote = "";
    }

    private void Refresh()
    {
        Existing.Clear();
        foreach (var account in services.Store.ListMailAccounts())
            Existing.Add(account);
        OnPropertyChanged(nameof(HasExisting));
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(PasswordHint));
        OnPropertyChanged(nameof(CanCancel));
        ShowSignIn();
    }

    [RelayCommand]
    private void Pick(MailAccount account) => Edit(account);

    [RelayCommand]
    private void AddAnother() => StartNew();

    private MailAccount Build() => (editing ?? new MailAccount
    {
        Id = MailAccount.NewId(),
        DisplayName = "",
        Address = "",
        ImapHost = "",
        SmtpHost = "",
        Created = DateTimeOffset.UtcNow,
    }) with
    {
        Address = Address.Trim().ToLowerInvariant(),
        DisplayName = DisplayName.Trim(),
        ImapHost = ImapHost.Trim(),
        ImapPort = int.TryParse(ImapPort, out var imap) ? imap : 0,
        SmtpHost = SmtpHost.Trim(),
        SmtpPort = int.TryParse(SmtpPort, out var smtp) ? smtp : 0,
        UserName = string.IsNullOrWhiteSpace(UserName) ? null : UserName.Trim(),
        SmtpUserName = string.IsNullOrWhiteSpace(SmtpUserName) ? null : SmtpUserName.Trim(),
        SignInWith = UsesMicrosoft ? MicrosoftMail.Name : null,
        Signature = string.IsNullOrWhiteSpace(Signature) ? null : Signature.TrimEnd(),
        SignatureImage = SignatureImage,
        SignatureImageType = SignatureImage is null ? null : signatureImageType,
        SendsInvoices = SendsInvoices,
        AssistantsMayRead = AssistantsMayRead,
    };

    [RelayCommand]
    private Task Save() => SaveAsync(signInAgain: false);

    private async Task SaveAsync(bool signInAgain)
    {
        var account = Build();
        if (MailAccounts.Check(account, services.Store.ListMailAccounts()).FirstOrDefault() is { } problem)
        {
            Say(problem, true);
            return;
        }
        var microsoft = MailAccounts.UsesToken(account);
        var signsIn = microsoft && (signInAgain || SignsInOnSave);
        var needsPassword = !microsoft && (editing is null || MailAccounts.UsesToken(editing) || !services.Mail.HasPassword(account));
        if (Password.Length == 0 && needsPassword)
        {
            Say(Picked?.SignIn == MailSignIn.AppPassword ? "Type the app password." : "Type the mailbox password.", true);
            return;
        }
        StopLooking();

        var at = left;
        var serverChanged = editing is null || editing.ImapHost != account.ImapHost || editing.SmtpHost != account.SmtpHost
            || editing.ImapPort != account.ImapPort || editing.SmtpPort != account.SmtpPort || editing.Address != account.Address
            || editing.UserName != account.UserName || editing.SmtpUserName != account.SmtpUserName || editing.SignInWith != account.SignInWith;
        if (signsIn || (!microsoft && Password.Length > 0) || serverChanged)
        {
            IsChecking = true;
            // What is kept for the mailbox (a password, or Microsoft's token to stay signed in) and what its servers are shown now.
            string kept, shown;
            MailChecked check;
            try
            {
                if (signsIn)
                {
                    if (await SignInAsync(account.Address) is not { } tokens)
                        return;
                    (kept, shown) = (tokens.Refresh!, tokens.Access);
                }
                else
                {
                    kept = !microsoft && Password.Length > 0 ? Password : services.Secrets.Read(MailService.SecretName(editing!)) ?? "";
                    shown = await services.Mail.ForSignInAsync(account, kept);
                }
                Say("Checking with the mail server…", false);
                check = await Check(account, shown);
            }
            catch (MailException e)
            {
                if (at == left)
                    Say(e.Message, true);
                return;
            }
            finally
            {
                IsChecking = false; // a surprise error still frees the Save button
            }
            // Cancelled, or another mailbox picked, while the server was busy: this one isn't saved, and the one showing now is left alone.
            if (at != left)
                return;
            if ((microsoft ? MicrosoftSaid(check, account.Address) : MailSetupCheck.Said(check)) is { } error)
            {
                // A server that couldn't be reached is fixed in the server settings, so they are shown.
                ShowServers |= !check.Refused;
                Say(error, true);
                return;
            }
            // As it worked: the servers and sign-in names that got in, where more than one was tried.
            account = check.Account;
            if (editing is not null && editing.Address != account.Address)
                services.Secrets.Delete(MailService.SecretName(editing));
            services.Mail.SavePassword(account, kept);
        }

        services.Store.SaveMailAccount(account);
        // Another address is another mailbox: what this PC kept of the old one goes, and the rules start from its newest mail.
        if (editing is not null && !editing.Address.Equals(account.Address, StringComparison.OrdinalIgnoreCase))
        {
            services.Store.KeepOnlyMailFolders(account.Id, []);
            services.Settings.ChangeMailRules(rules => rules with { RanUpTo = rules.RanUpTo.Where(r => r.Key != account.Id).ToDictionary(), LookedAt = rules.LookedAt.Where(r => r.Key != account.Id).ToDictionary() });
        }
        Watch(services.Store.ListMailAccounts());
        Password = "";
        IsOpen = false;
        done(true);
    }

    // Opens Microsoft's page and waits, for a few minutes at most; null when the person stopped or Microsoft said no (and that is said).
    private async Task<MicrosoftTokens?> SignInAsync(string address)
    {
        using var waiting = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        stopSigningIn = waiting.Cancel;
        IsSigningIn = true;
        Say("Sign in on Microsoft's page, which has opened in your browser. Ignis carries on by itself once you have.", false);
        try
        {
            var tokens = await SignInWithMicrosoft(address, waiting.Token);
            if (tokens.Problem is null)
                return tokens;
            Say(tokens.Problem, true);
            return null;
        }
        catch (OperationCanceledException)
        {
            // Said only when the person stopped it here, not when the form moved on to something else.
            if (stopSigningIn is not null)
                Say("Not signed in. Click Sign in with Microsoft to try again.", false);
            return null;
        }
        finally
        {
            stopSigningIn = null;
            IsSigningIn = false;
        }
    }

    // Signed in at Microsoft, and then its mail servers said no: that is another account than the address typed, or a switch on Microsoft's side, not a wrong password.
    private static string? MicrosoftSaid(MailChecked check, string address) => check switch
    {
        { Problem: null } => null,
        { Refused: true } when !check.Problem.Contains("Microsoft 365", StringComparison.Ordinal) =>
            $"Microsoft signed you in, but its mail server didn't let Ignis in. If you picked another account than {address} on Microsoft's page, sign in again and pick that one. "
            + "Otherwise, with a work or school mailbox, whoever looks after your Microsoft 365 may have to allow IMAP for it. "
            + "With Outlook.com, switch IMAP on in Outlook's settings on the web, under Mail, Forwarding and IMAP.",
        _ => check.Problem,
    };

    // With no mailbox yet there is nothing to go back to (the button is hidden), so Esc leaves the form as it is.
    [RelayCommand]
    private void Cancel()
    {
        if (!CanCancel)
        {
            stopSigningIn?.Invoke();
            return;
        }
        LeaveSignIn();
        StopLooking();
        Password = "";
        IsOpen = false;
        done(false);
    }

    /// <summary>
    /// Removes the mailbox and its copy from this PC, after the yes in the flyout on "Remove this mailbox"
    /// (Controls/ConfirmFlyout). The mail on the server is not touched.
    /// </summary>
    [RelayCommand]
    private async Task Remove()
    {
        if (editing is not { } removing)
            return;
        LeaveSignIn();
        var at = left;
        var gone = removing.Id;
        await services.Mail.RemoveAccountAsync(removing);
        // Its watch stops now, and what was set up for it goes too: its rules, mail set for later and snoozes.
        services.MailWatch.Keep(services.Store.ListMailAccounts());
        services.Settings.ChangeMailRules(rules => rules with
        {
            Rules = [.. rules.Rules.Where(r => r.AccountId != gone)],
            RanUpTo = rules.RanUpTo.Where(r => r.Key != gone).ToDictionary(), LookedAt = rules.LookedAt.Where(r => r.Key != gone).ToDictionary(),
        });
        var snooze = services.Settings.Snooze;
        services.Settings.Snooze = snooze with { Snoozed = [.. snooze.Snoozed.Where(s => s.AccountId != gone)], Woken = [.. snooze.Woken.Where(w => w.AccountId != gone)] };
        var later = services.Settings.SendLater;
        var unsent = later.Scheduled.Count(s => s.AccountId == gone);
        services.Settings.SendLater = later with { Scheduled = [.. later.Scheduled.Where(s => s.AccountId != gone)] };
        if (unsent > 0)
            services.ShowNote?.Invoke("Mail set for later won't go",
                $"{Webignite.Core.Wording.Count(unsent, "mail")} set to go later from {removing.Address} {(unsent == 1 ? "is" : "are")} still in Drafts on its mail server.", null);
        // Another mailbox clicked meanwhile stays open; the list no longer has this one.
        if (at != left)
        {
            Refresh();
            return;
        }
        IsOpen = false;
        done(true);
    }

    private void Say(string message, bool problem)
    {
        Message = message;
        MessageIsProblem = problem;
    }
}

/// <summary>One line of "Which mail do you use?": a service Ignis knows, or none for an own domain or anything else.</summary>
public sealed record MailProviderChoice(MailProvider? Provider, string Label)
{
    public static MailProviderChoice Other { get; } = new(null, "My own domain, or another service");
}

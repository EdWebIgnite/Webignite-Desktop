using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Adding and changing mailboxes. The password is typed here, checked against the server, and kept in
/// Windows Credential Manager. It is never written to the database or shown again.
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
    public string PasswordHint => editing is null ? "The mailbox password" : "Leave empty to keep the saved password";
    public bool CanCancel => services.Store.ListMailAccounts().Count > 0;

    partial void OnAddressChanged(string value)
    {
        if (editing is not null || !value.Contains('@'))
            return;
        var suggested = MailAccounts.Suggest(value, DisplayName);
        ImapHost = suggested.ImapHost;
        ImapPort = suggested.ImapPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SmtpHost = suggested.SmtpHost;
        SmtpPort = suggested.SmtpPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SendsInvoices = suggested.SendsInvoices;
        // Said before the usual password is tried and refused.
        if (MailAccounts.SignInNote(value) is { } note)
            Say(noted = note, false);
        else if (Message == noted)
            Say("", false);
    }

    private string noted = "";

    /// <summary>Something is typed for a new mailbox and not saved yet.</summary>
    public bool HasTyped => IsOpen && !IsEditing && (Address.Length > 0 || Password.Length > 0 || DisplayName.Length > 0 || Signature.Length > 0);

    public void StartNew()
    {
        HidePhoneCode();
        editing = null;
        IsOpen = true;
        Heading = services.Store.ListMailAccounts().Count == 0 ? "Add your first mailbox" : "Add a mailbox";
        Address = DisplayName = Password = Signature = Message = "";
        SignatureImage = null;
        signatureImageType = null;
        ImapHost = SmtpHost = "";
        ImapPort = "993";
        SmtpPort = "465";
        SendsInvoices = false;
        AssistantsMayRead = true;
        ShowServers = false;
        Refresh();
    }

    public void Edit(MailAccount account)
    {
        HidePhoneCode();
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
        Signature = account.Signature ?? "";
        SignatureImage = account.SignatureImage;
        signatureImageType = account.SignatureImageType;
        SendsInvoices = account.SendsInvoices;
        AssistantsMayRead = account.AssistantsMayRead;
        ShowServers = false;
        Message = services.Mail.HasPassword(account) ? "" : "The password isn't saved on this PC yet.";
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
        Signature = string.IsNullOrWhiteSpace(Signature) ? null : Signature.TrimEnd(),
        SignatureImage = SignatureImage,
        SignatureImageType = SignatureImage is null ? null : signatureImageType,
        SendsInvoices = SendsInvoices,
        AssistantsMayRead = AssistantsMayRead,
    };

    [RelayCommand]
    private async Task Save()
    {
        var account = Build();
        if (MailAccounts.Check(account, services.Store.ListMailAccounts()).FirstOrDefault() is { } problem)
        {
            Say(problem, true);
            return;
        }
        var needsPassword = editing is null || !services.Mail.HasPassword(account);
        if (Password.Length == 0 && needsPassword)
        {
            Say("Type the mailbox password.", true);
            return;
        }

        var serverChanged = editing is null || editing.ImapHost != account.ImapHost || editing.SmtpHost != account.SmtpHost
            || editing.ImapPort != account.ImapPort || editing.SmtpPort != account.SmtpPort || editing.Address != account.Address;
        if (Password.Length > 0 || serverChanged)
        {
            IsChecking = true;
            Say("Checking with the mail server…", false);
            var password = Password.Length > 0 ? Password : services.Secrets.Read(MailService.SecretName(editing!)) ?? "";
            string? error;
            try
            {
                error = await MailService.TestAsync(account, password);
            }
            finally
            {
                IsChecking = false; // a surprise error still frees the Save button
            }
            if (error is not null)
            {
                Say(error, true);
                return;
            }
            if (editing is not null && editing.Address != account.Address)
                services.Secrets.Delete(MailService.SecretName(editing));
            services.Mail.SavePassword(account, password);
        }

        services.Store.SaveMailAccount(account);
        // Another address is another mailbox: what this PC kept of the old one goes, and the rules start from its newest mail.
        if (editing is not null && !editing.Address.Equals(account.Address, StringComparison.OrdinalIgnoreCase))
        {
            services.Store.KeepOnlyMailFolders(account.Id, []);
            services.Settings.ChangeMailRules(rules => rules with { RanUpTo = rules.RanUpTo.Where(r => r.Key != account.Id).ToDictionary(), LookedAt = rules.LookedAt.Where(r => r.Key != account.Id).ToDictionary() });
        }
        services.MailWatch.Keep(services.Store.ListMailAccounts());
        Password = "";
        IsOpen = false;
        done(true);
    }

    // With no mailbox yet there is nothing to go back to (the button is hidden), so Esc leaves the form as it is.
    [RelayCommand]
    private void Cancel()
    {
        if (!CanCancel)
            return;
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
        if (editing is null)
            return;
        var gone = editing.Id;
        await services.Mail.RemoveAccountAsync(editing);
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
                $"{Webignite.Core.Wording.Count(unsent, "mail")} set to go later from {editing.Address} {(unsent == 1 ? "is" : "are")} still in Drafts on its mail server.", null);
        IsOpen = false;
        done(true);
    }

    private void Say(string message, bool problem)
    {
        Message = message;
        MessageIsProblem = problem;
    }
}

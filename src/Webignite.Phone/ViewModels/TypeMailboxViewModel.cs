using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// A mailbox typed in on the phone, with the servers filled in from the address as on the PC: those of the mail
/// service the address is with (<see cref="MailProviders"/>), else the usual guess.
/// </summary>
public sealed partial class TypeMailboxViewModel(PhoneShell shell) : PhonePage(shell)
{
    internal Func<MailAccount, string, Task<MailChecked>>? Test { get; init; }

    public override string Title => "Type in a mailbox";

    [ObservableProperty] public partial string Address { get; set; } = "";
    [ObservableProperty] public partial string DisplayName { get; set; } = "";
    [ObservableProperty] public partial string Password { get; set; } = "";
    [ObservableProperty] public partial bool ShowServers { get; set; }
    [ObservableProperty] public partial string ImapHost { get; set; } = "";
    [ObservableProperty] public partial string ImapPort { get; set; } = "993";
    [ObservableProperty] public partial string SmtpHost { get; set; } = "";
    [ObservableProperty] public partial string SmtpPort { get; set; } = "465";

    /// <summary>What the address's mail service wants in the password box, e.g. an app password. Empty for most.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHelp))]
    public partial string Help { get; set; } = "";

    public bool HasHelp => Help.Length > 0;

    [ObservableProperty] public partial string PasswordLabel { get; set; } = "Password";
    [ObservableProperty] public partial string PasswordHint { get; set; } = MailProviders.PasswordHint(null);

    partial void OnAddressChanged(string value)
    {
        if (!value.Contains('@'))
            return;
        var suggested = MailAccounts.Suggest(value.Trim(), DisplayName);
        ImapHost = suggested.ImapHost;
        ImapPort = suggested.ImapPort.ToString(CultureInfo.InvariantCulture);
        SmtpHost = suggested.SmtpHost;
        SmtpPort = suggested.SmtpPort.ToString(CultureInfo.InvariantCulture);
        var provider = MailProviders.ForAddress(value);
        Help = MailProviders.HelpOnPhone(provider, value);
        PasswordLabel = MailProviders.PasswordLabel(provider);
        PasswordHint = MailProviders.PasswordHint(provider);
    }

    [RelayCommand]
    public async Task Add()
    {
        if (IsBusy)
            return;
        var address = Address.Trim();
        if (!address.Contains('@') || Password.Length == 0)
        {
            Say("Type the email address and its password.", problem: true);
            return;
        }
        if (!int.TryParse(ImapPort, NumberStyles.None, CultureInfo.InvariantCulture, out var imapPort)
            || !int.TryParse(SmtpPort, NumberStyles.None, CultureInfo.InvariantCulture, out var smtpPort))
        {
            ShowServers = true;
            Say("The ports are numbers, usually 993 and 465.", problem: true);
            return;
        }
        var account = new MailAccount
        {
            Id = Guid.NewGuid().ToString("N"),
            Address = address,
            DisplayName = DisplayName.Trim().Length > 0 ? DisplayName.Trim() : address,
            ImapHost = ImapHost.Trim(),
            ImapPort = imapPort,
            SmtpHost = SmtpHost.Trim(),
            SmtpPort = smtpPort,
        };
        IsBusy = true;
        Say("Checking " + address + " with its mail server…");
        string? problem;
        try
        {
            problem = await MailboxAdding.AddAsync(Services, account, Password, Test);
        }
        finally
        {
            IsBusy = false;
        }
        if (problem is not null)
        {
            ShowServers = true;
            Say(problem, problem: true);
            return;
        }
        Password = "";
        var kept = Services.Store.ListMailAccounts().First(a => a.Address == address);
        Shell.ShowFolder(kept, Shell.InboxOf(kept));
    }
}

using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>Every mailbox on the phone with its folders (Inbox, Sent and Drafts first, as on the PC).</summary>
public sealed partial class MailboxesViewModel(PhoneShell shell) : PhonePage(shell)
{
    public override string Title => "Mailboxes";

    public IReadOnlyList<MailboxGroup> Mailboxes { get; private set; } = [];

    public override Task ShownAsync()
    {
        Show();
        // Mailboxes added on the PC come over by themselves once the phone is signed in from it.
        if (Services.Account.IsSignedIn && PhoneBusiness.Due(Services.Sync.State.LastSynced, Services.Now))
            BringFromPcAsync().Forget("Bringing mailboxes over from the PC");
        return Task.CompletedTask;
    }

    private async Task BringFromPcAsync()
    {
        var before = Services.Store.ListMailAccounts().Count;
        await Services.SyncBusinessAsync();
        if (Services.Store.ListMailAccounts().Count != before && Shell.Current == this)
            Show();
    }

    private void Show()
    {
        Mailboxes = [.. Services.Store.ListMailAccounts().Select(account => new MailboxGroup(account,
            [.. MailFolders.Sort(Services.Store.ListMailFolders(account.Id)).Select(f => new FolderRow(account, f))]))];
        OnPropertyChanged(nameof(Mailboxes));
        OnPropertyChanged(nameof(HasAllInboxes));
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(UpdateText));
    }

    [RelayCommand]
    private void Open(FolderRow row) => Shell.ShowFolder(row.Account, row.Folder.Path);

    /// <summary>With more than one mailbox, every inbox together comes first.</summary>
    public bool HasAllInboxes => Mailboxes.Count > 1;

    [RelayCommand]
    private void OpenAllInboxes() => Shell.ShowAllInboxes();

    [RelayCommand]
    private void Add() => Shell.Go(new WelcomeViewModel(Shell));

    [RelayCommand]
    private void OpenSettings() => Shell.Go(new SettingsViewModel(Shell));

    /// <summary>A newer Ignis, when the update check found one.</summary>
    public bool HasUpdate => Shell.HasUpdate;

    public string UpdateText => Shell.UpdateText;

    [RelayCommand]
    private void GetUpdate() => Shell.GetUpdateCommand.Execute(null);

    /// <summary>Which Ignis this is, at the bottom, so it's easy to tell whether the newest is on the phone.</summary>
    public string Version => "Ignis " + Services.Phone.VersionName;
}

public sealed record MailboxGroup(MailAccount Account, IReadOnlyList<FolderRow> Folders)
{
    public string Address => Account.Address;
}

public sealed record FolderRow(MailAccount Account, MailFolder Folder)
{
    public string Name => Folder.Name;
    public string Unread => Folder.Unread > 0 ? Folder.Unread.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";

    /// <summary>Folders inside folders are set in a step per level.</summary>
    public Avalonia.Thickness Indent => new(Math.Min(Folder.Path.Count(c => c is '/' or '.'), 4) * 16, 0, 0, 0);
}

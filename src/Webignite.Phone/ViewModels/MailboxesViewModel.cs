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
        Mailboxes = [.. Services.Store.ListMailAccounts().Select(account => new MailboxGroup(account,
            [.. MailFolders.Sort(Services.Store.ListMailFolders(account.Id)).Select(f => new FolderRow(account, f))]))];
        OnPropertyChanged(nameof(Mailboxes));
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void Open(FolderRow row) => Shell.ShowFolder(row.Account, row.Folder.Path);

    [RelayCommand]
    private void Add() => Shell.Go(new WelcomeViewModel(Shell));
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

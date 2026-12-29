using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>Where to move the mail being read, or mails picked in a list: their mailbox's other folders, Drafts left out, as on the PC.</summary>
public sealed partial class MovePickerViewModel(PhoneShell shell, IReadOnlyList<MailAt> mail) : PhonePage(shell)
{
    public override string Title => mail.Count == 1 ? "Move to" : "Move " + mail.Count + " mails to";

    public override string? Subtitle => mail[0].Account.Address;

    public IReadOnlyList<FolderRow> Folders { get; } =
        [.. MailFolders.Sort(FolderNames.MoveTargets(shell.Services.Store.ListMailFolders(mail[0].Account.Id), mail[0].Mail.Folder))
            .Select(f => new FolderRow(mail[0].Account, f))];

    [RelayCommand]
    private Task Pick(FolderRow row)
    {
        // Back to the list straight away, past the open mail too, while the mail server does it.
        while (Shell.Current is not MailListViewModel && Shell.Back())
        {
        }
        return Shell.MoveMail(mail, (mail.Count == 1 ? "Moved to " : mail.Count + " moved to ") + row.Folder.Name,
            (service, account, some) => service.MoveAsync(account, some, row.Folder.Path));
    }
}

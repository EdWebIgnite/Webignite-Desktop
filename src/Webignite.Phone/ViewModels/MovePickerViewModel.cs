using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>Where to move the mail being read: the mailbox's other folders, Drafts left out, as on the PC.</summary>
public sealed partial class MovePickerViewModel(PhoneShell shell, ReaderViewModel reader) : PhonePage(shell)
{
    public override string Title => "Move to";

    public override string? Subtitle => reader.Account.Address;

    public IReadOnlyList<FolderRow> Folders { get; } =
        [.. MailFolders.Sort(FolderNames.MoveTargets(shell.Services.Store.ListMailFolders(reader.Account.Id), reader.Summary.Folder))
            .Select(f => new FolderRow(reader.Account, f))];

    [RelayCommand]
    private Task Pick(FolderRow row) => reader.MoveTo(row.Folder);
}

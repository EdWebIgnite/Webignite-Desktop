using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Core.Phone;

namespace Webignite.Phone.ViewModels;

/// <summary>Something another app shared to Ignis: words or a link with their title, and files, read in full.</summary>
public sealed record SharedToIgnis(string? Subject, string? Text, IReadOnlyList<PickedFile> Files);

/// <summary>Shared to Ignis from another app: a mail with it, or, for words and links, a task or a calendar entry.</summary>
public sealed partial class ShareViewModel(PhoneShell shell, SharedToIgnis shared) : PhonePage(shell)
{
    public override string Title => "Share with Ignis";

    private string Words => (shared.Text ?? "").Trim();

    /// <summary>What it's called: its title, else its first line.</summary>
    public string Name => shared.Subject?.Trim() is { Length: > 0 } subject ? subject
        : Words.Split('\n')[0].Trim() is { Length: > 0 } first ? first.Length > 120 ? first[..120] + "…" : first : FilesText;

    public string FilesText => shared.Files.Count switch
    {
        0 => "",
        1 => shared.Files[0].Name,
        var n => $"{n} files",
    };

    public string Detail => Words.Length > 0 && Words != Name ? Words.Length > 400 ? Words[..400] + "…" : Words : shared.Files.Count > 0 && FilesText != Name ? FilesText : "";

    public bool HasDetail => Detail.Length > 0;

    public bool CanMail => Services.Store.ListMailAccounts().Count > 0;

    public bool CanKeep => Words.Length > 0 && Services.CanChange;

    public bool CanNothing => !CanMail && !CanKeep;

    // What isn't already the name goes in the notes.
    private string Rest => Words == Name ? "" : Words;

    [RelayCommand]
    private void Mail()
    {
        if (MailAccounts.ForEveryday(Services.Store.ListMailAccounts()) is not { } account)
            return;
        Shell.Back();
        Shell.Go(new ComposeViewModel(Shell, account, new OutgoingMail { AccountId = account.Id, Subject = shared.Subject?.Trim() ?? "", Body = Words }, files: shared.Files));
    }

    [RelayCommand]
    private void Task()
    {
        Shell.Back();
        // Its name is the page's or the mail's own, not typed here: no day is read out of it.
        Shell.Go(new TaskEditViewModel(Shell, readsName: false) { Name = Name, Note = Rest });
    }

    [RelayCommand]
    private void Entry()
    {
        Shell.Back();
        Shell.Go(new EntryEditViewModel(Shell, DateOnly.FromDateTime(Services.Now.DateTime)) { Name = Name, Note = Rest });
    }
}

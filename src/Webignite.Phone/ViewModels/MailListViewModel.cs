using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>One folder's mail, newest first: shown from the phone at once, then brought up to date with the server.</summary>
public sealed partial class MailListViewModel(PhoneShell shell, MailAccount account, string path) : PhonePage(shell)
{
    private bool fetchedOnce;

    public MailAccount Account { get; } = account;
    public string Path { get; } = path;

    public override string Title =>
        Services.Store.ListMailFolders(Account.Id).FirstOrDefault(f => f.Path == Path)?.Name ?? (Path == "INBOX" ? "Inbox" : Path);

    public override string? Subtitle => Account.Address;

    public ObservableCollection<MailRow> Mail { get; } = [];

    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    public string EmptyText => IsSearching ? "Nothing found in the mail on this phone." : "Nothing in this folder.";

    public override async Task ShownAsync()
    {
        Reload();
        if (fetchedOnce)
            return;
        fetchedOnce = true;
        await Refresh();
    }

    [RelayCommand]
    public async Task Refresh()
    {
        if (IsBusy)
            return;
        if (await Busy(() => Services.Mail.SyncFolderAsync(Account, Path)))
            Say("");
        Reload();
        // What's in the inbox now has been seen, so the look for new mail doesn't tell about it later.
        PhoneMailCheck.Seen(Services, Account, Path);
    }

    [RelayCommand]
    public async Task Older()
    {
        if (IsBusy)
            return;
        await Busy(() => Services.Mail.SyncFolderAsync(Account, Path, older: true));
        Reload();
    }

    /// <summary>A draft opens to carry on writing it; any other mail opens to read.</summary>
    [RelayCommand]
    private async Task Open(MailRow row)
    {
        var drafts = Services.Store.ListMailFolders(Account.Id).FirstOrDefault(f => f.Role == FolderRole.Drafts)?.Path;
        if (row.Summary.Folder != drafts)
        {
            Shell.Go(new ReaderViewModel(Shell, Account, row.Summary));
            return;
        }
        byte[] mime = [];
        if (await Busy(async () => mime = await Services.Mail.GetMessageAsync(Account, row.Summary.Folder, row.Summary.Uid)))
            Shell.Go(new ComposeViewModel(Shell, Account, MailComposer.FromDraft(mime, Account, row.Summary.Uid), source: mime));
    }

    [RelayCommand]
    private void Write() => Shell.Go(new ComposeViewModel(Shell, Account, new OutgoingMail { AccountId = Account.Id }));

    private int searching;

    /// <summary>Words to look for in this mailbox's mail kept on the phone: sender, subject and the first lines.</summary>
    [ObservableProperty] public partial string Search { get; set; } = "";

    [ObservableProperty] public partial bool IsSearching { get; private set; }

    partial void OnSearchChanged(string value) => Find(value).Forget("Searching mail");

    [RelayCommand]
    private void ClearSearch() => Search = "";

    private async Task Find(string text)
    {
        var mine = ++searching;
        var words = text.Trim();
        IsSearching = words.Length > 0;
        if (!IsSearching)
        {
            Reload();
            return;
        }
        var store = Services.Store;
        var id = Account.Id;
        var found = await Task.Run(() => store.SearchMail([id], words, 100));
        if (mine != searching)
            return;
        Show(found, withFolder: true);
    }

    internal void Reload()
    {
        if (IsSearching)
        {
            Find(Search).Forget("Searching mail");
            return;
        }
        Show(Services.Store.ListMailSummaries(Account.Id, Path, 300), withFolder: false);
    }

    private void Show(IReadOnlyList<MailSummary> mail, bool withFolder)
    {
        var now = Services.Now;
        var zone = Services.Clock.LocalTimeZone;
        var folders = withFolder ? Services.Store.ListMailFolders(Account.Id).ToDictionary(f => f.Path, f => f.Name) : null;
        var rows = mail
            .Select(summary => new MailRow(summary, PhoneDates.ForList(summary.Date, now, zone, CultureInfo.CurrentCulture),
                folders is null ? null : folders.GetValueOrDefault(summary.Folder, summary.Folder)))
            .ToList();
        Mail.Clear();
        foreach (var row in rows)
            Mail.Add(row);
        IsEmpty = Mail.Count == 0 && !IsBusy;
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(Title));
    }
}

/// <summary>A mail in the list: who it's from, the subject, a line of it and when.</summary>
public sealed record MailRow(MailSummary Summary, string When, string? FolderName = null)
{
    /// <summary>In search results, the folder the mail is in.</summary>
    public bool ShowsFolder => FolderName is not null;
    public string From => Summary.From?.Display ?? "(no sender)";
    public string Subject => Summary.Subject.Length > 0 ? Summary.Subject : "(no subject)";
    public string Preview => Summary.Preview;
    public bool Unread => !Summary.Seen;
    public bool HasAttachments => Summary.HasAttachments;
    public bool Flagged => Summary.Flagged;
}

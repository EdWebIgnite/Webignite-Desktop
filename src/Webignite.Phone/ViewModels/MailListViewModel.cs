using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// One folder's mail, newest first: shown from the phone at once, then brought up to date with the server. Or, with
/// more than one mailbox, every inbox together (<see cref="AllInboxes"/>), each mail saying which mailbox it came to.
/// A mail swiped right is archived, swiped left goes to Trash, with Undo on the note.
/// </summary>
public sealed partial class MailListViewModel : PhonePage
{
    private bool fetchedOnce;
    private readonly bool allInboxes;

    public MailListViewModel(PhoneShell shell, MailAccount account, string path) : base(shell)
    {
        Account = account;
        Path = path;
    }

    private MailListViewModel(PhoneShell shell, MailAccount first) : base(shell)
    {
        Account = first;
        Path = "";
        allInboxes = true;
    }

    /// <summary>Every mailbox's inbox in one list, newest first; Write starts from the first mailbox.</summary>
    public static MailListViewModel AllInboxes(PhoneShell shell, MailAccount first) => new(shell, first);

    /// <summary>The mailbox shown; with every inbox together, the first, which Write starts from.</summary>
    public MailAccount Account { get; }

    /// <summary>The folder shown; empty with every inbox together.</summary>
    public string Path { get; }

    public bool IsAllInboxes => allInboxes;

    /// <summary>What the search box says before anything is typed.</summary>
    public string SearchHint => allInboxes ? "Search all inboxes" : "Search this mailbox";

    public override string Title => allInboxes ? "All inboxes"
        : Services.Store.ListMailFolders(Account.Id).FirstOrDefault(f => f.Path == Path)?.Name ?? (Path == "INBOX" ? "Inbox" : Path);

    public override string? Subtitle => allInboxes ? null : Account.Address;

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

    /// <summary>The mailboxes and folders this list shows: one, or every mailbox's inbox.</summary>
    private IReadOnlyList<(MailAccount Account, string Path)> Shown =>
        allInboxes ? [.. Services.Store.ListMailAccounts().Select(a => (a, Shell.InboxOf(a)))] : [(Account, Path)];

    [RelayCommand]
    public async Task Refresh()
    {
        if (IsBusy)
            return;
        // Every mailbox is tried, one that can't be reached doesn't stop the rest; the first problem is said. The list
        // is filled again before it stops being busy, so nothing reads it while it is refilled.
        await Busy(async () =>
        {
            try
            {
                await EachAsync((account, path) => Services.Mail.SyncFolderAsync(account, path));
                Say("");
            }
            finally
            {
                Reload();
                // What's in the inbox now has been seen, so the look for new mail doesn't tell about it later.
                foreach (var (account, path) in Shown)
                    PhoneMailCheck.Seen(Services, account, path);
            }
        });
    }

    [RelayCommand]
    public async Task Older()
    {
        if (IsBusy)
            return;
        await Busy(async () =>
        {
            try
            {
                await EachAsync((account, path) => Services.Mail.SyncFolderAsync(account, path, older: true));
            }
            finally
            {
                Reload();
            }
        });
    }

    private async Task EachAsync(Func<MailAccount, string, Task> work)
    {
        MailException? first = null;
        foreach (var (account, path) in Shown)
        {
            try
            {
                await work(account, path);
            }
            catch (MailException e)
            {
                first ??= e;
            }
        }
        if (first is not null)
            throw first;
    }

    private MailAccount AccountOf(MailRow row) =>
        allInboxes ? Services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == row.Summary.AccountId) ?? Account : Account;

    /// <summary>A draft opens to carry on writing it; any other mail opens to read.</summary>
    [RelayCommand]
    private async Task Open(MailRow row)
    {
        var account = AccountOf(row);
        var drafts = Services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Drafts)?.Path;
        if (row.Summary.Folder != drafts)
        {
            Shell.Go(new ReaderViewModel(Shell, account, row.Summary));
            return;
        }
        byte[] mime = [];
        if (await Busy(async () => mime = await Services.Mail.GetMessageAsync(account, row.Summary.Folder, row.Summary.Uid)))
            Shell.Go(new ComposeViewModel(Shell, account, MailComposer.FromDraft(mime, account, row.Summary.Uid), source: mime));
    }

    [RelayCommand]
    private void Write() => Shell.Go(new ComposeViewModel(Shell, Account, new OutgoingMail { AccountId = Account.Id }));

    /// <summary>Swiped right: archived, with Undo.</summary>
    [RelayCommand]
    private Task ArchiveRow(MailRow row)
    {
        var account = AccountOf(row);
        return MoveRow(row, account, "Archived", () => Services.Mail.ArchiveAsync(account, [row.Summary]));
    }

    /// <summary>Swiped left: to Trash, with Undo. Mail already in Trash is deleted for good only from the open mail, after a yes.</summary>
    [RelayCommand]
    private Task TrashRow(MailRow row)
    {
        var account = AccountOf(row);
        if (Services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == row.Summary.Folder)?.Role == FolderRole.Trash)
        {
            Shell.Tell("It's in Trash already. Open it to delete it for good.");
            return Task.CompletedTask;
        }
        return MoveRow(row, account, "Moved to Trash", () => Services.Mail.DeleteAsync(account, [row.Summary]));
    }

    // Off the list at once, so the swipe feels done; back again if the server says no.
    private async Task MoveRow(MailRow row, MailAccount account, string said, Func<Task<IReadOnlyList<MailMoved>>> move)
    {
        Mail.Remove(row);
        IReadOnlyList<MailMoved> moved = [];
        if (!await Busy(async () => moved = await move()))
        {
            Reload();
            return;
        }
        Reload();
        Shell.Tell(said, actionText: moved.Count > 0 ? "Undo" : null,
            action: moved.Count > 0 ? () => Shell.PutBackAsync(account, moved) : null, lasts: TimeSpan.FromSeconds(8));
    }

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
        var ids = Shown.Select(s => s.Account.Id).ToList();
        var found = await Task.Run(() => store.SearchMail(ids, words, 100));
        if (mine != searching)
            return;
        Show(found, searchResults: true);
    }

    internal void Reload()
    {
        if (IsSearching)
        {
            Find(Search).Forget("Searching mail");
            return;
        }
        var mail = allInboxes
            ? [.. Shown.SelectMany(s => Services.Store.ListMailSummaries(s.Account.Id, s.Path, 300)).OrderByDescending(m => m.Date).Take(300)]
            : Services.Store.ListMailSummaries(Account.Id, Path, 300);
        Show(mail, searchResults: false);
    }

    // Search results say the folder each mail is in; every inbox together says the mailbox.
    private void Show(IReadOnlyList<MailSummary> mail, bool searchResults)
    {
        var now = Services.Now;
        var zone = Services.Clock.LocalTimeZone;
        var accounts = Services.Store.ListMailAccounts().ToDictionary(a => a.Id);
        var folders = searchResults
            ? Shown.SelectMany(s => Services.Store.ListMailFolders(s.Account.Id)).ToLookup(f => (f.AccountId, f.Path), f => f.Name)
            : null;
        string? Where(MailSummary m)
        {
            var folder = folders?[(m.AccountId, m.Folder)].FirstOrDefault() ?? (folders is null ? null : m.Folder);
            var mailbox = allInboxes ? accounts.GetValueOrDefault(m.AccountId)?.Address : null;
            return (folder, mailbox) switch
            {
                (null, null) => null,
                (null, _) => mailbox,
                (_, null) => folder,
                _ => mailbox + " · " + folder,
            };
        }
        var rows = mail
            .Select(summary => new MailRow(summary, PhoneDates.ForList(summary.Date, now, zone, CultureInfo.CurrentCulture), Where(summary)))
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
    /// <summary>In search results the folder the mail is in; with every inbox together, the mailbox it came to.</summary>
    public bool ShowsFolder => FolderName is not null;
    public string From => Summary.From?.Display ?? "(no sender)";
    public string Subject => Summary.Subject.Length > 0 ? Summary.Subject : "(no subject)";
    public string Preview => Summary.Preview;
    public bool Unread => !Summary.Seen;
    public bool HasAttachments => Summary.HasAttachments;
    public bool Flagged => Summary.Flagged;
}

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

    public override string Title => title ??= allInboxes ? "All inboxes"
        : Services.Store.ListMailFolders(Account.Id).FirstOrDefault(f => f.Path == Path)?.Name ?? (Path == "INBOX" ? "Inbox" : Path);

    private string? title;

    public override string? Subtitle => allInboxes ? null : Account.Address;

    public Rows<MailRow> Mail { get; } = new(row => row.Key, (row, newer) => row.Take(newer));

    [ObservableProperty] public partial bool IsEmpty { get; private set; }

    public string EmptyText => IsSearching ? "Nothing found in the mail on this phone." : "Nothing in this folder.";

    /// <summary>Mails shown before scrolling down brings the next ones.</summary>
    private const int Page = 300;

    /// <summary>Enough for the first screens, read and shown before the rest so the app opens on mail.</summary>
    private const int FirstScreens = 40;

    private int showing = Page;

    /// <summary>What the folder shows, kept while searching so clearing the search puts it straight back.</summary>
    private List<MailRow> folderRows = [];

    /// <summary>How long mail counts as fresh when the app comes back in sight; after that it is looked for again.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);

    private DateTimeOffset? fetchedAt;

    public override async Task ShownAsync()
    {
        // Its mailbox was taken off the phone meanwhile, here or on the PC: nothing is left to list, or to write from.
        var mailboxes = Services.Store.ListMailAccounts();
        if (mailboxes.All(a => a.Id != Account.Id) || (allInboxes && mailboxes.Count < 2))
        {
            Shell.Home();
            return;
        }
        if (fetchedOnce)
        {
            await Reload();
            return;
        }
        fetchedOnce = true;
        await Busy(async () =>
        {
            await PrepareAsync();
            await FetchAsync();
        });
    }

    /// <summary>Puts the mail on the phone on the list, the newest first few at once and the rest right after.</summary>
    public override async Task PrepareAsync()
    {
        if (folderRows.Count == 0)
            await Reload(FirstScreens);
        await Reload();
    }

    public override async Task CameBackAsync()
    {
        if (fetchedOnce && (fetchedAt is not { } at || Services.Now - at >= Fresh))
            await Refresh();
    }

    /// <summary>The mailboxes and folders this list shows: one, or every mailbox's inbox.</summary>
    private IReadOnlyList<(MailAccount Account, string Path)> Shown =>
        allInboxes ? [.. Services.Store.ListMailAccounts().Select(a => (a, Shell.InboxOf(a)))] : [(Account, Path)];

    [RelayCommand]
    public async Task Refresh()
    {
        if (!IsBusy)
            await Busy(FetchAsync);
    }

    // Every mailbox is tried, one that can't be reached doesn't stop the rest; the first problem is said. The list is
    // filled again before it stops being busy.
    private async Task FetchAsync()
    {
        fetchedAt = Services.Now;
        try
        {
            await EachAsync((mail, account, path) => mail.SyncFolderAsync(account, path));
            Say("");
            FetchAheadAsync().Forget("Fetching the newest mail ahead");
        }
        finally
        {
            await Reload();
            // What's in the inbox now has been seen, so the look for new mail doesn't tell about it later.
            await Task.Run(() =>
            {
                foreach (var (account, path) in Shown)
                    PhoneMailCheck.Seen(Services, account, path);
            });
        }
    }

    // The newest mail of the inbox, fetched whole so a tap opens it at once.
    private async Task FetchAheadAsync()
    {
        var shown = await Task.Run(() => Shown);
        if (!shown.All(s => s.Path == Shell.InboxOf(s.Account)))
            return;
        var accounts = shown.ToDictionary(s => s.Account.Id, s => s.Account);
        await Services.FetchAheadAsync([.. folderRows.Take(PhoneServices.AheadCount * 2)
            .Where(r => accounts.ContainsKey(r.Summary.AccountId)).Select(r => (accounts[r.Summary.AccountId], r.Summary))]);
    }

    /// <summary>Set once the server had nothing older, so scrolling to the end doesn't ask again and again.</summary>
    private bool noOlder;

    /// <summary>Scrolled near the end: the next mails, from the phone when it has them, otherwise from the server.</summary>
    public async Task MoreAsync()
    {
        if (IsBusy || IsSearching || noOlder)
            return;
        if (folderRows.Count >= showing)
        {
            showing += Page;
            await Busy(() => Reload());
            return;
        }
        var before = folderRows.Count;
        // No signal: the button under the list tries again, rather than every scroll.
        noOlder = !await Busy(OlderAsync) || folderRows.Count == before;
    }

    [RelayCommand]
    public async Task Older()
    {
        noOlder = false;
        await MoreAsync();
    }

    private async Task OlderAsync()
    {
        try
        {
            await EachAsync((mail, account, path) => mail.SyncFolderAsync(account, path, older: true));
        }
        finally
        {
            showing += Page;
            await Reload();
        }
    }

    // Each mailbox has its own line to its server, so they are asked at the same time.
    private async Task EachAsync(Func<MailService, MailAccount, string, Task> work)
    {
        var shown = await Task.Run(() => Shown);
        var asked = shown.Select(s => Services.MailAsync(mail => work(mail, s.Account, s.Path))).ToList();
        MailException? first = null;
        foreach (var one in asked)
        {
            try
            {
                await one;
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
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Open(MailRow row)
    {
        var account = AccountOf(row);
        var drafts = Services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Drafts)?.Path;
        if (row.Summary.Folder != drafts)
        {
            Shell.Go(new ReaderViewModel(Shell, account, row.Summary));
            return;
        }
        if (openingDraft)
            return;
        openingDraft = true;
        try
        {
            (OutgoingMail Mail, byte[] Source)? draft = null;
            if (await Busy(async () => draft = await Task.Run(async () =>
                {
                    var mime = await Services.ReadMailAsync(account, row.Summary.Folder, row.Summary.Uid);
                    return (MailComposer.FromDraft(mime, account, row.Summary.Uid), mime);
                }))
                && draft is { } opened)
                Shell.Go(new ComposeViewModel(Shell, account, opened.Mail, source: opened.Source));
        }
        finally
        {
            openingDraft = false;
        }
    }

    private bool openingDraft;

    [RelayCommand]
    private void Write() => Shell.Go(new ComposeViewModel(Shell, Account, new OutgoingMail { AccountId = Account.Id }));

    /// <summary>Swiped right: archived, with Undo.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ArchiveRow(MailRow row) => Shell.ArchiveMail(AccountOf(row), row.Summary);

    /// <summary>Swiped left: to Trash, with Undo. Mail already in Trash is deleted for good only from the open mail, after a yes.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task TrashRow(MailRow row)
    {
        var account = AccountOf(row);
        if (Services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Path == row.Summary.Folder)?.Role == FolderRole.Trash)
        {
            Shell.Tell("It's in Trash already. Open it to delete it for good.");
            return Task.CompletedTask;
        }
        return Shell.TrashMail(account, row.Summary);
    }

    /// <summary>Something was done to mail: a mail leaving goes off the list this very moment, and the rest is read again.</summary>
    internal Task MailChanged()
    {
        for (var i = Mail.Count - 1; i >= 0; i--)
        {
            var row = Mail[i];
            if (Services.Pending.Now(row.Summary) is not { } now)
                Mail.RemoveAt(i);
            else if (!ReferenceEquals(now, row.Summary))
                row.Take(new MailRow(now, row.When, row.FolderName));
        }
        return Reload();
    }

    private int searching;

    /// <summary>Words to look for in this mailbox's mail kept on the phone: sender, subject and the first lines.</summary>
    [ObservableProperty] public partial string Search { get; set; } = "";

    [ObservableProperty] public partial bool IsSearching { get; private set; }

    partial void OnSearchChanged(string value) => Find(value).Forget("Searching mail");

    [RelayCommand]
    private void ClearSearch() => Search = "";

    // Waits for a pause in the typing, so each letter doesn't start its own search.
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(120);

    private async Task Find(string text, bool typed = true)
    {
        var mine = ++searching;
        var words = text.Trim();
        IsSearching = words.Length > 0;
        if (!IsSearching)
        {
            Show(folderRows);
            await Reload();
            return;
        }
        if (typed)
            await Task.Delay(TypingPause);
        if (mine != searching)
            return;
        var found = await Task.Run(() => RowsOf(Services.Store.SearchMail([.. Shown.Select(s => s.Account.Id)], words, 100), searchResults: true));
        if (mine == searching)
            Show(found);
    }

    private int reading;

    /// <summary>Reads the list from the phone again, away from the screen, and brings the rows up to date in place.</summary>
    internal async Task Reload(int? first = null)
    {
        if (IsSearching)
        {
            await Find(Search, typed: false);
            return;
        }
        var mine = ++reading;
        var most = first ?? showing;
        var rows = await Task.Run(() =>
        {
            var shown = Shown;
            var mail = shown.SelectMany(s => Services.Store.ListMailSummaries(s.Account.Id, s.Path, most));
            return RowsOf(shown.Count > 1 ? mail.OrderByDescending(m => m.Date).Take(most) : mail, searchResults: false);
        });
        // A newer reading is on its way, or a search began meanwhile.
        if (mine != reading)
            return;
        folderRows = rows;
        if (!IsSearching)
            Show(rows);
    }

    // Search results say the folder each mail is in; every inbox together says the mailbox. Mail that is leaving is
    // left out, and marks the server hasn't answered to yet are shown (MailPending).
    private List<MailRow> RowsOf(IEnumerable<MailSummary> mail, bool searchResults)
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
        return [.. mail.Select(Services.Pending.Now).OfType<MailSummary>()
            .Select(m => new MailRow(m, PhoneDates.ForList(m.Date, now, zone, CultureInfo.CurrentCulture), Where(m)))];
    }

    private void Show(IReadOnlyList<MailRow> rows)
    {
        Mail.Show(rows);
        SayIfEmpty();
        OnPropertyChanged(nameof(EmptyText));
    }

    private void SayIfEmpty() => IsEmpty = Mail.Count == 0 && !IsBusy;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsBusy))
            SayIfEmpty();
    }
}

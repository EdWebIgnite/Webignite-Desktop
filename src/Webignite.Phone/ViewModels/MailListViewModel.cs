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

    public string EmptyText => IsSearching ? askedServer ? "Nothing found on this phone or the mail server." : "Nothing found in the mail on this phone."
        : Filter == MailFilter.All ? "Nothing in this folder." : MailFilters.Empty(Filter);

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
        // Settings may have changed them meanwhile.
        OnPropertyChanged(nameof(SwipeRightDoes));
        OnPropertyChanged(nameof(SwipeLeftDoes));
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
        if (!fetchedOnce)
            return;
        if (fetchedAt is not { } at || Services.Now - at >= Fresh)
            await Refresh();
        else
            // Only a moment away: whatever landed meanwhile comes without a busy mark.
            await Task.WhenAll(Shown.Select(s => Shell.BringAsync(s.Account.Id)));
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
            await SeenAsync();
            // A mailbox added meanwhile is watched from now on too.
            Shell.WatchForMail();
        }
    }

    // What's in the inbox now has been seen, so the look for new mail doesn't tell about it later.
    private Task SeenAsync() => Task.Run(() =>
    {
        foreach (var (account, path) in Shown)
            PhoneMailCheck.Seen(Services, account, path);
    });

    /// <summary>New mail landed while Ignis was open: seen if this list is on the screen, and fetched whole ahead of a tap.</summary>
    internal async Task Landed(bool onScreen)
    {
        fetchedAt = Services.Now;
        if (onScreen)
            await SeenAsync();
        await FetchAheadAsync();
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
        // In another order the whole folder is in the list already, and older mail would land anywhere in it: that is
        // asked for with the button under the list, not by scrolling.
        if (IsBusy || IsSearching || noOlder || Order != MailOrder.Newest)
            return;
        // By the mails read, not the rows: a conversation is one row for several mails, and a filter leaves most out.
        if (mailsRead >= mostRead)
        {
            showing = mostRead + Page;
            await Busy(() => Reload());
            return;
        }

        var before = mailsRead;
        // No signal: the button under the list tries again, rather than every scroll.
        noOlder = !await Busy(OlderAsync) || mailsRead == before;
    }

    [RelayCommand]
    public async Task Older()
    {
        noOlder = false;
        if (Order == MailOrder.Newest)
            await MoreAsync();
        else if (!IsBusy && !IsSearching)
            await Busy(OlderAsync);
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

    // The mailbox a row's mail is in. Null once that mailbox is off the phone with its rows still on the list (taken off
    // on the PC a moment ago): never another mailbox in its place, where the same folder and number are another mail.
    private MailAccount? AccountOf(MailRow row) =>
        allInboxes ? Services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == row.Summary.AccountId) : Account;

    // A row of a mailbox that is no longer on the phone was tapped or swiped: said, and the list is put right.
    private void MailboxGone()
    {
        Shell.Tell("That mailbox is no longer on this phone, so nothing was done.", problem: true);
        ShownAsync().Forget("Taking a mailbox's mail off the list");
    }

    /// <summary>A draft opens to carry on writing it; any other mail opens to read.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Open(MailRow row)
    {
        if (IsPicking)
        {
            Pick(row);
            return;
        }
        if (AccountOf(row) is not { } account)
        {
            MailboxGone();
            return;
        }
        var drafts = Services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Drafts)?.Path;
        if (row.Summary.Folder != drafts)
        {
            Shell.Go(new ReaderViewModel(Shell, account, row.Summary, [.. row.Conversation]));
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
            {
                // Written on again, it no longer goes by itself at the time it was set for.
                if (PhoneLater.DontSend(Services, account.Id, row.Summary.Uid))
                    Shell.Tell("It was set to go later. Set the time again when you send it.");
                Shell.Go(ComposeViewModel.FromDrafts(Shell, account, opened.Mail, opened.Source));
            }
        }
        finally
        {
            openingDraft = false;
        }
    }

    private bool openingDraft;

    [RelayCommand]
    private void Write()
    {
        // From All inboxes, the everyday mailbox, not the one kept for invoices that happens to be first.
        var from = IsAllInboxes ? MailAccounts.ForEveryday(Services.Store.ListMailAccounts()) ?? Account : Account;
        Shell.Go(new ComposeViewModel(Shell, from, new OutgoingMail { AccountId = from.Id }));
    }

    /// <summary>What a swipe each way does, picked in Settings.</summary>
    public SwipeDoes SwipeRightDoes => PhoneSwipes.Right(Services);
    public SwipeDoes SwipeLeftDoes => PhoneSwipes.Left(Services);

    /// <summary>Swiped right: archived, unless Settings says something else.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SwipedRight(MailRow row) => Do(SwipeRightDoes, row);

    /// <summary>Swiped left: to Trash, unless Settings says something else.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SwipedLeft(MailRow row) => Do(SwipeLeftDoes, row);

    private Task Do(SwipeDoes what, MailRow row)
    {
        var mail = AllOf(row);
        if (mail.Count == 0)
        {
            MailboxGone();
            return Task.CompletedTask;
        }
        return what switch
        {
            SwipeDoes.Archive => Shell.ArchiveMail(mail),
            SwipeDoes.Trash => Shell.TrashMail(mail),
            SwipeDoes.Read => Shell.MarkMail(mail, MailMark.Read, row.Unread),
            SwipeDoes.Flag => Shell.MarkMail(row.Flagged ? mail : [mail[^1]], MailMark.Important, !row.Flagged),
            _ => Task.CompletedTask,
        };
    }

    // A conversation's row stands for every mail of it in this folder; nothing once its mailbox is off the phone.
    private List<MailAt> AllOf(MailRow row) =>
        AccountOf(row) is { } account ? [.. row.Conversation.Select(m => new MailAt(account, m))] : [];

    /// <summary>Something was done to mail: a mail leaving goes off the list this very moment, and the rest is read again.</summary>
    internal Task MailChanged()
    {
        // Mail found on the server isn't kept on the phone, so what's done to it is remembered here.
        serverFound = [.. serverFound.Select(Services.Pending.Now).OfType<MailSummary>()];
        for (var i = Mail.Count - 1; i >= 0; i--)
        {
            var row = Mail[i];
            if (Services.Pending.Now(row.Summary) is not { } now)
                Mail.RemoveAt(i);
            else
            {
                List<MailSummary> all = [.. row.Conversation.Select(Services.Pending.Now).OfType<MailSummary>()];
                if (!all.SequenceEqual(row.Conversation))
                    row.Take(new MailRow(now, row.When, row.FolderName, all, row.IsOutgoing));
            }
        }
        SayPicked();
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
        if (typed)
        {
            StopPicking();
            (serverFound, askedServer) = ([], false);
            OnPropertyChanged(nameof(CanAskServer));
        }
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
        var order = Order = PhoneMailOrder.Get(Services);
        var more = serverFound;
        // The search for what was typed before stops: each one looks through all the mail on the phone.
        stopFinding?.Invoke();
        using var source = new CancellationTokenSource();
        var (cancel, stop) = (source.Token, (Action)source.Cancel);
        stopFinding = stop;
        var found = await Task.Run(() =>
        {
            IReadOnlyList<MailSummary> here;
            try
            {
                here = Services.Store.SearchMail([.. Shown.Select(s => s.Account.Id)], words, 100, cancel: cancel);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            // Opened since, a mail found on the server may be on the phone as well by now.
            return RowsOf(more.Count == 0 ? here : here.Concat(more).DistinctBy(MailKey.Of).OrderByDescending(m => m.Date), searchResults: true, order);
        });
        if (stopFinding == stop)
            stopFinding = null;
        if (mine == searching && found is not null)
            Show(found);
    }

    private Action? stopFinding;

    private int reading;

    /// <summary>Reads the list from the phone again, away from the screen, and brings the rows up to date in place.</summary>
    internal Task Reload(int? first = null) => newest = ReadAgain(first);

    private Task newest = Task.CompletedTask;

    // How many mails the list was last read from, and the most that were asked for: as many means the phone has more.
    private int mailsRead, mostRead;

    private async Task ReadAgain(int? first)
    {
        if (IsSearching)
        {
            await Find(Search, typed: false);
            return;
        }
        var mine = ++reading;
        // Picked on any mail list, it holds for this one too.
        var order = Order = PhoneMailOrder.Get(Services);
        // Unread or flagged mail may be far down, and so is the oldest, so with a filter on or in another order the whole
        // folder is looked through.
        var most = Filter == MailFilter.All && order == MailOrder.Newest ? first ?? showing : Math.Max(showing, 5000);
        var (rows, read) = await Task.Run(() =>
        {
            var shown = Shown;
            List<MailSummary> mail = [.. shown.SelectMany(s => Services.Store.ListMailSummaries(s.Account.Id, s.Path, most))];
            if (shown.Count > 1)
                mail = [.. mail.OrderByDescending(m => m.Date).Take(most)];
            return (RowsOf(mail, searchResults: false, order), mail.Count);
        });
        if (mine != reading)
        {
            // A newer reading is on its way and shows what is there now: whoever waits for this one waits for that, or
            // they would go on with the list as it was before.
            await newest;
            return;
        }
        // A search may have begun meanwhile.
        (folderRows, mailsRead, mostRead) = (rows, read, most);
        if (!IsSearching)
            Show(rows);
    }

    // Search results say the folder each mail is in; every inbox together says the mailbox. Mail that is leaving is
    // left out, and marks the server hasn't answered to yet are shown (MailPending).
    private List<MailRow> RowsOf(IEnumerable<MailSummary> mail, bool searchResults, MailOrder order)
    {
        var now = Services.Now;
        var zone = Services.Clock.LocalTimeZone;
        var accounts = Services.Store.ListMailAccounts().ToDictionary(a => a.Id);
        var known = Shown.SelectMany(s => Services.Store.ListMailFolders(s.Account.Id)).ToList();
        var folders = searchResults ? known.ToLookup(f => (f.AccountId, f.Path), f => f.Name) : null;
        // In Sent and Drafts a row names who the mail goes to: it is from the person themselves on every one.
        var outgoing = known.Where(f => MailFolders.IsOutgoing(f.Role)).Select(f => (f.AccountId, f.Path)).ToHashSet();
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
        var sends = PhoneLater.Sends(Services);
        string? Later(MailSummary m) => sends.Count > 0 && SendLater.For(sends, m.AccountId, m.Uid) is { } send
            && Shell.DraftsOf(m.AccountId) == m.Folder ? "Goes " + SendLater.When(send.SendAt.ToOffset(now.Offset), now) : null;
        var woken = PhoneLater.Snoozes(Services).Woken;
        DateTimeOffset Arrived(MailSummary m) => woken.Count == 0 ? m.Date : Snooze.Arrived(m, woken, now);
        var shown = mail.Select(Services.Pending.Now).OfType<MailSummary>();
        var threads = !searchResults && PhoneConversations.On(Services)
            ? MailThreads.Group(shown, Arrived, accounts.Values.Select(a => a.Address))
            : MailThreads.Single(shown, Arrived);
        var kept = threads.Where(t => t.Messages.Any(m => MailFilters.Keep(m, Filter)));
        // Newest first is how they come; any other order is made here.
        return [.. (order == MailOrder.Newest ? kept : MailOrders.Sort(kept, order, Arrived))
            .Select(t => new MailRow(t.Latest, PhoneDates.ForList(Arrived(t.Latest), now, zone, CultureInfo.CurrentCulture), Later(t.Latest) ?? Where(t.Latest), t.Messages,
                outgoing.Contains((t.Latest.AccountId, t.Latest.Folder))))];
    }

    private void Show(IReadOnlyList<MailRow> rows)
    {
        Mail.Show(rows);
        SayPicked();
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

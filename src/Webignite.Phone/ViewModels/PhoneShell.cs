using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// The phone app's frame: a stack of screens with a back step, and the lock. With a fingerprint, face or screen lock
/// on the phone, Ignis opens locked and locks again after <see cref="PhoneLock.Away"/> out of sight.
/// </summary>
public sealed partial class PhoneShell : ObservableObject, IAsyncDisposable
{
    private readonly List<PhonePage> stack = [];
    private DateTimeOffset? wentAway;

    public PhoneShell(PhoneServices services)
    {
        Services = services;
    }

    public PhoneServices Services { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack), nameof(ShowsMailboxes), nameof(ShowsTabs), nameof(OnMail), nameof(OnOpenMail), nameof(OnMyDay), nameof(OnCalendar), nameof(OnClients), nameof(OnBilling))]
    public partial PhonePage? Current { get; private set; }

    public bool CanGoBack => stack.Count > 1;

    /// <summary>The mailboxes button, on a folder's list at the bottom of the stack.</summary>
    public bool ShowsMailboxes => stack.Count == 1 && Current is MailListViewModel;

    /// <summary>
    /// Mail, My day, Calendar, Clients and Billing along the bottom, on the first screen of each, once the phone is signed in to the
    /// workspace; before that there's only mail, so no tabs.
    /// </summary>
    public bool ShowsTabs => stack.Count == 1 && Services.Account.IsSignedIn;

    public bool OnMyDay => Current is MyDayViewModel;
    public bool OnCalendar => Current is CalendarViewModel;
    public bool OnClients => Current is ClientsViewModel;
    public bool OnBilling => Current is BillingViewModel;
    public bool OnMail => !OnMyDay && !OnCalendar && !OnClients && !OnBilling;
    public bool OnOpenMail => Current is ReaderViewModel;

    // The first screen of each tab, kept once opened, so going back to one shows it at once and where it was left.
    private readonly Dictionary<Type, PhonePage> tabs = [];

    /// <summary>A screen was let go for good: whatever shows it can be let go of too.</summary>
    public event Action<PhonePage>? Gone;

    [RelayCommand]
    private void ShowMail()
    {
        if (OnMail && stack.Count == 1)
            return;
        // Mail as it was left, unless its mailbox has been changed or taken off the phone meanwhile.
        if (tabs.TryGetValue(typeof(MailListViewModel), out var page) && page is MailListViewModel list && StillThere(list))
            ResetTo(list);
        else
            Home();
    }

    private bool StillThere(MailListViewModel list)
    {
        var accounts = Services.Store.ListMailAccounts();
        return list.IsAllInboxes ? accounts.Count > 1 && Same(accounts[0], list.Account) : accounts.Any(a => Same(a, list.Account));
    }

    private static bool Same(MailAccount a, MailAccount b) =>
        a.Id == b.Id && a.Address == b.Address && a.DisplayName == b.DisplayName && a.Signature == b.Signature && MailAccounts.SameSignIn(a, b);

    private void ShowTab<T>(Func<T> make) where T : PhonePage
    {
        if (Current is T && stack.Count == 1)
            return;
        ResetTo(tabs.TryGetValue(typeof(T), out var kept) ? kept : make());
    }

    [RelayCommand]
    private void ShowMyDay() => ShowTab(() => new MyDayViewModel(this));

    [RelayCommand]
    private void ShowCalendar() => ShowTab(() => new CalendarViewModel(this));

    [RelayCommand]
    private void ShowClients() => ShowTab(() => new ClientsViewModel(this));

    [RelayCommand]
    private void ShowBilling() => ShowTab(() => new BillingViewModel(this));

    /// <summary>Android asks for memory back: the tabs not on the screen are let go, and made again when next opened.</summary>
    public void LetGoOfUnused()
    {
        foreach (var page in tabs.Values.Where(p => !stack.Contains(p)).ToList())
            LetGo(page);
        Services.Store.LetGoOfUnused(TimeSpan.Zero);
    }

    private void LetGo(PhonePage page)
    {
        if (tabs.TryGetValue(page.GetType(), out var kept) && kept == page)
            tabs.Remove(page.GetType());
        page.Closed();
        Gone?.Invoke(page);
    }

    /// <summary>Signed in or out: the tabs come or go, and signed out, the business screens go back to mail.</summary>
    public void SignInChanged()
    {
        if (!Services.Account.IsSignedIn)
        {
            foreach (var page in stack.Concat(tabs.Values).Where(IsBusiness).Distinct().ToList())
            {
                stack.Remove(page);
                LetGo(page);
            }
            if (stack.Count == 0)
            {
                Home();
                return;
            }
            // Mail goes underneath whatever is left open (Settings), so Back leads to it.
            if (stack[0] is not (MailListViewModel or WelcomeViewModel))
            {
                var home = HomePage();
                stack.Insert(0, home);
                if (home is MailListViewModel)
                    tabs[typeof(MailListViewModel)] = home;
            }
        }
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(ShowsTabs));
        OnPropertyChanged(nameof(ShowsMailboxes));
    }

    private static bool IsBusiness(PhonePage page) => page is BusinessPage or ClientViewModel or DocumentViewModel or TaskViewModel or EventViewModel;

    /// <summary>
    /// Opens a link. A mail link starts a mail here, from the first mailbox on the phone; anything else goes to the
    /// phone's own app for it, and a phone with none for it says so.
    /// </summary>
    public void OpenLink(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (Services.Store.ListMailAccounts().FirstOrDefault() is { } first && MailLink.Start(link, first.Id) is { } mail)
        {
            var from = Current is ReaderViewModel reading ? reading.Account : first;
            Go(new ComposeViewModel(this, from, mail with { AccountId = from.Id }));
            return;
        }
        if (!Services.Phone.OpenLink(link))
            Tell("Nothing on this phone can open that link.", problem: true);
    }

    /// <summary>Rings a number with the phone's own dialler, which asks before it calls.</summary>
    public void Call(string? number)
    {
        var digits = new string((number ?? "").Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (digits.Length > 0)
            OpenLink(new Uri("tel:" + digits));
    }

    /// <summary>A new mail to someone, from the first mailbox on the phone; with no mailbox here, the phone's own mail app.</summary>
    public void WriteTo(string? name, string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return;
        var to = new Webignite.Core.Mail.MailPerson(string.IsNullOrWhiteSpace(name) ? null : name.Trim(), address.Trim());
        if (Services.Store.ListMailAccounts().FirstOrDefault() is { } account)
            Go(new ComposeViewModel(this, account, new OutgoingMail { AccountId = account.Id, To = [to] }));
        else if (Uri.TryCreate("mailto:" + to.Address, UriKind.Absolute, out var link))
            OpenLink(link);
    }

    /// <summary>The lock over the screen; the screen under it stays as it was, so unlocking goes back to it.</summary>
    [ObservableProperty] public partial LockViewModel? Lock { get; private set; }

    public bool IsLocked => Lock is not null;

    /// <summary>Opens on the person's mail, locked first when the phone has a lock of its own, and looks for a newer Ignis.</summary>
    public void Start()
    {
        if (Services.Phone.CanLock)
            LockNow();
        Services.UseCurrency();
        Home();
        SayIfUnsent();
        // One found before Ignis was closed is still offered, in Mailboxes and Settings, without waiting for the next look.
        if (Services.Store.GetSetting<PhoneRelease>(UpdateFoundName) is { } found && found.Version > Services.Phone.Version)
            Update = found;
        CheckForUpdateAsync().Forget("Looking for a newer Ignis");
    }

    private const string UpdateCheckedName = "phone-update-checked";
    private const string UpdateFoundName = "phone-update-found";

    /// <summary>A newer Ignis on GitHub, once the update check found one; Mailboxes offers it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(UpdateText))]
    public partial PhoneRelease? Update { get; private set; }

    public bool HasUpdate => Update is not null;

    public string UpdateText => Update is { } update ? "A newer Ignis is ready: " + update.Name + "." : "";

    /// <summary>
    /// Looks on GitHub for a newer Ignis, at most every <see cref="PhoneUpdates.CheckEvery"/> unless asked from Settings
    /// (<paramref name="now"/>), and says so with Get it, which downloads it in the phone's browser; Android then asks
    /// to install it over this one. False when GitHub couldn't be reached.
    /// </summary>
    public async Task<bool> CheckForUpdateAsync(bool now = false, CancellationToken cancel = default)
    {
        var last = Services.Store.GetSetting<DateTimeOffset?>(UpdateCheckedName);
        if (!now && !PhoneUpdates.Due(last, Services.Now))
            return true;
        string releases;
        try
        {
            releases = await Services.FetchReleases(cancel);
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (TaskCanceledException) when (!cancel.IsCancellationRequested)
        {
            // Timed out: no signal, try again next time.
            return false;
        }
        Services.Store.SetSetting(UpdateCheckedName, Services.Now);
        if (PhoneUpdates.Newest(releases, Services.Phone.Version) is not { } newer)
            return true;
        Update = newer;
        Services.Store.SetSetting(UpdateFoundName, newer);
        Tell(UpdateText, actionText: "Get it", action: GetUpdate, lasts: TimeSpan.FromSeconds(10));
        return true;
    }

    [RelayCommand]
    private Task GetUpdate()
    {
        if (Update is { } update)
            OpenLink(update.Download);
        return Task.CompletedTask;
    }

    public void LockNow()
    {
        Lock = new LockViewModel(this);
        OnPropertyChanged(nameof(IsLocked));
    }

    internal void Unlocked()
    {
        Lock = null;
        OnPropertyChanged(nameof(IsLocked));
        if (Current is { } page)
            ShowAgain(page).Forget("Opening " + page.Title);
    }

    private async Task ShowAgain(PhonePage page)
    {
        await page.ShownAsync();
        if (!cameBackLocked || Current != page)
            return;
        cameBackLocked = false;
        await page.CameBackAsync();
    }

    /// <summary>The inbox, every inbox together with more than one mailbox, or the welcome screen when there's no mailbox yet.</summary>
    public void Home() => ResetTo(HomePage());

    private PhonePage HomePage()
    {
        var accounts = Services.Store.ListMailAccounts();
        // The inbox already open is kept, with its place in the list.
        if (tabs.TryGetValue(typeof(MailListViewModel), out var page) && page is MailListViewModel list && IsHome(list, accounts))
            return list;
        return accounts.Count switch
        {
            0 => new WelcomeViewModel(this),
            1 => new MailListViewModel(this, accounts[0], InboxOf(accounts[0])),
            _ => MailListViewModel.AllInboxes(this, accounts[0]),
        };
    }

    private bool IsHome(MailListViewModel list, IReadOnlyList<MailAccount> accounts) =>
        StillThere(list) && list.IsAllInboxes == accounts.Count > 1 && (list.IsAllInboxes || list.Path == InboxOf(list.Account));

    public void ShowAllInboxes()
    {
        if (tabs.TryGetValue(typeof(MailListViewModel), out var page) && page is MailListViewModel { IsAllInboxes: true } list && StillThere(list))
            ResetTo(list);
        else if (Services.Store.ListMailAccounts().FirstOrDefault() is { } first)
            ResetTo(MailListViewModel.AllInboxes(this, first));
    }

    /// <summary>Archives a mail: off the screen at once, with Undo while the server does it.</summary>
    internal Task ArchiveMail(MailAccount account, MailSummary mail)
    {
        if (FolderNames.Archive(Services.Store.ListMailFolders(account.Id)) is { } archive && archive.Path == mail.Folder)
        {
            Tell("It's in " + archive.Name + " already.");
            return Task.CompletedTask;
        }
        return MoveMail(account, mail, "Archived", service => service.ArchiveAsync(account, [mail]));
    }

    /// <summary>Puts a mail in Trash: off the screen at once, with Undo while the server does it.</summary>
    internal Task TrashMail(MailAccount account, MailSummary mail) =>
        MoveMail(account, mail, "Moved to Trash", service => service.DeleteAsync(account, [mail]));

    /// <summary>
    /// Archive, Delete and Move: the mail goes off the lists the moment it's asked, and Undo is offered straight away.
    /// The server does it behind that; if it says no, the mail comes back and the note says why.
    /// </summary>
    internal async Task MoveMail(MailAccount account, MailSummary mail, string said, Func<MailService, Task<IReadOnlyList<MailMoved>>> move)
    {
        var hold = Services.Pending.Leave(mail);
        var undone = false;
        var moving = Services.MailAsync(move);
        Tell(said, actionText: "Undo", action: async () =>
        {
            undone = true;
            hold.Dispose();
            MailChanged().Forget("Showing the mail again");
            IReadOnlyList<MailMoved> moved;
            try
            {
                moved = await moving;
            }
            catch (MailException)
            {
                // It never went, so it's back already; what was wrong is said below.
                return;
            }
            if (moved.Count == 0)
                Tell("The mail server didn't say where it put the mail, so it can't be put back from here. Look in the folder it went to.", problem: true);
            else
                await PutBackAsync(account, moved);
        }, lasts: TimeSpan.FromSeconds(8));
        MailChanged().Forget("Taking the mail off the list");
        try
        {
            await moving;
        }
        catch (MailException e)
        {
            Tell(e.Message + " The mail is back where it was.", problem: true);
        }
        finally
        {
            hold.Dispose();
        }
        if (!undone)
            await MailChanged();
    }

    /// <summary>Marks a mail read, unread or flagged: shown so at once, and put back as it was if the server says no. True when it worked.</summary>
    internal async Task<bool> MarkMail(MailAccount account, MailSummary mail, MailMark mark, bool on, bool quiet = false)
    {
        var hold = mark == MailMark.Read ? Services.Pending.Set(mail, seen: on) : Services.Pending.Set(mail, flagged: on);
        MailChanged().Forget("Showing the mark");
        try
        {
            await Services.MailAsync(service => service.MarkAsync(account, [mail], mark, on));
            return true;
        }
        catch (MailException e)
        {
            // Opening a mail marks it read; without a signal that's no reason to interrupt the reading.
            if (quiet)
                PhoneBackground.Note("Marking a mail", e);
            else
                Tell(e.Message, problem: true);
            return false;
        }
        finally
        {
            hold.Dispose();
            await MailChanged();
        }
    }

    // Every list of mail that's open, on the screen or kept behind it.
    private Task MailChanged() =>
        Task.WhenAll(stack.Concat(tabs.Values).OfType<MailListViewModel>().Distinct().ToList().Select(list => list.MailChanged()));

    /// <summary>Undo after Archive, Delete or Move: puts the mail back where it was and brings the list up to date.</summary>
    internal async Task PutBackAsync(MailAccount account, IReadOnlyList<MailMoved> moved)
    {
        try
        {
            await Services.MailAsync(async service =>
            {
                foreach (var (_, folder, mail) in MailMoves.PutBack(moved))
                    await service.MoveAsync(account, mail, folder);
            });
        }
        catch (MailException e)
        {
            Tell(e.Message, problem: true);
        }
        await MailChanged();
    }

    /// <summary>A folder's mail; the one already open is shown as it was left.</summary>
    public void ShowFolder(MailAccount account, string path) =>
        ResetTo(tabs.TryGetValue(typeof(MailListViewModel), out var page) && page is MailListViewModel { IsAllInboxes: false } list
            && list.Path == path && Same(list.Account, account) ? list : new MailListViewModel(this, account, path));

    /// <summary>
    /// Opens what a new mail notification points at: the folder's list, with the mail open over it when there's one.
    /// Under the lock when the app is locked, so unlocking shows it. A mailbox taken off the phone meanwhile opens home.
    /// </summary>
    public void Open(MailTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (Services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == target.AccountId) is not { } account)
        {
            Home();
            return;
        }
        ShowFolder(account, target.Folder);
        if (target.Uid is { } uid && Services.Store.GetMailSummary(account.Id, target.Folder, uid) is { } summary)
            Go(new ReaderViewModel(this, account, summary));
    }

    internal string InboxOf(MailAccount account) =>
        Services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Path ?? "INBOX";

    public void Go(PhonePage page)
    {
        if (closing)
            return;
        stack.Add(page);
        Show(page);
    }

    /// <summary>The bar's back arrow.</summary>
    [RelayCommand]
    private void GoBack() => Back();

    /// <summary>
    /// Android's back button. On My day, Calendar, Clients or Billing it goes to mail first; false at the bottom of mail, when the phone
    /// should close the app.
    /// </summary>
    public bool Back()
    {
        if (IsLocked)
            return false;
        if (stack.Count == 1 && !OnMail)
        {
            Home();
            return true;
        }
        // From another folder, or one mailbox's inbox, Back goes to the first inbox before it closes the app.
        if (stack.Count == 1 && Current is MailListViewModel list && !IsHome(list, Services.Store.ListMailAccounts()))
        {
            Home();
            return true;
        }
        if (stack.Count <= 1)
            return false;
        var leaving = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        LetGo(leaving);
        Show(stack[^1]);
        return true;
    }

    [RelayCommand]
    private void OpenMailboxes() => Go(new MailboxesViewModel(this));

    public void ResetTo(PhonePage page)
    {
        var type = page.GetType();
        var isTab = page is BusinessPage or MailListViewModel;
        // Kept tabs only step aside; everything over them, and a tab's screen that this one takes the place of, goes.
        var going = stack.Where(old => old != page && !(tabs.TryGetValue(old.GetType(), out var kept) && kept == old)).ToList();
        if (isTab && tabs.TryGetValue(type, out var before) && before != page)
            going.Add(before);
        stack.Clear();
        stack.Add(page);
        if (isTab)
            tabs[type] = page;
        Show(page);
        foreach (var old in going.Distinct())
            LetGo(old);
    }

    /// <summary>
    /// Work on a screen is done (a mail moved, a draft kept), so it goes, with the folder picker over it. Whatever else
    /// was opened meanwhile stays where it is.
    /// </summary>
    internal void Done(PhonePage page)
    {
        var at = stack.IndexOf(page);
        if (at < 0)
            return;
        var gone = at + 1 < stack.Count && stack[at + 1] is MovePickerViewModel ? new[] { stack[at + 1], page } : [page];
        foreach (var one in gone)
        {
            stack.Remove(one);
            LetGo(one);
        }
        if (stack.Count == 0)
            Home();
        else if (gone.Contains(Current))
            Show(stack[^1]);
        else
        {
            OnPropertyChanged(nameof(CanGoBack));
            OnPropertyChanged(nameof(ShowsMailboxes));
            OnPropertyChanged(nameof(ShowsTabs));
        }
    }

    /// <summary>Whether a screen is still open, on top or under another.</summary>
    internal bool Has(PhonePage page) => stack.Contains(page);

    private void Show(PhonePage page)
    {
        Current = page;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(ShowsMailboxes));
        OnPropertyChanged(nameof(ShowsTabs));
        (IsLocked ? page.PrepareAsync() : page.ShownAsync()).Forget("Opening " + page.GetType().Name);
    }

    /// <summary>The app went out of sight (another app, or the screen off).</summary>
    public void WentAway(DateTimeOffset now) => wentAway = now;

    /// <summary>The app is back in sight: locked again after long enough away.</summary>
    public void CameBack(DateTimeOffset now)
    {
        if (wentAway is { } away && Services.Phone.CanLock && !IsLocked && PhoneLock.LocksAgain(away, now))
            LockNow();
        else if (wentAway is not null && !IsLocked && Current is { } page)
            page.CameBackAsync().Forget("Bringing the screen up to date");
        // Locked: it's brought up to date once it's unlocked.
        cameBackLocked = cameBackLocked || wentAway is not null && IsLocked;
        wentAway = null;
    }

    private bool cameBackLocked;

    private CancellationTokenSource? noteTimer;

    /// <summary>The note along the bottom of the app, if one is showing.</summary>
    [ObservableProperty] public partial ShellNote? Note { get; private set; }

    /// <summary>How the shell waits (the note's few seconds, the Undo before sending); the tests wait no time at all.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Wait { get; set; } = (time, cancel) => Task.Delay(time, cancel);

    /// <summary>Shows a note along the bottom, with an action such as Undo; it goes after <paramref name="lasts"/>.</summary>
    public ShellNote Tell(string text, bool problem = false, string? actionText = null, Func<Task>? action = null, TimeSpan? lasts = null)
    {
        noteTimer?.Cancel();
        noteTimer?.Dispose();
        var note = new ShellNote(text, problem, actionText, action);
        Note = note;
        var timer = noteTimer = new CancellationTokenSource();
        HideLater(note, lasts ?? TimeSpan.FromSeconds(problem ? 8 : 4), timer.Token).Forget("Putting a note away");
        return note;
    }

    [RelayCommand]
    private void CloseNote() => Note = null;

    private async Task HideLater(ShellNote note, TimeSpan after, CancellationToken cancel)
    {
        try
        {
            await Wait(after, cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (Note == note)
            Note = null;
    }

    /// <summary>
    /// Sends a finished mail after <see cref="Core.Phone.PhoneWriting.UndoFor"/>, with Undo on the note meanwhile,
    /// which opens the mail again as it was. A mail that fails to go is kept in Drafts and the note says why.
    /// </summary>
    internal async Task SendAfterUndo(ComposeViewModel mail)
    {
        var undone = false;
        var going = false;
        var waiting = new CancellationTokenSource();
        mail.KeepWhileGoing();
        Services.Store.SetSetting(SendingName, Named(mail));
        Tell("Sending…", actionText: "Undo", action: () =>
        {
            // The note stays up while the mail goes, which can take a while on a slow line: by then it is too late
            // to undo, and the wait it would cancel is over.
            if (going)
                return Task.CompletedTask;
            undone = true;
            waiting.Cancel();
            Go(mail);
            mail.Undone();
            return Task.CompletedTask;
        }, lasts: Core.Phone.PhoneWriting.UndoFor + TimeSpan.FromSeconds(1));
        try
        {
            await Wait(Core.Phone.PhoneWriting.UndoFor, waiting.Token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            waiting.Dispose();
        }
        if (undone)
        {
            Services.Store.SetSetting(SendingName, "");
            return;
        }
        going = true;
        // Undo comes off the note now, so it isn't offered for a mail already on its way.
        Tell("Sending…");
        var (sent, said) = await mail.SendNowAsync();
        Services.Store.SetSetting(SendingName, "");
        Tell(said, problem: !sent);
    }

    private const string SendingName = "phone-sending";

    private static string Named(ComposeViewModel mail) => string.IsNullOrWhiteSpace(mail.Subject) ? "A mail with no subject" : $"\"{mail.Subject.Trim()}\"";

    /// <summary>Ignis was closed before the last mail had gone: says so, as it may only be in Drafts.</summary>
    private void SayIfUnsent()
    {
        if (Services.Store.GetSetting<string>(SendingName) is not { Length: > 0 } mail)
            return;
        Services.Store.SetSetting(SendingName, "");
        Tell($"{mail} was still going when Ignis closed. If it isn't in Sent, it's in Drafts.", problem: true);
    }

    /// <summary>Set once the app is closing: no screen is put up after that, a mail that couldn't be kept included.</summary>
    private bool closing;

    public async ValueTask DisposeAsync()
    {
        if (closing)
            return;
        closing = true;
        // A screen closing may want another put up (a mail that couldn't be kept in Drafts opens again), so the list
        // is taken first: nothing is added to it while it is being gone through.
        var pages = stack.Concat(tabs.Values).Distinct().ToList();
        stack.Clear();
        tabs.Clear();
        foreach (var page in pages)
            page.Closed();
        await Services.DisposeAsync();
    }
}

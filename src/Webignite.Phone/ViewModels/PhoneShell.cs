using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Core.Phone;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// The phone app's frame: a stack of screens with a back step, and the lock on the money. Mail, tasks, the calendar
/// and clients open freely; on a phone with a fingerprint, face or screen lock, quotes, invoices and what's owed ask
/// for it, once, and again after <see cref="PhoneLock.Away"/> out of sight.
/// </summary>
public sealed partial class PhoneShell : ObservableObject, IAsyncDisposable
{
    private readonly List<PhonePage> stack = [];
    private DateTimeOffset? wentAway;

    public PhoneShell(PhoneServices services)
    {
        Services = services;
        services.SignedOutByItself += SignedOutByServer;
        services.MailboxesCame += MailboxesCame;
        services.MailboxesTaken = MailboxesTaken;
    }

    public PhoneServices Services { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack), nameof(ShowsMailboxes), nameof(ShowsTabs), nameof(OnMail), nameof(OnOpenMail), nameof(OnMyDay), nameof(OnCalendar), nameof(OnClients), nameof(OnBilling), nameof(ShowsMoney))]
    public partial PhonePage? Current { get; private set; }

    /// <summary>How many screens deep: one more slides in, one fewer slides off.</summary>
    public int Depth => stack.Count;

    /// <summary>The mailboxes and folders as last read, so Mailboxes opens filled (<see cref="MailboxesViewModel"/>).</summary>
    internal IReadOnlyList<MailboxGroup> KeptMailboxes { get; set; } = [];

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

            // The screen in sight was one of them, over one that stays (a new task over the mail, say).
            if (Current is null || !stack.Contains(Current))
                Show(stack[^1]);
        }
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(ShowsTabs));
        OnPropertyChanged(nameof(ShowsMailboxes));
    }

    /// <summary>The first bringing over after signing in is under way; Welcome says so.</summary>
    [ObservableProperty] public partial bool BringingOver { get; private set; }

    /// <summary>Why the first bringing over didn't work, until it does; empty otherwise.</summary>
    [ObservableProperty] public partial string BringOverProblem { get; private set; } = "";

    /// <summary>
    /// Brings the PC's mailboxes, clients, quotes and invoices over after signing in. Signed in from the welcome screen,
    /// the inbox shows once a mailbox is here. When it can't (no signal, a server that doesn't answer) it says so, with
    /// Try again, rather than leaving "on their way" to be believed.
    /// </summary>
    internal async Task BringOverAsync()
    {
        if (BringingOver || closing)
            return;
        (BringingOver, BringOverProblem) = (true, "");
        Webignite.Services.SyncResult result;
        try
        {
            result = await Services.SyncBusinessAsync();
        }
        finally
        {
            BringingOver = false;
        }
        // Signed out meanwhile, by the person or the server: that has been said.
        if (closing || !Services.Account.IsSignedIn)
            return;
        if (result.Problem is { } problem)
        {
            BringOverProblem = problem;
            Tell(problem + " Nothing has come over from the PC yet.", problem: true, actionText: "Try again", action: BringOverAsync, lasts: TimeSpan.FromMinutes(1));
            return;
        }
        ShowMailboxesThatCame();
    }

    // Told on the thread the sync ran on.
    private void MailboxesCame()
    {
        if (screen is { } on)
            on.Post(_ => ShowMailboxesThatCame(), null);
        else
            ShowMailboxesThatCame();
    }

    // The welcome screen was only there for want of a mailbox: with one here, the inbox takes its place, and new mail is watched for.
    private void ShowMailboxesThatCame()
    {
        if (closing || stack.Count == 0 || Services.Store.ListMailAccounts().Count == 0)
            return;
        WatchForMail();
        if (stack.Count == 1 && Current is WelcomeViewModel)
            Home();
    }

    // Told on the thread the sync ran on: the screens are the screen's.
    private void SignedOutByServer()
    {
        if (screen is { } on)
            on.Post(_ => AfterSignedOut(), null);
        else
            AfterSignedOut();
    }

    private void AfterSignedOut()
    {
        // Before the first screen is up there is nothing to put away, and Start says it.
        if (closing || stack.Count == 0)
            return;
        SignInChanged();
        SaySignedOut();
    }

    /// <summary>
    /// The sync server ended the phone's sign-in, which shows only as the tabs going: says so, with how to sign in again,
    /// each time Ignis is opened until OK is tapped.
    /// </summary>
    internal void SaySignedOut()
    {
        if (Services.Account.IsSignedIn || Services.SignedOut is not { Told: false } signedOut)
            return;
        Tell("This phone was signed out, so clients, billing, your tasks and calendar are off it. Mail carries on as before. "
            + "To sign in again, open Settings on the PC, then Account and sync, and pick Put Ignis on a phone; then pick Sign in from the PC in Settings here."
            + (signedOut.KeptUnsent ? " What you changed here that hadn't gone yet is kept, and goes once you've signed in again." : ""),
            problem: true, actionText: "OK", action: () =>
            {
                Services.ToldSignedOut();
                Note = null;
                // Mail that didn't go waited its turn behind this.
                SayNotSent();
                return Task.CompletedTask;
            }, lasts: TimeSpan.FromMinutes(10));
    }

    private static bool IsBusiness(PhonePage page) => page is BusinessPage or ClientViewModel or DocumentViewModel or TaskViewModel or EventViewModel or TaskEditViewModel or EntryEditViewModel or DocumentEditViewModel;

    /// <summary>
    /// Opens a link. A mail link starts a mail here, from the mailbox being read or the everyday one; anything else goes
    /// to the phone's own app for it, and a phone with none for it says so.
    /// </summary>
    public void OpenLink(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (MailAccounts.ForEveryday(Services.Store.ListMailAccounts()) is { } first && MailLink.Start(link, first.Id) is { } mail)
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
        if (PhoneCalls.Dial(number) is { } digits)
            OpenLink(new Uri("tel:" + digits));
    }

    /// <summary>
    /// A new mail to someone, from the everyday mailbox on the phone; with no mailbox here, the phone's own mail app.
    /// What's kept as their address may be several ("a@x.co.za; b@x.co.za"): each is someone the mail goes to, and the
    /// name goes on the address only when there is one, as it says nothing of whose the others are.
    /// </summary>
    public void WriteTo(string? name, string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return;
        var called = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        IReadOnlyList<MailPerson> to = Recipients.Parse(address).People is { Count: > 0 } people
            ? people is [{ Name: null } only] ? [only with { Name = called }] : people
            : [new MailPerson(called, address.Trim())];
        if (MailAccounts.ForEveryday(Services.Store.ListMailAccounts()) is { } account)
            Go(new ComposeViewModel(this, account, new OutgoingMail { AccountId = account.Id, To = to }));
        else if (Uri.TryCreate("mailto:" + string.Join(",", to.Select(p => p.Address)), UriKind.Absolute, out var link))
            OpenLink(link);
    }

    /// <summary>The lock over the screen; the screen under it stays as it was, so unlocking goes back to it.</summary>
    [ObservableProperty] public partial LockViewModel? Lock { get; private set; }

    public bool IsLocked => Lock is not null;

    /// <summary>Opens on the person's mail, locked first when the phone has a lock of its own, and looks for a newer Ignis.</summary>
    public void Start()
    {
        MoneyIsLocked = Services.Phone.CanLock;
        Services.UseCurrency();
        Home();
        WatchForMail();
        CatchUpAsync().Forget("Mail set for later");
        SayIfUnsent();
        // One found before Ignis was closed is still offered, in Mailboxes and Settings, without waiting for the next look.
        if (Services.Store.GetSetting<PhoneRelease>(UpdateFoundName) is { } found && found.Version > Services.Phone.Version)
            Update = found;
        CheckForUpdateAsync().Forget("Looking for a newer Ignis");
        // What was changed just before Ignis was closed may not have gone.
        BackToChanges();
        // The look in the background may have found the sign-in ended while Ignis was closed.
        SaySignedOut();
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
        PhoneRelease? found;
        try
        {
            found = PhoneUpdates.Newest(await Services.FetchReleases(cancel), Services.Phone.Version);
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
        catch (System.Text.Json.JsonException)
        {
            // Not GitHub's list at all: a Wi-Fi network's own sign-in page answers in its place. GitHub wasn't reached,
            // so the look doesn't count and the next one isn't put off.
            return false;
        }
        Services.Store.SetSetting(UpdateCheckedName, Services.Now);
        if (found is not { } newer)
            return true;
        Update = newer;
        Services.Store.SetSetting(UpdateFoundName, newer);
        // GitHub answers whenever it does. A note that offers something, such as Undo for what was just deleted, is
        // never pushed aside for it: Mailboxes offers the newer Ignis all the same.
        if (Note is not { HasAction: true })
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

    /// <summary>Quotes, invoices and what's owed are out of sight until the fingerprint, face or PIN.</summary>
    public bool MoneyIsLocked { get; private set; }

    /// <summary>
    /// Amounts are on the screen now: a money screen, or the clients with what they owe, with the fingerprint given. The
    /// Android app keeps such a screen out of the picture the recent apps list shows, which anyone holding the phone sees.
    /// </summary>
    public bool ShowsMoney => !MoneyIsLocked && Current is { IsMoney: true } or ClientsViewModel or ClientViewModel;

    /// <summary>Puts the lock back on the money, whatever screen is showing.</summary>
    public void LockNow()
    {
        MoneyIsLocked = true;
        if (Current?.IsMoney == true)
            Lock = new LockViewModel(this);
        OnPropertyChanged(nameof(IsLocked));
        MoneyChanged();
    }

    /// <summary>Asks for the fingerprint, face or PIN; true once the money may show.</summary>
    public async Task<bool> UnlockMoneyAsync()
    {
        if (!MoneyIsLocked)
            return true;
        // The phone's own lock was taken off since Ignis locked (Android asks for it first): there is nothing left to
        // ask for, as on a phone that never had one, and asking would only ever answer no.
        if (Services.Phone.CanLock && !await Services.Phone.UnlockAsync())
            return false;
        MoneyIsLocked = false;
        var waited = Lock is not null;
        Lock = null;
        OnPropertyChanged(nameof(IsLocked));
        MoneyChanged();
        if (waited && Current is { } page)
            page.ShownAsync().Forget("Opening " + page.Title);
        return true;
    }

    // The screens left open too: a tab kept as it was mustn't still show an amount.
    private void MoneyChanged()
    {
        OnPropertyChanged(nameof(ShowsMoney));
        foreach (var page in stack.Concat(tabs.Values).Distinct().ToList())
            page.MoneyChanged();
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

    internal string? DraftsOf(string accountId) =>
        Services.Store.ListMailFolders(accountId).FirstOrDefault(f => f.Role == FolderRole.Drafts)?.Path;

    internal string InboxOf(MailAccount account) =>
        Services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Path ?? "INBOX";

    public void Go(PhonePage page)
    {
        if (closing)
            return;
        // A row tapped twice before its screen has come up opens it once: the same thing is never put over itself.
        if (Current is { Shows: { } there } && Current.GetType() == page.GetType() && there.Equals(page.Shows))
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
        if (Current?.TakesBack() == true)
            return true;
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
        Lock = MoneyIsLocked && page.IsMoney ? new LockViewModel(this) : null;
        OnPropertyChanged(nameof(IsLocked));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(ShowsMailboxes));
        OnPropertyChanged(nameof(ShowsTabs));
        (IsLocked ? page.PrepareAsync() : page.ShownAsync()).Forget("Opening " + page.GetType().Name);
    }

    /// <summary>The app went out of sight (another app, or the screen off).</summary>
    public void WentAway(DateTimeOffset now)
    {
        wentAway = now;
        StopWatching();
        Current?.GoingAway();
        SendBeforeLeaving();
        Services.Phone.DrawWidgets();
    }

    /// <summary>The app is back in sight: locked again after long enough away.</summary>
    public void CameBack(DateTimeOffset now)
    {
        if (wentAway is { } away && Services.Phone.CanLock && !MoneyIsLocked && PhoneLock.LocksAgain(away, now))
            LockNow();
        // Locked, and the phone's own lock was taken off meanwhile: open, as it is when Ignis starts on such a phone.
        else if (MoneyIsLocked && !Services.Phone.CanLock)
            UnlockMoneyAsync().Forget("Unlocking on a phone with no lock");
        if (wentAway is not null && !IsLocked && Current is { } page)
            page.CameBackAsync().Forget("Bringing the screen up to date");
        wentAway = null;
        BackToChanges();
        WatchForMail();
        CatchUpAsync().Forget("Mail set for later");
        SaySignedOut();
        SayNotSent();
    }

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

    /// <summary>Puts the note away. One about mail that didn't go has been read by then, so it isn't said again.</summary>
    [RelayCommand]
    private void CloseNote()
    {
        if (Note is { } note && note == notSentNote)
            ToldNotSent();
        Note = null;
    }

    /// <summary>Takes a note back that turned out wrong, if it is still the one showing.</summary>
    internal void Unsay(ShellNote note)
    {
        if (Note == note)
            Note = null;
    }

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
        if (Note != note)
            return;
        Note = null;
        // A note about mail that didn't go was pushed aside by this one: it is back until it has been read.
        SayNotSent();
    }

    /// <summary>
    /// Sends a finished mail after <see cref="Core.Phone.PhoneWriting.UndoFor"/>, with Undo on the note meanwhile,
    /// which opens the mail again as it was. A mail that fails to go is kept in Drafts and the note says why.
    /// </summary>
    internal async Task SendAfterUndo(ComposeViewModel mail)
    {
        if (mail.Document is not { } about)
        {
            await SendAfterUndoAsync(mail);
            return;
        }
        // Its quote or invoice doesn't offer Email again while this one goes.
        mailsGoing.Add(about);
        ShowChanges();
        try
        {
            await SendAfterUndoAsync(mail);
        }
        finally
        {
            mailsGoing.Remove(about);
            ShowChanges();
        }
    }

    private readonly HashSet<string> mailsGoing = new(StringComparer.Ordinal);

    /// <summary>Whether a mail for this quote or invoice is on its way: sent, with Undo still offered or going now.</summary>
    internal bool IsMailing(string documentId) => mailsGoing.Contains(documentId);

    private async Task SendAfterUndoAsync(ComposeViewModel mail)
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
        var name = Named(mail);
        if (undone)
        {
            NoLongerSending(name);
            return;
        }
        going = true;
        // Undo comes off the note now, so it isn't offered for a mail already on its way.
        Tell("Sending…");
        var (sent, kept, said) = await mail.SendNowAsync();
        NoLongerSending(name);
        // Its draft is gone from Drafts and it is in Sent, or the other way round: the lists that are open show it.
        MailChangedElsewhere();
        if (!sent && !kept)
        {
            // With no signal it can neither go nor be put in Drafts: it comes back up rather than being lost.
            Go(mail);
            mail.CameBack(said);
            Note = null;
            return;
        }
        if (sent)
            Tell(said);
        else
            NotSent(Named(mail) + ": " + said);
    }

    private const string SendingName = "phone-sending";

    // Another mail sent meanwhile is still going, and keeps its own name there.
    private void NoLongerSending(string name)
    {
        if (Services.Store.GetSetting<string>(SendingName) == name)
            Services.Store.SetSetting(SendingName, "");
    }

    private static string Named(ComposeViewModel mail) => string.IsNullOrWhiteSpace(mail.Subject) ? "A mail with no subject" : $"\"{mail.Subject.Trim()}\"";

    /// <summary>
    /// Ignis was closed before the last mail had gone: says so, as it may only be in Drafts. And what was said of mail
    /// that didn't go, and nobody has read yet, is said again.
    /// </summary>
    private void SayIfUnsent()
    {
        if (Services.Store.GetSetting<string>(SendingName) is { Length: > 0 } mail)
        {
            Services.Store.SetSetting(SendingName, "");
            NotSent($"{mail} was still going when Ignis closed. If it isn't in Sent, it's in Drafts.", now: true);
        }
        else
            SayNotSent(now: true);
    }

    private const string NotSentName = "phone-not-sent";

    private ShellNote? notSentNote;

    /// <summary>What is still to be read about mail that didn't go, oldest first.</summary>
    internal IReadOnlyList<string> NotSentYet => Services.Store.GetSetting<List<string>>(NotSentName) ?? [];

    /// <summary>
    /// A mail didn't go. That is the one thing a note may not say in passing: the phone may be in a pocket by then, and
    /// the person would take the mail for sent. So it is kept, and stays on the screen until OK is tapped: it comes
    /// back after any note that takes its place, when Ignis comes back in sight, and the next time it starts.
    /// </summary>
    /// <param name="now">As Ignis starts, when no other note has been up yet.</param>
    private void NotSent(string said, bool now = false)
    {
        Services.Store.SetSetting(NotSentName, NotSentYet.Append(said).TakeLast(MostNotSent).ToList());
        SayNotSent(now);
    }

    /// <summary>More than this many unread notes about unsent mail and the oldest go: the newest say most.</summary>
    private const int MostNotSent = 20;

    internal void SayNotSent(bool now = false)
    {
        if (closing || NotSentYet is not { Count: > 0 } not)
            return;
        // Never in place of a note that offers something, such as Undo: this one comes once that has gone.
        if (!now && Note is { HasAction: true, Taken: false } showing && showing != notSentNote)
            return;
        notSentNote = Tell(not.Count == 1 ? not[0] : $"{not.Count} mails didn't go as they should. The last: {not[^1]}", problem: true, actionText: "OK", action: () =>
        {
            ToldNotSent();
            Note = null;
            // What the PC couldn't do waited its turn behind this.
            SayNotDone();
            return Task.CompletedTask;
        }, lasts: Timeout.InfiniteTimeSpan);
    }

    /// <summary>Whether the note showing is the one about mail that didn't go, which nothing but a tap puts away.</summary>
    private bool SaysNotSent => Note is { Taken: false } note && note == notSentNote;

    private void ToldNotSent()
    {
        Services.Store.SetSetting(NotSentName, new List<string>());
        notSentNote = null;
    }

    /// <summary>Set once the app is closing: no screen is put up after that, a mail that couldn't be kept included.</summary>
    private bool closing;

    public async ValueTask DisposeAsync()
    {
        if (closing)
            return;
        closing = true;
        sending?.Cancel();
        // A screen closing may want another put up (a mail that couldn't be kept in Drafts opens again), so the list
        // is taken first: nothing is added to it while it is being gone through.
        var pages = stack.Concat(tabs.Values).Distinct().ToList();
        stack.Clear();
        tabs.Clear();
        foreach (var page in pages)
            page.Closed();
        if (watch is not null)
            await watch.DisposeAsync();
        await Services.DisposeAsync();
    }
}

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
    [NotifyPropertyChangedFor(nameof(CanGoBack), nameof(ShowsMailboxes), nameof(ShowsTabs), nameof(OnMail), nameof(OnMyDay), nameof(OnCalendar), nameof(OnClients), nameof(OnBilling))]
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

    [RelayCommand]
    private void ShowMail()
    {
        if (!OnMail || stack.Count > 1)
            Home();
    }

    [RelayCommand]
    private void ShowMyDay()
    {
        if (!OnMyDay)
            ResetTo(new MyDayViewModel(this));
    }

    [RelayCommand]
    private void ShowCalendar()
    {
        if (!OnCalendar)
            ResetTo(new CalendarViewModel(this));
    }

    [RelayCommand]
    private void ShowClients()
    {
        if (!OnClients)
            ResetTo(new ClientsViewModel(this));
    }

    [RelayCommand]
    private void ShowBilling()
    {
        if (!OnBilling)
            ResetTo(new BillingViewModel(this));
    }

    /// <summary>Signed in or out: the tabs come or go, and signed out, the business screens go back to mail.</summary>
    public void SignInChanged()
    {
        if (!Services.Account.IsSignedIn)
        {
            foreach (var page in stack.Where(IsBusiness).ToList())
            {
                stack.Remove(page);
                page.Closed();
            }
            if (stack.Count == 0)
            {
                Home();
                return;
            }
            // Mail goes underneath whatever is left open (Settings), so Back leads to it.
            if (stack[0] is not (MailListViewModel or WelcomeViewModel))
                stack.Insert(0, HomePage());
        }
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(ShowsTabs));
        OnPropertyChanged(nameof(ShowsMailboxes));
    }

    private static bool IsBusiness(PhonePage page) => page is BusinessPage or ClientViewModel or DocumentViewModel or TaskViewModel or EventViewModel;

    /// <summary>Rings a number with the phone's own dialler, which asks before it calls.</summary>
    public void Call(string? number)
    {
        var digits = new string((number ?? "").Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (digits.Length > 0)
            Services.Phone.OpenLink(new Uri("tel:" + digits));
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
            Services.Phone.OpenLink(link);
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
        CheckForUpdateAsync().Forget("Looking for a newer Ignis");
    }

    private const string UpdateCheckedName = "phone-update-checked";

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
        Tell(UpdateText, actionText: "Get it", action: GetUpdate, lasts: TimeSpan.FromSeconds(10));
        return true;
    }

    [RelayCommand]
    private Task GetUpdate()
    {
        if (Update is { } update)
            Services.Phone.OpenLink(update.Download);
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
            page.ShownAsync().Forget("Opening " + page.Title);
    }

    /// <summary>The inbox, every inbox together with more than one mailbox, or the welcome screen when there's no mailbox yet.</summary>
    public void Home() => ResetTo(HomePage());

    private PhonePage HomePage()
    {
        var accounts = Services.Store.ListMailAccounts();
        return accounts.Count switch
        {
            0 => new WelcomeViewModel(this),
            1 => new MailListViewModel(this, accounts[0], InboxOf(accounts[0])),
            _ => MailListViewModel.AllInboxes(this, accounts[0]),
        };
    }

    public void ShowAllInboxes()
    {
        if (Services.Store.ListMailAccounts().FirstOrDefault() is { } first)
            ResetTo(MailListViewModel.AllInboxes(this, first));
    }

    /// <summary>Undo after Archive, Delete or Move: puts the mail back where it was and brings the list up to date.</summary>
    internal async Task PutBackAsync(MailAccount account, IReadOnlyList<MailMoved> moved)
    {
        try
        {
            foreach (var (_, folder, mail) in MailMoves.PutBack(moved))
                await Services.Mail.MoveAsync(account, mail, folder);
            if (Current is MailListViewModel list)
                await list.Refresh();
        }
        catch (MailException e)
        {
            Tell(e.Message, problem: true);
        }
    }

    public void ShowFolder(MailAccount account, string path) => ResetTo(new MailListViewModel(this, account, path));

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
        if (stack.Count <= 1)
            return false;
        var leaving = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        leaving.Closed();
        Show(stack[^1]);
        return true;
    }

    [RelayCommand]
    private void OpenMailboxes() => Go(new MailboxesViewModel(this));

    public void ResetTo(PhonePage page)
    {
        foreach (var old in stack)
            old.Closed();
        stack.Clear();
        stack.Add(page);
        Show(page);
    }

    private void Show(PhonePage page)
    {
        Current = page;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(ShowsMailboxes));
        OnPropertyChanged(nameof(ShowsTabs));
        if (!IsLocked)
            page.ShownAsync().Forget("Opening " + page.Title);
    }

    /// <summary>The app went out of sight (another app, or the screen off).</summary>
    public void WentAway(DateTimeOffset now) => wentAway = now;

    /// <summary>The app is back in sight: locked again after long enough away.</summary>
    public void CameBack(DateTimeOffset now)
    {
        if (wentAway is { } away && Services.Phone.CanLock && !IsLocked && PhoneLock.LocksAgain(away, now))
            LockNow();
        wentAway = null;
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
        var pages = stack.ToList();
        stack.Clear();
        foreach (var page in pages)
            page.Closed();
        await Services.DisposeAsync();
    }
}

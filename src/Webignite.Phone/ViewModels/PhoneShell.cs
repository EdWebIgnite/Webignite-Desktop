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
    [NotifyPropertyChangedFor(nameof(CanGoBack), nameof(ShowsMailboxes))]
    public partial PhonePage? Current { get; private set; }

    public bool CanGoBack => stack.Count > 1;

    /// <summary>The mailboxes button, on a folder's list at the bottom of the stack.</summary>
    public bool ShowsMailboxes => stack.Count == 1 && Current is MailListViewModel;

    /// <summary>The lock over the screen; the screen under it stays as it was, so unlocking goes back to it.</summary>
    [ObservableProperty] public partial LockViewModel? Lock { get; private set; }

    public bool IsLocked => Lock is not null;

    /// <summary>Opens on the person's mail, locked first when the phone has a lock of its own, and looks for a newer Ignis.</summary>
    public void Start()
    {
        if (Services.Phone.CanLock)
            LockNow();
        Home();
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
    public void Home()
    {
        var accounts = Services.Store.ListMailAccounts();
        if (accounts.Count == 0)
            ResetTo(new WelcomeViewModel(this));
        else if (accounts.Count > 1)
            ShowAllInboxes();
        else
            ShowFolder(accounts[0], InboxOf(accounts[0]));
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

    /// <summary>Android's back button. False at the bottom of the stack, when the phone should close the app.</summary>
    public bool Back()
    {
        if (stack.Count <= 1 || IsLocked)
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
        var waiting = new CancellationTokenSource();
        Tell("Sending…", actionText: "Undo", action: () =>
        {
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
            return;
        var (sent, said) = await mail.SendNowAsync();
        Tell(said, problem: !sent);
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

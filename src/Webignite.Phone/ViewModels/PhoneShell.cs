using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Core.Phone;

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

    /// <summary>Opens on the person's mail, locked first when the phone has a lock of its own.</summary>
    public void Start()
    {
        if (Services.Phone.CanLock)
            LockNow();
        Home();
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

    /// <summary>The first mailbox's inbox, or the welcome screen when there's no mailbox yet.</summary>
    public void Home()
    {
        var account = Services.Store.ListMailAccounts().FirstOrDefault();
        if (account is null)
        {
            ResetTo(new WelcomeViewModel(this));
            return;
        }
        ShowFolder(account, InboxOf(account));
    }

    public void ShowFolder(MailAccount account, string path) => ResetTo(new MailListViewModel(this, account, path));

    internal string InboxOf(MailAccount account) =>
        Services.Store.ListMailFolders(account.Id).FirstOrDefault(f => f.Role == FolderRole.Inbox)?.Path ?? "INBOX";

    public void Go(PhonePage page)
    {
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

    public async ValueTask DisposeAsync()
    {
        foreach (var page in stack)
            page.Closed();
        stack.Clear();
        await Services.DisposeAsync();
    }
}

using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;

namespace Webignite.Phone.ViewModels;

/// <summary>Every mailbox on the phone with its folders (Inbox, Sent and Drafts first, as on the PC).</summary>
public sealed partial class MailboxesViewModel : PhonePage
{
    // Opens on what was read the time before, so the screen comes in filled; the reading that follows puts it right.
    public MailboxesViewModel(PhoneShell shell) : base(shell) => Show(shell.KeptMailboxes);

    public override string Title => "Mailboxes";

    public IReadOnlyList<MailboxGroup> Mailboxes { get; private set; } = [];

    /// <summary>What the screen lists: each mailbox's address (<see cref="MailboxHeading"/>), then its folders.</summary>
    public IReadOnlyList<object> Lines { get; private set; } = [];

    /// <summary>The last reading; the tests wait for it.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    public override Task ShownAsync()
    {
        Reading = ReadAsync();
        // Mailboxes added on the PC come over by themselves once the phone is signed in from it.
        if (Services.Account.IsSignedIn && PhoneBusiness.Due(Services.Sync.State.LastSynced, Services.Now))
            BringFromPcAsync().Forget("Bringing mailboxes over from the PC");
        return Reading;
    }

    private async Task BringFromPcAsync()
    {
        await Services.SyncBusinessAsync();
        if (Shell.Current == this)
            await ReadAsync();
    }

    // Every folder is unlocked for this, so it's read away from the thread that draws the screen.
    private async Task ReadAsync() => Show(await Task.Run(() => (IReadOnlyList<MailboxGroup>)[.. Services.Store.ListMailAccounts()
        .Select(account => new MailboxGroup(account, [.. MailFolders.Sort(Services.Store.ListMailFolders(account.Id)).Select(f => new FolderRow(account, f))]))]));

    private void Show(IReadOnlyList<MailboxGroup> groups)
    {
        Shell.KeptMailboxes = groups;
        List<object> lines = [.. groups.SelectMany(g => new object[] { new MailboxHeading(g.Address) }.Concat(g.Folders))];
        // Nothing changed, nothing is drawn again.
        static object Shown(object line) => line is FolderRow row ? (row.Account.Id, row.Folder.Path, row.Name, row.Unread) : line;
        if (!ShownRows.Same(Lines, lines, Shown))
        {
            (Mailboxes, Lines) = (groups, lines);
            OnPropertyChanged(nameof(Mailboxes));
            OnPropertyChanged(nameof(Lines));
            OnPropertyChanged(nameof(HasAllInboxes));
        }
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(UpdateText));
    }

    [RelayCommand]
    private void Open(FolderRow row) => Shell.ShowFolder(row.Account, row.Folder.Path);

    /// <summary>With more than one mailbox, every inbox together comes first.</summary>
    public bool HasAllInboxes => Mailboxes.Count > 1;

    [RelayCommand]
    private void OpenAllInboxes() => Shell.ShowAllInboxes();

    [RelayCommand]
    private void Add() => Shell.Go(new WelcomeViewModel(Shell));

    [RelayCommand]
    private void OpenSettings() => Shell.Go(new SettingsViewModel(Shell));

    /// <summary>A newer Ignis, when the update check found one.</summary>
    public bool HasUpdate => Shell.HasUpdate;

    public string UpdateText => Shell.UpdateText;

    [RelayCommand]
    private void GetUpdate() => Shell.GetUpdateCommand.Execute(null);

    /// <summary>Which Ignis this is, at the bottom, so it's easy to tell whether the newest is on the phone.</summary>
    public string Version => "Ignis " + Services.Phone.VersionName;
}

/// <summary>A mailbox's address, above its folders.</summary>
public sealed record MailboxHeading(string Address);

public sealed record MailboxGroup(MailAccount Account, IReadOnlyList<FolderRow> Folders)
{
    public string Address => Account.Address;
}

public sealed record FolderRow(MailAccount Account, MailFolder Folder)
{
    public string Name => Folder.Name;
    public string Unread => Folder.Unread > 0 ? Folder.Unread.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";

    /// <summary>Folders inside folders are set in a step per level.</summary>
    public Avalonia.Thickness Indent => new(Math.Min(Folder.Path.Count(c => c is '/' or '.'), 4) * 16, 0, 0, 0);
}

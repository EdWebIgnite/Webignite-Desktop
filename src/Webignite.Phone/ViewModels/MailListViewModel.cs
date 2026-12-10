using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Core.Phone;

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
    }

    [RelayCommand]
    public async Task Older()
    {
        if (IsBusy)
            return;
        await Busy(() => Services.Mail.SyncFolderAsync(Account, Path, older: true));
        Reload();
    }

    [RelayCommand]
    private void Open(MailRow row) => Shell.Go(new ReaderViewModel(Shell, Account, row.Summary));

    internal void Reload()
    {
        var now = Services.Now;
        var zone = Services.Clock.LocalTimeZone;
        var rows = Services.Store.ListMailSummaries(Account.Id, Path, 300)
            .Select(summary => new MailRow(summary, PhoneDates.ForList(summary.Date, now, zone, CultureInfo.CurrentCulture)))
            .ToList();
        Mail.Clear();
        foreach (var row in rows)
            Mail.Add(row);
        IsEmpty = Mail.Count == 0 && !IsBusy;
        OnPropertyChanged(nameof(Title));
    }
}

/// <summary>A mail in the list: who it's from, the subject, a line of it and when.</summary>
public sealed record MailRow(MailSummary Summary, string When)
{
    public string From => Summary.From?.Display ?? "(no sender)";
    public string Subject => Summary.Subject.Length > 0 ? Summary.Subject : "(no subject)";
    public string Preview => Summary.Preview;
    public bool Unread => !Summary.Seen;
    public bool HasAttachments => Summary.HasAttachments;
    public bool Flagged => Summary.Flagged;
}

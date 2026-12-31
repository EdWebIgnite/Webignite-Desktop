using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Phone.ViewModels;

// Picking several mails, the filters above the list, and asking the mail server when the phone hasn't got it.
public sealed partial class MailListViewModel
{
    private readonly HashSet<MailKey> picked = [];

    /// <summary>Mails are being picked, to file or mark together: a tap picks instead of opening, and rows don't swipe.</summary>
    [ObservableProperty] public partial bool IsPicking { get; private set; }

    public string PickedText => picked.Count.ToString(System.Globalization.CultureInfo.CurrentCulture) + " picked";

    /// <summary>Any picked mail unread: the button marks them read, otherwise unread.</summary>
    public bool PickedHasUnread => Picked.Any(r => r.Unread);

    public string PickedReadText => PickedHasUnread ? "Mark read" : "Mark unread";

    private IEnumerable<MailRow> Picked => Mail.Where(r => picked.Contains(r.Key));

    private List<MailAt> PickedMail => [.. Picked.SelectMany(AllOf)];

    /// <summary>A mail held, or its circle tapped: picked, and the first one starts the picking.</summary>
    [RelayCommand]
    private void Pick(MailRow row)
    {
        if (!picked.Remove(row.Key))
            picked.Add(row.Key);
        IsPicking = picked.Count > 0;
        SayPicked();
    }

    [RelayCommand]
    private void PickAll()
    {
        foreach (var row in Mail)
            picked.Add(row.Key);
        SayPicked();
    }

    [RelayCommand]
    public void StopPicking()
    {
        if (!IsPicking)
            return;
        picked.Clear();
        SayPicked();
    }

    // The ticks follow what's picked, on rows read again too; a mail that has gone is no longer picked.
    private void SayPicked()
    {
        if (!IsPicking && picked.Count == 0)
            return;
        picked.IntersectWith(Mail.Select(r => r.Key));
        foreach (var row in Mail)
            row.IsPicked = picked.Contains(row.Key);
        IsPicking = picked.Count > 0;
        OnPropertyChanged(nameof(PickedText));
        OnPropertyChanged(nameof(PickedReadText));
        OnPropertyChanged(nameof(PickedHasUnread));
    }

    public override bool TakesBack()
    {
        if (IsSorting)
        {
            IsSorting = false;
            return true;
        }
        if (IsPicking)
            StopPicking();
        else if (IsSearching)
            ClearSearch();
        else if (Filter != MailFilter.All)
            Filter = MailFilter.All;
        else
            return false;
        return true;
    }

    private Task WithPicked(Func<IReadOnlyList<MailAt>, Task> work)
    {
        var mail = PickedMail;
        StopPicking();
        return mail.Count == 0 ? Task.CompletedTask : work(mail);
    }

    [RelayCommand]
    private Task ArchivePicked() => WithPicked(Shell.ArchiveMail);

    [RelayCommand]
    private Task TrashPicked() => WithPicked(Shell.TrashMail);

    [RelayCommand]
    private Task MarkPicked()
    {
        var read = PickedHasUnread;
        return WithPicked(mail => Shell.MarkMail(mail, MailMark.Read, read));
    }

    [RelayCommand]
    private Task FlagPicked()
    {
        var on = Picked.Any(r => !r.Flagged);
        return WithPicked(mail => Shell.MarkMail(mail, MailMark.Important, on));
    }

    [RelayCommand]
    private void SnoozePicked()
    {
        var mail = PickedMail;
        Shell.Go(Shell.PickSnooze(when => WithPicked(_ => Shell.SnoozeMail(mail, when)).Forget("Snoozing mail")));
    }

    [RelayCommand]
    private Task JunkPicked() => WithPicked(Shell.JunkMail);

    /// <summary>To a folder of their mailbox; mail from two mailboxes has no folder in common, so that is said instead.</summary>
    [RelayCommand]
    private void MovePicked()
    {
        var mail = PickedMail;
        if (mail.Select(m => m.Account.Id).Distinct().Count() > 1)
        {
            Shell.Tell("Pick mail from one mailbox at a time to move it to a folder.", problem: true);
            return;
        }
        StopPicking();
        if (mail.Count > 0)
            Shell.Go(new MovePickerViewModel(Shell, mail));
    }

    /// <summary>What the list is narrowed to, picked above it; kept until it's changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAll), nameof(ShowsUnread), nameof(ShowsFlagged), nameof(ShowsWithFiles))]
    public partial MailFilter Filter { get; set; }

    public bool ShowsAll => Filter == MailFilter.All;
    public bool ShowsUnread => Filter == MailFilter.Unread;
    public bool ShowsFlagged => Filter == MailFilter.Important;
    public bool ShowsWithFiles => Filter == MailFilter.Attachments;

    partial void OnFilterChanged(MailFilter value)
    {
        StopPicking();
        noOlder = false;
        Reload().Forget("Narrowing the mail list");
    }

    [RelayCommand]
    private void ShowOnly(MailFilter filter) => Filter = filter;

    /// <summary>The order of the list, picked above it and kept for every mail list on the phone (<see cref="PhoneMailOrder"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OrderText), nameof(SortsNewest), nameof(SortsOldest), nameof(SortsUnread), nameof(SortsSender))]
    public partial MailOrder Order { get; private set; }

    public string OrderText => MailOrders.Label(Order);
    public bool SortsNewest => Order == MailOrder.Newest;
    public bool SortsOldest => Order == MailOrder.Oldest;
    public bool SortsUnread => Order == MailOrder.UnreadFirst;
    public bool SortsSender => Order == MailOrder.Sender;

    /// <summary>The orders are offered where the filters were.</summary>
    [ObservableProperty] public partial bool IsSorting { get; private set; }

    [RelayCommand]
    private void ChooseOrder() => IsSorting = !IsSorting;

    [RelayCommand]
    private async Task SortBy(MailOrder order)
    {
        IsSorting = false;
        if (order == Order)
            return;
        PhoneMailOrder.Set(Services, order);
        noOlder = false;
        await Reload();
    }

    // What the mail server found that isn't on the phone, for the words now in the search box.
    private IReadOnlyList<MailSummary> serverFound = [];
    private bool askedServer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAskServer))]
    public partial bool IsAskingServer { get; private set; }

    /// <summary>Under what was found on the phone: the rest of the mail is on the server.</summary>
    public bool CanAskServer => IsSearching && !askedServer && !IsAskingServer;

    /// <summary>Looks for the words in every mail on the server, in every folder but Trash and Junk.</summary>
    [RelayCommand]
    public async Task SearchServer()
    {
        var words = Search.Trim();
        if (words.Length == 0 || IsAskingServer)
            return;
        IsAskingServer = true;
        try
        {
            var accounts = await Task.Run(() => Shown.Select(s => s.Account).ToList());
            var found = new List<MailSummary>();
            var worked = await Busy(async () =>
            {
                // One that can't be reached doesn't hide what the others found; the first problem is said beside it.
                MailException? first = null;
                foreach (var asked in accounts.Select(a => Services.SearchServerAsync(a, words)).ToList())
                {
                    try
                    {
                        found.AddRange(await asked);
                    }
                    catch (MailException e)
                    {
                        first ??= e;
                    }
                }

                if (first is not null)
                    throw first;
            });
            // Other words were typed meanwhile: these aren't theirs.
            if (Search.Trim() != words)
                return;
            askedServer = worked;
            serverFound = found;
            if (worked)
                Say("");
            await Find(words, typed: false);
        }
        finally
        {
            IsAskingServer = false;
            OnPropertyChanged(nameof(CanAskServer));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    partial void OnIsSearchingChanged(bool value) => OnPropertyChanged(nameof(CanAskServer));
}

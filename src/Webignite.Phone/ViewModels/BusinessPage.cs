using CommunityToolkit.Mvvm.Input;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// A screen showing what came over from the PC (clients, quotes, invoices): shown at once from the phone, then
/// brought up to date from the sync server when it's been a while.
/// </summary>
public abstract partial class BusinessPage(PhoneShell shell) : PhonePage(shell)
{
    public override async Task ShownAsync()
    {
        await ReloadAsync();
        if (PhoneBusiness.Due(Services.Sync.State.LastSynced, Services.Now))
            await Refresh();
    }

    public override Task PrepareAsync() => ReloadAsync();

    public override Task CameBackAsync() => ShownAsync();

    /// <summary>
    /// Reads what the screen shows from the phone, away from the thread that draws it, as unlocking a few hundred
    /// quotes and invoices takes a while; hands back what puts it on the screen.
    /// </summary>
    protected abstract Action Read();

    /// <summary>Something on it was changed on the phone: shown as it is now.</summary>
    internal void ShowAgain() => ReloadAsync().Forget("Showing a change");

    private int reading;

    /// <summary>The last reading; the tests wait for it.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    protected Task ReloadAsync() => Reading = ReadAndShowAsync();

    private async Task ReadAndShowAsync()
    {
        var mine = ++reading;
        var show = await Task.Run(Read);
        if (mine == reading)
            show();
    }

    private Task? refreshing;

    /// <summary>
    /// Pull to refresh, and Try again: brings what changed on the PC, then shows it. Asked again while one runs (the
    /// one started on opening the page), that one is waited for rather than skipped.
    /// </summary>
    [RelayCommand]
    public Task Refresh() => refreshing is { IsCompleted: false } running ? running : refreshing = RefreshNowAsync();

    private async Task RefreshNowAsync()
    {
        IsBusy = true;
        try
        {
            var result = await Services.SyncBusinessAsync();
            Say(result.Problem ?? "", problem: result.Problem is not null);
        }
        finally
        {
            IsBusy = false;
        }
        await ReloadAsync();
        OnPropertyChanged(nameof(Subtitle));
        Shell.SayNotDone();
    }

    /// <summary>"Updated at 14:32", under the title, so it's plain how fresh it is.</summary>
    public override string? Subtitle => Services.Sync.State.LastSynced is { } at
        ? "Updated at " + at.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture)
        : null;
}

using CommunityToolkit.Mvvm.Input;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// A screen showing what came over from the PC (clients, quotes, invoices): shown at once from the phone, then
/// brought up to date from the sync server when it's been a while. Nothing on it is changed from the phone.
/// </summary>
public abstract partial class BusinessPage(PhoneShell shell) : PhonePage(shell)
{
    public override async Task ShownAsync()
    {
        Reload();
        if (PhoneBusiness.Due(Services.Sync.State.LastSynced, Services.Now))
            await Refresh();
    }

    /// <summary>Shows what's on the phone now.</summary>
    protected abstract void Reload();

    /// <summary>Pull to refresh, and Try again: brings what changed on the PC, then shows it.</summary>
    [RelayCommand]
    public async Task Refresh()
    {
        if (IsBusy)
            return;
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
        Reload();
        OnPropertyChanged(nameof(Subtitle));
    }

    /// <summary>"Updated at 14:32", under the title, so it's plain how fresh it is.</summary>
    public override string? Subtitle => Services.Sync.State.LastSynced is { } at
        ? "Updated at " + at.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture)
        : null;
}

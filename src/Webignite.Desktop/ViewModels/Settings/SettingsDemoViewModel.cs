using CommunityToolkit.Mvvm.Input;
using Webignite.Data;

namespace Webignite.Desktop.ViewModels;

// Settings, Demo data: switch between the real data and the demo, which lives in a folder of its own. Switching
// restarts Webignite, the same way restoring a backup does, so open work is saved first.
public sealed partial class SettingsDemoViewModel(AppServices services) : ViewModelBase
{
    public bool IsDemo => services.IsDemo;

    public string State => IsDemo
        ? "Webignite is showing demo data: two invented companies, their diary, mail, quotes, invoices and card spends. Nothing connects to Xero, mail or anything else real, and nothing is sent."
        : "Demo data fills Webignite with two invented companies, their diary, mail, quotes, invoices and card spends, to show what it does. It is kept in a folder of its own; your own data is left exactly as it is.";

    public string SwitchText => IsDemo ? "Back to my own data" : "Show demo data";

    /// <summary>The showcase tour shows its keys faintly in a corner; off for a clean recording.</summary>
    public bool TourShowsKeys
    {
        get => services.Settings.TourShowsKeys;
        set
        {
            services.Settings.TourShowsKeys = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Why the tour didn't start, shown under its button.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] public partial string TourMessage { get; private set; } = "";

    /// <summary>Plays the showcase tour over the window: on demo data only, as it shows the invented companies.</summary>
    [RelayCommand]
    private void PlayTour()
    {
        if (Showcase.ShowcaseTour.Refusal(services) is { } refused)
        {
            TourMessage = refused;
            return;
        }
        TourMessage = "";
        services.Go.PlayTour();
    }

    /// <summary>Set by tests and the screenshot tool, which have no app to restart.</summary>
    internal Action<bool>? Switched { get; set; }

    [RelayCommand]
    private void Switch()
    {
        DataPaths.UseDemo(!IsDemo);
        if (Switched is { } told)
        {
            told(!IsDemo);
            return;
        }
        App.RestartAfterExit = true;
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow?.Close(); // the usual way out, so open work is saved first
    }
}

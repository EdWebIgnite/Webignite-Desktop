using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Layout;

namespace Webignite.Desktop.ViewModels;

// The back arrow, as a browser's: one step back each time through the pages and what was open on them, in the order
// they were visited, and forward again. Kept for as long as the app is open (PlaceTrail in Core).
public partial class MainViewModel
{
    private readonly PlaceTrail trail = new();
    private PageHost? watched;
    private bool stepping, looking;

    /// <summary>Somewhere to go back to: the arrow is greyed out when there isn't.</summary>
    public bool CanStepBack => trail.CanGoBack;

    public bool CanStepForward => trail.CanGoForward;

    /// <summary>Back to the place before this one, whichever page it is on.</summary>
    public bool StepBack() => Step(trail.Back);

    /// <summary>Forward again after going back.</summary>
    public bool StepForward() => Step(trail.Forward);

    [RelayCommand]
    private void Back() => StepBack();

    /// <summary>The page on screen changed: its changes are followed, for what is opened on it.</summary>
    private void WatchPlace(PageHost? host)
    {
        if (watched is { IsBuilt: true } before)
            before.Page.PropertyChanged -= SpotMayHaveChanged;
        watched = host;
        if (host is not null)
            host.Page.PropertyChanged += SpotMayHaveChanged;
        LookAgain();
    }

    private void SpotMayHaveChanged(object? sender, PropertyChangedEventArgs e) => LookAgain();

    // Once what is happening is over: opening an invoice from a mail goes to Invoices and then opens it, which is one place.
    private void LookAgain()
    {
        if (stepping || looking)
            return;
        looking = true;
        Dispatcher.UIThread.Post(() =>
        {
            looking = false;
            NotePlace();
        }, DispatcherPriority.Background);
    }

    private void NotePlace()
    {
        if (stepping || PlaceNow() is not { } place)
            return;
        trail.Visit(place);
        OnPropertyChanged(nameof(CanStepBack));
        OnPropertyChanged(nameof(CanStepForward));
    }

    private AppPlace? PlaceNow() => Current is { } host ? new AppPlace(PlaceName(host), (host.Page as IHasSpot)?.Spot ?? "") : null;

    private static string PlaceName(PageHost host) => host.IsMain ? host.Key.ToString() : $"{host.Key}:{host.Id}";

    private bool Step(Func<Func<AppPlace, bool>, bool> go)
    {
        NotePlace();
        stepping = true;
        try
        {
            return go(ShowPlace);
        }
        finally
        {
            stepping = false;
            OnPropertyChanged(nameof(CanStepBack));
            OnPropertyChanged(nameof(CanStepForward));
        }
    }

    // A copy of a page closed since, or now in a window of its own, is shown in the page's copy here instead.
    private bool ShowPlace(AppPlace place)
    {
        if (!Enum.TryParse<Page>(place.Page.Split(':')[0], out var key) || Modules.FirstOrDefault(m => m.Key == key) is not { } module || module.IsOff(services.Settings))
            return false;
        var host = Open.FirstOrDefault(h => h.Module == module && PlaceName(h) == place.Page && !IsElsewhere(h)) ?? LastUsed(module);
        if (host.Page is IHasSpot page)
        {
            if (page.Spot != place.Spot && !page.ShowSpot(place.Spot))
                return false;
        }
        else if (host == Current)
            return false;
        if (host != Current)
            Current = host;
        return true;
    }
}

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Webignite.Desktop.Showcase;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

// The showcase tour and the demo walkthrough: played over the window, maximised, on demo data only. Its overlay and the tour itself are made
// when it starts and let go when it ends.
public partial class MainWindow
{
    private ShowcaseTour? tour;

    private void WireTour(AppServices services, MainViewModel main) =>
        services.Go.PlayTourAction = () => PlayTour(services, main, TourClock.Real, countdown: false);

    /// <summary>
    /// Starts the tour, unless one is playing or this isn't demo data (then a note says why). Returns the tour, or
    /// null. The clock is the real one in the app; tests and the screenshot tool pass a fast one.
    /// </summary>
    public ShowcaseTour? PlayTour(AppServices services, MainViewModel main, TourClock clock, bool countdown, bool walkthrough = false)
    {
        if (tour is not null)
            return tour;
        if (ShowcaseTour.Refusal(services) is { } refused)
        {
            services.ShowNote?.Invoke("The tour needs demo data", refused, null);
            return null;
        }
        var wasState = WindowState;
        WindowState = WindowState.Maximized;
        var playing = walkthrough
            ? new ShowcaseTour(main, services, clock, () => TourHost, Webignite.Core.Showcase.WalkthroughScript.Steps, waits: true)
            : new ShowcaseTour(main, services, clock, () => TourHost);
        tour = playing;
        TourHost.Content = new TourOverlay { DataContext = playing };
        AddHandler(KeyDownEvent, TourKeys, RoutingStrategies.Tunnel);
        playing.Ended += () =>
        {
            RemoveHandler(KeyDownEvent, TourKeys);
            TourHost.Content = null;
            tour = null;
            WindowState = wasState;
        };
        playing.RunAsync(countdown).Forget("Playing the showcase tour", tell: true);
        return playing;
    }

    // While the tour plays it takes Space, the arrows, Esc and H before the page sees them.
    private void TourKeys(object? sender, KeyEventArgs e)
    {
        if (tour is { } playing && playing.HandleKey(e.Key))
            e.Handled = true;
    }
}

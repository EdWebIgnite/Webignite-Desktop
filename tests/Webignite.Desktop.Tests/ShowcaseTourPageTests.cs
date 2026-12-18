using Webignite.Desktop.Showcase;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The walkthrough's player keeps to demo data: it never plays over the person's own.</summary>
public sealed class ShowcaseTourPageTests
{
    [Fact]
    public Task It_refuses_to_play_outside_demo_data() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Assert.NotNull(ShowcaseTour.Refusal(app.Services));

        var main = new MainViewModel(app.Services);
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 860 };
        window.Show();
        string? told = null;
        app.Services.ShowNote = (title, _, _) => told = title;
        Assert.Null(window.PlayTour(app.Services, main, TourClock.Fast, countdown: false));
        Assert.Equal("The walkthrough needs demo data", told);
        window.Close();

        var demo = AppServices.ForDemo(app.Store);
        Assert.Null(ShowcaseTour.Refusal(demo));
    });
}

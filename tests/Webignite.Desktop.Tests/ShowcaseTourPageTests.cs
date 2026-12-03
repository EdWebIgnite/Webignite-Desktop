using Avalonia.Controls;
using Avalonia.Threading;
using Webignite.Core.Showcase;
using Webignite.Desktop.Showcase;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The showcase tour played headless on the demo with a fast clock: it opens its pages, says its words and finds what it outlines.</summary>
public sealed class ShowcaseTourPageTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public void Every_step_names_a_page_an_action_and_a_kind_of_control_the_app_has()
    {
        var controls = typeof(MainWindow).Assembly.GetTypes().Where(t => typeof(Control).IsAssignableFrom(t)).Select(t => t.Name).ToHashSet();
        Assert.All(TourScript.Steps.Where(s => !s.IsCard), step =>
        {
            Assert.True(Enum.TryParse<Page>(step.Page, out _), step.Page);
            if (step.Do is { } key)
                Assert.True(TourActions.All.ContainsKey(key), key);
            if (step.Target is { } target && target.StartsWith("type:", StringComparison.Ordinal))
                Assert.Contains(target[5..], controls);
        });
    }

    [Fact]
    public Task The_tour_refuses_to_play_outside_demo_data() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Assert.NotNull(ShowcaseTour.Refusal(app.Services));
        var settings = new SettingsViewModel(app.Services);
        settings.Demo.PlayTourCommand.Execute(null);
        Assert.Contains("only on demo data", settings.Demo.TourMessage, StringComparison.Ordinal);
        settings.Dispose();

        var main = new MainViewModel(app.Services);
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 860 };
        window.Show();
        string? told = null;
        app.Services.ShowNote = (title, _, _) => told = title;
        Assert.Null(window.PlayTour(app.Services, main, TourClock.Fast, countdown: false));
        Assert.Equal("The tour needs demo data", told);
        window.Close();

        var demo = AppServices.ForDemo(app.Store);
        Assert.Null(ShowcaseTour.Refusal(demo));
    });

    [Fact]
    public Task The_tour_plays_on_the_demo_opening_its_pages_with_its_captions() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Services.Settings.PaTools = true; // the demo and its tour belong to the personal assistant tools
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes
        demo.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off };
        DemoLoader.LoadIfEmpty(demo, Today);
        var main = new MainViewModel(demo);
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 860 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var seen = new List<(Page Page, string Caption)>();
        var tour = window.PlayTour(demo, main, TourClock.Fast, countdown: false)!;
        Assert.NotNull(tour);
        tour.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShowcaseTour.IsStep) && tour.IsStep)
                seen.Add((main.Selected.Key, tour.Caption));
        };
        var ended = new TaskCompletionSource();
        tour.Ended += ended.SetResult;
        Assert.Same(tour, window.PlayTour(demo, main, TourClock.Fast, countdown: false)); // one at a time
        await ended.Task.WaitAsync(TimeSpan.FromMinutes(3));

        var steps = TourScript.Steps;
        var expected = steps.Where(s => !s.IsCard).ToList();
        Assert.Equal(steps.Count, tour.Shown.Count);
        Assert.Equal(expected.Count, seen.Count);
        // The first few: Overview twice, then My day, each with its own caption.
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(expected[i].Caption, seen[i].Caption);
            Assert.Equal(MainViewModel.NowIn(Enum.Parse<Page>(expected[i].Page!)), seen[i].Page);
        }
        Assert.Equal(Page.Overview, seen[0].Page);
        Assert.Equal(Page.Home, seen[2].Page);
        // Every step's caption and page came up, in order.
        Assert.Equal(expected.Select(s => s.Caption), seen.Select(s => s.Caption));
        Assert.Equal(expected.Select(s => MainViewModel.NowIn(Enum.Parse<Page>(s.Page!))), seen.Select(s => s.Page));
        // Every outline was found on screen, and the window is left as it was, with the overlay gone.
        Assert.Empty(tour.Missed);
        Assert.False(tour.IsRunning);
        Assert.Null(window.FindControl<ContentControl>("TourHost")!.Content);
        Assert.Equal(Page.Overview, main.Selected.Key);
        window.Close();
    });

    [Fact]
    public Task The_keys_pause_skip_go_back_and_stop() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes
        DemoLoader.LoadIfEmpty(demo, Today);
        var main = new MainViewModel(demo);
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 860 };
        window.Show();
        var tour = window.PlayTour(demo, main, TourClock.Fast, countdown: false)!;
        var ended = new TaskCompletionSource();
        tour.Ended += ended.SetResult;

        Assert.True(tour.HandleKey(Avalonia.Input.Key.Space));
        Assert.True(tour.IsPaused);
        Assert.True(tour.HandleKey(Avalonia.Input.Key.Right));
        for (var i = 0; i < 200 && tour.Index < 1; i++)
            await Task.Delay(5);
        Assert.Equal(1, tour.Index);
        Assert.True(tour.HandleKey(Avalonia.Input.Key.Left));
        for (var i = 0; i < 200 && tour.Index > 0; i++)
            await Task.Delay(5);
        Assert.Equal(0, tour.Index);
        var keys = tour.ShowKeys;
        Assert.True(tour.HandleKey(Avalonia.Input.Key.H));
        Assert.NotEqual(keys, tour.ShowKeys);
        Assert.False(tour.HandleKey(Avalonia.Input.Key.A));
        Assert.True(tour.HandleKey(Avalonia.Input.Key.Escape));
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(tour.IsRunning);
        window.Close();
    });
}

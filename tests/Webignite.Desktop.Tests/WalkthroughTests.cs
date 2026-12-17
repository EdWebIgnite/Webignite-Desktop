using Avalonia.Controls;
using Avalonia.Threading;
using Webignite.Core.Showcase;
using Webignite.Desktop.Showcase;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The demo walkthrough on the web studio: it waits for Next on each step, opens its pages and finds what it outlines.</summary>
public sealed class WalkthroughTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public void Every_step_names_a_page_an_action_and_a_kind_of_control_the_app_has()
    {
        var controls = typeof(MainWindow).Assembly.GetTypes().Where(t => typeof(Control).IsAssignableFrom(t)).Select(t => t.Name).ToHashSet();
        Assert.All(WalkthroughScript.Steps.Where(s => !s.IsCard), step =>
        {
            Assert.True(Enum.TryParse<Page>(step.Page, out _), step.Page);
            if (step.Do is { } key)
                Assert.True(TourActions.All.ContainsKey(key), key);
            if (step.Target is { } target && target.StartsWith("type:", StringComparison.Ordinal))
                Assert.Contains(target[5..], controls);
        });
        // No web tools, and no em dashes in what's said.
        Assert.DoesNotContain(WalkthroughScript.Steps, s => s.Page is "SiteCheck" or "Crawler" or "Domains");
        Assert.DoesNotContain(WalkthroughScript.Steps, s => s.Caption.Contains('\u2014') || (s.Heading ?? "").Contains('\u2014'));
    }

    [Fact]
    public Task The_walkthrough_waits_for_next_on_each_step_and_shows_every_page() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes
        DemoLoader.LoadStudio(demo, Today, DateTimeOffset.Now);
        demo.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off };
        var main = new MainViewModel(demo);
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 860 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var tour = window.PlayTour(demo, main, TourClock.Fast, countdown: false, walkthrough: true)!;
        Assert.True(tour.Waits);
        var ended = new TaskCompletionSource();
        tour.Ended += ended.SetResult;

        // It stays on the first step until Next.
        await Task.Delay(200);
        Assert.Equal(0, tour.Index);
        Assert.True(tour.IsCard);

        var seen = new List<string>();
        tour.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShowcaseTour.IsStep) && tour.IsStep)
                seen.Add(tour.Caption);
        };
        var steps = WalkthroughScript.Steps;
        for (var step = 1; step <= steps.Count; step++)
        {
            tour.NextStepCommand.Execute(null);
            for (var i = 0; i < 2000 && tour.IsRunning && tour.Shown.Count <= step; i++)
                await Task.Delay(5);
        }
        await ended.Task.WaitAsync(TimeSpan.FromMinutes(3));

        Assert.Equal(steps.Where(s => !s.IsCard).Select(s => s.Caption), seen);
        Assert.Empty(tour.Missed);
        Assert.False(tour.IsRunning);
        Assert.Null(window.FindControl<ContentControl>("TourHost")!.Content);
        window.Close();
    });

    [Fact]
    public Task Play_runs_it_on_by_itself_and_a_clicker_steps_it() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadStudio(demo, Today, DateTimeOffset.Now);
        var main = new MainViewModel(demo);
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 860 };
        window.Show();
        var tour = window.PlayTour(demo, main, TourClock.Fast, countdown: false, walkthrough: true)!;
        var ended = new TaskCompletionSource();
        tour.Ended += ended.SetResult;

        Assert.True(tour.HandleKey(Avalonia.Input.Key.PageDown));
        for (var i = 0; i < 400 && tour.Index < 1; i++)
            await Task.Delay(5);
        Assert.Equal(1, tour.Index);
        Assert.True(tour.HandleKey(Avalonia.Input.Key.PageUp));
        for (var i = 0; i < 400 && tour.Index > 0; i++)
            await Task.Delay(5);
        Assert.Equal(0, tour.Index);

        Assert.Equal("Play", tour.PlayText);
        Assert.True(tour.HandleKey(Avalonia.Input.Key.Space));
        Assert.True(tour.IsPlaying);
        Assert.Equal("Pause", tour.PlayText);
        for (var i = 0; i < 2000 && tour.Index < 3; i++)
            await Task.Delay(5);
        Assert.True(tour.Index >= 3);

        tour.StopTourCommand.Execute(null);
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(tour.IsRunning);
        window.Close();
    });

    [Fact]
    public Task Settings_opens_it_in_a_copy_of_its_own() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var settings = new SettingsViewModel(app.Services);
        var opened = 0;
        settings.OpenWalkthrough = () => ++opened > 1;
        settings.StartWalkthroughCommand.Execute(null);
        Assert.Contains("couldn't open", settings.WalkthroughMessage, StringComparison.Ordinal);
        settings.StartWalkthroughCommand.Execute(null);
        Assert.Equal("", settings.WalkthroughMessage);
        Assert.Equal(2, opened);
        settings.Dispose();
    });
}

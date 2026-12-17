using Webignite.Core.Layout;
using Webignite.Core.Search;
using Webignite.Core.Time;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Settings, Features: a feature switched off is hidden everywhere and comes back whole when switched on.</summary>
public sealed class FeatureSwitchTests
{
    [Fact]
    public Task Time_switched_off_leaves_the_menus_search_and_its_page_and_comes_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        var settings = new SettingsViewModel(app.Services);
        var time = main[Page.Time];
        var row = settings.Features.Rows.Single(r => r.Title == "Time");
        bool Found()
        {
            main.Search.Show();
            main.Search.Query = "Time";
            return main.Search.Results.Any(h => h.Kind == HitKind.Page && h.Title == "Time");
        }

        // On after an update: nothing to switch on first.
        Assert.True(row.IsOn);
        Assert.False(main.Sidebar.Hides(time));
        Assert.True(Found());
        main.Selected = time;

        row.IsOn = false;

        Assert.False(app.Services.Settings.Features.Has(Feature.Time));
        Assert.True(main.Sidebar.Hides(time));
        Assert.DoesNotContain(main.DrawerPart.For(AppArea.Planner), i => i.Title == "Time");
        Assert.False(Found());
        // The page on screen went back to Overview, and a link to Time doesn't open it.
        Assert.Equal(Page.Overview, main.Selected.Key);
        main.Selected = time;
        Assert.Equal(Page.Overview, main.Selected.Key);
        Assert.False(main.ShowsTime);

        row.IsOn = true;

        Assert.False(main.Sidebar.Hides(time));
        Assert.True(Found());
        main.Selected = time;
        Assert.Equal(Page.Time, main.Selected.Key);
    });

    [Fact]
    public Task Switching_time_off_stops_a_running_timer_and_keeps_its_time_and_entries() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        app.Services.Store.SaveTime(new TimeEntry { Id = "t1", Date = new DateOnly(2026, 12, 1), Minutes = 90, Note = "Homepage" });
        app.Services.Timer.Start(new RunningTimer { Started = DateTimeOffset.Now.AddMinutes(-20), Note = "Layout" });

        app.Services.Settings.Features = app.Services.Settings.Features.With(Feature.Time, on: false);

        Assert.False(app.Services.Timer.IsRunning);
        var kept = app.Services.Store.ListTime(DateOnly.MinValue, DateOnly.MaxValue);
        Assert.Contains(kept, e => e.Id == "t1");
        Assert.Contains(kept, e => e.Note == "Layout");
    });

    [Fact]
    public Task The_timer_widget_is_left_out_while_time_is_off_and_kept_on_the_page() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var overview = new OverviewViewModel(app.Services);
        overview.AddWidgetsCommand.Execute(null);
        overview.Board!.AddWidget(WidgetKind.Timer);
        overview.Board.AddWidget(WidgetKind.Note);

        app.Services.Settings.Features = app.Services.Settings.Features.With(Feature.Time, on: false);
        var off = new OverviewViewModel(app.Services);
        Assert.False(off.Board!.Shows(WidgetKind.Timer));
        Assert.Equal([WidgetKind.Note], off.Board.Widgets.Select(w => w.Kind));

        app.Services.Settings.Features = app.Services.Settings.Features.With(Feature.Time, on: true);
        var on = new OverviewViewModel(app.Services);
        Assert.Equal([WidgetKind.Timer, WidgetKind.Note], on.Board!.Widgets.Select(w => w.Kind));
    });

    [Fact]
    public Task The_client_page_drops_rates_and_time_while_time_is_off() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Features = app.Services.Settings.Features.With(Feature.Time, on: false);
        var client = app.Services.Clients.Add("Kloof Street Bakery");
        var page = new ClientDetailViewModel(client, isNew: false, app.Services, () => { });

        Assert.False(page.ShowsTime);
        Assert.Equal("Projects", page.ProjectsTitle);
        Assert.DoesNotContain("time", page.ProjectsSummary, StringComparison.OrdinalIgnoreCase);
    });
}

using Webignite.Core.Alerts;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 9: the sweep run on the demo tells what it finds once, and Overview and My day show it.</summary>
public sealed class SweepWatchTests
{
    [Fact]
    public Task A_sweep_on_the_demo_tells_once_and_overview_lists_it() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        var notes = new List<string>();
        demo.ShowNote = (title, _, _) => notes.Add(title);

        var found = demo.Sweep.Run(DateTimeOffset.Now, sweeping: true, tellEvenIfQuiet: true);

        Assert.NotEmpty(found);
        Assert.Contains(found, a => a.Kind == AlertKind.Diary && a.Urgent); // the demo's clash today
        Assert.Single(notes);
        Assert.Equal(found.Count, demo.Settings.SweepFound.Told.Count);

        demo.Sweep.Run(DateTimeOffset.Now.AddMinutes(1), sweeping: true, tellEvenIfQuiet: true);
        Assert.Single(notes); // nothing new, nothing told again

        var overview = new OverviewViewModel(demo);
        Assert.True(overview.HasSweep);
        Assert.True(overview.SweepRows[0].Urgent);
        overview.Dispose();
    });

    [Fact]
    public Task Nothing_is_told_while_the_sweep_is_off() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var notes = 0;
        app.Services.ShowNote = (_, _, _) => notes++;
        app.Services.Settings.Sweep = new SweepSettings { On = false };
        app.Services.Sweep.Tick(DateTimeOffset.Now);
        Assert.Equal(0, notes);
        Assert.Empty(app.Services.Settings.SweepFound.Alerts);
    });
}

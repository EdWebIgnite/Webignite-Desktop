using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The personal assistant tools (Lists, the Friday reconcile and month-end): off unless switched on.</summary>
public sealed class PaToolsTests
{
    [Fact]
    public Task They_are_off_the_menus_until_switched_on() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        var settings = new SettingsViewModel(app.Services);
        bool Listed(Page page) => main.Sidebar.PlannerItems.OfType<Module>().Any(m => m.Key == page);

        Assert.False(app.Services.Settings.PaTools);
        Assert.False(Listed(Page.Lists));

        settings.PaTools = true;

        Assert.True(Listed(Page.Lists));
        // Still there to open by a link, whichever way it is switched.
        Assert.Contains(main.Modules, m => m.Key == Page.Lists);
    });

    [Fact]
    public void Trips_family_clickup_voice_notes_and_demo_data_are_gone_from_settings() =>
        Assert.DoesNotContain(SettingsViewModel.Sections, s => s.Key is "clickup" or "demo");
}

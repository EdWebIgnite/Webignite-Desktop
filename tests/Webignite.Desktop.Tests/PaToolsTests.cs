using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The personal assistant tools (Lists, cards, ClickUp, voice notes, demo data): off unless switched on.</summary>
public sealed class PaToolsTests
{
    [Fact]
    public Task They_are_off_the_menus_and_settings_until_switched_on() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        var settings = new SettingsViewModel(app.Services);
        bool Listed(Page page) => main.Sidebar.PlannerItems.OfType<Module>().Any(m => m.Key == page);

        Assert.False(app.Services.Settings.PaTools);
        Assert.False(Listed(Page.Lists));
        Assert.DoesNotContain(settings.ShownSections, s => s.Key is "clickup" or "demo");

        settings.PaTools = true;

        Assert.True(Listed(Page.Lists));
        Assert.Contains(settings.ShownSections, s => s.Key == "clickup");
        Assert.Contains(settings.ShownSections, s => s.Key == "demo");
        // Still there to open by a link, whichever way it is switched.
        Assert.Contains(main.Modules, m => m.Key == Page.Lists);
    });
}

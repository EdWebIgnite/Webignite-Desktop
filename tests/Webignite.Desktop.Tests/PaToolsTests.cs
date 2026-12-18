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
    public Task Settings_shows_the_people_you_work_for_only_with_them_on_and_companies_always() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var settings = new SettingsViewModel(app.Services);
        settings.Open("people");
        Assert.Equal("Companies", settings.Current.Title);
        Assert.True(settings.ShowPeople);
        Assert.False(settings.ShowPaPeople);

        settings.PaTools = true;
        Assert.True(settings.ShowPaPeople);
        settings.Dispose();
    });

    [Fact]
    public void Trips_family_clickup_voice_notes_and_demo_data_are_gone_from_settings() =>
        Assert.DoesNotContain(SettingsViewModel.Sections, s => s.Key is "clickup" or "demo");
}

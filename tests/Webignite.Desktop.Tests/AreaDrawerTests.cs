using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The drawers under the tabs across the top: each holds its area's pages, and picking one opens it.</summary>
public sealed class AreaDrawerTests
{
    [Fact]
    public Task Each_drawer_holds_its_areas_pages_in_the_order_the_area_lists_them() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        string[] Titles(AppArea area) => [.. main.DrawerPart.For(area).Select(i => i.Title)];

        Assert.Equal(["Clients", "Quotes", "Invoices", "Money", "Recurring", "Studio"], Titles(AppArea.Business));
        // Time is tucked away: off the ribbon, still under More. Overview is a tab of its own, not on Planner's ribbon.
        Assert.Equal(["My day", "Projects", "Lists", "Calendar", "Briefs", "Find a time", "Renewals", "Templates", "My pages"], Titles(AppArea.Planner));
        // Trips and Family are personal assistant tools: on the ribbon only once they're switched on.
        app.Services.Settings.PaTools = true;
        Assert.Equal(["My day", "Projects", "Lists", "Calendar", "Briefs", "Find a time", "Trips", "Family", "Renewals", "Templates", "My pages"], Titles(AppArea.Planner));
        Assert.Equal(["Mail", "Contacts"], Titles(AppArea.Mail));
        Assert.Contains("Calculator", Titles(AppArea.Computer));
        // Mark-up is with the screen tools, next to Text from the screen.
        Assert.Equal(["Text from the screen", "Mark-up"], Titles(AppArea.Computer)[^2..]);
        Assert.Equal(["Browser and phone preview", "Site check", "Site crawler", "Page to PDF or picture", "Is a domain free?", "DNS records", "Web helpers", "QR code", "Smaller pictures", "Logos and brand sheet", "Social images", "Colours"],
            Titles(AppArea.Tools));
    });

    [Fact]
    public Task Picking_a_page_in_a_drawer_opens_it_and_closes_the_drawer() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);

        main.DrawerPart.Show(AppArea.Business);
        Assert.True(main.DrawerPart.IsOpen);
        main.DrawerPart.Items.Single(i => i.Title == "Invoices").OpenCommand.Execute(null);

        Assert.Equal(Page.Invoices, main.Selected.Key);
        Assert.False(main.DrawerPart.IsOpen);
    });

    [Fact]
    public Task The_middle_button_on_a_drawer_page_or_a_top_tab_opens_it_in_a_window_and_leaves_the_screen_as_it_was() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        var onScreen = main.Current;

        main.DrawerPart.Show(AppArea.Business);
        main.DrawerPart.Items.Single(i => i.Title == "Invoices").PopOut();

        Assert.Same(onScreen, main.Current);
        Assert.Contains(main.PoppedOut, h => h.Module.Key == Page.Invoices);
        Assert.False(main.DrawerPart.IsOpen);

        main.AreaTabs.Single(t => t.Area == AppArea.Mail).PopOut();
        Assert.Contains(main.PoppedOut, h => h.Module.Key == Page.Mail);
        Assert.Same(onScreen, main.Current);
    });

    [Fact]
    public Task The_dock_is_off_until_chosen_and_the_tabs_go_only_for_the_dock_alone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);

        Assert.Equal(Core.Layout.MenuPlaces.Top, app.Services.Settings.Appearance.Places);
        Assert.False(main.MenuPart.IsDockMenu);
        Assert.True(main.MenuPart.HasTopTabs);

        app.Services.Settings.Appearance = app.Services.Settings.Appearance with { Places = Core.Layout.MenuPlaces.Dock };
        Assert.True(main.MenuPart.IsDockMenu);
        Assert.False(main.MenuPart.HasTopTabs);

        app.Services.Settings.Appearance = app.Services.Settings.Appearance with { Places = Core.Layout.MenuPlaces.Both };
        Assert.True(main.MenuPart.IsDockMenu);
        Assert.True(main.MenuPart.HasTopTabs);
    });
}

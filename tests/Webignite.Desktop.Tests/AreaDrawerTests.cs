using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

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
        Assert.Equal(["My day", "Projects", "Calendar", "Briefs", "Find a time", "Renewals", "Templates", "My pages"], Titles(AppArea.Planner));
        // Lists is one of the personal assistant tools: on the ribbon only once they're switched on.
        app.Services.Settings.PaTools = true;
        Assert.Equal(["My day", "Projects", "Lists", "Calendar", "Briefs", "Find a time", "Renewals", "Templates", "My pages"], Titles(AppArea.Planner));
        Assert.Equal(["Mail", "Contacts"], Titles(AppArea.Mail));
        Assert.Contains("Calculator", Titles(AppArea.Computer));
        // Mark-up is with the screen tools, next to Text from the screen.
        Assert.Equal(["Text from the screen", "Mark-up"], Titles(AppArea.Computer)[^2..]);
        Assert.Equal(["Browser and phone preview", "Site check", "Site crawler", "Page to PDF or picture", "Is a domain free?", "DNS records", "Web helpers", "QR code", "Smaller pictures", "Logos and brand sheet", "Social images", "Colours"],
            Titles(AppArea.Tools));
    });

    [Fact]
    public Task A_tool_dragged_along_the_ribbon_stays_there_and_a_right_click_puts_the_order_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        var window = new MainWindow { DataContext = main, Width = 1700, Height = 800 };
        window.Show();
        app.Services.Go.To(Page.Files);
        Dispatcher.UIThread.RunJobs();
        string[] Titles() => [.. main.DrawerPart.RibbonItems.Select(i => i.Title)];
        var usual = Titles();
        Assert.Equal(["Files", "Notes", "PDF tools"], usual[..3]);
        Assert.False(main.DrawerPart.RibbonMoved);

        var ribbon = window.FindControl<ItemsControl>("Ribbon")!;
        Point On(int i, double across)
        {
            var at = ribbon.ContainerFromIndex(i)!;
            return at.TranslatePoint(new Point(at.Bounds.Width * across, at.Bounds.Height / 2), window)!.Value;
        }
        window.MouseDown(On(2, 0.5), MouseButton.Left);
        window.MouseMove(On(1, 0.5), RawInputModifiers.LeftMouseButton);
        window.MouseMove(On(0, 0.2), RawInputModifiers.LeftMouseButton);
        window.MouseUp(On(0, 0.2), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["PDF tools", "Files", "Notes", .. usual[3..]], Titles());
        Assert.Equal(Page.Files, main.Selected.Key);
        Assert.True(main.DrawerPart.RibbonItems.Single(i => i.Title == "Files").IsCurrent);
        // Kept: another tab and back, and the next time the app opens. Other tabs are as they were.
        app.Services.Go.To(Page.Invoices);
        Assert.Equal("Clients", Titles()[0]);
        app.Services.Go.To(Page.Files);
        Assert.Equal("PDF tools", Titles()[0]);
        Assert.Equal("PDF tools", new MainViewModel(app.Services).DrawerPart.For(AppArea.Computer)[0].Title);

        main.DrawerPart.UsualRibbonOrder();
        Assert.Equal(usual, Titles());
        Assert.Null(app.Services.Settings.Appearance.RibbonOrder);
        window.Close();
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

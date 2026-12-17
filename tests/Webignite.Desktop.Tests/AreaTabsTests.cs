using Webignite.Core.Layout;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>
/// The app in five areas: tabs across the top, a page of tiles for Business, Computer and Tools, and the menus as
/// the shortlist of what is pinned, grouped by the tabs.
/// </summary>
public sealed class AreaTabsTests
{
    private static List<Page> OnMenus(MainViewModel main) => [.. main.Sidebar.OnMenus().OfType<Module>().Where(m => !m.InPlanner).Select(m => m.Key)];

    [Fact]
    public Task There_are_five_tabs_and_the_menus_are_a_shortlist_in_the_tabs_order() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);

        Assert.Equal(["Mail", "Planner", "Business", "Computer", "Tools"], main.AreaTabs.Select(t => t.Title));
        // Overview is a tab of its own before them, and on the menus it is first, above the groups.
        Assert.Equal(["Overview", "Mail", "Planner", "Business", "Computer", "Tools"], main.TopTabs.Select(t => t.Title));
        Assert.IsType<Module>(main.Sidebar.OnMenus()[0]);
        Assert.Null(((Module)main.Sidebar.OnMenus()[0]).Group);
        Assert.Equal([Page.Overview, Page.Mail, Page.Billing, Page.Files, Page.Notes, Page.Settings], OnMenus(main));
        // Tools has nothing on the menus to start with (its tools are pinned from its page), so its heading waits too.
        Assert.Equal(["mail", "planner", "accounts", "computer", "end"], main.Sidebar.OnMenus().OfType<NavGroup>().Select(g => g.Key));
        Assert.Contains(main.Sidebar.OnMenus(), item => item is SectionLink);
        Assert.Empty(main.Sidebar.OnMenus().OfType<ToolLink>());
    });

    [Fact]
    public Task A_tab_opens_its_area_and_is_lit_while_a_page_of_that_area_is_open() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);

        main.AreaTabs.Single(t => t.Area == AppArea.Tools).PickCommand.Execute(null);
        Assert.Equal(Page.Tools, main.Selected.Key);
        Assert.Equal(AppArea.Tools, main.AreaTabs.Single(t => t.IsOn).Area);

        main.AreaTabs.Single(t => t.Area == AppArea.Planner).PickCommand.Execute(null);
        Assert.Equal(Page.Home, main.Selected.Key);
        main.Selected = main[Page.Calendar];
        Assert.Equal(AppArea.Planner, main.AreaTabs.Single(t => t.IsOn).Area);

        main.Selected = main[Page.Invoices];
        Assert.Equal(AppArea.Business, main.AreaTabs.Single(t => t.IsOn).Area);

        main.Selected = main[Page.Settings];
        Assert.DoesNotContain(main.AreaTabs, t => t.IsOn);

        // Overview lights its own tab and has no ribbon; a click on a tab still shows that tab's ribbon over it.
        main.Selected = main[Page.Overview];
        Assert.True(main.OverviewTab.IsOn);
        Assert.DoesNotContain(main.AreaTabs, t => t.IsOn);
        Assert.False(main.DrawerPart.HasRibbon);
        main.PeekArea(AppArea.Mail);
        Assert.False(main.OverviewTab.IsOn);
        Assert.True(main.DrawerPart.HasRibbon);
        Assert.Equal(Page.Overview, main.Selected.Key);
        // Planner's ribbon has no Overview now: it has a tab of its own.
        main.Selected = main[Page.Home];
        Assert.DoesNotContain(main.DrawerPart.RibbonItems, i => i.Page == Page.Overview);
        Assert.Contains(main.DrawerPart.RibbonItems, i => i.Page == Page.Calendar);
    });

    [Fact]
    public Task The_areas_own_pages_are_never_on_the_menus() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);

        foreach (var page in new[] { Page.Business, Page.Computer, Page.Tools })
        {
            Assert.True(main[page].IsArea);
            Assert.False(main.Sidebar.IsOnMenus(SidebarViewModel.KeyOf(page)));
            Assert.False(main.Sidebar.CanTakeOff(main[page]));
            main.Sidebar.ShowOnMenus(SidebarViewModel.KeyOf(page), true);
            Assert.DoesNotContain(main[page], main.Sidebar.OnMenus());
        }
    });

    [Fact]
    public Task Pinning_a_tile_puts_it_on_the_sidebar_and_it_is_still_there_next_time() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        main.Selected = main[Page.Computer];
        var computer = (AreaViewModel)main.Current.Page;
        var calculator = computer.Groups.SelectMany(g => g.Tiles).Single(t => t.Title == "Calculator");
        Assert.False(calculator.IsPinned);

        calculator.PinCommand.Execute(null);
        Assert.True(calculator.IsPinned);
        Assert.Equal(ToolKind.Calculator, main.Sidebar.OnMenus().OfType<ToolLink>().Single().Kind);

        // Taken off again, it goes back to living on its area's page only.
        calculator.PinCommand.Execute(null);
        Assert.False(calculator.IsPinned);
        Assert.Empty(main.Sidebar.OnMenus().OfType<ToolLink>());

        calculator.PinCommand.Execute(null);
        var again = new MainViewModel(app.Services);
        Assert.Equal(ToolKind.Calculator, again.Sidebar.OnMenus().OfType<ToolLink>().Single().Kind);
    });

    [Fact]
    public Task A_page_the_person_makes_goes_on_the_sidebar() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        Assert.DoesNotContain(Page.MyPages, OnMenus(main));

        main.Selected = main[Page.MyPages];
        var pages = (MyPagesViewModel)main.Current.Page;
        pages.NewPage();
        pages.EditName = "Monday";
        pages.Keep();

        Assert.Contains(Page.MyPages, OnMenus(main));
        Assert.Contains(main.Sidebar.Items.OfType<MyPageLink>(), link => link.Title == "Monday");
    });

    [Fact]
    public Task Someone_who_already_has_pages_of_their_own_keeps_them_on_the_sidebar() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.MyPages = [new MyPage { Id = "p1", Name = "Monday" }];
        var main = new MainViewModel(app.Services);

        Assert.Contains(Page.MyPages, OnMenus(main));
        Assert.Contains(main.Sidebar.Items.OfType<MyPageLink>(), link => link.Title == "Monday");
    });

    [Fact]
    public Task A_new_install_with_the_dock_has_everything_the_dock_starts_with() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Assert.Equal(MenuKind.Dock, app.Services.Settings.Appearance.Menu);
        app.Services.Settings.Appearance = app.Services.Settings.Appearance with { Places = MenuPlaces.Both };
        var main = new MainViewModel(app.Services);

        Assert.Equal(DockPages.Usual, main.MenuPart.Dock.Select(e => e.PageKey));
        Assert.Equal([Page.Overview, Page.Mail, Page.Billing, Page.Files, Page.Notes, Page.Settings], OnMenus(main));
    });

    [Fact]
    public Task Someone_who_uses_the_dock_keeps_what_is_on_it() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Appearance = app.Services.Settings.Appearance with { Menu = MenuKind.Dock, Dock = ["Overview", "Contacts", DockKeys.Tool("Calculator")] };
        var main = new MainViewModel(app.Services);

        Assert.Contains(Page.Contacts, OnMenus(main));
        Assert.Equal(ToolKind.Calculator, main.Sidebar.OnMenus().OfType<ToolLink>().Single().Kind);
        Assert.DoesNotContain(Page.Time, OnMenus(main));

        main.Selected = main[Page.Business];
        Assert.Equal("1 of these is pinned to the menu.", ((AreaViewModel)main.Current.Page).Summary); // Contacts is under Mail
    });

    [Fact]
    public Task The_bar_draws_its_tabs_itself_and_finds_the_one_under_a_click() => Ui.Run(() =>
    {
        var picked = new List<AppArea>();
        List<AreaTab> tabs = [.. Enum.GetValues<AppArea>().Select(area => new AreaTab(area, picked.Add))];
        var bar = new Webignite.Desktop.Controls.AreaBar { Tabs = tabs };
        bar.Measure(Avalonia.Size.Infinity);

        Assert.True(bar.DesiredSize.Width > 300 && bar.DesiredSize.Height > 20);
        Assert.Equal(AppArea.Mail, (bar.TabAt(new Avalonia.Point(5, 5)) as AreaTab)?.Area);
        Assert.Equal(AppArea.Tools, (bar.TabAt(new Avalonia.Point(bar.DesiredSize.Width - 5, 5)) as AreaTab)?.Area);
        Assert.Null(bar.TabAt(new Avalonia.Point(bar.DesiredSize.Width + 10, 5)));
    });

    [Fact]
    public Task A_PC_that_had_the_Menu_button_opens_with_the_dock() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Appearance = app.Services.Settings.Appearance with { Menu = MenuKind.Button, Places = MenuPlaces.Both };

        Assert.Equal(MenuKind.Dock, app.Services.Settings.Appearance.Menu);
        var main = new MainViewModel(app.Services);
        Assert.True(main.MenuPart.IsDockMenu);
    });

    [Fact]
    public Task Contacts_is_on_the_Mail_tab_only_and_keeps_the_ribbon_there() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);

        Assert.Contains(main.DrawerPart.For(AppArea.Mail), item => item.Page == Page.Contacts);
        Assert.DoesNotContain(main.DrawerPart.For(AppArea.Business), item => item.Page == Page.Contacts);
        main.Selected = main[Page.Mail];
        main.Selected = main[Page.Contacts];
        Assert.Equal(AppArea.Mail, main.DrawerPart.RibbonArea);
        Assert.Equal(AppArea.Mail, main.AreaTabs.Single(t => t.IsOn).Area);
    });

    [Fact]
    public Task The_menu_behind_More_has_a_column_for_each_tab_with_what_its_ribbon_has() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Appearance = app.Services.Settings.Appearance with { Places = MenuPlaces.Both };
        var main = new MainViewModel(app.Services);
        foreach (var entry in ToolCatalogue.All)
            main.Sidebar.ShowOnMenus(entry.MenuKey, true);

        main.MenuPart.ToggleMenuCommand.Execute(null);

        var columns = main.MenuPart.MenuColumns;
        Assert.Equal(["Overview", "Mail", "Planner", "Business", "Computer", "Tools", "Ignis"], columns.Select(c => c.Title));
        Assert.Equal("Overview", Assert.Single(columns[0].Entries).PageKey);
        foreach (var area in ToolCatalogue.TabOrder)
        {
            var column = columns.Single(c => c.Title == ToolCatalogue.AreaTitle(area));
            var ribbon = main.DrawerPart.For(area).Where(i => i.Title != "Templates").Select(i => i.Title).ToList();
            var listed = column.Entries.Where(e => !e.IsLink).Select(e => e.Title).ToList();
            // Accounts has one entry on the menus (Clients and billing); its ribbon shows that entry's five tabs, then Studio.
            if (area == AppArea.Business)
                Assert.Equal(["Clients and billing", "Studio"], listed);
            else if (area == AppArea.Planner)
            {
                // Time is tucked away: under More, but off the ribbon.
                Assert.Contains("Time", listed);
                Assert.Equal(ribbon, listed.Where(t => t != "Time"));
            }
            else
                Assert.Equal(ribbon, listed);
        }
        Assert.Contains(columns.Single(c => c.Title == "Planner").Entries, e => e.Item is ProjectLink { Kind: ProjectLinkKind.Templates });
    });
}

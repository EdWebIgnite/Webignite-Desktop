using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Layout;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The side menu as a person uses it: the real window, clicked with a mouse.</summary>
public sealed class SideMenuTests
{
    private static (MainWindow Window, MainViewModel Main) Open(TestApp app, double width = 1280, double height = 1400)
    {
        app.Services.ShowNote = (_, _, _) => { };
        app.Services.ShowWindowsNote = (_, _, _) => { };
        app.Services.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off, Places = MenuPlaces.Side };
        var main = new MainViewModel(app.Services);
        var window = new MainWindow { DataContext = main, Width = width, Height = height };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, main);
    }

    private static Point Middle(Control control, Window window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static void Click(Window window, Point at, MouseButton button = MouseButton.Left, RawInputModifiers keys = RawInputModifiers.None)
    {
        window.MouseMove(at, keys);
        window.MouseDown(at, button, keys);
        window.MouseUp(at, button, keys);
        Dispatcher.UIThread.RunJobs();
    }

    private static Control Row(ListBox list, object item) => list.ContainerFromItem(item) ?? throw new InvalidOperationException($"{item} isn't on the list");

    private static void Click(Window window, ListBox list, object item) => Click(window, Middle(Row(list, item), window));

    private static ListBox List(Window window, string name) => window.FindControl<ListBox>(name)!;

    private static Button Shown(Window window, Func<Button, bool> which) => window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && which(b));

    private static void Fold(Window window, MainViewModel main) =>
        Click(window, Middle(Shown(window, b => ReferenceEquals(b.Command, main.Sidebar.ToggleCommand)), window));

    private static string Showing(MainViewModel main) => main.Sidebar.IsFull ? "names" : main.Sidebar.IsIcons ? "icons" : main.Sidebar.IsHidden ? "away" : "nothing";

    [Fact] // X110
    public Task A_click_on_a_heading_folds_its_group_and_another_opens_it() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        var nav = List(window, "Nav");
        foreach (var group in main.Sidebar.Items.OfType<NavGroup>().Where(g => g.CanFold).ToList())
        {
            var before = main.Sidebar.Items.Count;
            Click(window, nav, group);
            Assert.False(group.IsOpen, group.Name);
            Assert.True(main.Sidebar.Items.Count < before, group.Name);
            Assert.Contains(group.Key, app.Services.Settings.Sidebar!.Folded); // kept for next time
            Click(window, nav, group);
            Assert.True(group.IsOpen, group.Name);
            Assert.Equal(before, main.Sidebar.Items.Count);
        }
        Assert.Equal(Page.Overview, main.Selected.Key); // folding opens nothing
        Assert.Same(main[Page.Overview], nav.SelectedItem);

        // The page on screen is marked again once its group is open.
        Click(window, nav, main[Page.Mail]);
        var mail = main.Sidebar.Items.OfType<NavGroup>().First(g => g.Key == "mail");
        Click(window, nav, mail);
        Assert.Null(nav.SelectedItem);
        Click(window, nav, mail);
        Assert.Same(main[Page.Mail], nav.SelectedItem);
        window.Close();
    });

    [Fact] // X111
    public Task The_button_and_ctrl_b_change_what_is_on_screen_every_time_at_any_width() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        List<string> seen = [Showing(main)];
        for (var i = 0; i < 3; i++)
        {
            Fold(window, main);
            seen.Add(Showing(main));
        }
        Assert.Equal(["names", "icons", "away", "names"], seen);

        window.Width = 800;
        Dispatcher.UIThread.RunJobs();
        seen = [Showing(main)];
        for (var i = 0; i < 2; i++)
        {
            Fold(window, main);
            seen.Add(Showing(main));
        }
        for (var i = 0; i < 2; i++)
        {
            window.KeyPress(Key.B, RawInputModifiers.Control, PhysicalKey.B, "b");
            Dispatcher.UIThread.RunJobs();
            seen.Add(Showing(main));
        }
        Assert.Equal(["icons", "away", "icons", "away", "icons"], seen);

        window.Width = 1280;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("names", Showing(main));
        window.Close();
    });

    [Fact] // X112
    public Task Planner_comes_back_after_going_back_from_it() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        var nav = List(window, "Nav");
        var planner = main.PlannerSection;
        for (var i = 0; i < 3; i++)
        {
            Click(window, nav, planner);
            Assert.True(main.Sidebar.IsPlanner);
            Assert.Same(main[Page.Home], List(window, "PlannerNav").SelectedItem);
            Click(window, Middle(Shown(window, b => ReferenceEquals(b.Command, main.Sidebar.BackCommand)), window));
            Assert.False(main.Sidebar.IsPlanner);
            Assert.Same(planner, nav.SelectedItem);
        }
        // The same by icons: a click on a Planner page, back, and the group it is in is marked.
        main.Sidebar.ShowOnMenus(SidebarViewModel.KeyOf(Page.MyPages), true);
        Fold(window, main);
        var icons = List(window, "NavIcons");
        main.SelectedNav = planner;
        Dispatcher.UIThread.RunJobs();
        Assert.Same(main[Page.Home], icons.SelectedItem);
        Click(window, icons, main[Page.Calendar]);
        Assert.Same(main[Page.Calendar], icons.SelectedItem);
        Click(window, icons, main.Sidebar.PlannerBack);
        Assert.False(main.Sidebar.IsPlanner);
        Assert.Same(planner.Group, icons.SelectedItem);
        window.Close();
    });

    [Fact] // X113
    public Task A_tool_opens_on_every_click_and_the_page_stays_marked() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        var opened = new List<ToolKind>();
        app.Services.Go.OpenToolAction = opened.Add;
        main.Sidebar.ShowOnMenus(SidebarViewModel.KeyOf(ToolKind.Calculator), true);
        Dispatcher.UIThread.RunJobs();
        var nav = List(window, "Nav");
        var calculator = main.Sidebar.Items.OfType<ToolLink>().Single();
        for (var i = 0; i < 3; i++)
            Click(window, nav, calculator);
        Assert.Equal([ToolKind.Calculator, ToolKind.Calculator, ToolKind.Calculator], opened);
        Assert.Same(main[Page.Overview], nav.SelectedItem);
        window.Close();
    });

    [Fact] // X117, X118
    public Task The_browser_every_page_and_an_update_are_on_the_side_menu() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        var opened = new List<ToolKind>();
        app.Services.Go.OpenToolAction = opened.Add;
        Click(window, Middle(Shown(window, b => ReferenceEquals(b.Command, main.OpenBrowserCommand)), window));
        Assert.Equal([ToolKind.Browser], opened);

        Click(window, Middle(Shown(window, b => ReferenceEquals(b.Command, main.MenuPart.ToggleMenuCommand)), window));
        Assert.True(main.MenuPart.IsMenuOpen);
        // Each area's page with everything in it, as there are no tabs to open it.
        var all = main.MenuPart.MenuColumns.SelectMany(c => c.Entries).Where(e => e.Item is Module { IsArea: true }).ToList();
        Assert.Equal(["Everything in Business", "Everything in Computer", "Everything in Tools"], all.Select(e => e.Title));
        Assert.All(all, e => Assert.Null(e.PageKey));
        main.MenuPart.PickFromMenuCommand.Execute(all[^1]);
        Assert.Equal(Page.Tools, main.Selected.Key);
        Assert.False(main.MenuPart.IsMenuOpen);
        // Not while choosing what is on the menu, and not with tabs.
        main.MenuPart.EditMenuCommand.Execute(null);
        Assert.DoesNotContain(main.MenuPart.MenuColumns.SelectMany(c => c.Entries), e => e.Item is Module { IsArea: true });
        main.MenuPart.CloseMenuCommand.Execute(null);

        Fold(window, main);
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "UpdateIcon" && ReferenceEquals(b.Command, main.Updates.RestartCommand));
        window.Close();
    });

    [Fact] // X125: a page opened some other way isn't left under the whole menu
    public Task Opening_a_page_closes_the_whole_menu() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        main.MenuPart.ToggleMenuCommand.Execute(null);
        main.GoToCommand.Execute("2");
        Assert.NotEqual(Page.Overview, main.Selected.Key);
        Assert.False(main.MenuPart.IsMenuOpen);
        window.Close();
    });

    [Fact] // X119
    public Task Counts_are_seen_on_a_folded_heading_a_groups_icon_and_planner() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        var mail = main.Sidebar.Items.OfType<NavGroup>().First(g => g.Key == "mail");
        main[Page.Mail].Badge = 4;
        Assert.Equal(4, mail.Badge);
        Assert.False(mail.ShowsBadge); // open, Mail says it itself
        Click(window, List(window, "Nav"), mail);
        Assert.True(mail.ShowsBadge);
        main[Page.Mail].Badge = 0;
        Assert.False(mail.ShowsBadge);
        // Inbox counts for Planner only while it is on the menus.
        main[Page.Inbox].Badge = 2;
        Assert.Equal(0, main.PlannerSection.Badge);
        main.Sidebar.Hides = _ => false;
        Assert.Equal(2, main.PlannerSection.Badge);
        Assert.Equal(2, main.PlannerSection.Group!.Badge);
        window.Close();
    });

    [Fact] // X120
    public Task An_entry_is_dragged_to_another_place() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        var nav = List(window, "Nav");
        var (files, notes) = (main[Page.Files], main[Page.Notes]);
        Assert.True(main.Sidebar.Items.IndexOf(files) < main.Sidebar.Items.IndexOf(notes));
        var from = Middle(Row(nav, files), window);
        var to = Middle(Row(nav, notes), window) + new Point(0, 8);
        window.MouseMove(from);
        window.MouseDown(from, MouseButton.Left);
        for (var step = 1; step <= 5; step++)
            window.MouseMove(from + (to - from) * (step / 5.0), RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(main.Sidebar.Items.IndexOf(files) > main.Sidebar.Items.IndexOf(notes));
        Assert.Equal(Page.Overview, main.Selected.Key); // a drag isn't a click
        Assert.False(main.Sidebar.CanDrag(main[Page.Overview]));
        window.Close();
    });

    [Fact] // X121
    public Task One_move_up_or_down_is_one_place_on_the_list() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        var (pages, planner) = (main[Page.MyPages], main.PlannerSection);
        main.Sidebar.ShowOnMenus(SidebarViewModel.KeyOf(Page.MyPages), true);
        int At(object item) => main.Sidebar.Items.IndexOf(item);
        Assert.True(At(pages) > At(planner));
        pages.MoveUpCommand.Execute(null);
        Assert.True(At(pages) < At(planner));
        planner.MoveUpCommand.Execute(null);
        Assert.True(At(pages) > At(planner));

        // Planner's own list: what is under Plan moves among itself, the rest keeps its place.
        var list = main.Sidebar.PlannerItems;
        Assert.All(new[] { Page.Home, Page.Projects }, page => Assert.False(main[page].CanMoveUp || main[page].CanMoveDown || main.Sidebar.CanDrag(main[page])));
        var plan = list.OfType<Module>().Skip(2).ToList();
        Assert.False(plan[0].CanMoveUp);
        Assert.False(plan[^1].CanMoveDown);
        plan[1].MoveUpCommand.Execute(null);
        Assert.Equal([plan[1], plan[0], .. plan.Skip(2)], list.OfType<Module>().Skip(2));
        window.Close();
    });

    [Fact] // X122
    public Task Work_and_plan_fold_in_planners_list_and_stay_open_on_the_dock() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        Click(window, List(window, "Nav"), main.PlannerSection);
        var list = List(window, "PlannerNav");
        var plan = main.Sidebar.PlannerShown.OfType<NavHeading>().First(h => h.Title == "PLAN");
        Click(window, list, plan);
        Assert.True(plan.IsFolded);
        Assert.DoesNotContain(main[Page.Calendar], main.Sidebar.PlannerShown);
        Assert.Contains(main[Page.Calendar], main.Sidebar.PlannerItems); // what the dock and the whole menu list
        Click(window, list, plan);
        Assert.Contains(main[Page.Calendar], main.Sidebar.PlannerShown);
        window.Close();
    });

    [Fact] // X123
    public Task Inbox_waits_until_there_is_someone_to_share_with() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        Assert.False(app.Services.MaySync);
        Assert.DoesNotContain(main[Page.Inbox], main.Sidebar.PlannerItems);
        Assert.DoesNotContain(main[Page.Inbox], main.Sidebar.Pages); // so Ctrl+1 to Ctrl+9 count what is seen
        window.Close();
    });

    [Fact] // X125
    public Task Ctrl_click_opens_a_tab_and_the_arrow_keys_open_nothing_until_enter() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        var nav = List(window, "Nav");
        var tabs = main.Tabs.Count;
        Click(window, Middle(Row(nav, main.PlannerSection), window), keys: RawInputModifiers.Control);
        Assert.True(main.Tabs.Count > tabs);
        Assert.Equal(Page.Home, main.Tabs[^1].Key);

        main.Selected = main[Page.Overview];
        Dispatcher.UIThread.RunJobs();
        Assert.True(Row(nav, main[Page.Overview]).Focus());
        void Press(Key key, PhysicalKey physical)
        {
            window.KeyPress(key, RawInputModifiers.None, physical, null);
            Dispatcher.UIThread.RunJobs();
        }
        Press(Key.Down, PhysicalKey.ArrowDown); // the heading, which folds
        Press(Key.Down, PhysicalKey.ArrowDown); // Mail
        Assert.Equal(Page.Overview, main.Selected.Key);
        Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal(Page.Mail, main.Selected.Key);
        Press(Key.Up, PhysicalKey.ArrowUp);
        Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(main[Page.Mail].Group!.IsFolded);
        Assert.Equal(Page.Mail, main.Selected.Key);
        window.Close();
    });

    [Fact] // X125
    public Task A_heading_with_nothing_under_it_goes() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main) = Open(app);
        var planner = main.PlannerSection.Group!;
        main.Sidebar.TakeOff(main[Page.MyPages]);
        Assert.Contains(planner, main.Sidebar.Items);
        main.Sidebar.TakeOff(main.PlannerSection);
        Assert.DoesNotContain(planner, main.Sidebar.Items);
        main.Sidebar.PutBack(main.PlannerSection);
        Assert.Contains(planner, main.Sidebar.Items);
        window.Close();
    });
}

/// <summary>The dock as a person uses it: the real window.</summary>
public sealed class DockUseTests
{
    private static (MainWindow Window, MainViewModel Main, DockView Dock) Open(TestApp app, double width = 1280, IReadOnlyList<string>? dock = null)
    {
        app.Services.ShowNote = (_, _, _) => { };
        app.Services.ShowWindowsNote = (_, _, _) => { };
        app.Services.Settings.Appearance = new AppearanceSettings { Motion = Motion.Off, Menu = MenuKind.Dock, Places = MenuPlaces.Dock, Dock = dock };
        var main = new MainViewModel(app.Services);
        var window = new MainWindow { DataContext = main, Width = width, Height = 800 };
        window.Show();
        // The window follows the menu from the app's own services, which a test doesn't have: the dock is put in its place as it does.
        var view = new DockView();
        window.FindControl<ContentControl>("DockHost")!.Content = view;
        main.MenuPart.FillDock();
        Dispatcher.UIThread.RunJobs();
        return (window, main, view);
    }

    private static readonly string[] Full = ["Overview", "Mail", "Contacts", "Home", "Billing", "Studio", "Files", "Notes", "Pdf", "Markup", "MyPages", "Settings"];

    [Fact] // X114
    public Task Changing_the_dock_keeps_what_isnt_showing_on_it_just_now() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main, _) = Open(app, dock: ["Overview", "Mail", "Files", "Notes", "Contacts"]);
        string[] OnDock() => [.. main.MenuPart.Dock.Select(e => e.PageKey!)];
        main.Sidebar.TakeOff(main[Page.Files]);
        Assert.Equal(["Overview", "Mail", "Notes", "Contacts"], OnDock());
        main.MenuPart.MoveOnDock(main.MenuPart.OnDock("Contacts")!, main.MenuPart.OnDock("Notes")!, after: false);
        main.MenuPart.TakeOffDockCommand.Execute(main.MenuPart.OnDock("Notes"));
        Assert.Equal(["Overview", "Mail", "Contacts"], OnDock());
        main.Sidebar.PutBack(main[Page.Files]);
        Assert.Equal(["Overview", "Mail", "Files", "Contacts"], OnDock());
        window.Close();
    });

    [Theory] // X115
    [InlineData(1400, false)]
    [InlineData(1000, false)]
    [InlineData(900, true)]
    [InlineData(680, true)]
    public Task A_full_dock_fits_the_window(double width, bool iconsOnly) => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main, dock) = Open(app, width, Full);
        Assert.Equal(DockPages.Most, main.MenuPart.Dock.Count);
        // A change of order makes the buttons anew, and those fit as well.
        main.MenuPart.MoveOnDock(main.MenuPart.OnDock("Notes")!, main.MenuPart.OnDock("Contacts")!, after: false);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var buttons = dock.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("dockitem") && b.IsEffectivelyVisible).ToList();
        Assert.Equal(DockPages.Most + 2, buttons.Count); // Back and More too
        Assert.All(buttons, button =>
        {
            var left = button.TranslatePoint(default, window)!.Value.X;
            Assert.InRange(left, 0, width - button.Bounds.Width);
            Assert.Equal(iconsOnly, button.Classes.Contains("iconsonly"));
        });
        // With room again they are as wide as they were.
        window.Width = 1400;
        Dispatcher.UIThread.RunJobs();
        Assert.All(buttons, button => Assert.Equal(70, button.Bounds.Width));
        window.Close();
    });

    [Fact] // X119
    public Task A_group_and_planner_have_a_count_on_the_dock() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main, _) = Open(app, dock: ["Overview", DockKeys.Group("mail"), "Home"]);
        main[Page.Mail].Badge = 3;
        Assert.Equal(3, main.MenuPart.OnDock(DockKeys.Group("mail"))!.Counts!.Badge);
        Assert.Same(main.PlannerSection, main.MenuPart.OnDock("Home")!.Counts);
        window.Close();
    });

    [Fact] // X124
    public Task A_list_on_the_dock_is_as_things_stand_when_it_opens() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main, _) = Open(app);
        Assert.DoesNotContain(main.MenuPart.ListOf("Home"), e => e.Title == "Karoo website");
        app.Services.Projects.Add(new Webignite.Core.Projects.Project { Id = "p1", Name = "Karoo website" });
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(main.MenuPart.ListOf("Home"), e => e.Title == "Karoo website");
        window.Close();
    });

    [Fact] // X116
    public Task With_the_dock_alone_the_bell_the_browser_and_the_version_are_on_the_whole_menu() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (window, main, _) = Open(app);
        Assert.True(main.MenuPart.HasNoTabs);
        main.MenuPart.ToggleMenuCommand.Execute(null);
        var menu = new MenuOverlayView();
        window.FindControl<ContentControl>("MenuHost")!.Content = menu;
        Dispatcher.UIThread.RunJobs();
        Assert.True(menu.FindControl<Button>("Bell")!.IsEffectivelyVisible);
        Assert.Contains(menu.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == main.Updates.VersionText);
        var opened = new List<ToolKind>();
        app.Services.Go.OpenToolAction = opened.Add;
        main.MenuPart.FromMenuCommand.Execute("browser");
        Assert.Equal([ToolKind.Browser], opened);
        Assert.False(main.MenuPart.IsMenuOpen);

        // With the tabs they are beside those.
        app.Services.Settings.Appearance = app.Services.Settings.Appearance with { Places = MenuPlaces.Both };
        Assert.False(main.MenuPart.HasNoTabs);
        window.Close();
    });
}

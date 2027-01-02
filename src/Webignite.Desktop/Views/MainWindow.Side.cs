using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

// The side menu (Settings, Look and feel, Menu: Side menu): the list down the left in its three widths, names, icons
// or tucked away, with Planner's own list while a Planner page is open.
public partial class MainWindow
{
    private FlyoutBase? groupList;

    /// <summary>Below this width the side menu shows icons rather than names, so the page keeps its room.</summary>
    public const double NarrowSideMenu = 900;

    // The side menu folds to icons while the window is narrow (SidebarViewModel.Narrow), and opens again when it widens.
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (e.WidthChanged && DataContext is MainViewModel main)
            main.Sidebar.Narrow = e.NewSize.Width < NarrowSideMenu;
    }

    // The lists take their clicks and keys from here, and only show what is marked: a click opens what it is on each
    // time, also what is marked already (a tool, Planner after going back), folds a heading, and is not a drag. The
    // arrow keys move along without opening every page they pass; Enter or Space opens.
    private void WireSideMenu(MainViewModel main)
    {
        foreach (var list in new[] { Nav, PlannerNav, NavIcons })
        {
            list.AddHandler(KeyDownEvent, NavKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            Controls.DragReorder.Attach(list, new Controls.DragRules
            {
                CanDrag = item => list != NavIcons && main.Sidebar.CanDrag(item),
                CanDrop = main.Sidebar.CanMoveTo,
                Drop = main.Sidebar.MoveTo,
                Click = item => PickNav(main, list, item),
                Label = item => item switch { Module page => page.Title, NavGroup group => group.Name, ToolLink tool => tool.Title, SectionLink section => section.Title, _ => "" },
            });
            // Last, as on the way down the handler added last is asked first: a Ctrl+click is not a click as well.
            list.AddHandler(PointerPressedEvent, NavPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }
    }

    private void PickNav(MainViewModel main, ListBox list, object item)
    {
        if (item is NavGroup group)
        {
            if (list != NavIcons)
                group.Toggle();
            else if (list.ContainerFromItem(group)?.GetVisualDescendants().OfType<Panel>().FirstOrDefault(p => FlyoutBase.GetAttachedFlyout(p) is not null) is { } icon)
                ShowGroupList(icon);
            return;
        }
        if (item is NavHeading heading)
        {
            heading.ToggleFoldCommand.Execute(null);
            return;
        }
        list.ContainerFromItem(item)?.Focus();
        main.SelectedNav = item;
    }

    private void NavKey(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (sender is not ListBox list || DataContext is not MainViewModel main || e.KeyModifiers != Avalonia.Input.KeyModifiers.None
            || (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } row)
            return;
        var at = list.IndexFromContainer(row);
        if (at < 0)
            return;
        var (from, step) = e.Key switch
        {
            Avalonia.Input.Key.Up => (at - 1, -1),
            Avalonia.Input.Key.Down => (at + 1, 1),
            Avalonia.Input.Key.Home => (0, 1),
            Avalonia.Input.Key.End => (list.ItemCount - 1, -1),
            _ => (at, 0),
        };
        if (step == 0)
        {
            if (e.Key is not (Avalonia.Input.Key.Enter or Avalonia.Input.Key.Space) || list.Items[at] is not { } item)
                return;
            PickNav(main, list, item);
        }
        for (var next = from; step != 0 && next >= 0 && next < list.ItemCount; next += step)
        {
            if (list.Items[next] is NavGroup { CanFold: false } or NavHeading { IsGap: true } || list.ContainerFromIndex(next) is not { } beside)
                continue;
            beside.Focus(Avalonia.Input.NavigationMethod.Directional);
            break;
        }
        e.Handled = true;
    }

    // Ctrl+click or a middle click on a page in the side menu, or in a group's list beside its icon: a tab of its own, leaving the pick where it was.
    private void NavPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this).Properties;
        var newTab = point.IsMiddleButtonPressed || point.IsLeftButtonPressed && e.KeyModifiers == Here.MainKey;
        if (!newTab || DataContext is not MainViewModel main
            || PageOf((e.Source as StyledElement)?.DataContext, main) is not { } module)
            return;
        groupList?.Hide();
        main.OpenInNewTab(module);
        e.Handled = true;
    }

    // Planner's entry opens on My day.
    private static Module? PageOf(object? entry, MainViewModel main) => entry switch
    {
        Module module => module,
        SectionLink => main[Page.Home],
        GroupEntry line => PageOf(line.Target, main),
        _ => null,
    };

    // Gaps in the list can't be picked, and a heading folds; the way back from Planner's list looks like a heading of its own.
    private void PrepareNavItem(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is not ListBoxItem item)
            return;
        var entry = (sender as ListBox)?.Items[e.Index];
        var gap = entry is NavGroup { CanFold: false } or NavHeading { IsGap: true };
        if (sender == NavIcons)
        {
            item.Focusable = !gap;
            return;
        }
        var heading = entry is NavGroup or NavHeading;
        item.Classes.Set("heading", heading);
        item.Classes.Set("gap", gap);
        item.Classes.Set("back", entry is SidebarBack);
        item.Focusable = !gap;
    }

    // A group's icon on the folded side menu: its pages open in a list beside it. Only one list is open at a time.
    private void ShowGroupList(object? sender, Avalonia.Input.PointerEventArgs e) => ShowGroupList(sender);

    private void ShowGroupList(object? sender)
    {
        if (sender is not Control icon || FlyoutBase.GetAttachedFlyout(icon) is not { } list || list.IsOpen)
            return;
        if (groupList != list)
            groupList?.Hide();
        groupList = list;
        if (icon.DataContext is NavGroup group && DataContext is MainViewModel main)
            foreach (var entry in group.Entries)
                entry.IsCurrent = ReferenceEquals(entry.Target, main.SelectedNav);
        list.ShowAt(icon);
    }

    // The list is in a window of its own, so its Ctrl+clicks and middle clicks are taken there.
    private void GroupListShown(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control list)
            return;
        list.RemoveHandler(PointerPressedEvent, NavPressed);
        list.AddHandler(PointerPressedEvent, NavPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    // A page, tool or link picked in a group's list opens as if picked in the side menu.
    private void OpenGroupEntry(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: GroupEntry entry } || DataContext is not MainViewModel main)
            return;
        groupList?.Hide();
        main.SelectedNav = entry.Target;
    }

    // The bell in the side menu: the kept notes, made the first time the list opens, and nothing in it is new any more.
    private void SideNotificationsOpened(object? sender, EventArgs e)
    {
        if (sender is Flyout { Content: null } flyout)
            flyout.Content = new NotificationsList { DataContext = DataContext };
        (DataContext as MainViewModel)?.NotificationsSeen();
    }
}

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

    // Ctrl+click or a middle click on a page in the side menu: a tab of its own, leaving the pick where it was.
    private void NavPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this).Properties;
        var newTab = point.IsMiddleButtonPressed || point.IsLeftButtonPressed && e.KeyModifiers == Here.MainKey;
        if (!newTab || DataContext is not MainViewModel main
            || (e.Source as Avalonia.StyledElement)?.DataContext is not Module module)
            return;
        main.OpenInNewTab(module);
        e.Handled = true;
    }

    // Headings and gaps in the list can't be picked; the way back from Planner's list looks like a heading of its own.
    private void PrepareNavItem(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is not ListBoxItem item)
            return;
        var entry = (sender as ListBox)?.Items[e.Index];
        var heading = entry is NavGroup or NavHeading;
        item.Classes.Set("heading", heading);
        item.Classes.Set("gap", entry is NavGroup { CanFold: false } or NavHeading { IsGap: true });
        item.Classes.Set("back", entry is SidebarBack);
        item.Focusable = !heading;
    }

    // A group's icon on the folded side menu: its pages open in a list beside it. Only one list is open at a time.
    private void ShowGroupList(object? sender, Avalonia.Input.PointerEventArgs e) => ShowGroupList(sender);

    private void ShowGroupList(object? sender, Avalonia.Input.TappedEventArgs e) => ShowGroupList(sender);

    private void ShowGroupList(object? sender)
    {
        if (sender is not Control icon || FlyoutBase.GetAttachedFlyout(icon) is not { } list || list.IsOpen)
            return;
        if (groupList != list)
            groupList?.Hide();
        groupList = list;
        list.ShowAt(icon);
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

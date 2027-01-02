using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

// The ribbon under the tabs (MainWindow.axaml, MainDrawerPart).
public partial class MainWindow
{
    // Anything in the ribbon can be dragged along it to another place, as on the dock.
    private void DragInRibbon() => Controls.DragReorder.Attach(Ribbon, new Controls.DragRules
    {
        CanDrag = item => item is DrawerItem,
        CanDrop = (item, target, _) => item is DrawerItem && target is DrawerItem && !ReferenceEquals(item, target),
        Drop = (item, target, after) =>
        {
            if (item is DrawerItem moved && target is DrawerItem beside)
                (DataContext as MainViewModel)?.DrawerPart.MoveInRibbon(moved, beside, after);
        },
        Across = _ => true,
        ScrollsAcross = true,
        Label = item => (item as DrawerItem)?.Title ?? "",
    });

    // The ribbon's right-click menu, only once something in it was moved: back to the order it came in.
    private void RibbonAsked(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control ribbon || DataContext is not MainViewModel { DrawerPart: { RibbonMoved: true } part })
            return;
        var back = new MenuItem { Header = "Back to the usual order" };
        back.Click += (_, _) => part.UsualRibbonOrder();
        var menu = new ContextMenu { ItemsSource = new[] { back } };
        menu.Open(ribbon);
        e.Handled = true;
    }

    // The ribbon's own: a middle click opens the page in a window of its own, as on the tabs.
    private void RibbonPressed(object? sender, PointerPressedEventArgs e)
    {
        if ((sender as Control)?.DataContext is DrawerItem item && e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed)
        {
            item.PopOut();
            e.Handled = true;
        }
    }

    // A double click on the ribbon's empty space folds it away, and on the strip left behind brings it back, as in
    // Word. A double click on a page, the fold arrow or the scroll bar is theirs, not the ribbon's.
    private void RibbonDoubleTapped(object? sender, TappedEventArgs e)
    {
        for (var at = e.Source as Visual; at is not null && at != sender; at = at.GetVisualParent())
        {
            if (at is Button or Avalonia.Controls.Primitives.ScrollBar)
                return;
        }
        if (DataContext is MainViewModel main)
        {
            main.DrawerPart.ToggleRibbonCommand.Execute(null);
            e.Handled = true;
        }
    }
}

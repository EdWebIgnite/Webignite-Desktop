using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

// The ribbon under the tabs (MainWindow.axaml, MainDrawerPart), and the card of icons My pages opens.
public partial class MainWindow
{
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

    public Border DrawerCard(IReadOnlyList<DrawerItem> items)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, MaxWidth = 92 * 6 };
        foreach (var item in items)
        {
            var tile = new Border
            {
                Classes = { "grouptile" },
                Child = new Controls.Icon { Data = this.FindResource("Icon." + item.Icon) as Geometry, Size = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            var entry = new Button
            {
                Classes = { "drawerentry" },
                Command = item.OpenCommand,
                Content = new StackPanel { Children = { tile, new TextBlock { Classes = { "drawername" }, Text = item.Title } } },
            };
            // The middle button opens the page in a window of its own instead.
            entry.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (e.GetCurrentPoint(entry).Properties.IsMiddleButtonPressed)
                {
                    item.PopOut();
                    e.Handled = true;
                }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            row.Children.Add(entry);
        }
        var card = new Border { Classes = { "dockpopcard" }, Child = row, Margin = new Thickness(0, 6, 0, 0) };
        Looks.PopUps(card);
        return card;
    }
}

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>The tasks drawer (<see cref="TasksDrawerPart"/>). Esc closes a panel inside it first, then the drawer.</summary>
public partial class TasksDrawerView : UserControl
{
    public TasksDrawerView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, Keys, RoutingStrategies.Bubble);
        AttachedToVisualTree += (_, _) => Focus();
        Focusable = true;
    }

    // Esc that nothing inside took (the New task panel closes itself on Esc first).
    private void Keys(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled && DataContext is TasksDrawerPart drawer)
        {
            drawer.Back();
            e.Handled = true;
        }
    }

    private void ClickedOutside(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is TasksDrawerPart drawer)
            drawer.CloseCommand.Execute(null);
    }

    // A click inside the panel stays inside: it doesn't reach the shade behind, which closes the drawer.
    private void ClickedInside(object? sender, PointerPressedEventArgs e) => e.Handled = true;

    private void RowMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((sender as Control)?.DataContext is DrawerTaskRow row)
            e.Handled = Menus.Show(sender as Control, row.Menu());
    }

    private void RowMenuClicked(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is DrawerTaskRow row)
            Menus.Show(sender as Control, row.Menu());
    }
}

using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

// The bar along the top is made with the window; the dock only while it is picked in Settings, and the open menu the
// first time it is opened.
public partial class MainWindow
{
    private void FollowMenu(MainViewModel main)
    {
        // The menu and the dock say for themselves when their kind, the open menu or the dock's place changes.
        main.MenuPart.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainMenuPart.IsDockMenu) or nameof(MainMenuPart.IsMenuOpen))
                ShowMenuParts(main);
        };
        main.DockBarPart.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainDockBarPart.DockFloats))
                ShowMenuParts(main);
        };
        ShowMenuParts(main);
    }

    private void ShowMenuParts(MainViewModel main)
    {
        if (MenuBarHost.Content is not MenuBarView)
        {
            MenuBarHost.Content = new MenuBarView();
            TopRow.Squeeze = SqueezeTop;
        }
        if (main.MenuPart.IsDockMenu != DockHost.Content is DockView)
        {
            if (DockHost.Content is DockView old)
                old.SizeChanged -= DockSized;
            var dock = main.MenuPart.IsDockMenu ? new DockView() : null;
            if (dock is not null)
                dock.SizeChanged += DockSized;
            DockHost.Content = dock;
        }
        PlaceDock(main);
        if (main.MenuPart.IsMenuOpen && MenuHost.Content is null)
            MenuHost.Content = new MenuOverlayView();
    }

    // The top row as the window narrows: 1, the buttons on the right lose their words; 2, the area tabs are icons
    // too; 3, Search and Chat go into the ... menu. Nothing is ever drawn over anything else.
    private void SqueezeTop(int step)
    {
        if (MenuBarHost.Content is MenuBarView bar)
            bar.Squeeze(step);
        Areas.Compact = step >= 2;
    }

    private void DockSized(object? sender, Avalonia.Controls.SizeChangedEventArgs e)
    {
        if (DataContext is MainViewModel main)
            PlaceDock(main);
    }

    // Floating, the dock takes no room of its own: it is drawn up over the bottom of the page by its own height,
    // so the page has the window's full height under it. Otherwise it has its strip below the page.
    private void PlaceDock(MainViewModel main)
    {
        var height = main.MenuPart.IsDockMenu && main.DockBarPart.DockFloats && DockHost.Content is DockView dock ? dock.Bounds.Height : 0;
        DockHost.Margin = new Avalonia.Thickness(0, -height, 0, 0);
    }
}

using Avalonia.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>The bar along the top that stands in for the sidebar's top and foot when the menu is the dock.</summary>
public partial class MenuBarView : UserControl
{
    public MenuBarView()
    {
        InitializeComponent();
        Looks.Attach(this, "Menu");
    }

    /// <summary>
    /// How tight the bar is (<see cref="Controls.SqueezeRow"/>): from 1 the buttons are icons only, their words in
    /// the tooltip; at 3 Search, Sync now and Chat are in the ... menu instead.
    /// </summary>
    public void Squeeze(int step)
    {
        foreach (var word in new Control[] { WorkWord, BrowserWord, MyPagesWord, SearchWord, SearchKeys, ChatWord })
            word.IsVisible = step < 1;
        SearchButton.IsVisible = SyncButton.IsVisible = ChatButton.IsVisible = step < 3;
        SearchInMore.IsVisible = SyncInMore.IsVisible = ChatInMore.IsVisible = step >= 3;
    }

    private void NotificationsOpened(object? sender, EventArgs e)
    {
        if (sender is Flyout { Content: null } flyout)
            flyout.Content = new NotificationsList { DataContext = DataContext };
        (DataContext as MainViewModel)?.NotificationsSeen();
    }

    // Made each time it opens, so it lists the pages as they are now; picking one closes it.
    private void MyPagesOpened(object? sender, EventArgs e)
    {
        if (sender is not Flyout flyout || DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not MainWindow window)
            return;
        var items = main.MyPagesItems().Select(i => new DrawerItem(i.Title, i.Icon, () => i.OpenCommand.Execute(null), flyout.Hide, i.PopOut)).ToList();
        flyout.Content = window.DrawerCard(items);
    }
}

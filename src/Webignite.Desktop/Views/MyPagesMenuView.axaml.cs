using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>What My pages on the top bar opens: the pages one under the other, the one on screen marked, and New page.</summary>
public partial class MyPagesMenuView : UserControl
{
    public MyPagesMenuView()
    {
        InitializeComponent();
        Looks.PopUps(this);
    }

    // With many pages, the one on screen is scrolled into view.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() =>
        {
            if ((DataContext as MyPagesMenu)?.Rows.OfType<DrawerItem>().FirstOrDefault(r => r.IsCurrent) is { } current)
                Rows.ContainerFromItem(current)?.BringIntoView();
        }, DispatcherPriority.Loaded);
    }
}

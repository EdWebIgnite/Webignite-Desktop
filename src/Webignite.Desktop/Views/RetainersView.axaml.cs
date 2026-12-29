using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

public partial class RetainersView : UserControl
{
    public RetainersView() => InitializeComponent();

    // The menu's Send now: the question opens on the row the menu was for, and only its yes sends.
    private void SendNowClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: RetainerRowViewModel row } item && item.FindLogicalAncestorOfType<ContextMenu>()?.PlacementTarget is { } target)
            ConfirmFlyout.Ask(target, row.SendQuestion, "Yes, send it now", row.SendNowCommand, null, row.SendDetail);
    }
}

using Avalonia.Controls;
using Avalonia.Input;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

public partial class ApprovalsView : UserControl
{
    public ApprovalsView() => InitializeComponent();

    // A waiting quote's or invoice's right-click menu: open it, its client, Reject.
    private void RowMenu(object? sender, ContextRequestedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ApprovalRowViewModel row && DataContext is ApprovalsViewModel approvals)
            e.Handled = Menus.Show(sender as Control, approvals.RowMenu(row));
    }
}

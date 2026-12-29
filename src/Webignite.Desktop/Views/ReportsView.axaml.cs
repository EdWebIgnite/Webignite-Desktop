using Avalonia.Controls;
using Avalonia.Input;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

public partial class ReportsView : UserControl
{
    public ReportsView() => InitializeComponent();

    // A month's row opens that month under the Month tab.
    private void MonthPressed(object? sender, PointerPressedEventArgs e)
    {
        if ((sender as Control)?.DataContext is MonthRowViewModel row && DataContext is ReportsViewModel reports
            && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            reports.OpenMonth(row);
        }
    }

    // Enter or Space on a month reached with Tab does the same.
    private void MonthKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space && (sender as Control)?.DataContext is MonthRowViewModel row && DataContext is ReportsViewModel reports)
        {
            e.Handled = true;
            reports.OpenMonth(row);
        }
    }
}

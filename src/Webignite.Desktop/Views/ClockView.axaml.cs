using Avalonia;
using Avalonia.Controls;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Views;

/// <summary>Alarms, a countdown, a stopwatch and the time in other countries. It ticks only while on screen.</summary>
public partial class ClockView : UserControl
{
    private ClockToolViewModel? showing;

    public ClockView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        showing = DataContext as ClockToolViewModel;
        showing?.Showing(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        showing?.Showing(false);
        showing = null;
        base.OnDetachedFromVisualTree(e);
    }
}

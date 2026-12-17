using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Views;

public partial class CalendarView : UserControl
{
    /// <summary>How far sideways a finger goes, and how much more sideways than up or down, to count as a swipe.</summary>
    private const double SwipeAt = 70;

    private Point? down;

    public CalendarView()
    {
        InitializeComponent();
        BusinessPull.Wire(Pull, () => DataContext);
        // Seen before the day buttons and the list take the touch, so a swipe anywhere turns the month, week or day.
        Swipe.AddHandler(PointerPressedEvent, (_, e) => down = e.GetPosition(this), RoutingStrategies.Tunnel, handledEventsToo: true);
        Swipe.AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (down is not { } from || DataContext is not CalendarViewModel page)
            return;
        down = null;
        var moved = e.GetPosition(this) - from;
        if (Math.Abs(moved.X) < SwipeAt || Math.Abs(moved.X) < 2 * Math.Abs(moved.Y))
            return;
        if (moved.X < 0)
            page.GoOn();
        else
            page.GoBack();
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Webignite.Phone.Controls;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Views;

public partial class CalendarView : UserControl
{
    /// <summary>How far sideways a finger goes to turn the month, week or day.</summary>
    private const double SwipeAt = 56;

    private Point? down;
    private bool scrolling;

    public CalendarView()
    {
        InitializeComponent();
        BusinessPull.Wire(Pull, () => DataContext);
        // Seen before the day buttons and the list take the touch, so a swipe anywhere turns the month, week or day.
        Swipe.AddHandler(PointerPressedEvent, (_, e) => (down, scrolling) = (e.GetPosition(this), false), RoutingStrategies.Tunnel, handledEventsToo: true);
        Swipe.AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel, handledEventsToo: true);
        Swipe.AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    // A thumb goes across in an arc. The page's own scrolling and pull-down take the finger for themselves once it
    // has gone a few dots up or down, and then no release is seen here: so until the finger is clearly going up or
    // down, and all the while it goes across, they don't get to see it.
    private void Moved(object? sender, PointerEventArgs e)
    {
        if (down is not { } from || scrolling)
            return;
        var moved = e.GetPosition(this) - from;
        if (PhoneSwipes.IsSwipe(moved.X, moved.Y) == false || PhoneSwipes.IsScrollAfterAll(moved.X, moved.Y))
        {
            scrolling = true;
            ScrollHold.GiveBack(e);
        }
        else
            ScrollHold.Keep(e);
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (down is not { } from || DataContext is not CalendarViewModel page)
            return;
        down = null;
        var moved = e.GetPosition(this) - from;
        if (scrolling || Math.Abs(moved.X) < SwipeAt || Math.Abs(moved.X) < 1.2 * Math.Abs(moved.Y))
            return;
        // The day or entry under the finger isn't tapped as well.
        e.Handled = true;
        if (moved.X < 0)
            page.GoOn();
        else
            page.GoBack();
    }
}

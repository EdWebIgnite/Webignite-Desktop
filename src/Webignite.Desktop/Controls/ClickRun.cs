using Avalonia;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Webignite.Desktop.Controls;

/// <summary>
/// Counts quick clicks on the same text: two for a word, three for all of it. Avalonia starts again at one when the
/// mouse moved more than two pixels between them, which a hand does easily by the third click, so a little more is
/// let through here. How quick they must be is the PC's own double-click speed, from each click to the next.
/// </summary>
internal sealed class ClickRun
{
    /// <summary>How far the mouse may move between one click and the next, in pixels each way.</summary>
    internal const double Slack = 6;

    private WeakReference<Visual>? on;
    private Point at;
    private ulong when;
    private int count;

    /// <summary>Which click in a row this press is. Asked once for each press.</summary>
    public int Count(Visual text, PointerPressedEventArgs e)
    {
        var place = e.GetPosition(text);
        if (!e.GetCurrentPoint(text).Properties.IsLeftButtonPressed)
        {
            count = 0;
            return e.ClickCount;
        }
        var quick = text.GetPlatformSettings()?.GetDoubleTapTime(e.Pointer.Type) ?? TimeSpan.FromMilliseconds(500);
        var follows = count > 0 && on is not null && on.TryGetTarget(out var last) && ReferenceEquals(last, text)
            && e.Timestamp >= when && e.Timestamp - when <= quick.TotalMilliseconds
            && Math.Abs(place.X - at.X) <= Slack && Math.Abs(place.Y - at.Y) <= Slack;
        count = follows ? count + 1 : e.ClickCount;
        (on, at, when) = (new WeakReference<Visual>(text), place, e.Timestamp);
        return count;
    }
}

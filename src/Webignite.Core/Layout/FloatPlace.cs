namespace Webignite.Core.Layout;

/// <summary>
/// Where the person dragged a floating button to (the Tasks button). It always sits against the right side, so only
/// how far down the window its middle is counts, from 0 to 1, so it keeps its place when the window is resized. Across
/// is kept only so places saved before still read; it is always 1 now. Saved on this PC.
/// </summary>
public sealed record FloatPlace(double Across, double Down)
{
    /// <summary>Where it starts: on the right edge, halfway down.</summary>
    public static FloatPlace Start { get; } = new(1, 0.5);
}

public static class FloatPlacing
{
    /// <summary>How far the pointer has to move before a press becomes a drag rather than a click.</summary>
    public const double DragFrom = 5;

    /// <summary>The button's top left corner in a window of the given size: against the right side, wholly inside it.</summary>
    public static (double Left, double Top) Position(FloatPlace place, double width, double height, double buttonWidth, double buttonHeight)
    {
        var roomX = Math.Max(0, width - buttonWidth);
        var roomY = Math.Max(0, height - buttonHeight);
        return (roomX, Math.Clamp(place.Down, 0, 1) * roomY);
    }

    /// <summary>The place for a button dropped with its top at this height: against the right side, kept inside the window.</summary>
    public static FloatPlace Dropped(double top, double height, double buttonHeight)
    {
        var roomY = Math.Max(0, height - buttonHeight);
        return new FloatPlace(1, roomY == 0 ? 0.5 : Math.Clamp(top, 0, roomY) / roomY);
    }

    /// <summary>Whether the pointer has moved far enough from where it was pressed to be a drag.</summary>
    public static bool IsDrag(double movedX, double movedY) => movedX * movedX + movedY * movedY >= DragFrom * DragFrom;
}

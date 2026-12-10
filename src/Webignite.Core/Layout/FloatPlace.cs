namespace Webignite.Core.Layout;

/// <summary>Which edge a dragged button sits against, so it can be shaped as a tab on that side; None when it's out in the open.</summary>
public enum FloatEdge { None, Left, Right }

/// <summary>
/// Where the person dragged a floating button to (the Tasks button), as how far across and down the window its middle
/// is, from 0 to 1, so it keeps its place when the window is resized. Saved on this PC.
/// </summary>
public sealed record FloatPlace(double Across, double Down)
{
    /// <summary>Where it starts: on the right edge, halfway down.</summary>
    public static FloatPlace Start { get; } = new(1, 0.5);
}

public static class FloatPlacing
{
    /// <summary>Dropped this close to a side, it goes against it.</summary>
    public const double Snap = 24;

    /// <summary>How far the pointer has to move before a press becomes a drag rather than a click.</summary>
    public const double DragFrom = 5;

    /// <summary>The button's top left corner in a window of the given size, kept wholly inside it.</summary>
    public static (double Left, double Top) Position(FloatPlace place, double width, double height, double buttonWidth, double buttonHeight)
    {
        var roomX = Math.Max(0, width - buttonWidth);
        var roomY = Math.Max(0, height - buttonHeight);
        return (Math.Clamp(place.Across, 0, 1) * roomX, Math.Clamp(place.Down, 0, 1) * roomY);
    }

    /// <summary>
    /// The place for a button dropped with its top left corner here: kept inside the window, and against a side when
    /// dropped near it.
    /// </summary>
    public static FloatPlace Dropped(double left, double top, double width, double height, double buttonWidth, double buttonHeight)
    {
        var roomX = Math.Max(0, width - buttonWidth);
        var roomY = Math.Max(0, height - buttonHeight);
        left = Math.Clamp(left, 0, roomX);
        top = Math.Clamp(top, 0, roomY);
        if (left <= Snap)
            left = 0;
        else if (left >= roomX - Snap)
            left = roomX;
        return new FloatPlace(roomX == 0 ? 1 : left / roomX, roomY == 0 ? 0.5 : top / roomY);
    }

    /// <summary>The side it's against, if any.</summary>
    public static FloatEdge Edge(FloatPlace place) => place.Across switch
    {
        <= 0 => FloatEdge.Left,
        >= 1 => FloatEdge.Right,
        _ => FloatEdge.None,
    };

    /// <summary>Whether the pointer has moved far enough from where it was pressed to be a drag.</summary>
    public static bool IsDrag(double movedX, double movedY) => movedX * movedX + movedY * movedY >= DragFrom * DragFrom;
}

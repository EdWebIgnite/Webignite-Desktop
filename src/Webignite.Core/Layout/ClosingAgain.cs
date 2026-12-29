namespace Webignite.Core.Layout;

/// <summary>
/// "Close again to leave without it": whether closing goes through though something isn't saved. Only when the same thing
/// was said a moment ago; something else open, or the same much later in the day, is said again. Closing three times in a
/// minute always goes through, so a message that keeps changing can't hold Ignis open.
/// </summary>
public sealed class ClosingAgain
{
    public static readonly TimeSpan SameFor = TimeSpan.FromMinutes(5);
    private readonly List<(string Problem, DateTimeOffset At)> said = [];

    /// <summary>True to close now. False when this has to be said first, which this notes.</summary>
    public bool Leaves(string? problem, DateTimeOffset now)
    {
        if (problem is null)
            return true;
        said.RemoveAll(s => now - s.At > SameFor || s.At > now);
        if (said.Any(s => s.Problem == problem) || said.Count(s => now - s.At <= TimeSpan.FromMinutes(1)) >= 2)
            return true;
        said.Add((problem, now));
        return false;
    }
}

/// <summary>The window put back on a screen it may be too big for now, such as the laptop's own after a day on a big one.</summary>
public static class WindowFitting
{
    /// <summary>
    /// The size and place for a window on a screen (its working area in pixels, and its scaling): no bigger than the
    /// screen, and moved to it only when it had to be made smaller.
    /// </summary>
    public static (int X, int Y, double Width, double Height) Into(int x, int y, double width, double height,
        (int X, int Y, int Width, int Height) area, double scaling, double minWidth, double minHeight)
    {
        var most = (Width: area.Width / scaling, Height: area.Height / scaling);
        var fitted = (Width: Math.Max(minWidth, Math.Min(width, most.Width)), Height: Math.Max(minHeight, Math.Min(height, most.Height)));
        return (fitted.Width < width ? area.X : x, fitted.Height < height ? area.Y : y, fitted.Width, fitted.Height);
    }
}

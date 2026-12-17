namespace Webignite.Core.Layout;

/// <summary>A rectangle on the screen in pixels: where a window or a screen's working area is.</summary>
public readonly record struct ScreenBox(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public bool Holds(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>
/// Where a mail being written goes when it opens in a window of its own (setting <c>mail-compose-place</c>, this
/// PC's own): on the screen the main window is on, wholly inside that screen's working area (above the taskbar),
/// never bigger than it, at the size and place it was last left when that still fits.
/// </summary>
public static class WindowFit
{
    public const string SettingName = "mail-compose-place";

    /// <summary>A new mail window's size, in the app's own units (pixels at 100%).</summary>
    public const double StartWidth = 780, StartHeight = 720;

    public const double MinWidth = 440, MinHeight = 420;

    /// <summary>How far down and right of the main window's corner a new mail window opens.</summary>
    public const double Step = 60;

    /// <summary>
    /// Room for the title bar and border Windows draws around the window, which the window's own size leaves out.
    /// </summary>
    public const double FrameWidth = 16, FrameHeight = 40;

    /// <summary>
    /// Where the window goes and its size. <paramref name="screen"/> is the working area of the screen the main window
    /// is on, in pixels; <paramref name="main"/> is the main window, in pixels; <paramref name="last"/> is how it was
    /// left, if it was. The size comes back in the app's units (as a window's Width and Height); the place in pixels.
    /// </summary>
    public static (int X, int Y, double Width, double Height) Place(ScreenBox screen, ScreenBox main, double scaling, ComposePlace? last)
    {
        if (scaling <= 0)
            scaling = 1;
        // The most the window can be and still sit wholly on the screen, frame included.
        var roomWidth = Math.Max(1, screen.Width / scaling - FrameWidth);
        var roomHeight = Math.Max(1, screen.Height / scaling - FrameHeight);
        var width = Math.Min(Math.Max(last?.Width ?? StartWidth, MinWidth), roomWidth);
        var height = Math.Min(Math.Max(last?.Height ?? StartHeight, MinHeight), roomHeight);

        // Where it was left, when that is still on this screen; else a step in from the main window's corner.
        var (x, y) = last is { } was && screen.Holds(was.X, was.Y)
            ? (was.X, was.Y)
            : (main.X + (int)(Step * scaling), main.Y + (int)(Step * scaling));
        var outerWidth = (int)Math.Ceiling((width + FrameWidth) * scaling);
        var outerHeight = (int)Math.Ceiling((height + FrameHeight) * scaling);
        x = Math.Clamp(x, screen.X, Math.Max(screen.X, screen.Right - outerWidth));
        y = Math.Clamp(y, screen.Y, Math.Max(screen.Y, screen.Bottom - outerHeight));
        return (x, y, width, height);
    }
}

/// <summary>How a mail window was left: its place in pixels and its size in the app's units.</summary>
public sealed record ComposePlace(int X, int Y, double Width, double Height);

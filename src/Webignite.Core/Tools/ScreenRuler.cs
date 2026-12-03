using System.Globalization;

namespace Webignite.Core.Tools;

/// <summary>A stretch of pixels along a line, both ends included.</summary>
public readonly record struct PixelRun(int Start, int End)
{
    public int Length => End - Start + 1;
}

/// <summary>
/// What was measured on the screen, in real pixels. A width or a height on its own has 0 for the other. A diagonal
/// line has its length in <see cref="Diagonal"/>, with the box it crosses as width and height.
/// </summary>
public readonly record struct Measured(int Width, int Height)
{
    public int? Diagonal { get; init; }
}

/// <summary>What the ruler measures: across and down together, only across (a width), or only down (a height).</summary>
public enum RulerMode { Both, Width, Height }

/// <summary>
/// How the ruler measures: the stretch under the pointer, a straight line between two points (dead level across or
/// plumb down, never a little skew), or a diagonal line between two points.
/// </summary>
public enum RulerLine { UnderPointer, Straight, Diagonal }

/// <summary>
/// The screen ruler's rules. Pointing at something measures the stretch of one colour through the pointer, across
/// and down: the gap between two things, or the size of a flat block. Dragging measures a box.
/// </summary>
public static class ScreenRuler
{
    /// <summary>How far a colour may drift, per channel, and still count as the same stretch. Soaks up smoothing at edges of text.</summary>
    public const int Tolerance = 10;

    /// <summary>
    /// The stretch of pixels through position <paramref name="at"/> that are the colour found there, give or
    /// take the tolerance. Pixels are 32-bit with the top byte ignored.
    /// </summary>
    public static PixelRun Reach(ReadOnlySpan<uint> line, int at, int tolerance = Tolerance)
    {
        if (line.Length == 0)
            return new PixelRun(0, 0);
        at = Math.Clamp(at, 0, line.Length - 1);
        var colour = line[at];
        var start = at;
        while (start > 0 && Near(line[start - 1], colour, tolerance))
            start--;
        var end = at;
        while (end < line.Length - 1 && Near(line[end + 1], colour, tolerance))
            end++;
        return new PixelRun(start, end);
    }

    private static bool Near(uint a, uint b, int tolerance) =>
        Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= tolerance
        && Math.Abs((int)(a >> 8 & 0xFF) - (int)(b >> 8 & 0xFF)) <= tolerance
        && Math.Abs((int)(a >> 16 & 0xFF) - (int)(b >> 16 & 0xFF)) <= tolerance;

    /// <summary>The box between two corners, whichever way it was dragged. Both corner pixels are inside it.</summary>
    public static (int X, int Y, Measured Size) Box(int x1, int y1, int x2, int y2) =>
        (Math.Min(x1, x2), Math.Min(y1, y2), new Measured(Math.Abs(x2 - x1) + 1, Math.Abs(y2 - y1) + 1));

    /// <summary>A drag shorter than this, in pixels, is a click.</summary>
    public const int ClickSlack = 3;

    /// <summary>The size in a mode: a width keeps only the width, a height only the height.</summary>
    public static Measured In(RulerMode mode, Measured size) => mode switch
    {
        RulerMode.Width => size with { Height = 0 },
        RulerMode.Height => size with { Width = 0 },
        _ => size,
    };

    /// <summary>
    /// From one point to another, as the ruler's point to point does: in Width mode only across (the two points'
    /// heights don't matter), in Height mode only down, else the box between them. Both points are counted.
    /// </summary>
    public static Measured Between(int x1, int y1, int x2, int y2, RulerMode mode) =>
        In(mode, new Measured(Math.Abs(x2 - x1) + 1, Math.Abs(y2 - y1) + 1));

    /// <summary>
    /// Which way a straight line goes: across or down as the mode says, and in Both, the way the pointer has moved
    /// further, so a hand that drifts a pixel or two still measures dead level or dead plumb.
    /// </summary>
    public static RulerMode StraightWay(int x1, int y1, int x2, int y2, RulerMode mode) =>
        mode != RulerMode.Both ? mode : Math.Abs(x2 - x1) >= Math.Abs(y2 - y1) ? RulerMode.Width : RulerMode.Height;

    /// <summary>
    /// A line between two points, both counted: straight gives only the width or only the height (<see cref="StraightWay"/>);
    /// diagonal gives the length of the line itself, with the box it crosses. Both points count in a diagonal too,
    /// so a diagonal laid flat is as long as the straight line.
    /// </summary>
    public static Measured Line(int x1, int y1, int x2, int y2, RulerLine line, RulerMode mode) => line == RulerLine.Diagonal
        ? new Measured(Math.Abs(x2 - x1) + 1, Math.Abs(y2 - y1) + 1) { Diagonal = Straight(x1, y1, x2, y2) + 1 }
        : Between(x1, y1, x2, y2, StraightWay(x1, y1, x2, y2, mode));

    /// <summary>The straight line between two points, rounded: for "233 px straight" beside a box.</summary>
    public static int Straight(int x1, int y1, int x2, int y2) => (int)Math.Round(Math.Sqrt(Math.Pow(x2 - x1, 2) + Math.Pow(y2 - y1, 2)));

    /// <summary>A pixel as a colour code, "#E8590C" (the top byte ignored).</summary>
    public static string Hex(uint pixel) =>
        "#" + (pixel >> 16 & 0xFF).ToString("X2", CultureInfo.InvariantCulture) + (pixel >> 8 & 0xFF).ToString("X2", CultureInfo.InvariantCulture)
        + (pixel & 0xFF).ToString("X2", CultureInfo.InvariantCulture);

    /// <summary>The next mode for the Tab key: both, width, height, and round again.</summary>
    public static RulerMode Next(RulerMode mode) => mode switch { RulerMode.Both => RulerMode.Width, RulerMode.Width => RulerMode.Height, _ => RulerMode.Both };

    /// <summary>"480 × 270", or a width or height on its own, "480", as copied.</summary>
    public static string Plain(Measured size) => size.Diagonal is { } diagonal ? diagonal.ToString(CultureInfo.InvariantCulture) : (size.Width, size.Height) switch
    {
        (_, 0) => size.Width.ToString(CultureInfo.InvariantCulture),
        (0, _) => size.Height.ToString(CultureInfo.InvariantCulture),
        _ => $"{size.Width.ToString(CultureInfo.InvariantCulture)} × {size.Height.ToString(CultureInfo.InvariantCulture)}",
    };

    /// <summary>
    /// "480 × 270 px", and on a screen Windows enlarges, what that is at 100%: "(320 × 180 at 100%)", which is
    /// the size a website's CSS would call it.
    /// </summary>
    public static string Words(Measured size, double scaling)
    {
        if (size.Diagonal is { } diagonal)
        {
            var line = $"{Length(diagonal)} px diagonal";
            return scaling is <= 0 or (> 0.995 and < 1.005) ? line : $"{line} ({Length((int)Math.Round(diagonal / scaling))} at 100%)";
        }
        var what = size.Height == 0 ? " wide" : size.Width == 0 ? " high" : "";
        var words = Plain(size) + " px" + what;
        if (scaling is <= 0 or (> 0.995 and < 1.005))
            return words;
        var plain = new Measured((int)Math.Round(size.Width / scaling), (int)Math.Round(size.Height / scaling));
        return $"{words} ({Plain(plain)} at 100%)";
    }

    /// <summary>One length on its own, for the lines drawn while pointing.</summary>
    public static string Length(int pixels) => pixels.ToString(CultureInfo.InvariantCulture);
}

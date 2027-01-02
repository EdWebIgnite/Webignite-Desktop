using Avalonia;
using Avalonia.Controls;

namespace Webignite.Desktop.Controls;

/// <summary>
/// The ribbon's two parts: the pages on the left, and what the page on screen adds on the right (Mail's buttons for the
/// open mail). The second starts where <see cref="SplitAt"/> says, so it sits over the part of the page it works on and
/// moves with it. Where it wouldn't fit from there it starts further left, never over the pages. With no second part
/// the pages have the whole width.
/// </summary>
public sealed class RibbonSplit : Panel
{
    /// <summary>Where the second part starts, across the window; null for straight after the pages.</summary>
    public static readonly StyledProperty<double?> SplitAtProperty = AvaloniaProperty.Register<RibbonSplit, double?>(nameof(SplitAt));

    public double? SplitAt
    {
        get => GetValue(SplitAtProperty);
        set => SetValue(SplitAtProperty, value);
    }

    static RibbonSplit() => AffectsMeasure<RibbonSplit>(SplitAtProperty);

    private double start;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (pages, second) = (Children[0], Children[1]);
        var width = availableSize.Width;
        second.Measure(Size.Infinity);
        var wanted = second.DesiredSize.Width;
        if (double.IsInfinity(width) || wanted <= 0)
        {
            pages.Measure(availableSize);
            start = pages.DesiredSize.Width;
            return new Size(double.IsInfinity(width) ? start + wanted : Math.Min(width, start), Math.Max(pages.DesiredSize.Height, second.DesiredSize.Height));
        }
        // Too little room for both: each can scroll in its half.
        pages.Measure(new Size(Math.Max(width - wanted, width / 2), availableSize.Height));
        start = Start(pages.DesiredSize.Width, wanted, width, Here(SplitAt));
        second.Measure(new Size(width - start, availableSize.Height));
        return new Size(width, Math.Max(pages.DesiredSize.Height, second.DesiredSize.Height));
    }

    /// <summary>Where the second part starts: at the split, sooner when it wouldn't fit from there, never over the pages.</summary>
    internal static double Start(double pages, double second, double width, double? split) =>
        Math.Max(pages, Math.Min(split ?? pages, width - second));

    // The window's own measure, as this row has it: the ribbon starts a little in from the window's edge.
    private double? Here(double? across) =>
        across is { } x && TopLevel.GetTopLevel(this) is { } window && window.TranslatePoint(new Point(x, 0), this) is { } point ? point.X : null;

    protected override Size ArrangeOverride(Size finalSize)
    {
        var alone = Children[1].DesiredSize.Width <= 0;
        Children[0].Arrange(new Rect(0, 0, alone ? finalSize.Width : start, finalSize.Height));
        Children[1].Arrange(alone ? default : new Rect(start, 0, Math.Max(0, finalSize.Width - start), finalSize.Height));
        return finalSize;
    }
}

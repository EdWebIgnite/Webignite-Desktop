using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A row with something on the left and something on the right that never overlap: when the two don't fit side by
/// side, the row asks for one step tighter at a time (<see cref="Squeeze"/>, 0 for everything with its words, up to
/// <see cref="MostSteps"/>) until they do. The first child sits on the left, the second on the right. What each step
/// takes away is up to whoever sets <see cref="Squeeze"/>; at the last step the left one is cut off rather than drawn
/// under the right one.
/// </summary>
public sealed class SqueezeRow : Panel
{
    public int MostSteps { get; set; } = 3;

    /// <summary>Makes the row one step tighter (0 is room for everything). Called while the row is laid out.</summary>
    public Action<int>? Squeeze { get; set; }

    /// <summary>The step the row is at now, as last laid out.</summary>
    public int Step { get; private set; } = -1;

    public SqueezeRow() => ClipToBounds = true;

    // How wide the two were together at each step, as last measured, so the row knows when a looser step fits again
    // without trying it (which would undo and redo the squeeze on every pass).
    private readonly Dictionary<int, double> widths = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        var infinite = new Size(double.PositiveInfinity, availableSize.Height);
        if (Step < 0)
            Go(0);
        var room = availableSize.Width;
        Size left, right;
        while (true)
        {
            left = Measure(0, infinite);
            right = Measure(1, infinite);
            widths[Step] = left.Width + right.Width;
            if (double.IsInfinity(room))
                break;
            if (widths[Step] > room && Step < MostSteps)
                Go(Step + 1);
            else if (Step > 0 && widths.TryGetValue(Step - 1, out var looser) && looser <= room)
                Go(Step - 1);
            else
                break;
        }
        var width = double.IsInfinity(room) ? left.Width + right.Width : room;
        return new Size(width, Math.Max(left.Height, right.Height));
    }

    private void Go(int step)
    {
        Step = step;
        Squeeze?.Invoke(step);
        // A word hidden deep inside only tells its parents at the next layout pass; they are told now, so the sizes
        // measured straight after are the new ones.
        foreach (var child in Children)
        {
            child.InvalidateMeasure();
            foreach (var inside in child.GetVisualDescendants().OfType<Layoutable>())
                inside.InvalidateMeasure();
        }
    }

    private Size Measure(int at, Size size)
    {
        if (at >= Children.Count)
            return default;
        Children[at].Measure(size);
        return Children[at].DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var right = Children.Count > 1 ? Children[1].DesiredSize.Width : 0;
        if (Children.Count > 1)
            Children[1].Arrange(new Rect(Math.Max(0, finalSize.Width - right), 0, right, finalSize.Height));
        if (Children.Count > 0)
            Children[0].Arrange(new Rect(0, 0, Math.Max(0, Math.Min(Children[0].DesiredSize.Width, finalSize.Width - right)), finalSize.Height));
        return finalSize;
    }
}

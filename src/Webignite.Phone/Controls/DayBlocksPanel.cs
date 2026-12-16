using Avalonia;
using Avalonia.Controls;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Controls;

/// <summary>
/// The entries in a day's hours: each child (an item of <see cref="DayBlock"/>) goes down as far as its start and
/// as tall as it lasts, and side by side with whatever shares its time, splitting the width into its lanes.
/// </summary>
public sealed class DayBlocksPanel : Panel
{
    private const double Gap = 3;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width;
        var height = 0.0;
        foreach (var child in Children)
        {
            if (child.DataContext is not DayBlock block)
                continue;
            child.Measure(new Size(Math.Max(0, width / block.Lanes - Gap), block.Height));
            height = Math.Max(height, block.Top + block.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children)
        {
            if (child.DataContext is not DayBlock block)
                continue;
            var lane = finalSize.Width / block.Lanes;
            child.Arrange(new Rect(lane * block.Lane, block.Top, Math.Max(0, lane - Gap), block.Height));
        }
        return finalSize;
    }
}

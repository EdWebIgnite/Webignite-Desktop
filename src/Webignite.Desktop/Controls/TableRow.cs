using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;
using Avalonia.VisualTree;
using Webignite.Core.Layout;

namespace Webignite.Desktop.Controls;

/// <summary>
/// Lays one row of a table out in the columns of the <see cref="Table"/> it is in: each child goes in the column
/// its <c>Grid.Column</c> names (across <c>Grid.ColumnSpan</c> columns), <see cref="Table.CellInset"/> in from
/// the column's edges, and in the middle of the row's height unless it asks for the top or bottom. A child that
/// is right-aligned (an amount) keeps to the right of its column. Outside a table, every child is in one column.
/// A panel of its own rather than a <see cref="Panel"/>, so the heading can draw its dividers over its background.
/// </summary>
public class TableRow : Control
{
    public static readonly StyledProperty<Thickness> PaddingProperty =
        AvaloniaProperty.Register<TableRow, Thickness>(nameof(Padding), new Thickness(4, 6));

    public static readonly StyledProperty<IBrush?> BackgroundProperty = Panel.BackgroundProperty.AddOwner<TableRow>();

    static TableRow()
    {
        AffectsMeasure<TableRow>(PaddingProperty, Table.StateProperty);
        AffectsRender<TableRow>(BackgroundProperty);
    }

    private TableState? joined;

    public TableRow() => Children.CollectionChanged += ChildrenChanged;

    /// <summary>The cells, each placed by its <c>Grid.Column</c>.</summary>
    [Content]
    public Avalonia.Controls.Controls Children { get; } = [];

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    private void ChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            LogicalChildren.Clear();
            VisualChildren.Clear();
            LogicalChildren.AddRange(Children);
            VisualChildren.AddRange(Children);
        }
        else
        {
            foreach (var old in e.OldItems?.OfType<Control>() ?? [])
            {
                LogicalChildren.Remove(old);
                VisualChildren.Remove(old);
            }
            foreach (var added in e.NewItems?.OfType<Control>() ?? [])
            {
                LogicalChildren.Add(added);
                VisualChildren.Add(added);
            }
        }
        InvalidateMeasure();
    }

    public override void Render(DrawingContext context)
    {
        if (Background is { } background)
            context.FillRectangle(background, new Rect(Bounds.Size));
    }

    /// <summary>Room round the cells: the sides line the first and last cells up with the heading's, top and bottom keep a tall cell off the row's lines.</summary>
    public Thickness Padding
    {
        get => GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    /// <summary>Where each column ends, from the left of the row, as last laid out.</summary>
    protected double[] Edges { get; private set; } = [];

    protected TableState? State => Table.GetState(this);

    protected IReadOnlyList<TableColumn> Columns => State?.Columns ?? [];

    /// <summary>The room the columns share in a row this wide.</summary>
    protected double Room(double width) => double.IsInfinity(width) ? width : Math.Max(0, width - Padding.Left - Padding.Right);

    protected double[] WidthsFor(double width) =>
        Columns.Count == 0 ? [Room(double.IsInfinity(width) ? 0 : width)] : TableColumns.Widths(Columns, Room(width));

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Join();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Leave();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == Table.StateProperty && this.IsAttachedToVisualTree())
        {
            Leave();
            Join();
        }
    }

    private void Join()
    {
        if (State is not { } state)
            return;
        joined = state;
        state.Changed += ColumnsChanged;
        if (this is not TableHead)
            state.Join(this);
    }

    private void Leave()
    {
        if (joined is null)
            return;
        joined.Changed -= ColumnsChanged;
        joined.Leave(this);
        joined = null;
    }

    private void ColumnsChanged(object? sender, EventArgs e) => InvalidateMeasure();

    private (int First, int Last) Span(Control child, int count)
    {
        var first = Math.Clamp(Grid.GetColumn(child), 0, Math.Max(0, count - 1));
        var last = Math.Clamp(first + Math.Max(1, Grid.GetColumnSpan(child)) - 1, first, Math.Max(0, count - 1));
        return (first, last);
    }

    private static double Across(double[] widths, int first, int last)
    {
        var sum = 0.0;
        for (var i = first; i <= last; i++)
            sum += widths[i];
        return sum;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var widths = WidthsFor(availableSize.Width);
        var tallest = 0.0;
        foreach (var child in Children)
        {
            var (first, last) = Span(child, widths.Length);
            var room = Math.Max(0, Across(widths, first, last) - 2 * Table.CellInset);
            child.Measure(new Size(room, double.PositiveInfinity));
            if (child.IsVisible)
                tallest = Math.Max(tallest, child.DesiredSize.Height);
        }
        var least = widths.Sum() + Padding.Left + Padding.Right;
        var width = double.IsInfinity(availableSize.Width) ? least : Math.Max(least, availableSize.Width);
        return new Size(width, tallest + Padding.Top + Padding.Bottom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var widths = WidthsFor(finalSize.Width);
        var edges = new double[widths.Length];
        var x = Padding.Left;
        for (var i = 0; i < widths.Length; i++)
        {
            x += widths[i];
            edges[i] = x;
        }
        Edges = edges;
        var top = Padding.Top;
        var height = Math.Max(0, finalSize.Height - Padding.Top - Padding.Bottom);
        foreach (var child in Children)
        {
            var (first, last) = Span(child, widths.Length);
            var left = (first == 0 ? Padding.Left : edges[first - 1]) + Table.CellInset;
            var room = Math.Max(0, edges[last] - Table.CellInset - left);
            if (child.VerticalAlignment == VerticalAlignment.Stretch)
            {
                // Text in a cell sits in the middle of the row, as a table's should; only a child that asks keeps to an edge.
                var tall = Math.Min(child.DesiredSize.Height, height);
                child.Arrange(new Rect(left, top + (height - tall) / 2, room, tall));
            }
            else
            {
                child.Arrange(new Rect(left, top, room, height));
            }
        }
        return finalSize;
    }

    /// <summary>How wide the widest cell in a column wants to be, untrimmed, for fitting the column to it.</summary>
    internal double Widest(int column)
    {
        var widest = 0.0;
        foreach (var child in Children)
        {
            if (!child.IsVisible || Grid.GetColumn(child) != column || Grid.GetColumnSpan(child) > 1)
                continue;
            child.Measure(Size.Infinity);
            widest = Math.Max(widest, child.DesiredSize.Width);
        }
        InvalidateMeasure();
        return widest;
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A table's heading row: the column titles, laid out as its rows are (<see cref="TableRow"/>), with a thin
/// divider between titles. The divider is also the grip: the pointer turns to the resize arrows on it, a drag
/// makes the column on its left wider or narrower, and a double-click fits that column to what is in it. The
/// widths are kept under the table's key. Right-click puts the columns back as the page had them.
/// </summary>
public sealed class TableHead : TableRow
{
    /// <summary>How near a divider the pointer must be to take hold of it, either side.</summary>
    private const double Grip = 5;

    public static readonly StyledProperty<IBrush?> DividerBrushProperty =
        AvaloniaProperty.Register<TableHead, IBrush?>(nameof(DividerBrush));

    private static readonly Cursor Resize = new(StandardCursorType.SizeWestEast);

    static TableHead() => AffectsRender<TableHead>(DividerBrushProperty);

    private int dragging = -1;
    private double dragFrom;
    private double widthFrom;

    public TableHead()
    {
        var reset = new MenuItem { Header = "Put the column widths back" };
        reset.Click += (_, _) =>
        {
            State?.Reset();
            State?.Save();
        };
        ContextMenu = new ContextMenu { Items = { reset } };
    }

    public IBrush? DividerBrush
    {
        get => GetValue(DividerBrushProperty);
        set => SetValue(DividerBrushProperty, value);
    }

    /// <summary>The divider after column <paramref name="column"/> is drawn and can be dragged: the column can change
    /// width, and a column after it does too (not only a chevron that keeps its width).</summary>
    private bool HasDivider(int column)
    {
        var columns = Columns;
        if (column < 0 || column >= columns.Count - 1 || !columns[column].CanResize)
            return false;
        for (var i = column + 1; i < columns.Count; i++)
            if (columns[i].CanResize)
                return true;
        return false;
    }

    private int DividerAt(double x)
    {
        var edges = Edges;
        for (var i = 0; i < edges.Length; i++)
            if (HasDivider(i) && Math.Abs(x - edges[i]) <= Grip)
                return i;
        return -1;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        InvalidateVisual();
        return size;
    }

    public sealed override void Render(DrawingContext context)
    {
        base.Render(context);
        if (DividerBrush is not { } brush)
            return;
        var pen = new Pen(brush, 1);
        var inset = Math.Round(Bounds.Height * 0.25);
        var edges = Edges;
        for (var i = 0; i < edges.Length; i++)
        {
            if (!HasDivider(i))
                continue;
            var x = Math.Round(edges[i]) + 0.5;
            context.DrawLine(pen, new Point(x, inset), new Point(x, Bounds.Height - inset));
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var x = e.GetPosition(this).X;
        if (dragging >= 0 && State is { } state)
        {
            state.Resize(dragging, widthFrom + x - dragFrom, Room(Bounds.Width));
            e.Handled = true;
            return;
        }
        Cursor = DividerAt(x) >= 0 ? Resize : null;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (dragging < 0)
            Cursor = null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (State is not { } state || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var x = e.GetPosition(this).X;
        var column = DividerAt(x);
        if (column < 0)
            return;
        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            state.Fit(column, ContentWidth(column), Room(Bounds.Width));
            state.Save();
            return;
        }
        var widths = WidthsFor(Bounds.Width);
        dragging = column;
        dragFrom = x;
        widthFrom = widths[column];
        e.Pointer.Capture(this);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (dragging < 0)
            return;
        e.Handled = true;
        e.Pointer.Capture(null);
        EndDrag();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
    }

    private void EndDrag()
    {
        if (dragging < 0)
            return;
        dragging = -1;
        State?.Save();
    }

    /// <summary>The width that shows the title and every cell on screen in the column whole, with their insets.</summary>
    private double ContentWidth(int column)
    {
        var widest = Widest(column);
        if (State is { } state)
            foreach (var row in state.Rows)
                widest = Math.Max(widest, row.Widest(column));
        return widest + 2 * Table.CellInset;
    }
}

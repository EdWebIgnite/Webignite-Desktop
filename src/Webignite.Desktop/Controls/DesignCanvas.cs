using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Webignite.Core.Documents;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Controls;

/// <summary>
/// The pages of a quote or invoice design, one under the other, as they print. Blocks are clicked to pick them and
/// dragged to move them, with a line where they would land; the edges between columns are dragged to make them wider.
/// Sizes and places are in points on the page, so nothing depends on how big the window is.
/// </summary>
public sealed class DesignCanvas : Control
{
    private const double Around = 20, Between = 20, Widest = 1.7, Narrowest = 0.55, StartsMoving = 4;

    private DesignToolViewModel? tool;
    private double zoom = 1;
    private string? over;
    private (int Page, Point At)? pressed;
    private string? moving;
    private DesignBlockKind? adding;
    private bool dragging;
    private DesignSpot? spot;
    private int spotPage;
    private Point pointer;
    private (int? Row, int Cell, double Left, double Right)? sizing;

    public DesignCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        Avalonia.Automation.AutomationProperties.SetName(this, "The page");
    }

    /// <summary>A block is on its way to a new place.</summary>
    public bool IsDragging => dragging;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(DataContext as DesignToolViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as DesignToolViewModel);
    }

    private void Follow(DesignToolViewModel? next)
    {
        if (tool == next)
            return;
        if (tool is not null)
            tool.Drawn -= Show;
        tool = next;
        if (tool is not null)
            tool.Drawn += Show;
        Show();
    }

    private void Show()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    // Laying out

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width;
        zoom = Math.Clamp((width - 2 * Around) / DocumentPages.Width, Narrowest, Widest);
        var pages = Math.Max(1, tool?.Pages.Count ?? 1);
        return new Size(Math.Min(width, DocumentPages.Width * zoom + 2 * Around), 2 * Around + pages * DocumentPages.Height * zoom + (pages - 1) * Between);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Drawn again at the size shown, so the words stay sharp; put off until this pass is over, as it measures again.
        var wanted = zoom * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => tool?.DrawAt(wanted));
        return base.ArrangeOverride(finalSize);
    }

    private Rect PageAt(int page) =>
        new(Math.Max(Around, (Bounds.Width - DocumentPages.Width * zoom) / 2), Around + page * (DocumentPages.Height * zoom + Between), DocumentPages.Width * zoom, DocumentPages.Height * zoom);

    private Rect OnScreen(int page, DesignBox box)
    {
        var at = PageAt(page);
        return new Rect(at.X + box.X * zoom, at.Y + box.Y * zoom, box.Width * zoom, box.Height * zoom);
    }

    // The page under a point and where on it, in points; between pages, the nearest one.
    private (int Page, Point At) OnPage(Point point)
    {
        var pages = Math.Max(1, tool?.Pages.Count ?? 1);
        var page = Math.Clamp((int)((point.Y - Around + Between / 2) / (DocumentPages.Height * zoom + Between)), 0, pages - 1);
        var at = PageAt(page);
        return (page, new Point((point.X - at.X) / zoom, (point.Y - at.Y) / zoom));
    }

    /// <summary>Where on this control the middle of a block is, for tests and the screenshot tool.</summary>
    public Point? MiddleOf(string blockId) =>
        tool?.Places.Blocks.FirstOrDefault(b => b.Id == blockId) is { } place ? OnScreen(place.Page, place.Box).Center : null;

    // Drawing. The pages are drawn beforehand (DesignToolViewModel), so nothing here can fail over a font or a picture.

    private IBrush Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Gray;

    public override void Render(DrawingContext context)
    {
        // Something to click on between the pages.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (tool is not { } model)
            return;
        var line = new Pen(Brush("Line"));
        for (var i = 0; i < model.Pages.Count; i++)
        {
            var at = PageAt(i);
            context.DrawImage(model.Pages[i], new Rect(model.Pages[i].Size), at);
            context.DrawRectangle(line, at);
        }

        var accent = Brush("DropMark");
        var picked = model.SelectedRow is { } row ? model.Places.Rows.Where(r => r.Id == row.Id).ToList() : [];
        foreach (var place in picked)
        {
            // The row picked, with its columns, so it shows what can be made wider.
            context.DrawRectangle(new Pen(accent, 1, DashStyle.Dash), OnScreen(place.Page, place.Box).Inflate(new Thickness(5, 2)));
            for (var i = 0; i + 1 < place.Cells.Count; i++)
                Handle(context, accent, place.Page, DesignPlaces.Middle(place, i), place.Box);
        }
        foreach (var place in model.Places.Blocks)
        {
            if (place.Id == model.SelectedId)
                context.DrawRectangle(new Pen(accent, 2), OnScreen(place.Page, place.Box).Inflate(3), 3);
            else if (place.Id == over && !dragging)
                context.DrawRectangle(new Pen(accent), OnScreen(place.Page, place.Box).Inflate(3), 3);
        }
        if (model.IsLines)
            foreach (var (page, table) in model.Places.Tables)
                foreach (var edge in DesignPlaces.ColumnEdges(model.Design, table))
                    Handle(context, accent, page, edge, table);

        if (!dragging)
            return;
        if (spot is { } where && model.Places.LineFor(model.Design, where, spotPage) is var (onPage, mark))
        {
            var bar = OnScreen(onPage, mark);
            context.DrawLine(new Pen(accent, 4, lineCap: PenLineCap.Round), bar.TopLeft, bar.BottomRight);
        }
        var kind = adding ?? model.Design.Block(moving)?.Kind;
        if (kind is { } dragged)
        {
            var words = new FormattedText(DesignEditing.Label(dragged), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 13, Brush("OnPrimary"));
            var card = new Rect(pointer.X + 12, pointer.Y + 8, words.Width + 20, words.Height + 10);
            context.DrawRectangle(Brush("Primary"), null, card, 5, 5);
            context.DrawText(words, new Point(card.X + 10, card.Y + 5));
        }
    }

    private void Handle(DrawingContext context, IBrush brush, int page, double x, DesignBox box)
    {
        var line = OnScreen(page, new DesignBox(x, box.Y, 0, box.Height));
        context.DrawLine(new Pen(brush, 1, DashStyle.Dot), line.TopLeft, line.BottomLeft);
        context.DrawRectangle(brush, null, new Rect(line.X - 2.5, line.Center.Y - 9, 5, 18), 2.5, 2.5);
    }

    // Picking and dragging

    /// <summary>Starts dragging something new onto the page, as the pointer leaves its button.</summary>
    public void StartAdding(DesignBlockKind kind, PointerEventArgs e)
    {
        e.Pointer.Capture(this);
        adding = kind;
        dragging = true;
        Focus();
        Hover(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (tool is not { } model || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        Focus();
        e.Handled = true;
        e.Pointer.Capture(this);
        var (page, at) = OnPage(e.GetPosition(this));
        if (EdgeAt(page, at) is { } edge)
        {
            // A step of its own, so Esc puts back this drag and nothing before it.
            model.EndStep();
            sizing = Sides(edge, page);
            return;
        }
        var block = model.Places.BlockAt(page, at.X, at.Y);
        pressed = (page, e.GetPosition(this));
        moving = block?.Id;
        model.Pick(block?.Id, model.Places.Rows.FirstOrDefault(r => r.Page == page && at.Y >= r.Box.Y && at.Y <= r.Box.Bottom && at.X >= r.Box.X - 8 && at.X <= r.Box.Right + 8)?.Id);
    }

    // Only the edges of what is picked are dragged, as those are the ones with a handle showing.
    private (int? Row, int Cell)? EdgeAt(int page, Point at)
    {
        if (tool?.Places.EdgeAt(tool.Design, page, at.X, at.Y) is not { } edge)
            return null;
        return edge.Row is { } row ? tool.Design.Rows[row].Id == tool.SelectedRow?.Id ? edge : null : tool.IsLines ? edge : null;
    }

    // The two columns either side of an edge: where the first starts and the second ends.
    private (int? Row, int Cell, double Left, double Right)? Sides((int? Row, int Cell) edge, int page)
    {
        if (edge.Row is { } row)
        {
            var cells = tool!.Places.Rows.First(r => r.Row == row && r.Page == page).Cells;
            return (row, edge.Cell, cells[edge.Cell].X, cells[edge.Cell + 1].X + cells[edge.Cell + 1].Width);
        }
        var table = tool!.Places.Tables.First(t => t.Page == page).Box;
        double[] edges = [table.X, .. DesignPlaces.ColumnEdges(tool.Design, table), table.Right];
        return (null, edge.Cell, edges[edge.Cell], edges[edge.Cell + 2]);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (tool is not { } model)
            return;
        var (page, at) = OnPage(e.GetPosition(this));
        if (sizing is { } size)
        {
            model.Resize(size.Row, size.Cell, (at.X - size.Left) / (size.Right - size.Left));
            return;
        }
        if (!dragging && pressed is { } start && moving is not null && Point.Distance(start.At, e.GetPosition(this)) > StartsMoving)
            dragging = true;
        if (dragging)
        {
            Hover(e);
            return;
        }
        var under = model.Places.BlockAt(page, at.X, at.Y)?.Id;
        Cursor = EdgeAt(page, at) is not null ? new Cursor(StandardCursorType.SizeWestEast) : under is not null ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
        if (under == over)
            return;
        over = under;
        InvalidateVisual();
    }

    private void Hover(PointerEventArgs e)
    {
        if (tool is not { } model)
            return;
        pointer = e.GetPosition(this);
        var (page, at) = OnPage(pointer);
        var kind = adding ?? model.Design.Block(moving)?.Kind;
        // Well off the paper is a change of mind: letting go there does nothing.
        spot = kind is { } dragged && at.X > -20 && at.X < DocumentPages.Width + 20 ? model.Places.SpotAt(model.Design, dragged, page, at.X, at.Y, adding is null ? moving : null) : null;
        spotPage = page;
        ScrollAlong(e);
        InvalidateVisual();
    }

    // Near the top or bottom of what shows, the page moves along.
    private void ScrollAlong(PointerEventArgs e)
    {
        if (this.FindAncestorOfType<ScrollViewer>() is not { } scroller)
            return;
        var y = e.GetPosition(scroller).Y;
        var by = y < 30 ? -14 : y > scroller.Bounds.Height - 30 ? 14 : 0;
        if (by != 0)
            scroller.Offset = scroller.Offset.WithY(Math.Clamp(scroller.Offset.Y + by, 0, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height)));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var (what, isNew, where, wasDragging) = (moving, adding, spot, dragging);
        Stop();
        e.Pointer.Capture(null);
        if (!wasDragging || where is null || tool is null)
            return;
        if (isNew is { } kind)
            tool.Add(kind, where);
        else if (what is not null)
            tool.Move(what, where);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Stop();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        over = null;
        InvalidateVisual();
    }

    private void Stop()
    {
        if (sizing is not null)
            tool?.EndStep();
        sizing = null;
        pressed = null;
        moving = null;
        adding = null;
        dragging = false;
        spot = null;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || tool is not { } model || e.KeyModifiers != KeyModifiers.None)
            return;
        switch (e.Key)
        {
            // Esc puts back what is being dragged, then lets go of what is picked, and only then closes the window.
            case Key.Escape when dragging || sizing is not null:
                if (sizing is not null)
                    model.TakeStepBack();
                Stop();
                break;
            case Key.Escape when model.SelectedRow is not null:
                model.Pick(null);
                break;
            case Key.Delete or Key.Back when model.IsBlock:
                model.RemoveCommand.Execute(null);
                break;
            case Key.Up when model.SelectedRow is not null:
                model.NudgeCommand.Execute("-1");
                break;
            case Key.Down when model.SelectedRow is not null:
                model.NudgeCommand.Execute("1");
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}

/// <summary>The size of the paper, in points.</summary>
internal static class DocumentPages
{
    public const double Width = Webignite.Tools.DocumentPdfMaker.PageWidth, Height = Webignite.Tools.DocumentPdfMaker.PageHeight;
}

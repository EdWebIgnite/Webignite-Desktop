using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Webignite.Core.Tools;

namespace Webignite.Desktop.Views;

/// <summary>
/// The screen ruler: the frozen screen shown over the real one. Pointing measures the stretch of one colour
/// through the pointer, across and down (the gap between two things, or a block's size); dragging measures a
/// box. A click or Enter keeps the size, Esc or a right-click stops. One covers each monitor.
/// </summary>
public sealed class RulerWindow : Window
{
    private readonly TaskCompletionSource<Measured?> measured = new();
    private bool closed;

    public RulerWindow(Bitmap frozen, PixelRect bounds, double scaling, bool showHelp = true)
    {
        WindowDecorations = WindowDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = bounds.Position;
        Width = bounds.Width / scaling;
        Height = bounds.Height / scaling;
        Cursor = new Cursor(StandardCursorType.Cross);
        Scaling = scaling;
        Canvas = new RulerCanvas(frozen, scaling) { Done = Finish, ShowHelp = showHelp };
        Content = Canvas;
        Closed += (_, _) =>
        {
            closed = true;
            measured.TrySetResult(null);
        };
    }

    /// <summary>How much Windows enlarges this monitor, to say what a size is at 100%.</summary>
    public double Scaling { get; }

    public RulerCanvas Canvas { get; }

    /// <summary>The size kept, or null when stopped.</summary>
    public Task<Measured?> Kept => measured.Task;

    public void Dismiss()
    {
        if (!closed)
            Close();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Activate();
        Canvas.Focus();
    }

    private void Finish(Measured? size)
    {
        measured.TrySetResult(size);
        Dismiss();
    }
}

/// <summary>
/// Draws the frozen screen with the measuring lines; reads one row and one column of pixels each move. A bar at the
/// top picks how to measure: the stretch under the pointer, a straight line or a diagonal line between two clicks
/// (U, S and D; P switches the straight line on and off). A straight line is only ever dead level or plumb: across
/// or down as W and H say, or in B the way the pointer moved further. W measures only widths, H only heights, B
/// both (Tab goes round them). Dragging a box works in every mode. The arrow keys move a pixel at a time (Shift,
/// ten); a magnifier shows the pixels round the pointer and their colour code.
/// </summary>
public sealed class RulerCanvas : Control
{
    private readonly Bitmap frozen;
    private readonly double scaling;
    private (int X, int Y) pointer;
    private (int X, int Y)? dragFrom;
    private (int X, int Y)? firstPoint;
    private PixelRun across;
    private PixelRun down;
    private uint colour;
    private bool pointed;
    private readonly List<(Rect Area, Action Pick)> bar = [];

    public RulerCanvas(Bitmap frozen, double scaling)
    {
        this.frozen = frozen;
        this.scaling = scaling;
        Focusable = true;
    }

    internal Action<Measured?>? Done { get; init; }

    internal bool ShowHelp { get; init; } = true;

    /// <summary>What is measured: both ways, only widths, or only heights.</summary>
    public RulerMode Mode { get; private set; }

    /// <summary>How it measures: under the pointer, a straight line or a diagonal line.</summary>
    public RulerLine Line { get; private set; }

    /// <summary>Between two points: click the first point, then the second.</summary>
    public bool Points => Line != RulerLine.UnderPointer;

    /// <summary>The first point while measuring point to point, before the second is clicked.</summary>
    public bool HasFirstPoint => firstPoint is not null;

    /// <summary>What a click would keep now: the box being dragged, the line from the first point, or the stretch under the pointer.</summary>
    public Measured? Now => !pointed ? null
        : dragFrom is { } from && IsDrag(from) ? ScreenRuler.In(Mode, ScreenRuler.Box(from.X, from.Y, pointer.X, pointer.Y).Size)
        : firstPoint is { } first ? ScreenRuler.Line(first.X, first.Y, pointer.X, pointer.Y, Line, Mode)
        : Points ? null
        : ScreenRuler.In(Mode, new Measured(across.Length, down.Length));

    private bool IsDrag((int X, int Y) from) =>
        Math.Abs(pointer.X - from.X) > ScreenRuler.ClickSlack || Math.Abs(pointer.Y - from.Y) > ScreenRuler.ClickSlack;

    // Public so the screenshot tool can drive it without a mouse.
    public void Hover(Point at) => MoveTo((int)(at.X * scaling), (int)(at.Y * scaling));

    private void MoveTo(int x, int y)
    {
        var size = frozen.PixelSize;
        pointer = (Math.Clamp(x, 0, size.Width - 1), Math.Clamp(y, 0, size.Height - 1));
        var row = Read(new PixelRect(0, pointer.Y, size.Width, 1));
        across = ScreenRuler.Reach(row, pointer.X);
        down = ScreenRuler.Reach(Read(new PixelRect(pointer.X, 0, 1, size.Height)), pointer.Y);
        colour = row[pointer.X];
        pointed = true;
        InvalidateVisual();
    }

    public void Press(Point at)
    {
        Hover(at);
        dragFrom = pointer;
    }

    public void Release(Point at)
    {
        Hover(at);
        var from = dragFrom ?? pointer;
        var dragged = dragFrom is not null && IsDrag(from);
        dragFrom = null;
        if (Points && !dragged)
        {
            // Point to point: the first click sets where it starts, the second keeps the measure.
            if (firstPoint is null)
            {
                firstPoint = pointer;
                InvalidateVisual();
                return;
            }
        }
        else if (dragged)
        {
            Done?.Invoke(ScreenRuler.In(Mode, ScreenRuler.Box(from.X, from.Y, pointer.X, pointer.Y).Size));
            return;
        }
        Done?.Invoke(Now);
    }

    public void Stop() => Done?.Invoke(null);

    /// <summary>Measures only widths, only heights, or both; a measure started stays where it is.</summary>
    public void Use(RulerMode mode)
    {
        Mode = mode;
        InvalidateVisual();
    }

    /// <summary>How to measure; switching drops a first point already set.</summary>
    public void Use(RulerLine line)
    {
        Line = line;
        firstPoint = null;
        InvalidateVisual();
    }

    /// <summary>A straight line between two points on or off.</summary>
    public void UsePoints(bool on) => Use(on ? RulerLine.Straight : RulerLine.UnderPointer);

    /// <summary>Clicks the bar at the top, as the mouse would: true when a button there was hit.</summary>
    public bool ClickBar(Point at)
    {
        foreach (var (area, pick) in bar)
        {
            if (!area.Contains(at))
                continue;
            pick();
            return true;
        }
        return false;
    }

    private bool OnBar(Point at) => bar.Any(b => b.Area.Contains(at));

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        Cursor = OnBar(at) ? new Cursor(StandardCursorType.Hand) : null;
        Hover(at);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            // A right-click lets go of a first point; with none, it stops.
            if (firstPoint is not null)
            {
                firstPoint = null;
                InvalidateVisual();
            }
            else
                Stop();
        }
        else if (!ClickBar(e.GetPosition(this)))
            Press(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (dragFrom is not null)
            Release(e.GetPosition(this));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        switch (e.Key)
        {
            case Key.Escape when firstPoint is not null:
                firstPoint = null;
                InvalidateVisual();
                break;
            case Key.Escape:
                Stop();
                break;
            case Key.Enter when Points && firstPoint is null && pointed:
                firstPoint = pointer;
                InvalidateVisual();
                break;
            case Key.Enter when Now is not null:
                Done?.Invoke(Now);
                break;
            case Key.W:
                Use(RulerMode.Width);
                break;
            case Key.H:
                Use(RulerMode.Height);
                break;
            case Key.B:
                Use(RulerMode.Both);
                break;
            case Key.Tab:
                Use(ScreenRuler.Next(Mode));
                break;
            case Key.P:
                Use(Line == RulerLine.Straight ? RulerLine.UnderPointer : RulerLine.Straight);
                break;
            case Key.U:
                Use(RulerLine.UnderPointer);
                break;
            case Key.S:
                Use(RulerLine.Straight);
                break;
            case Key.D:
                Use(RulerLine.Diagonal);
                break;
            // The arrows move a pixel at a time, Shift ten, for edges too fine for the mouse.
            case Key.Left when pointed:
                MoveTo(pointer.X - step, pointer.Y);
                break;
            case Key.Right when pointed:
                MoveTo(pointer.X + step, pointer.Y);
                break;
            case Key.Up when pointed:
                MoveTo(pointer.X, pointer.Y - step);
                break;
            case Key.Down when pointed:
                MoveTo(pointer.X, pointer.Y + step);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private uint[] Read(PixelRect area)
    {
        var found = new uint[area.Width * area.Height];
        var handle = GCHandle.Alloc(found, GCHandleType.Pinned);
        try
        {
            frozen.CopyPixels(area, handle.AddrOfPinnedObject(), found.Length * 4, area.Width * 4);
        }
        finally
        {
            handle.Free();
        }
        return found;
    }

    private string Help => Line switch
    {
        RulerLine.Straight => "Click two points: the line stays dead level or plumb.  W across · H down · B the way you move · arrows nudge · Esc to stop",
        RulerLine.Diagonal => "Click two points: the line runs straight between them, at any angle.  Arrows nudge · Esc to stop",
        _ => "Point at a gap or a block, or drag a box; a click copies.  W width · H height · B both · arrows nudge · Esc to stop",
    };

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        context.DrawImage(frozen, all);
        // While measuring near the top, the bar gets out of the way at the bottom.
        var busy = dragFrom is not null || firstPoint is not null;
        var barTop = busy && pointed && pointer.Y / scaling < 110 ? all.Height - 52 : 12;
        var barBottom = Bar(context, all, barTop);
        if (ShowHelp)
            Label(context, Help, new Point(all.Width / 2, barTop > 12 ? barTop - 34 : barBottom + 6), all, centred: true, size: 12);
        if (!pointed)
            return;
        var blue = Brush("MarkBlue", Colors.DodgerBlue);
        var line = new Pen(blue, 1);
        var x = pointer.X / scaling;
        var y = pointer.Y / scaling;
        Loupe(context, all, x, y);
        if (dragFrom is { } from && IsDrag(from))
        {
            var (left, top, size) = ScreenRuler.Box(from.X, from.Y, pointer.X, pointer.Y);
            var box = new Rect(left / scaling, top / scaling, size.Width / scaling, size.Height / scaling);
            using (context.PushOpacity(0.15))
                context.FillRectangle(blue, box);
            context.DrawRectangle(null, line, box);
            Label(context, ScreenRuler.Words(ScreenRuler.In(Mode, size), scaling), new Point(box.Right + 10, box.Bottom + 10), all);
            return;
        }
        if (firstPoint is { } first)
        {
            var a = new Point(first.X / scaling, first.Y / scaling);
            var size = ScreenRuler.Line(first.X, first.Y, pointer.X, pointer.Y, Line, Mode);
            if (Line == RulerLine.Diagonal)
            {
                var end = new Point(x, y);
                context.DrawLine(line, a, end);
                Dot(context, blue, a);
                Dot(context, blue, end);
                Label(context, $"{ScreenRuler.Words(size, scaling)}, {ScreenRuler.Length(size.Width)} across and {ScreenRuler.Length(size.Height)} down",
                    new Point(end.X + 14, end.Y + 14), all);
                return;
            }
            // A straight line: locked level or plumb from the first point, whatever the pointer's wobble, with a
            // tick across each end. A faint line to the pointer shows how far off the hand is.
            var across = ScreenRuler.StraightWay(first.X, first.Y, pointer.X, pointer.Y, Mode) == RulerMode.Width;
            var b = across ? new Point(x, a.Y) : new Point(a.X, y);
            if (b != new Point(x, y))
                using (context.PushOpacity(0.35))
                    context.DrawLine(new Pen(blue, 1, new DashStyle([3, 3], 0)), b, new Point(x, y));
            context.DrawLine(new Pen(blue, 2), a, b);
            foreach (var end in new[] { a, b })
                context.DrawLine(new Pen(blue, 2), across ? new Point(end.X, end.Y - 6) : new Point(end.X - 6, end.Y),
                    across ? new Point(end.X, end.Y + 6) : new Point(end.X + 6, end.Y));
            Label(context, ScreenRuler.Words(size, scaling) + (across ? ", dead level" : ", dead plumb"), new Point(b.X + 14, b.Y + 14), all);
            return;
        }
        if (Points)
        {
            Label(context, "Click the first point", new Point(x + 14, y + 14), all);
            return;
        }
        // Across and down through the pointer, each as long as the colour under it runs, with a tick at both ends.
        if (Mode != RulerMode.Height)
        {
            var acrossFrom = across.Start / scaling;
            var acrossTo = (across.End + 1) / scaling;
            context.DrawLine(line, new Point(acrossFrom, y), new Point(acrossTo, y));
            context.DrawLine(line, new Point(acrossFrom, y - 5), new Point(acrossFrom, y + 5));
            context.DrawLine(line, new Point(acrossTo, y - 5), new Point(acrossTo, y + 5));
        }
        if (Mode != RulerMode.Width)
        {
            var downFrom = down.Start / scaling;
            var downTo = (down.End + 1) / scaling;
            context.DrawLine(line, new Point(x, downFrom), new Point(x, downTo));
            context.DrawLine(line, new Point(x - 5, downFrom), new Point(x + 5, downFrom));
            context.DrawLine(line, new Point(x - 5, downTo), new Point(x + 5, downTo));
        }
        if (Now is { } now)
            Label(context, ScreenRuler.Words(now, scaling), new Point(x + 14, y + 14), all);
    }

    // The bar along the top: how to measure, which way, and Stop. Lays out its buttons for clicks and returns its bottom edge.
    private double Bar(DrawingContext context, Rect all, double top)
    {
        bar.Clear();
        var items = new (string Words, bool On, Action Pick)[]
        {
            ("Under the pointer", Line == RulerLine.UnderPointer, () => Use(RulerLine.UnderPointer)),
            ("Straight line", Line == RulerLine.Straight, () => Use(RulerLine.Straight)),
            ("Diagonal line", Line == RulerLine.Diagonal, () => Use(RulerLine.Diagonal)),
            ("", false, () => { }),
            ("Width", Mode == RulerMode.Width && Line != RulerLine.Diagonal, () => Use(RulerMode.Width)),
            ("Height", Mode == RulerMode.Height && Line != RulerLine.Diagonal, () => Use(RulerMode.Height)),
            ("Both", Mode == RulerMode.Both && Line != RulerLine.Diagonal, () => Use(RulerMode.Both)),
            ("", false, () => { }),
            ("Stop", false, Stop),
        };
        var ink = Brush("NavText", Colors.White);
        var muted = Brush("NavMuted", Colors.LightGray);
        var texts = items.Select(i => i.Words.Length == 0 ? null
            : new FormattedText(i.Words, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 13,
                i.Words is "Width" or "Height" or "Both" && Line == RulerLine.Diagonal ? muted : ink)).ToList();
        const double pad = 12, gap = 4, divider = 13, height = 30;
        var width = texts.Sum(t => t is null ? divider : t.Width + pad * 2 + gap) - gap + 8;
        var plate = new Rect(Math.Max(0, (all.Width - width) / 2), top, width, height + 8);
        context.FillRectangle(Brush("Nav", Colors.Black), plate, 8);
        var left = plate.X + 4;
        for (var i = 0; i < items.Length; i++)
        {
            if (texts[i] is not { } text)
            {
                context.FillRectangle(muted, new Rect(left + divider / 2 - gap / 2 - 0.5, top + 10, 1, height - 12));
                left += divider;
                continue;
            }
            var button = new Rect(left, top + 4, text.Width + pad * 2, height);
            if (items[i].On)
                context.FillRectangle(Brush("NavSelected", Colors.DimGray), button, 6);
            context.DrawText(text, new Point(button.X + pad, button.Y + (height - text.Height) / 2));
            if (items[i].On)
                context.FillRectangle(Brush("MarkBlue", Colors.DodgerBlue), new Rect(button.X + pad, button.Bottom - 3, text.Width, 2), 1);
            bar.Add((button, items[i].Pick));
            left += button.Width + gap;
        }
        return plate.Bottom;
    }

    private static void Dot(DrawingContext context, IBrush brush, Point at) =>
        context.DrawEllipse(brush, new Pen(Brushes.White, 1), at, 3.5, 3.5);

    // The pixels round the pointer, eight times as big, with the one under the pointer outlined and its colour code
    // under them, kept beside the pointer and on the screen.
    private void Loupe(DrawingContext context, Rect all, double x, double y)
    {
        const int span = 15;
        const double zoom = 8;
        var size = frozen.PixelSize;
        var source = new Rect(Math.Clamp(pointer.X - span / 2, 0, Math.Max(0, size.Width - span)), Math.Clamp(pointer.Y - span / 2, 0, Math.Max(0, size.Height - span)), span, span);
        var side = span * zoom;
        var left = x + 24 + side > all.Width ? x - 24 - side : x + 24;
        var top = y - 24 - side - 26 < 0 ? y + 24 : y - 24 - side - 26;
        var box = new Rect(left, top, side, side);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
            context.DrawImage(frozen, source, box);
        context.DrawRectangle(null, new Pen(Brush("Nav", Colors.Black), 2), box);
        var cell = new Rect(left + (pointer.X - source.X) * zoom, top + (pointer.Y - source.Y) * zoom, zoom, zoom);
        context.DrawRectangle(null, new Pen(Brushes.White, 1), cell);
        context.DrawRectangle(null, new Pen(Brushes.Black, 1), cell.Inflate(1));
        Label(context, ScreenRuler.Hex(colour), new Point(left, box.Bottom + 2), all);
    }
    // Words on a dark plate, kept on the screen: moved back inside when they would run off an edge.
    private static void Label(DrawingContext context, string words, Point at, Rect all, bool centred = false, double size = 13)
    {
        var text = new FormattedText(words, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, Brush("NavText", Colors.White));
        var plate = new Size(text.Width + 20, text.Height + 12);
        var left = centred ? at.X - plate.Width / 2 : at.X;
        var top = at.Y;
        if (left + plate.Width > all.Width)
            left = Math.Max(0, (centred ? all.Width : at.X - 28) - plate.Width);
        if (top + plate.Height > all.Height)
            top = Math.Max(0, at.Y - 28 - plate.Height);
        context.FillRectangle(Brush("Nav", Colors.Black), new Rect(left, top, plate.Width, plate.Height), 6);
        context.DrawText(text, new Point(left + 10, top + 6));
    }

    // A brush or a colour from the palette (MarkBlue is a colour), else the fallback.
    private static IBrush Brush(string key, Color fallback) =>
        Application.Current?.TryGetResource(key, null, out var found) != true ? new SolidColorBrush(fallback)
        : found switch { IBrush brush => brush, Color colour => new SolidColorBrush(colour), _ => new SolidColorBrush(fallback) };
}

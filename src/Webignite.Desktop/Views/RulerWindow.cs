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
/// Draws the frozen screen with the measuring lines; reads one row and one column of pixels each move. W measures
/// only widths, H only heights, B both (Tab goes round them). P switches to point to point: a click sets the first
/// point, the next the second, kept straight across in Width mode and straight down in Height mode. Dragging a box
/// works in every mode. The arrow keys move a pixel at a time (Shift, ten); a magnifier shows the pixels round the
/// pointer and their colour code.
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

    /// <summary>Point to point: click the first point, then the second.</summary>
    public bool Points { get; private set; }

    /// <summary>The first point while measuring point to point, before the second is clicked.</summary>
    public bool HasFirstPoint => firstPoint is not null;

    /// <summary>What a click would keep now: the box being dragged, the line from the first point, or the stretch under the pointer.</summary>
    public Measured? Now => !pointed ? null
        : dragFrom is { } from && IsDrag(from) ? ScreenRuler.In(Mode, ScreenRuler.Box(from.X, from.Y, pointer.X, pointer.Y).Size)
        : firstPoint is { } first ? ScreenRuler.Between(first.X, first.Y, pointer.X, pointer.Y, Mode)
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

    /// <summary>Point to point on or off; switching drops a first point already set.</summary>
    public void UsePoints(bool on)
    {
        Points = on;
        firstPoint = null;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Hover(e.GetPosition(this));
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
        else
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
                UsePoints(!Points);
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

    private string ModeWords => (Mode switch { RulerMode.Width => "Width only", RulerMode.Height => "Height only", _ => "Width and height" })
        + (Points ? ", point to point" : "");

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        context.DrawImage(frozen, all);
        if (ShowHelp)
            Label(context, $"{ModeWords}.  W width · H height · B both · P point to point · arrows nudge · drag a box · click to copy · Esc to stop",
                new Point(all.Width / 2, 24), all, centred: true);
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
            // Point to point: a line from the first point, kept straight across or down in those modes.
            var a = new Point(first.X / scaling, first.Y / scaling);
            var b = Mode switch { RulerMode.Width => new Point(x, a.Y), RulerMode.Height => new Point(a.X, y), _ => new Point(x, y) };
            context.DrawLine(line, a, b);
            Dot(context, blue, a);
            Dot(context, blue, b);
            var words = ScreenRuler.Words(ScreenRuler.Between(first.X, first.Y, pointer.X, pointer.Y, Mode), scaling);
            if (Mode == RulerMode.Both)
                words += $", {ScreenRuler.Straight(first.X, first.Y, pointer.X, pointer.Y).ToString(CultureInfo.InvariantCulture)} px straight";
            Label(context, words, new Point(b.X + 14, b.Y + 14), all);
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
    private static void Label(DrawingContext context, string words, Point at, Rect all, bool centred = false)
    {
        var text = new FormattedText(words, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 13, Brush("NavText", Colors.White));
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

    private static IBrush Brush(string key, Color fallback) =>
        Application.Current?.TryGetResource(key, null, out var found) == true && found is IBrush brush ? brush : new SolidColorBrush(fallback);
}

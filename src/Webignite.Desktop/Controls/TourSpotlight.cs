using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Webignite.Desktop.Controls;

/// <summary>
/// The demo walkthrough's spotlight: the window dimmed a little, with a soft rounded outline around the part being
/// talked about, which is left clear. Colours are the palette's Scrim and Primary. Made only while a tour plays.
/// </summary>
public sealed class TourSpotlight : Control
{
    public static readonly StyledProperty<Rect?> HoleProperty = AvaloniaProperty.Register<TourSpotlight, Rect?>(nameof(Hole));

    /// <summary>The part to leave clear, in this control's own space; null dims nothing and outlines nothing.</summary>
    public Rect? Hole
    {
        get => GetValue(HoleProperty);
        set => SetValue(HoleProperty, value);
    }

    private const double Room = 8;
    private const double Corner = 12;

    static TourSpotlight() => AffectsRender<TourSpotlight>(HoleProperty);

    public TourSpotlight()
    {
        IsHitTestVisible = false;
        // Light to dark (the palettes swap) redraws it in the new colours.
        ResourcesChanged += (_, _) => InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Hole is not { } hole)
            return;
        var clear = hole.Inflate(Room).Intersect(new Rect(Bounds.Size));
        if (clear.Width <= 0 || clear.Height <= 0)
            return;
        var round = new RoundedRect(clear, Corner);
        if (Brush("Scrim") is { } scrim)
        {
            // The window less the hole, drawn as one shape so the hole stays clear.
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
            {
                draw.SetFillRule(FillRule.EvenOdd);
                Outline(draw, new Rect(Bounds.Size), 0);
                Outline(draw, clear, Corner);
            }
            using (context.PushOpacity(0.7))
                context.DrawGeometry(scrim, null, shape);
        }
        if (Brush("Primary") is { } glow)
        {
            // A soft glow: two wide faint lines under a clear one.
            using (context.PushOpacity(0.18))
                context.DrawRectangle(null, new Pen(glow, 12), round);
            using (context.PushOpacity(0.35))
                context.DrawRectangle(null, new Pen(glow, 6), round);
            context.DrawRectangle(null, new Pen(glow, 2.5), round);
        }
    }

    private IBrush? Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) ? found as IBrush : null;

    private static void Outline(StreamGeometryContext draw, Rect r, double corner)
    {
        var c = Math.Min(corner, Math.Min(r.Width, r.Height) / 2);
        var arc = new Size(c, c);
        draw.BeginFigure(new Point(r.Left + c, r.Top), true);
        draw.LineTo(new Point(r.Right - c, r.Top));
        if (c > 0)
            draw.ArcTo(new Point(r.Right, r.Top + c), arc, 0, false, SweepDirection.Clockwise);
        draw.LineTo(new Point(r.Right, r.Bottom - c));
        if (c > 0)
            draw.ArcTo(new Point(r.Right - c, r.Bottom), arc, 0, false, SweepDirection.Clockwise);
        draw.LineTo(new Point(r.Left + c, r.Bottom));
        if (c > 0)
            draw.ArcTo(new Point(r.Left, r.Bottom - c), arc, 0, false, SweepDirection.Clockwise);
        draw.LineTo(new Point(r.Left, r.Top + c));
        if (c > 0)
            draw.ArcTo(new Point(r.Left + c, r.Top), arc, 0, false, SweepDirection.Clockwise);
        draw.EndFigure(true);
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A line icon from Styles/Icons.axaml (Iconoir), drawn on a 24px grid and scaled to its size. It takes the text colour
/// of whatever it sits in, so an icon in the sidebar is white and one on a page is the page's text colour.
/// </summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Size), 18);

    /// <summary>A colour inside the lines, e.g. a folder's yellow in Files; none for the usual line icon.</summary>
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<Icon, IBrush?>(nameof(Fill));

    /// <summary>The line's width on the 24px grid: 1.5 as Iconoir draws it, thinner for a big icon so it doesn't look heavy.</summary>
    public static readonly StyledProperty<double> StrokeWidthProperty = AvaloniaProperty.Register<Icon, double>(nameof(StrokeWidth), DefaultStroke);

    /// <summary>Iconoir's own line width on its 24px grid.</summary>
    public const double DefaultStroke = 1.5;

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, ForegroundProperty, FillProperty, StrokeWidthProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public double StrokeWidth { get => GetValue(StrokeWidthProperty); set => SetValue(StrokeWidthProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Data is not { } data || Foreground is not { } brush)
            return;
        var scale = Size / 24;
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            context.DrawGeometry(Fill, new Pen(brush, Stroke(StrokeWidth, Size), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), data);
    }

    /// <summary>
    /// The width to draw a line on the 24px grid, never thinner than <see cref="ThinnestLine"/> on screen, so a
    /// small icon (a 10px close cross, a 16px ribbon or button icon) keeps the weight of the text beside it.
    /// </summary>
    public static double Stroke(double width, double size) => size > 0 ? Math.Max(width, ThinnestLine * 24 / size) : width;

    /// <summary>The thinnest line an icon draws, in screen pixels: Iconoir's 1.5 on 24 is a hair at 16px.</summary>
    public const double ThinnestLine = 1.2;
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Webignite.Core.Tools;

namespace Webignite.Desktop.Controls;

/// <summary>
/// What the colour picker's square and bars share: the thumb's ring, edge and shadow, the checks shown through a
/// see-through colour, and the focus ring, all from the palette (the "Colour picker" names), so they follow light
/// and dark. Each part is drawn with gradients as it is shown; none holds a picture.
/// </summary>
public abstract class ColourPickerPart : Control
{
    public static readonly StyledProperty<IBrush?> ThumbBrushProperty = AvaloniaProperty.Register<ColourPickerPart, IBrush?>(nameof(ThumbBrush));
    public static readonly StyledProperty<IBrush?> ThumbEdgeBrushProperty = AvaloniaProperty.Register<ColourPickerPart, IBrush?>(nameof(ThumbEdgeBrush));
    public static readonly StyledProperty<IBrush?> FocusBrushProperty = AvaloniaProperty.Register<ColourPickerPart, IBrush?>(nameof(FocusBrush));
    public static readonly StyledProperty<IBrush?> CheckerLightProperty = AvaloniaProperty.Register<ColourPickerPart, IBrush?>(nameof(CheckerLight));
    public static readonly StyledProperty<IBrush?> CheckerDarkProperty = AvaloniaProperty.Register<ColourPickerPart, IBrush?>(nameof(CheckerDark));
    public static readonly StyledProperty<BoxShadows> ThumbShadowProperty = AvaloniaProperty.Register<ColourPickerPart, BoxShadows>(nameof(ThumbShadow));

    /// <summary>The thumb's size across.</summary>
    public const double ThumbSize = 14;

    static ColourPickerPart()
    {
        AffectsRender<ColourPickerPart>(ThumbBrushProperty, ThumbEdgeBrushProperty, FocusBrushProperty, CheckerLightProperty, CheckerDarkProperty, ThumbShadowProperty);
        FocusableProperty.OverrideDefaultValue<ColourPickerPart>(true);
    }

    protected ColourPickerPart()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        Bind(ThumbBrushProperty, this.GetResourceObservable("PickerThumb"));
        Bind(ThumbEdgeBrushProperty, this.GetResourceObservable("PickerThumbEdge"));
        Bind(FocusBrushProperty, this.GetResourceObservable("PrimaryLine"));
        Bind(CheckerLightProperty, this.GetResourceObservable("PickerCheckerLight"));
        Bind(CheckerDarkProperty, this.GetResourceObservable("PickerCheckerDark"));
        this.GetResourceObservable("PickerShadow").Subscribe(new Watcher(value => ThumbShadow = value is BoxShadows shadows ? shadows : default));
    }

    public IBrush? ThumbBrush { get => GetValue(ThumbBrushProperty); set => SetValue(ThumbBrushProperty, value); }
    public IBrush? ThumbEdgeBrush { get => GetValue(ThumbEdgeBrushProperty); set => SetValue(ThumbEdgeBrushProperty, value); }
    public IBrush? FocusBrush { get => GetValue(FocusBrushProperty); set => SetValue(FocusBrushProperty, value); }
    public IBrush? CheckerLight { get => GetValue(CheckerLightProperty); set => SetValue(CheckerLightProperty, value); }
    public IBrush? CheckerDark { get => GetValue(CheckerDarkProperty); set => SetValue(CheckerDarkProperty, value); }
    public BoxShadows ThumbShadow { get => GetValue(ThumbShadowProperty); set => SetValue(ThumbShadowProperty, value); }

    /// <summary>A colour is being tried (dragging, or an arrow key held) or, with true, picked (let go).</summary>
    public event Action<bool>? Picked;

    private bool dragging;

    protected void RaisePicked(bool done) => Picked?.Invoke(done);

    /// <summary>Moves the thumb to a point on the part, as a click or drag there does.</summary>
    protected abstract void MoveTo(Point point);

    /// <summary>Moves the thumb by a step of an arrow key, Shift for a bigger one. False for a key this part doesn't use.</summary>
    protected abstract bool Step(Key key, bool big);

    // The focus ring shows only when the part was reached with the keyboard, as round the app's buttons.
    private bool ShowsFocus => IsFocused && Classes.Contains(":focus-visible");

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        dragging = true;
        e.Pointer.Capture(this);
        Focus(NavigationMethod.Pointer);
        MoveTo(e.GetPosition(this));
        RaisePicked(false);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!dragging)
            return;
        MoveTo(e.GetPosition(this));
        RaisePicked(false);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!dragging)
            return;
        dragging = false;
        e.Pointer.Capture(null);
        MoveTo(e.GetPosition(this));
        RaisePicked(true);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!dragging)
            return;
        dragging = false;
        RaisePicked(true);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !Step(e.Key, e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
            return;
        RaisePicked(false);
        e.Handled = true;
    }

    // Picked when the key is let go, so holding an arrow down is one pick and not dozens.
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            RaisePicked(true);
            e.Handled = true;
        }
    }

    /// <summary>A round thumb: the colour it stands for inside a ring, with a soft shadow and, when focused, a focus ring.</summary>
    protected void DrawThumb(DrawingContext context, Point centre, Color fill, bool checks = false)
    {
        const double r = ThumbSize / 2;
        var round = new RoundedRect(new Rect(centre.X - r, centre.Y - r, ThumbSize, ThumbSize), r);
        if (checks && fill.A < 255)
        {
            context.DrawRectangle(ThumbBrush, null, round, ThumbShadow);
            using (context.PushGeometryClip(new EllipseGeometry(round.Rect)))
                DrawChecks(context, round.Rect, 3.5);
            context.DrawRectangle(new SolidColorBrush(fill), null, round);
        }
        else
            context.DrawRectangle(new SolidColorBrush(fill), null, round, ThumbShadow);
        if (ThumbBrush is { } ring)
            context.DrawEllipse(null, new Pen(ring, 2.5), centre, r - 1.25, r - 1.25);
        if (ThumbEdgeBrush is { } edge)
            context.DrawEllipse(null, new Pen(edge, 1), centre, r + 0.5, r + 0.5);
        if (ShowsFocus && FocusBrush is { } focus)
            context.DrawEllipse(null, new Pen(focus, 2), centre, r + 3, r + 3);
    }

    /// <summary>The checks seen through a see-through colour.</summary>
    protected void DrawChecks(DrawingContext context, Rect area, double cell = 4)
    {
        if (CheckerLight is { } light)
            context.FillRectangle(light, area);
        if (CheckerDark is not { } dark)
            return;
        var columns = (int)Math.Ceiling(area.Width / cell);
        var rows = (int)Math.Ceiling(area.Height / cell);
        for (var y = 0; y < rows; y++)
            for (var x = y % 2; x < columns; x += 2)
                context.FillRectangle(dark, new Rect(area.X + x * cell, area.Y + y * cell, cell, cell));
    }

    internal static Color ColourOf(Rgba c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    internal static Rgba RgbaOf(Color c) => new(c.R, c.G, c.B, c.A);

    private sealed class Watcher(Action<object?> changed) : IObserver<object?>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(object? value) => changed(value);
    }
}

/// <summary>
/// The colour picker's big square for strength of colour and brightness at one hue: white top left, the hue top
/// right, black along the bottom, with a ring where the colour is. With <see cref="Pastel"/> on, it holds only the
/// soft colours of the hue. Drawn as two gradients over each other.
/// </summary>
public sealed class ColourSquare : ColourPickerPart
{
    public static readonly StyledProperty<double> HueProperty = AvaloniaProperty.Register<ColourSquare, double>(nameof(Hue));
    public static readonly StyledProperty<double> SaturationProperty = AvaloniaProperty.Register<ColourSquare, double>(nameof(Saturation), 1);
    public static readonly StyledProperty<double> BrightnessProperty = AvaloniaProperty.Register<ColourSquare, double>(nameof(Brightness), 1);
    public static readonly StyledProperty<bool> PastelProperty = AvaloniaProperty.Register<ColourSquare, bool>(nameof(Pastel));

    public const double Corner = 6;

    static ColourSquare() => AffectsRender<ColourSquare>(HueProperty, SaturationProperty, BrightnessProperty, PastelProperty);

    public double Hue { get => GetValue(HueProperty); set => SetValue(HueProperty, value); }
    public double Saturation { get => GetValue(SaturationProperty); set => SetValue(SaturationProperty, value); }
    public double Brightness { get => GetValue(BrightnessProperty); set => SetValue(BrightnessProperty, value); }
    public bool Pastel { get => GetValue(PastelProperty); set => SetValue(PastelProperty, value); }

    private Hsva Now => new(Hue, Saturation, Brightness);

    /// <summary>Where the ring is, in the square's own pixels.</summary>
    public Point Marker
    {
        get
        {
            var (x, y) = ColourCodes.WhereOnSquare(Now, Pastel);
            return new Point(x * Bounds.Width, y * Bounds.Height);
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 256 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 180 : availableSize.Height);

    protected override void MoveTo(Point point)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
            return;
        Put(point.X / Bounds.Width, point.Y / Bounds.Height);
    }

    private void Put(double x, double y)
    {
        var picked = ColourCodes.OnSquare(Hue, x, y, Pastel);
        SetCurrentValue(SaturationProperty, picked.S);
        SetCurrentValue(BrightnessProperty, picked.V);
    }

    protected override bool Step(Key key, bool big)
    {
        var (x, y) = ColourCodes.WhereOnSquare(Now, Pastel);
        var step = big ? 0.1 : 0.01;
        switch (key)
        {
            case Key.Left: x -= step; break;
            case Key.Right: x += step; break;
            case Key.Up: y -= step; break;
            case Key.Down: y += step; break;
            case Key.Home: x = 0; break;
            case Key.End: x = 1; break;
            case Key.PageUp: y = 0; break;
            case Key.PageDown: y = 1; break;
            default: return false;
        }
        Put(x, y);
        return true;
    }

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        if (area.Width <= 0 || area.Height <= 0)
            return;
        var round = new RoundedRect(area, Corner);
        // Across: white to the hue (or, for pastels, to the softest the hue goes); down: clear to black (or to the least brightness).
        var top = ColourCodes.FromHsv(ColourCodes.OnSquare(Hue, 1, 0, Pastel));
        var across = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromRgb(255, 255, 255), 0), new GradientStop(ColourOf(top), 1) },
        };
        var darkest = Pastel ? (byte)Math.Round((1 - ColourCodes.PastelLeastBrightness) * 255) : (byte)255;
        var down = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Color.FromArgb(darkest, 0, 0, 0), 1) },
        };
        context.DrawRectangle(across, null, round);
        context.DrawRectangle(down, null, round);
        var colour = ColourCodes.FromHsv(Now with { A = 1 });
        DrawThumb(context, Marker, ColourOf(colour));
    }
}

/// <summary>A thin bar: the thumb slides along it, inset by half its size so it reaches both ends.</summary>
public abstract class ColourBar : ColourPickerPart
{
    public const double BarHeight = 8;

    /// <summary>Where along the bar the thumb is, 0 to 1.</summary>
    protected abstract double Along { get; set; }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 256 : availableSize.Width, ThumbSize + 2);

    protected Rect Bar => new(0, (Bounds.Height - BarHeight) / 2, Bounds.Width, BarHeight);

    protected Point ThumbAt => new(ThumbSize / 2 + Along * Math.Max(0, Bounds.Width - ThumbSize), Bounds.Height / 2);

    protected override void MoveTo(Point point)
    {
        var travel = Bounds.Width - ThumbSize;
        if (travel > 0)
            Along = Math.Clamp((point.X - ThumbSize / 2) / travel, 0, 1);
    }

    protected abstract double SmallStep { get; }

    protected override bool Step(Key key, bool big)
    {
        var step = big ? SmallStep * 10 : SmallStep;
        switch (key)
        {
            case Key.Left or Key.Down: Along = Math.Clamp(Along - step, 0, 1); break;
            case Key.Right or Key.Up: Along = Math.Clamp(Along + step, 0, 1); break;
            case Key.Home: Along = 0; break;
            case Key.End: Along = 1; break;
            default: return false;
        }
        return true;
    }

    protected static LinearGradientBrush Across(params GradientStop[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        };
        brush.GradientStops.AddRange(stops);
        return brush;
    }
}

/// <summary>The rainbow bar the hue is picked on, 0 to 360 round the colour wheel.</summary>
public sealed class HueBar : ColourBar
{
    public static readonly StyledProperty<double> HueProperty = AvaloniaProperty.Register<HueBar, double>(nameof(Hue));

    static HueBar() => AffectsRender<HueBar>(HueProperty);

    public double Hue { get => GetValue(HueProperty); set => SetValue(HueProperty, value); }

    protected override double Along
    {
        get => Math.Clamp(Hue / 360, 0, 1);
        set => SetCurrentValue(HueProperty, Math.Clamp(value, 0, 1) * 360);
    }

    // A degree at a time; Shift for ten.
    protected override double SmallStep => 1d / 360;

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width <= 0)
            return;
        var stops = Enumerable.Range(0, 7).Select(i => new GradientStop(ColourOf(Rgba.From(ColourCodes.Hue(i * 60))), i / 6d)).ToArray();
        context.DrawRectangle(Across(stops), null, new RoundedRect(Bar, BarHeight / 2));
        DrawThumb(context, ThumbAt, ColourOf(Rgba.From(ColourCodes.Hue(Hue))));
    }
}

/// <summary>The bar how see-through the colour is is picked on: clear on the left over checks, solid on the right.</summary>
public sealed class AlphaBar : ColourBar
{
    public static readonly StyledProperty<double> AlphaProperty = AvaloniaProperty.Register<AlphaBar, double>(nameof(Alpha), 1);
    public static readonly StyledProperty<Color> ColourProperty = AvaloniaProperty.Register<AlphaBar, Color>(nameof(Colour));

    static AlphaBar() => AffectsRender<AlphaBar>(AlphaProperty, ColourProperty);

    public double Alpha { get => GetValue(AlphaProperty); set => SetValue(AlphaProperty, value); }

    /// <summary>The colour shown solid at the right-hand end.</summary>
    public Color Colour { get => GetValue(ColourProperty); set => SetValue(ColourProperty, value); }

    protected override double Along
    {
        get => Math.Clamp(Alpha, 0, 1);
        set => SetCurrentValue(AlphaProperty, Math.Clamp(value, 0, 1));
    }

    // A percent at a time; Shift for ten.
    protected override double SmallStep => 0.01;

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width <= 0)
            return;
        var round = new RoundedRect(Bar, BarHeight / 2);
        var solid = Color.FromRgb(Colour.R, Colour.G, Colour.B);
        using (context.PushClip(round))
            DrawChecks(context, Bar);
        context.DrawRectangle(Across(new GradientStop(Color.FromArgb(0, solid.R, solid.G, solid.B), 0), new GradientStop(solid, 1)), null, round);
        DrawThumb(context, ThumbAt, Color.FromArgb((byte)Math.Round(Alpha * 255), solid.R, solid.G, solid.B), checks: true);
    }
}

/// <summary>
/// A small rounded swatch of a colour, with checks showing through when it is see-through. With
/// <see cref="Rainbow"/> on it is a tiny colour wheel instead, for a button that opens the colour picker.
/// </summary>
public sealed class ColourSwatch : ColourPickerPart
{
    public static readonly StyledProperty<Color> ColourProperty = AvaloniaProperty.Register<ColourSwatch, Color>(nameof(Colour));
    public static readonly StyledProperty<double> CornerProperty = AvaloniaProperty.Register<ColourSwatch, double>(nameof(Corner), 4);
    public static readonly StyledProperty<bool> RainbowProperty = AvaloniaProperty.Register<ColourSwatch, bool>(nameof(Rainbow));
    public static readonly StyledProperty<IBrush?> EdgeBrushProperty = AvaloniaProperty.Register<ColourSwatch, IBrush?>(nameof(EdgeBrush));

    static ColourSwatch()
    {
        AffectsRender<ColourSwatch>(ColourProperty, CornerProperty, RainbowProperty, EdgeBrushProperty);
        FocusableProperty.OverrideDefaultValue<ColourSwatch>(false);
        IsHitTestVisibleProperty.OverrideDefaultValue<ColourSwatch>(false);
    }

    public ColourSwatch()
    {
        Cursor = null;
        Bind(EdgeBrushProperty, this.GetResourceObservable("Line2"));
    }

    public Color Colour { get => GetValue(ColourProperty); set => SetValue(ColourProperty, value); }
    public double Corner { get => GetValue(CornerProperty); set => SetValue(CornerProperty, value); }
    public bool Rainbow { get => GetValue(RainbowProperty); set => SetValue(RainbowProperty, value); }
    public IBrush? EdgeBrush { get => GetValue(EdgeBrushProperty); set => SetValue(EdgeBrushProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(18, 18);

    protected override void MoveTo(Point point)
    {
    }

    protected override bool Step(Key key, bool big) => false;

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size);
        if (area.Width <= 0)
            return;
        var round = new RoundedRect(area, Math.Min(Corner, Math.Min(area.Width, area.Height) / 2));
        if (Rainbow)
        {
            var wheel = new ConicGradientBrush { Center = RelativePoint.Center, Angle = 90 };
            for (var i = 0; i <= 6; i++)
                wheel.GradientStops.Add(new GradientStop(ColourOf(Rgba.From(ColourCodes.Hue(i * 60))), i / 6d));
            context.DrawRectangle(wheel, null, round);
            // Soft in the middle, as a colour wheel is.
            var middle = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(Color.FromArgb(230, 255, 255, 255), 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) },
            };
            context.DrawRectangle(middle, null, round);
            return;
        }
        if (Colour.A < 255)
            using (context.PushClip(round))
                DrawChecks(context, area, Math.Max(3, Math.Round(area.Height / 4)));
        context.DrawRectangle(new SolidColorBrush(Colour), EdgeBrush is { } edge ? new Pen(edge, 1) : null, round.Deflate(0.5, 0.5));
    }
}

using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A row of tabs drawn as one part: an icon and a name each, the one for the page on screen lit. The areas across
/// the top of the window (Mail, Business, Planner, Computer, Tools) are one, and the tabs of a page that is several
/// pages in one (Billing) another. The areas are on screen from the first frame, so the row draws its tabs itself
/// instead of holding a button for each, which keeps start-up light. Its colours come from its style. When another tab
/// lights up, the highlight slides across to it, unless the Motion setting says not to move. With <see cref="Cards"/>
/// (the class tabs-card, as Billing's tabs have it) the lit tab is drawn as the card tabs of Styles/Tabs.axaml are: a
/// small card with a hairline top and sides, standing on the hairline under the row and covering it.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The slide's token is cancelled and let go of when the bar leaves the window.")]
public sealed class AreaBar : Control
{
    private const double IconSize = 15, IconGap = 8, Corner = 8, CardCorner = 4;

    public static readonly StyledProperty<IReadOnlyList<BarTab>?> TabsProperty = AvaloniaProperty.Register<AreaBar, IReadOnlyList<BarTab>?>(nameof(Tabs));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<AreaBar>();
    public static readonly StyledProperty<IBrush?> OnForegroundProperty = AvaloniaProperty.Register<AreaBar, IBrush?>(nameof(OnForeground));
    public static readonly StyledProperty<IBrush?> OnBackgroundProperty = AvaloniaProperty.Register<AreaBar, IBrush?>(nameof(OnBackground));
    public static readonly StyledProperty<BoxShadows> OnShadowProperty = AvaloniaProperty.Register<AreaBar, BoxShadows>(nameof(OnShadow));
    public static readonly StyledProperty<BoxShadows> HoverShadowProperty = AvaloniaProperty.Register<AreaBar, BoxShadows>(nameof(HoverShadow));
    public static readonly StyledProperty<bool> CardsProperty = AvaloniaProperty.Register<AreaBar, bool>(nameof(Cards));
    public static readonly StyledProperty<IBrush?> CardLineProperty = AvaloniaProperty.Register<AreaBar, IBrush?>(nameof(CardLine));

    /// <summary>Icons only, the name shown on hover: how the tabs make room when the window is narrow (<see cref="SqueezeRow"/>).</summary>
    public static readonly StyledProperty<bool> CompactProperty = AvaloniaProperty.Register<AreaBar, bool>(nameof(Compact));

    private readonly List<Rect> places = [];
    private IReadOnlyList<BarTab>? watched;
    private int hover = -1;

    // The highlight, sliding from where it was to the tab now lit: Slide runs 0 to 1.
    public static readonly StyledProperty<double> SlideProperty = AvaloniaProperty.Register<AreaBar, double>(nameof(Slide), 1d);
    private double Slide { get => GetValue(SlideProperty); set => SetValue(SlideProperty, value); }
    private Rect? slideFrom;
    private int lit = -1;
    private CancellationTokenSource? sliding;

    static AreaBar()
    {
        AffectsRender<AreaBar>(ForegroundProperty, OnForegroundProperty, OnBackgroundProperty, OnShadowProperty, HoverShadowProperty, SlideProperty, CardLineProperty);
        AffectsMeasure<AreaBar>(TabsProperty, TextElement.FontSizeProperty, TextElement.FontFamilyProperty, CardsProperty, CompactProperty);
    }

    public AreaBar()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        // One stop for Tab, as a row of tabs is: the arrows go along it, Enter or Space opens the one with the ring.
        Focusable = true;
        // An area's colour changed in Settings, Colours (or another look) is in the resources: draw it again.
        ResourcesChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<BarTab>? Tabs { get => GetValue(TabsProperty); set => SetValue(TabsProperty, value); }

    /// <summary>The colour of a tab's icon and name.</summary>
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    /// <summary>The colour of the lit tab's icon and name.</summary>
    public IBrush? OnForeground { get => GetValue(OnForegroundProperty); set => SetValue(OnForegroundProperty, value); }

    /// <summary>What the lit tab sits on; the tab under the pointer gets a fainter wash of it.</summary>
    public IBrush? OnBackground { get => GetValue(OnBackgroundProperty); set => SetValue(OnBackgroundProperty, value); }

    /// <summary>The soft shadow the lit tab is raised on, so it sits up off the row.</summary>
    public BoxShadows OnShadow { get => GetValue(OnShadowProperty); set => SetValue(OnShadowProperty, value); }

    /// <summary>The fainter shadow under the tab the pointer is on.</summary>
    public BoxShadows HoverShadow { get => GetValue(HoverShadowProperty); set => SetValue(HoverShadowProperty, value); }

    /// <summary>Whether the lit tab is a card standing on the row's hairline, instead of a filled pill.</summary>
    public bool Cards { get => GetValue(CardsProperty); set => SetValue(CardsProperty, value); }

    /// <summary>The hairline round the lit card, when <see cref="Cards"/>.</summary>
    public IBrush? CardLine { get => GetValue(CardLineProperty); set => SetValue(CardLineProperty, value); }

    public bool Compact { get => GetValue(CompactProperty); set => SetValue(CompactProperty, value); }

    // Room round each tab's icon and name, and between tabs: cards sit side by side, pills a little apart.
    private double PadX => Cards ? 12 : 14;
    private double PadY => Cards ? 8 : 7;
    private double Between => Cards ? 2 : 4;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TabsProperty && VisualRoot is not null)
            Watch(Tabs);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(Tabs);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Watch(null);
        sliding?.Cancel();
        sliding?.Dispose();
        sliding = null;
        base.OnDetachedFromVisualTree(e);
    }

    // A tab lights up or goes dark when the page on screen changes: drawn again then. Let go of when the bar is.
    private void Watch(IReadOnlyList<BarTab>? tabs)
    {
        if (ReferenceEquals(watched, tabs))
            return;
        foreach (var tab in watched ?? [])
            tab.PropertyChanged -= TabChanged;
        watched = tabs;
        foreach (var tab in watched ?? [])
            tab.PropertyChanged += TabChanged;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void TabChanged(object? sender, PropertyChangedEventArgs e)
    {
        // A name that changed (a count after it) changes the tab's width.
        if (e.PropertyName == nameof(BarTab.Title))
            InvalidateMeasure();
        if (e.PropertyName == nameof(BarTab.IsOn))
            SlideToLit();
        InvalidateVisual();
    }

    // Another tab lit up: the highlight starts where it was drawn and slides over, when the window allows movement.
    private void SlideToLit()
    {
        var now = Tabs is { } tabs ? tabs.ToList().FindIndex(t => t.IsOn) : -1;
        if (now == lit)
            return;
        var was = lit;
        lit = now;
        var moves = TopLevel.GetTopLevel(this) is Window { } window && window.Classes.Contains("motion-full");
        if (!moves || was < 0 || now < 0 || was >= places.Count || now >= places.Count)
        {
            slideFrom = null;
            return;
        }
        slideFrom = Current(was);
        sliding?.Cancel();
        sliding?.Dispose();
        sliding = new CancellationTokenSource();
        new Animation
        {
            Duration = TimeSpan.FromMilliseconds(220),
            Easing = new CubicEaseOut(),
            // Slide ends at 1, its own default, so nothing holds the bar once the slide has run.
            FillMode = FillMode.None,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Avalonia.Styling.Setter(SlideProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Avalonia.Styling.Setter(SlideProperty, 1d) } },
            },
        }.RunAsync(this, sliding.Token).Forget("Sliding the tab highlight");
    }

    // Where the highlight is drawn now: on its way from the last tab, or on the lit one.
    private Rect Current(int at)
    {
        var target = places[at];
        if (slideFrom is not { } from || Slide >= 1)
            return target;
        var t = Slide;
        return new Rect(from.X + (target.X - from.X) * t, target.Y, from.Width + (target.Width - from.Width) * t, target.Height);
    }

    // Measured in bold so a tab is as wide lit or not; a card tab that isn't lit is drawn in the usual weight.
    private FormattedText Words(string text, IBrush? brush, bool bold = true) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal), TextElement.GetFontSize(this), brush);

    // The lit card: a hairline up one side, across the top with rounded corners and down the other, filled with the
    // page's colour and reaching one pixel under the bar so it covers the hairline the tabs stand on.
    private void DrawCard(DrawingContext context, Rect place, IBrush? fill)
    {
        double left = Math.Round(place.X) + 0.5, right = Math.Round(place.Right) - 0.5, top = Math.Round(place.Y) + 0.5, bottom = Math.Round(place.Bottom) + 1;
        var edge = new StreamGeometry();
        using (var draw = edge.Open())
        {
            draw.BeginFigure(new Point(left, bottom), true);
            draw.LineTo(new Point(left, top + CardCorner));
            draw.ArcTo(new Point(left + CardCorner, top), new Size(CardCorner, CardCorner), 0, false, SweepDirection.Clockwise);
            draw.LineTo(new Point(right - CardCorner, top));
            draw.ArcTo(new Point(right, top + CardCorner), new Size(CardCorner, CardCorner), 0, false, SweepDirection.Clockwise);
            draw.LineTo(new Point(right, bottom));
            draw.EndFigure(false);
        }
        context.DrawGeometry(fill, CardLine is { } line ? new Pen(line, 1) : null, edge);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        places.Clear();
        double x = 0, height = 0;
        foreach (var tab in Tabs ?? [])
        {
            var words = Words(tab.Title, null);
            var width = Compact ? PadX + IconSize + PadX : PadX + IconSize + IconGap + Math.Ceiling(words.Width) + PadX;
            height = Math.Max(height, Math.Ceiling(Math.Max(words.Height, IconSize)) + PadY * 2);
            places.Add(new Rect(x, 0, width, height));
            x += width + Between;
        }
        for (var i = 0; i < places.Count; i++)
            places[i] = places[i].WithHeight(height);
        return new Size(Math.Max(0, x - Between), height);
    }

    public override void Render(DrawingContext context)
    {
        var tabs = Tabs;
        if (tabs is null)
            return;
        if (lit < 0 || lit >= tabs.Count || !tabs[lit].IsOn)
            lit = tabs.ToList().FindIndex(t => t.IsOn);
        if (Cards)
        {
            if (lit >= 0 && lit < places.Count)
                DrawCard(context, Current(lit), OnBackground);
        }
        else if (OnBackground is { } wash)
        {
            if (hover >= 0 && hover < places.Count && hover != lit)
                using (context.PushOpacity(0.6))
                    context.DrawRectangle(wash, null, new RoundedRect(places[hover], Corner), HoverShadow);
            if (lit >= 0 && lit < places.Count)
                context.DrawRectangle(wash, null, new RoundedRect(Current(lit), Corner), OnShadow);
        }
        if (keyed && IsFocused && at >= 0 && at < places.Count && OnForeground is { } ring)
            context.DrawRectangle(null, new Pen(ring, 1.5), new RoundedRect(places[at].Deflate(1), Cards ? CardCorner : Corner));
        for (var i = 0; i < tabs.Count && i < places.Count; i++)
        {
            var tab = tabs[i];
            var place = places[i];
            // A card tab under the pointer takes the lit tab's colour, as it has no wash to show it.
            var brush = tab.IsOn || (Cards && i == hover) ? OnForeground ?? Foreground : Foreground;
            if (brush is null)
                continue;
            if (IconConverter.Instance.Convert(tab.Icon, typeof(Geometry), null, CultureInfo.InvariantCulture) is Geometry icon)
            {
                var scale = IconSize / 24;
                // An area's icon in its own colour from the palette; the words stay in the usual colour.
                var tint = tab is ViewModels.AreaTab area && this.TryFindResource(area.AreaTint, ActualThemeVariant, out var found) && found is IBrush areaBrush ? areaBrush : brush;
                using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(place.X + PadX, place.Y + (place.Height - IconSize) / 2)))
                    context.DrawGeometry(null, new Pen(tint, Icon.Stroke(Icon.DefaultStroke, IconSize), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), icon);
            }
            if (Compact)
                continue;
            var words = Words(tab.Title, brush, bold: !Cards || tab.IsOn);
            context.DrawText(words, new Point(place.X + PadX + IconSize + IconGap, place.Y + (place.Height - words.Height) / 2));
        }
    }

    /// <summary>
    /// The pointer came to rest on a tab (with where it sits in the bar), or left the tabs (null). The window opens
    /// that tab's drawer of pages from it.
    /// </summary>
    public event Action<BarTab?, Rect>? Hovered;

    /// <summary>Where a tab sits in the bar, as last laid out.</summary>
    public Rect PlaceOf(BarTab tab) => Tabs?.ToList().IndexOf(tab) is int at and >= 0 && at < places.Count ? places[at] : default;

    /// <summary>The tab at a point in the bar, or null between tabs.</summary>
    public BarTab? TabAt(Point point)
    {
        var at = places.FindIndex(place => place.Contains(point));
        return at >= 0 && Tabs is { } tabs && at < tabs.Count ? tabs[at] : null;
    }

    // The tab the keyboard is on, shown with a ring once the keyboard is used.
    private int at = -1;
    private bool keyed;

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        at = Math.Max(0, Tabs is { } tabs ? tabs.ToList().FindIndex(t => t.IsOn) : 0);
        keyed = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        keyed = false;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Tabs is not { Count: > 0 } tabs || e.KeyModifiers != KeyModifiers.None)
            return;
        switch (e.Key)
        {
            case Key.Left: at = Math.Max(0, at - 1); break;
            case Key.Right: at = Math.Min(tabs.Count - 1, at + 1); break;
            case Key.Home: at = 0; break;
            case Key.End: at = tabs.Count - 1; break;
            case Key.Enter or Key.Space when at >= 0 && at < tabs.Count: tabs[at].PickCommand.Execute(null); break;
            default: return;
        }
        keyed = true;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new AreaBarPeer(this);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Hover(places.FindIndex(place => place.Contains(e.GetPosition(this))));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(-1);
    }

    private void Hover(int at)
    {
        if (at == hover)
            return;
        hover = at;
        InvalidateVisual();
        var tab = at >= 0 && Tabs is { } tabs && at < tabs.Count ? tabs[at] : null;
        ToolTip.SetTip(this, Compact ? tab?.Title : null);
        Hovered?.Invoke(tab, tab is null ? default : places[at]);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this).Properties;
        if (TabAt(e.GetPosition(this)) is not { } tab)
            return;
        // The middle button opens what the tab leads to in a window of its own, leaving this one as it is.
        if (point.IsMiddleButtonPressed)
        {
            tab.PopOut();
            e.Handled = true;
        }
        else if (point.IsLeftButtonPressed)
        {
            // An area's tab: one click shows its ribbon of quick tools, a double click opens the area's page.
            // A page's tab (Billing's) opens its page at once.
            if (tab is ViewModels.AreaTab area && e.ClickCount < 2)
                area.Peek();
            else
                tab.PickCommand.Execute(null);
            e.Handled = true;
        }
    }
}

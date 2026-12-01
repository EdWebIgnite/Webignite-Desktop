using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Webignite.Core.Tools;

namespace Webignite.Desktop.Controls;

/// <summary>
/// The colour picker, after Semi.Avalonia's SimpleColorPicker: a square for strength and brightness, a hue bar, a
/// bar for how see-through it is, and a row with a swatch, the code (hex, RGB or HSL, typed over to change it) and
/// the opacity. Two extras can be switched on: a Pastel switch that keeps the square to soft colours, and a row of
/// recent colours. <see cref="Colour"/> follows every move; <see cref="Picked"/> says when a colour is only being
/// tried (dragging) and when it is picked (let go, Enter, a recent colour clicked). It holds no pictures, so it
/// can be made each time it is opened.
/// </summary>
public sealed class SimpleColourPicker : UserControl
{
    public static readonly StyledProperty<Color> ColourProperty =
        AvaloniaProperty.Register<SimpleColourPicker, Color>(nameof(Colour), Color.FromRgb(0x39, 0xC4, 0xBB), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> ShowAlphaProperty = AvaloniaProperty.Register<SimpleColourPicker, bool>(nameof(ShowAlpha), true);
    public static readonly StyledProperty<bool> ShowPastelProperty = AvaloniaProperty.Register<SimpleColourPicker, bool>(nameof(ShowPastel));

    public static readonly StyledProperty<bool> PastelProperty =
        AvaloniaProperty.Register<SimpleColourPicker, bool>(nameof(Pastel), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<ColourFormat> FormatProperty = AvaloniaProperty.Register<SimpleColourPicker, ColourFormat>(nameof(Format));

    public static readonly StyledProperty<IReadOnlyList<Color>?> RecentProperty = AvaloniaProperty.Register<SimpleColourPicker, IReadOnlyList<Color>?>(nameof(Recent));

    public const double Wide = 280;

    private readonly ColourSquare square = new() { Height = 188 };
    private readonly HueBar hue = new();
    private readonly AlphaBar alpha = new();
    private readonly ColourSwatch swatch = new() { Width = 22, Height = 22, Corner = 5, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox code = new() { MinWidth = 0 };
    private readonly TextBlock hash = new() { Text = "#", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0) };
    private readonly TextBox opacity = new() { Width = 60, MinWidth = 0, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly ComboBox format = new() { Width = 74, MinWidth = 0, ItemsSource = new[] { "Hex", "RGB", "HSL" }, SelectedIndex = 0 };
    private readonly CheckBox pastel = new() { Content = "Pastel colours" };
    private readonly WrapPanel recent = new() { ItemSpacing = 6, LineSpacing = 6 };
    private readonly Border recentLine = new() { Height = 1, Margin = new Thickness(0, 2) };

    private Hsva now;
    private bool showing;
    private string written = "";
    private string writtenPercent = "";

    public SimpleColourPicker()
    {
        Classes.Add("colourpicker");
        Width = Wide;
        now = ColourCodes.ToHsv(ColourPickerPart.RgbaOf(Colour));

        hash.Classes.Add("muted");
        code.InnerLeftContent = hash;
        AutomationName(code, "Colour code");
        var percent = new TextBlock { Text = "%", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 7, 0) };
        percent.Classes.Add("muted");
        opacity.InnerRightContent = percent;
        AutomationName(opacity, "Opacity");
        ToolTip.SetTip(opacity, "How solid the colour is: 100% is solid, 0% clear");
        AutomationName(format, "Write the colour as");
        AutomationName(square, "Strength and brightness");
        AutomationName(hue, "Hue");
        AutomationName(alpha, "Opacity");

        square.Picked += done => Moved(now with { S = square.Saturation, V = square.Brightness }, done);
        hue.Picked += done => Moved(now with { H = hue.Hue }, done);
        alpha.Picked += done => Moved(now with { A = alpha.Alpha }, done);

        code.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            TakeCode();
            e.Handled = true;
        };
        code.LostFocus += (_, _) => TakeCode();
        opacity.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            TakePercent();
            e.Handled = true;
        };
        opacity.LostFocus += (_, _) => TakePercent();
        format.SelectionChanged += (_, _) =>
        {
            if (format.SelectedIndex >= 0)
                Format = (ColourFormat)format.SelectedIndex;
        };
        pastel.Margin = new Thickness(0, 2, 0, 0);
        recent.Margin = new Thickness(0, 2, 0, 0);
        pastel.IsCheckedChanged += (_, _) => Pastel = pastel.IsChecked == true;

        DockPanel.SetDock(swatch, Dock.Left);
        swatch.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(format, Dock.Right);
        format.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(opacity, Dock.Right);
        opacity.Margin = new Thickness(6, 0, 0, 0);
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 2), Children = { swatch, format, opacity, code } };
        recentLine.Bind(Border.BackgroundProperty, recentLine.GetResourceObservable("Line"));

        Content = new StackPanel
        {
            Spacing = 4,
            Children = { square, hue, alpha, row, pastel, recentLine, recent },
        };
        Show();
    }

    /// <summary>The colour, as it moves.</summary>
    public Color Colour { get => GetValue(ColourProperty); set => SetValue(ColourProperty, value); }

    /// <summary>Whether how see-through it is can be picked. Off where that makes no sense, such as a tag's colour.</summary>
    public bool ShowAlpha { get => GetValue(ShowAlphaProperty); set => SetValue(ShowAlphaProperty, value); }

    /// <summary>Whether the Pastel switch is offered.</summary>
    public bool ShowPastel { get => GetValue(ShowPastelProperty); set => SetValue(ShowPastelProperty, value); }

    /// <summary>The square holds only soft colours.</summary>
    public bool Pastel { get => GetValue(PastelProperty); set => SetValue(PastelProperty, value); }

    public ColourFormat Format { get => GetValue(FormatProperty); set => SetValue(FormatProperty, value); }

    /// <summary>Colours picked lately, shown as dots under the picker to pick again; none shows no row.</summary>
    public IReadOnlyList<Color>? Recent { get => GetValue(RecentProperty); set => SetValue(RecentProperty, value); }

    /// <summary>A colour is being tried (dragging) or, with true, picked.</summary>
    public event Action<Color, bool>? Picked;

    /// <summary>The square, the bars and the boxes, for tests and the screenshot tool.</summary>
    public ColourSquare Square => square;
    public HueBar HueBar => hue;
    public AlphaBar AlphaBar => alpha;
    public TextBox CodeBox => code;
    public TextBox OpacityBox => opacity;

    private static void AutomationName(Control control, string name) => Avalonia.Automation.AutomationProperties.SetName(control, name);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColourProperty)
        {
            if (showing)
                return;
            var c = ColourPickerPart.RgbaOf(Colour);
            now = ColourCodes.Follow(now, ShowAlpha ? c : c with { A = 255 });
            Show();
        }
        else if (change.Property == ShowAlphaProperty || change.Property == FormatProperty || change.Property == ShowPastelProperty || change.Property == RecentProperty)
            Show();
        else if (change.Property == PastelProperty)
        {
            // The colour comes onto the pastel square, so the ring sits on it; only tried, so it isn't kept by itself.
            if (Pastel && ColourCodes.Softened(now) != now)
                Moved(ColourCodes.Softened(now), done: false);
            else
                Show();
        }
    }

    private void Moved(Hsva colour, bool done)
    {
        now = ShowAlpha ? colour : colour with { A = 1 };
        Show();
        Picked?.Invoke(Colour, done);
    }

    // Everything shown from the colour held, and the colour handed out.
    private void Show()
    {
        showing = true;
        try
        {
            var c = ColourCodes.FromHsv(now);
            if (!ShowAlpha)
                c = c with { A = 255 };
            SetCurrentValue(ColourProperty, ColourPickerPart.ColourOf(c));
            square.Hue = now.H;
            square.Saturation = now.S;
            square.Brightness = now.V;
            square.Pastel = Pastel;
            hue.Hue = now.H;
            alpha.Alpha = now.A;
            alpha.Colour = ColourPickerPart.ColourOf(c with { A = 255 });
            alpha.IsVisible = ShowAlpha;
            opacity.IsVisible = ShowAlpha;
            swatch.Colour = ColourPickerPart.ColourOf(c);
            hash.IsVisible = Format == ColourFormat.Hex;
            code.InnerLeftContent = Format == ColourFormat.Hex ? hash : null;
            written = ColourCodes.Write(c, Format, ShowAlpha);
            if (code.Text != written)
                code.Text = written;
            writtenPercent = ColourCodes.Percent(c.A).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (opacity.Text != writtenPercent)
                opacity.Text = writtenPercent;
            if (format.SelectedIndex != (int)Format)
                format.SelectedIndex = (int)Format;
            pastel.IsVisible = ShowPastel;
            if (pastel.IsChecked != Pastel)
                pastel.IsChecked = Pastel;
            ShowRecent();
        }
        finally
        {
            showing = false;
        }
    }

    private IReadOnlyList<Color>? recentShown;

    private void ShowRecent()
    {
        var has = Recent is { Count: > 0 };
        recent.IsVisible = has;
        recentLine.IsVisible = has && !ShowPastel;
        if (ReferenceEquals(recentShown, Recent))
        {
            foreach (var dot in recent.Children.OfType<Button>())
                dot.Classes.Set("on", dot.Tag is Color c && c == Colour);
            return;
        }
        recentShown = Recent;
        recent.Children.Clear();
        foreach (var colour in Recent ?? [])
        {
            var dot = new Button { Tag = colour, Content = new ColourSwatch { Colour = colour, Width = 16, Height = 16, Corner = 8 } };
            dot.Classes.Add("pickerdot");
            dot.Classes.Set("on", colour == Colour);
            ToolTip.SetTip(dot, ColourCodes.Kept(ColourPickerPart.RgbaOf(colour)));
            AutomationName(dot, ColourCodes.Kept(ColourPickerPart.RgbaOf(colour)));
            dot.Click += (_, _) => Moved(ColourCodes.Follow(now, ColourPickerPart.RgbaOf(colour)), done: true);
            recent.Children.Add(dot);
        }
    }

    /// <summary>Takes a code typed in the box, as Enter or leaving the box does. Something that isn't a colour is put back.</summary>
    public void TakeCode()
    {
        var text = code.Text ?? "";
        if (text.Trim() == written)
            return;
        if (ColourCodes.Read(text, Format) is { } typed)
            Moved(ColourCodes.Follow(now, typed), done: true);
        else
            code.Text = written;
    }

    private void TakePercent()
    {
        var text = opacity.Text ?? "";
        if (text.Trim() == writtenPercent)
            return;
        if (ColourCodes.ReadPercent(text) is { } typed)
            Moved(now with { A = typed / 255d }, done: true);
        else
            opacity.Text = writtenPercent;
    }
}

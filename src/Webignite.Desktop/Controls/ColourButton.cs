using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Webignite.Core.Layout;
using Webignite.Core.Tools;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A small pill with a swatch of a colour, its code and a chevron, that opens the shared colour list under it (one
/// click picks one) with the colour picker for any other: how a colour of the person's own is picked in a form. <see cref="Colour"/> follows the picker as it moves; when the
/// picker closes on a new colour, <see cref="PickCommand"/> is given it as it is kept (#RRGGBB, or #RRGGBBAA when
/// see-through). <see cref="Code"/> takes a kept colour, a category colour's name included, to start from. The
/// picker is made when it opens and let go when it closes.
/// </summary>
public sealed class ColourButton : Button
{
    public static readonly StyledProperty<Color> ColourProperty =
        AvaloniaProperty.Register<ColourButton, Color>(nameof(Colour), Color.FromRgb(0x39, 0xC5, 0xBB), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> CodeProperty = AvaloniaProperty.Register<ColourButton, string?>(nameof(Code));
    public static readonly StyledProperty<bool> ShowAlphaProperty = AvaloniaProperty.Register<ColourButton, bool>(nameof(ShowAlpha), true);
    public static readonly StyledProperty<bool> ShowTextProperty = AvaloniaProperty.Register<ColourButton, bool>(nameof(ShowText), true);
    public static readonly StyledProperty<bool> MarkOwnProperty = AvaloniaProperty.Register<ColourButton, bool>(nameof(MarkOwn));
    public static readonly StyledProperty<ICommand?> PickCommandProperty = AvaloniaProperty.Register<ColourButton, ICommand?>(nameof(PickCommand));

    private readonly ColourSwatch swatch = new() { Width = 20, Height = 20, Corner = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock words = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 0, 0, 0) };
    private Flyout? open;
    private Color atOpen;

    public ColourButton()
    {
        Classes.Add("colourbutton");
        // Its look is its own (Styles/ColourButton.axaml) rather than the app's, so no other button carries it.
        Styles.Add(new StyleInclude((Uri?)null) { Source = new Uri("avares://Webignite/Styles/ColourButton.axaml") });
        Looks.Attach(this, "ColourButton");
        var chevron = new Icon { Size = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        chevron.Bind(Icon.DataProperty, chevron.GetResourceObservable("Icon.ChevronDown"));
        chevron.Bind(Icon.ForegroundProperty, chevron.GetResourceObservable("PrimaryText"));
        DockPanel.SetDock(swatch, Dock.Left);
        DockPanel.SetDock(chevron, Dock.Right);
        words.FontFeatures = FontFeatureCollection.Parse("+tnum");
        Content = new DockPanel { Children = { swatch, chevron, words } };
        Avalonia.Automation.AutomationProperties.SetName(this, "Pick a colour");
        Show();
    }

    // Styled as a button, with its own look laid over (Styles/ColourButton.axaml).
    protected override Type StyleKeyOverride => typeof(Button);

    public Color Colour { get => GetValue(ColourProperty); set => SetValue(ColourProperty, value); }

    /// <summary>A kept colour to start from: #RRGGBB, or a category colour's name, shown as the palette on screen has it.</summary>
    public string? Code { get => GetValue(CodeProperty); set => SetValue(CodeProperty, value); }

    public bool ShowAlpha { get => GetValue(ShowAlphaProperty); set => SetValue(ShowAlphaProperty, value); }

    /// <summary>Shows the code beside the swatch; off, the pill is the swatch and the chevron.</summary>
    public bool ShowText { get => GetValue(ShowTextProperty); set => SetValue(ShowTextProperty, value); }

    /// <summary>Rings the pill when <see cref="Code"/> is a colour of the person's own, beside colours offered by name (tags, categories).</summary>
    public bool MarkOwn { get => GetValue(MarkOwnProperty); set => SetValue(MarkOwnProperty, value); }

    /// <summary>Given the new colour as it is kept, when the picker closes on one.</summary>
    public ICommand? PickCommand { get => GetValue(PickCommandProperty); set => SetValue(PickCommandProperty, value); }

    /// <summary>The colour as it is kept: #RRGGBB, or #RRGGBBAA when see-through.</summary>
    public string Kept => ColourCodes.Kept(ColourPickerPart.RgbaOf(ShowAlpha ? Colour : Color.FromRgb(Colour.R, Colour.G, Colour.B)));

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CodeProperty || change.Property == MarkOwnProperty)
            FromCode();
        else if (change.Property == ColourProperty || change.Property == ShowAlphaProperty || change.Property == ShowTextProperty)
            Show();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FromCode();
    }

    private void FromCode()
    {
        if (Code is not { Length: > 0 } code)
            return;
        if (ColourCodes.Read(code) is { } read && code.TrimStart().StartsWith('#'))
            SetCurrentValue(ColourProperty, ColourPickerPart.ColourOf(read));
        else if (this.TryFindResource(CategoryDot.ResourceKey(code), ActualThemeVariant, out var found) && found is ISolidColorBrush brush)
            SetCurrentValue(ColourProperty, brush.Color);
        // A kept code is this colour of the person's own; a name is one of the colours offered beside it.
        Classes.Set("chosen", MarkOwn && WidgetLooks.Code(code) is not null);
    }

    private void Show()
    {
        var shown = ShowAlpha ? Colour : Color.FromRgb(Colour.R, Colour.G, Colour.B);
        swatch.Colour = shown;
        words.IsVisible = ShowText;
        words.Text = "# " + ColourCodes.Write(ColourPickerPart.RgbaOf(shown), ColourFormat.Hex, ShowAlpha);
        ToolTip.SetTip(this, ShowText ? "Pick any colour" : $"Pick any colour (now {Kept})");
    }

    protected override void OnClick()
    {
        base.OnClick();
        if (open is not null)
            return;
        atOpen = Colour;
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = Choices() };
        flyout.Closed += (_, _) =>
        {
            if (open == flyout)
                open = null;
            flyout.Content = null;
            if (Colour != atOpen && PickCommand is { } command && command.CanExecute(Kept))
                command.Execute(Kept);
        };
        open = flyout;
        flyout.ShowAt(this);
    }

    /// <summary>Closes the picker if it is open, keeping the colour it is on.</summary>
    public void Close() => open?.Hide();

    /// <summary>
    /// What the pill opens, built without opening it: the shared colour list with the picker under "Other colour…"
    /// (<see cref="ColourChoices"/>), or the picker alone where there is no list (no services, as in some tests).
    /// </summary>
    public Control Choices() => App.Services is null ? Picture() : new ColourChoices(this);

    /// <summary>The picker alone, built without opening it. For the screenshot tool, which can't draw pop-ups.</summary>
    public SimpleColourPicker Picture()
    {
        var picker = new SimpleColourPicker { ShowAlpha = ShowAlpha, Colour = Colour };
        picker.Picked += (colour, _) => SetCurrentValue(ColourProperty, colour);
        return picker;
    }
}

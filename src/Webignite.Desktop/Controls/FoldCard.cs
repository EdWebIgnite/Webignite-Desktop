using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;
using Webignite.Core.Layout;

namespace Webignite.Desktop.Controls;

/// <summary>
/// A card on Overview or My day the person can arrange: the chevron on its heading folds it to one line, the grip
/// along its bottom drags it shorter or taller (what doesn't fit scrolls inside it; a double-click on the grip
/// fits it to what is in it again), and the cross hides it until Customise brings it back. Kept by its
/// <see cref="Key"/> in <see cref="AppSettings.CardLayout"/>. A card with <see cref="Shows"/> off has nothing to show
/// and stays away whatever the person picked.
/// </summary>
public sealed class FoldCard : Border
{
    public static readonly StyledProperty<string> KeyProperty = AvaloniaProperty.Register<FoldCard, string>(nameof(Key), "");
    public static readonly StyledProperty<string> HeaderProperty = AvaloniaProperty.Register<FoldCard, string>(nameof(Header), "");
    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<FoldCard, Geometry?>(nameof(Icon));
    public static readonly StyledProperty<Control?> ExtraProperty = AvaloniaProperty.Register<FoldCard, Control?>(nameof(Extra));
    public static readonly StyledProperty<Control?> BodyProperty = AvaloniaProperty.Register<FoldCard, Control?>(nameof(Body));
    public static readonly StyledProperty<bool> ShowsProperty = AvaloniaProperty.Register<FoldCard, bool>(nameof(Shows), true);
    public static readonly StyledProperty<bool> HideableProperty = AvaloniaProperty.Register<FoldCard, bool>(nameof(Hideable), true);

    /// <summary>The name it is kept under, e.g. "overview.requests".</summary>
    public string Key { get => GetValue(KeyProperty); set => SetValue(KeyProperty, value); }
    public string Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Geometry? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }

    /// <summary>What sits at the right of the heading, such as a time or a button.</summary>
    public Control? Extra { get => GetValue(ExtraProperty); set => SetValue(ExtraProperty, value); }

    [Content]
    public Control? Body { get => GetValue(BodyProperty); set => SetValue(BodyProperty, value); }

    /// <summary>Whether the page has anything for it to show.</summary>
    public bool Shows { get => GetValue(ShowsProperty); set => SetValue(ShowsProperty, value); }

    /// <summary>Whether it has the cross to hide it; off where the card has its own way away.</summary>
    public bool Hideable { get => GetValue(HideableProperty); set => SetValue(HideableProperty, value); }

    private readonly TextBlock title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Icon icon = new() { VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly Icon chevron = new() { Size = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl extra = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ScrollViewer body = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly Button hide = new() { Padding = new Thickness(6, 2), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border grip = new() { Height = 12, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeNorthSouth) };
    private double dragFrom;
    private double heightFrom;
    private bool dragging;

    // Styled as a Border, so the app's card styles (Border.card) and the colours a person picks for cards apply.
    protected override Type StyleKeyOverride => typeof(Border);

    public FoldCard()
    {
        Classes.Add("card");
        title.Classes.Add("h2");
        icon.Classes.Add("cardicon");
        chevron.Bind(Controls.Icon.ForegroundProperty, this.GetResourceObservable("Muted"));

        var fold = new Button { Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left };
        fold.Classes.Add("link");
        fold.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { chevron, icon, title } };
        fold.Click += (_, _) => CardLayouts.Change(l => l.Fold(Key, !l.IsFolded(Key)));
        ToolTip.SetTip(fold, "Fold this card to its heading, or open it again");

        hide.Classes.Add("link");
        hide.Content = new Icon { Data = Find("Icon.Close"), Size = 12 };
        hide.Click += (_, _) => CardLayouts.Change(l => l.Hide(Key, true));
        ToolTip.SetTip(hide, "Hide this card. Customise, at the top of the page, brings it back.");
        DockPanel.SetDock(hide, Dock.Right);
        DockPanel.SetDock(extra, Dock.Right);
        extra.Margin = new Thickness(8, 0, 4, 0);

        var heading = new DockPanel { Children = { hide, extra, fold } };
        DockPanel.SetDock(heading, Dock.Top);

        var line = new Border { Width = 36, Height = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0.6 };
        line.Bind(Border.BackgroundProperty, this.GetResourceObservable("Line"));
        grip.Child = line;
        grip.Margin = new Thickness(0, 2, 0, -8);
        ToolTip.SetTip(grip, "Drag to make this card shorter or taller. Double-click to fit it again.");
        DockPanel.SetDock(grip, Dock.Bottom);
        grip.PointerPressed += GripPressed;
        grip.PointerMoved += GripMoved;
        grip.PointerReleased += GripReleased;
        grip.DoubleTapped += (_, _) => CardLayouts.Change(l => l.Height(Key, null));

        body.Margin = new Thickness(0, 10, 0, 0);
        Child = new DockPanel { Children = { heading, grip, body } };
        Read();
    }

    private Geometry? Find(string key) => Application.Current?.TryFindResource(key, out var found) == true ? found as Geometry : null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HeaderProperty)
            title.Text = Header;
        else if (change.Property == IconProperty)
        {
            icon.Data = Icon;
            icon.IsVisible = Icon is not null;
        }
        else if (change.Property == ExtraProperty)
            extra.Content = Extra;
        else if (change.Property == BodyProperty)
            body.Content = Body;
        else if (change.Property == KeyProperty || change.Property == ShowsProperty || change.Property == HideableProperty)
            Read();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        CardLayouts.Changed += Read;
        Read();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        CardLayouts.Changed -= Read;
        base.OnDetachedFromVisualTree(e);
    }

    private void Read()
    {
        var layout = CardLayouts.Now;
        var folded = Key.Length > 0 && layout.IsFolded(Key);
        IsVisible = Shows && !(Hideable && Key.Length > 0 && layout.IsHidden(Key));
        hide.IsVisible = Hideable && Key.Length > 0;
        body.IsVisible = !folded;
        grip.IsVisible = !folded && Key.Length > 0;
        chevron.Data = Find(folded ? "Icon.ChevronRight" : "Icon.ChevronDown");
        if (!dragging)
            body.MaxHeight = Key.Length > 0 && layout.HeightOf(Key) is { } height ? height : double.PositiveInfinity;
    }

    private void GripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed || e.ClickCount > 1)
            return;
        dragging = true;
        dragFrom = e.GetPosition(this).Y;
        heightFrom = body.Bounds.Height;
        e.Pointer.Capture(grip);
        e.Handled = true;
    }

    private void GripMoved(object? sender, PointerEventArgs e)
    {
        if (!dragging)
            return;
        body.MaxHeight = Math.Clamp(heightFrom + e.GetPosition(this).Y - dragFrom, CardLayout.MinHeight, CardLayout.MaxHeight);
    }

    private void GripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!dragging)
            return;
        dragging = false;
        e.Pointer.Capture(null);
        var height = (int)Math.Round(body.MaxHeight);
        if (Math.Abs(height - heightFrom) >= 2)
            CardLayouts.Change(l => l.Height(Key, height));
    }
}

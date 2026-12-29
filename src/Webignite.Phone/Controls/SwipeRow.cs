using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Transformation;

namespace Webignite.Phone.Controls;

/// <summary>
/// A mail in the list that can be tapped and swiped: the row itself is its only child and follows the finger sideways,
/// over a strip that says what letting go will do. Let go past a third of the way and <see cref="SwipedRight"/> or
/// <see cref="SwipedLeft"/> runs; short of that it springs back. Up and down is left to the list, to scroll; a tap that
/// doesn't move runs <see cref="TapCommand"/>.
/// </summary>
public sealed class SwipeRow : Decorator
{
    public static readonly StyledProperty<ICommand?> TapCommandProperty = AvaloniaProperty.Register<SwipeRow, ICommand?>(nameof(TapCommand));
    public static readonly StyledProperty<ICommand?> SwipedRightProperty = AvaloniaProperty.Register<SwipeRow, ICommand?>(nameof(SwipedRight));
    public static readonly StyledProperty<ICommand?> SwipedLeftProperty = AvaloniaProperty.Register<SwipeRow, ICommand?>(nameof(SwipedLeft));
    public static readonly StyledProperty<object?> ParameterProperty = AvaloniaProperty.Register<SwipeRow, object?>(nameof(Parameter));

    // What shows underneath on each side: its colour, its picture and its word.
    public static readonly StyledProperty<IBrush?> RightFillProperty = AvaloniaProperty.Register<SwipeRow, IBrush?>(nameof(RightFill));
    public static readonly StyledProperty<IBrush?> LeftFillProperty = AvaloniaProperty.Register<SwipeRow, IBrush?>(nameof(LeftFill));
    public static readonly StyledProperty<Geometry?> RightIconProperty = AvaloniaProperty.Register<SwipeRow, Geometry?>(nameof(RightIcon));
    public static readonly StyledProperty<Geometry?> LeftIconProperty = AvaloniaProperty.Register<SwipeRow, Geometry?>(nameof(LeftIcon));
    public static readonly StyledProperty<string?> RightTextProperty = AvaloniaProperty.Register<SwipeRow, string?>(nameof(RightText));
    public static readonly StyledProperty<string?> LeftTextProperty = AvaloniaProperty.Register<SwipeRow, string?>(nameof(LeftText));
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<SwipeRow, IBrush?>(nameof(Ink));

    public static readonly DirectProperty<SwipeRow, bool> IsPressedProperty =
        AvaloniaProperty.RegisterDirect<SwipeRow, bool>(nameof(IsPressed), r => r.IsPressed);

    /// <summary>How far the finger moves before it counts as a swipe rather than a tap.</summary>
    public const double Starts = 12;

    /// <summary>How much of the row's width it has to go to act.</summary>
    public const double Acts = 0.35;

    private Point? pressedAt;
    private bool swiping;
    private double moved;
    private bool pressed;

    static SwipeRow()
    {
        AffectsRender<SwipeRow>(RightFillProperty, LeftFillProperty, InkProperty);
        FocusableProperty.OverrideDefaultValue<SwipeRow>(true);
    }

    public SwipeRow()
    {
        AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, (_, _) => Reset(), RoutingStrategies.Direct);
        AddHandler(InputElement.TappedEvent, (_, _) => Run(TapCommand));
        ClipToBounds = true;
    }

    public ICommand? TapCommand { get => GetValue(TapCommandProperty); set => SetValue(TapCommandProperty, value); }
    public ICommand? SwipedRight { get => GetValue(SwipedRightProperty); set => SetValue(SwipedRightProperty, value); }
    public ICommand? SwipedLeft { get => GetValue(SwipedLeftProperty); set => SetValue(SwipedLeftProperty, value); }
    public object? Parameter { get => GetValue(ParameterProperty); set => SetValue(ParameterProperty, value); }
    public IBrush? RightFill { get => GetValue(RightFillProperty); set => SetValue(RightFillProperty, value); }
    public IBrush? LeftFill { get => GetValue(LeftFillProperty); set => SetValue(LeftFillProperty, value); }
    public Geometry? RightIcon { get => GetValue(RightIconProperty); set => SetValue(RightIconProperty, value); }
    public Geometry? LeftIcon { get => GetValue(LeftIconProperty); set => SetValue(LeftIconProperty, value); }
    public string? RightText { get => GetValue(RightTextProperty); set => SetValue(RightTextProperty, value); }
    public string? LeftText { get => GetValue(LeftTextProperty); set => SetValue(LeftTextProperty, value); }
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    /// <summary>A finger is on the row and hasn't started to scroll or swipe: the row darkens a little.</summary>
    public bool IsPressed { get => pressed; private set => SetAndRaise(IsPressedProperty, ref pressed, value); }

    public bool IsSwipingRight => moved > 0;
    public bool IsSwipingLeft => moved < 0;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // Used again for another mail as the list scrolls: it starts at rest.
        Reset();
    }

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        pressedAt = e.GetPosition(this);
        swiping = false;
        moved = 0;
        IsPressed = true;
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (pressedAt is not { } from || Child is null)
            return;
        var at = e.GetPosition(this);
        var (dx, dy) = (at.X - from.X, at.Y - from.Y);
        if (!swiping)
        {
            if (Math.Abs(dy) >= Starts && Math.Abs(dy) > Math.Abs(dx))
            {
                // Up or down: the list scrolls, this row stays put.
                pressedAt = null;
                IsPressed = false;
                return;
            }
            if (Math.Abs(dx) < Starts || Math.Abs(dx) < 2 * Math.Abs(dy))
                return;
            swiping = true;
            IsPressed = false;
            e.Pointer.Capture(this);
        }
        // Only the ways that do something move the row.
        Slide(dx switch
        {
            > 0 when SwipedRight is not null => dx,
            < 0 when SwipedLeft is not null => dx,
            _ => 0,
        });
        e.Handled = true;
    }

    private void Slide(double to)
    {
        // The strip underneath is drawn once per side; the row over it only moves.
        if (Math.Sign(to) != Math.Sign(moved))
            InvalidateVisual();
        moved = to;
        if (Child is not { } row)
            return;
        if (to == 0)
        {
            row.RenderTransform = null;
            return;
        }
        var slide = TransformOperations.CreateBuilder(1);
        slide.AppendTranslate(to, 0);
        row.RenderTransform = slide.Build();
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        IsPressed = false;
        if (!swiping)
        {
            pressedAt = null;
            return;
        }
        // A swipe, not a tap: the row underneath doesn't see the release.
        e.Handled = true;
        var command = Math.Abs(moved) >= Bounds.Width * Acts ? moved > 0 ? SwipedRight : SwipedLeft : null;
        e.Pointer.Capture(null);
        Reset();
        Run(command);
    }

    private void Run(ICommand? command)
    {
        var parameter = Parameter;
        if (command?.CanExecute(parameter) == true)
            command.Execute(parameter);
    }

    private void Reset()
    {
        pressedAt = null;
        swiping = false;
        IsPressed = false;
        Slide(0);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (moved == 0)
            return;
        var right = moved > 0;
        var bounds = new Rect(Bounds.Size);
        if ((right ? RightFill : LeftFill) is { } fill)
            context.FillRectangle(fill, bounds);
        const double edge = 20, icon = 24, gap = 8;
        var middle = bounds.Height / 2;
        if ((right ? RightIcon : LeftIcon) is { } picture)
            using (context.PushTransform(Matrix.CreateTranslation(right ? edge : bounds.Width - edge - icon, middle - icon / 2)))
                context.DrawGeometry(null, new Pen(Ink, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), picture);
        if ((right ? RightText : LeftText) is not { } word)
            return;
        var text = new FormattedText(word, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(TextElementFont(), weight: FontWeight.SemiBold), 15, Ink);
        context.DrawText(text, new Point(right ? edge + icon + gap : bounds.Width - edge - icon - gap - text.Width, middle - text.Height / 2));
    }

    private FontFamily TextElementFont() => GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>For the phone's screen reader: a button that reads the row out and opens it.</summary>
    private sealed class Peer(SwipeRow row) : ControlAutomationPeer(row), IInvokeProvider
    {
        public void Invoke() => row.Run(row.TapCommand);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string? GetNameCore() => AutomationProperties.GetName(row) ?? base.GetNameCore();

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;
    }
}

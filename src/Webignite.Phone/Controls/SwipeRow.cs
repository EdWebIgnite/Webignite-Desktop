using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Transformation;

namespace Webignite.Phone.Controls;

/// <summary>
/// A mail in the list that can be swiped: its first child shows underneath (what the swipe will do), its second is
/// the row itself, which follows the finger sideways. Let go past a third of the way and <see cref="SwipedRight"/> or
/// <see cref="SwipedLeft"/> runs; short of that it springs back. Up and down is left to the list, to scroll; a tap
/// that doesn't move still opens the mail.
/// </summary>
public sealed class SwipeRow : Panel
{
    public static readonly StyledProperty<ICommand?> SwipedRightProperty = AvaloniaProperty.Register<SwipeRow, ICommand?>(nameof(SwipedRight));
    public static readonly StyledProperty<ICommand?> SwipedLeftProperty = AvaloniaProperty.Register<SwipeRow, ICommand?>(nameof(SwipedLeft));
    public static readonly StyledProperty<object?> ParameterProperty = AvaloniaProperty.Register<SwipeRow, object?>(nameof(Parameter));

    public static readonly DirectProperty<SwipeRow, bool> IsSwipingRightProperty =
        AvaloniaProperty.RegisterDirect<SwipeRow, bool>(nameof(IsSwipingRight), r => r.IsSwipingRight);

    public static readonly DirectProperty<SwipeRow, bool> IsSwipingLeftProperty =
        AvaloniaProperty.RegisterDirect<SwipeRow, bool>(nameof(IsSwipingLeft), r => r.IsSwipingLeft);

    /// <summary>How far the finger moves before it counts as a swipe rather than a tap.</summary>
    public const double Starts = 12;

    /// <summary>How much of the row's width it has to go to act.</summary>
    public const double Acts = 0.35;

    private Point? pressedAt;
    private bool swiping;
    private double moved;

    public SwipeRow()
    {
        AddHandler(PointerPressedEvent, Pressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, Moved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, Released, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, (_, _) => Reset(), RoutingStrategies.Direct);
        ClipToBounds = true;
    }

    public ICommand? SwipedRight
    {
        get => GetValue(SwipedRightProperty);
        set => SetValue(SwipedRightProperty, value);
    }

    public ICommand? SwipedLeft
    {
        get => GetValue(SwipedLeftProperty);
        set => SetValue(SwipedLeftProperty, value);
    }

    public object? Parameter
    {
        get => GetValue(ParameterProperty);
        set => SetValue(ParameterProperty, value);
    }

    private bool right;
    private bool left;

    public bool IsSwipingRight
    {
        get => right;
        private set => SetAndRaise(IsSwipingRightProperty, ref right, value);
    }

    public bool IsSwipingLeft
    {
        get => left;
        private set => SetAndRaise(IsSwipingLeftProperty, ref left, value);
    }

    private Control? Row => Children.Count > 1 ? Children[1] : null;

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        pressedAt = e.GetPosition(this);
        swiping = false;
        moved = 0;
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (pressedAt is not { } from || Row is not { } row)
            return;
        var at = e.GetPosition(this);
        var (dx, dy) = (at.X - from.X, at.Y - from.Y);
        if (!swiping)
        {
            if (Math.Abs(dy) >= Starts && Math.Abs(dy) > Math.Abs(dx))
            {
                // Up or down: the list scrolls, this row stays put.
                pressedAt = null;
                return;
            }
            if (Math.Abs(dx) < Starts || Math.Abs(dx) < 2 * Math.Abs(dy))
                return;
            swiping = true;
            e.Pointer.Capture(this);
        }
        // Only the ways that do something move the row.
        moved = dx switch
        {
            > 0 when SwipedRight is not null => dx,
            < 0 when SwipedLeft is not null => dx,
            _ => 0,
        };
        // TransformOperations, not a TranslateTransform: the button's own press transition only animates those.
        var slide = TransformOperations.CreateBuilder(1);
        slide.AppendTranslate(moved, 0);
        row.RenderTransform = slide.Build();
        IsSwipingRight = moved > 0;
        IsSwipingLeft = moved < 0;
        e.Handled = true;
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (!swiping)
        {
            pressedAt = null;
            return;
        }
        // A swipe, not a tap: the row underneath doesn't see the release.
        e.Handled = true;
        var command = Math.Abs(moved) >= Bounds.Width * Acts ? moved > 0 ? SwipedRight : SwipedLeft : null;
        var parameter = Parameter;
        e.Pointer.Capture(null);
        Reset();
        if (command?.CanExecute(parameter) == true)
            command.Execute(parameter);
    }

    private void Reset()
    {
        pressedAt = null;
        swiping = false;
        moved = 0;
        if (Row is { } row)
            row.RenderTransform = null;
        IsSwipingRight = false;
        IsSwipingLeft = false;
    }
}

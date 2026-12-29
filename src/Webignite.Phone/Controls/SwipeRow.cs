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
using Avalonia.Threading;
using Avalonia.Media.Transformation;

namespace Webignite.Phone.Controls;

/// <summary>
/// A mail in the list that can be tapped and swiped: the row itself is its only child and follows the finger sideways,
/// over a strip that says what letting go will do. Let go past a third of the way and <see cref="SwipedRight"/> or
/// <see cref="SwipedLeft"/> runs once it has slid off; short of that it springs back. The phone buzzes lightly at the
/// point where letting go will act. Up and down is left to the list, to scroll; a tap that
/// doesn't move runs <see cref="TapCommand"/>, and holding a finger on it, or a tap on its left edge, <see cref="HoldCommand"/>.
/// </summary>
public sealed class SwipeRow : Decorator
{
    public static readonly StyledProperty<ICommand?> TapCommandProperty = AvaloniaProperty.Register<SwipeRow, ICommand?>(nameof(TapCommand));
    public static readonly StyledProperty<ICommand?> HoldCommandProperty = AvaloniaProperty.Register<SwipeRow, ICommand?>(nameof(HoldCommand));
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

    // Where the mail was over the last tenth of a second, to tell how fast the finger leaves.
    private readonly Queue<(ulong At, double Moved)> lately = new();

    private Point? pressedAt;
    private bool swiping;
    private double moved;
    private bool willAct;
    private bool letGo;
    // Counts up with each slide, so the frames of one that was cut short do nothing.
    private int slide;
    private bool sliding;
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
        AddHandler(PointerCaptureLostEvent, (_, _) => { if (!letGo) Reset(); }, RoutingStrategies.Direct);
        AddHandler(InputElement.TappedEvent, (_, e) => Run(e.GetPosition(this).X < HoldEdge && HoldCommand is not null ? HoldCommand : TapCommand));
        AddHandler(HoldingEvent, Held);
        ClipToBounds = true;
    }

    public ICommand? TapCommand { get => GetValue(TapCommandProperty); set => SetValue(TapCommandProperty, value); }
    public ICommand? HoldCommand { get => GetValue(HoldCommandProperty); set => SetValue(HoldCommandProperty, value); }

    /// <summary>A tap this close to the left edge counts as holding the row: the circle there picks the mail.</summary>
    public double HoldEdge { get; set; }

    /// <summary>What a swipe does leaves the row in the list, so it slides back rather than off.</summary>
    public bool RightStays { get; set; }

    /// <inheritdoc cref="RightStays"/>
    public bool LeftStays { get; set; }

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

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Reset();
    }

    private void Pressed(object? sender, PointerPressedEventArgs e)
    {
        // Caught while it was still sliding: on its way off it carries on, on its way back it's put there.
        if (sliding)
            return;
        pressedAt = e.GetPosition(this);
        swiping = false;
        keeps = false;
        moved = 0;
        // Darkened once the finger has rested a moment, as Android does it: a scroll starts sooner, and no row flashes for it.
        var mine = ++press;
        DispatcherTimer.RunOnce(() =>
        {
            if (mine == press && pressedAt is not null && !swiping)
                IsPressed = true;
        }, PressAfter);
    }

    private static readonly TimeSpan PressAfter = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan TapShows = TimeSpan.FromMilliseconds(120);
    private int press;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Asked of whatever is right under the pointer, which is the row's own child.
        if (change.Property == ChildProperty && Child is { } child)
            SetIsHoldWithMouseEnabled(child, true);
    }

    private void Held(object? sender, HoldingRoutedEventArgs e)
    {
        if (e.HoldingState != HoldingState.Started || swiping || HoldCommand is null)
            return;
        // Neither a swipe nor a tap from here on.
        pressedAt = null;
        IsPressed = false;
        Motion.Buzz?.Invoke();
        Run(HoldCommand);
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (pressedAt is not { } from || Child is null)
        {
            // Held until it was picked, and then moved: the list scrolls for it.
            if (keeps)
                GiveBack(e);
            return;
        }
        var at = e.GetPosition(this);
        var (dx, dy) = (at.X - from.X, at.Y - from.Y);
        if (!swiping)
        {
            switch (PhoneSwipes.IsSwipe(dx, dy))
            {
                case false:
                    // Up or down: the list scrolls, this row stays put.
                    pressedAt = null;
                    IsPressed = false;
                    GiveBack(e);
                    return;
                case null:
                    // Too little to say yet. Until it is said, the list's own scrolling and pull-down don't get to see
                    // the finger: they would take it for themselves after a few dots up or down, swipe or not.
                    keeps = true;
                    ScrollHold.Keep(e);
                    return;
            }
            swiping = true;
            IsPressed = false;
            lately.Clear();
            // From here the finger is this row's: the list under it no longer scrolls.
            e.Pointer.Capture(this);
        }
        else if (PhoneSwipes.IsScrollAfterAll(dx, dy))
        {
            Reset();
            GiveBack(e);
            return;
        }
        // A thumb goes across in an arc. Unless told so on every move, the list starts scrolling as soon as the finger
        // has drifted a little up or down, takes the finger, and the mail springs back.
        keeps = true;
        ScrollHold.Keep(e);
        // Only the ways that do something move the row.
        Slide(dx switch
        {
            > 0 when SwipedRight is not null => dx,
            < 0 when SwipedLeft is not null => dx,
            _ => 0,
        });
        lately.Enqueue((e.Timestamp, moved));
        while (lately.Count > 1 && e.Timestamp - lately.Peek().At > 100)
            lately.Dequeue();
        var acts = PhoneSwipes.Acts(moved, Bounds.Width, 0);
        if (acts != willAct && (willAct = acts))
            Motion.Buzz?.Invoke();
        e.Handled = true;
    }

    // Set while the finger is kept from the list (ScrollHold), which lasts until it is given back or lifted.
    private bool keeps;

    private void GiveBack(PointerEventArgs e)
    {
        keeps = false;
        ScrollHold.GiveBack(e);
    }

    // How fast the mail was going as the finger left, in dots a second; nought when the finger had come to rest.
    private double Leaving(ulong now)
    {
        if (lately.Count == 0)
            return 0;
        var (at, was) = lately.Peek();
        var took = now - at;
        return took is < 8 or > 160 ? 0 : (moved - was) / took * 1000;
    }

    /// <summary>Slides on from where the finger left it, then does what's next.</summary>
    private void SlideOn(double to, Action? then)
    {
        var from = moved;
        if (!Motion.On || from == to || TopLevel.GetTopLevel(this) is not { } screen)
        {
            Reset();
            then?.Invoke();
            return;
        }
        sliding = true;
        var mine = ++slide;
        TimeSpan? began = null;
        screen.RequestAnimationFrame(Frame);

        // With each frame the phone draws, so it's as even as the screen is.
        void Frame(TimeSpan now)
        {
            if (mine != slide)
                return;
            began ??= now;
            var done = (now - began.Value) / Motion.Row;
            if (done < 1)
            {
                Slide(from + (to - from) * Motion.Settle.Ease(done));
                screen.RequestAnimationFrame(Frame);
                return;
            }
            // Acting takes the mail off the list; the row is put back at rest for the next one.
            Reset();
            then?.Invoke();
        }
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
        if (!swiping)
        {
            // A tap quicker than the wait still shows where it landed, for a moment.
            var tapped = pressedAt is not null;
            pressedAt = null;
            var mine = ++press;
            IsPressed = tapped;
            if (tapped)
                DispatcherTimer.RunOnce(() =>
                {
                    if (mine == press)
                        IsPressed = false;
                }, TapShows);
            return;
        }
        IsPressed = false;
        // A swipe, not a tap: the row underneath doesn't see the release.
        e.Handled = true;
        var parameter = Parameter;
        var acts = PhoneSwipes.Acts(moved, Bounds.Width, Leaving(e.Timestamp));
        // A flick acts without having gone far enough to buzz on the way.
        if (acts && !willAct)
            Motion.Buzz?.Invoke();
        var command = acts ? moved > 0 ? SwipedRight : SwipedLeft : null;
        var off = (moved > 0 ? RightStays : LeftStays) ? 0 : moved > 0 ? Bounds.Width : -Bounds.Width;
        pressedAt = null;
        swiping = false;
        letGo = true;
        e.Pointer.Capture(null);
        letGo = false;
        if (command is null)
            SlideOn(0, null);
        else
            SlideOn(off, () => Run(command, parameter));
    }

    private void Run(ICommand? command) => Run(command, Parameter);

    private static void Run(ICommand? command, object? parameter)
    {
        if (command?.CanExecute(parameter) == true)
            command.Execute(parameter);
    }

    private void Reset()
    {
        slide++;
        press++;
        sliding = false;
        willAct = false;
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

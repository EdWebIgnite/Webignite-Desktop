using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Rendering.Composition;
using Webignite.Phone.ViewModels;

namespace Webignite.Phone.Controls;

/// <summary>
/// Shows the shell's screen, and keeps the ones behind it (and each tab's) as they were, out of sight: going back or
/// changing tabs shows a screen that is already there, at the same place in its list, instead of building it again.
/// A screen the shell lets go of (<see cref="PhoneShell.Gone"/>) goes from here too. One screen takes the place of
/// another as <see cref="ScreenChange"/> says: the old one is out of sight before the new one shows. The thread that
/// paints does the moving, so it stays even while the new screen is still being filled.
/// </summary>
public sealed class PageHost : Panel
{
    public static readonly StyledProperty<PhoneShell?> ShellProperty = AvaloniaProperty.Register<PageHost, PhoneShell?>(nameof(Shell));

    /// <summary>
    /// On a screen while it moves, and everything in it: the phone's mail viewer is painted over Ignis rather than by it,
    /// so it is told how its screen moves and does the same (<see cref="MailBodyHost"/>).
    /// </summary>
    public static readonly AttachedProperty<ScreenMove?> MoveProperty =
        AvaloniaProperty.RegisterAttached<PageHost, Control, ScreenMove?>("Move", inherits: true);

    public static ScreenMove? GetMove(Control on) => on.GetValue(MoveProperty);

    private static void SetMove(Control on, ScreenMove? move) => on.SetValue(MoveProperty, move);

    private readonly Dictionary<PhonePage, Control> pages = [];

    public PageHost() => ClipToBounds = true;

    public PhoneShell? Shell
    {
        get => GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    /// <summary>The screens built so far, shown or not.</summary>
    public int Kept => pages.Count;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // The screens' templates sit with the shell's view, which is only known from here on.
        Show();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ShellProperty)
            return;
        if (change.OldValue is PhoneShell was)
        {
            was.PropertyChanged -= Changed;
            was.Gone -= LetGo;
        }
        Finish();
        pages.Clear();
        Children.Clear();
        (showing, shown, shownIsGone) = (null, null, false);
        if (change.NewValue is not PhoneShell shell)
            return;
        shell.PropertyChanged += Changed;
        shell.Gone += LetGo;
        Show();
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhoneShell.Current))
            Show();
    }

    private void Show()
    {
        if (VisualRoot is null || Shell is not { Current: { } page } shell)
            return;
        if (!pages.TryGetValue(page, out var view))
        {
            view = this.FindDataTemplate(page)?.Build(page) ?? new TextBlock { Text = page.Title };
            view.DataContext = page;
            pages[page] = view;
            Children.Add(view);
        }
        if (page == showing)
            return;
        // Where the screen in sight is now: at rest, or itself still arriving when this is tapped in the middle of a change.
        var (seen, at) = (1.0, 0.0);
        if (leaving is not null)
        {
            var done = moving.Elapsed / movingTakes;
            (seen, at) = (ScreenChange.Arriving(done), movingFrom * (1 - ScreenChange.Slid(done)));
        }
        Finish();
        var before = shown;
        var depth = shell.Depth;
        var (deeper, back) = (depth > shownDepth, depth < shownDepth);
        var forGood = shownIsGone;
        (showing, shown, shownDepth, shownIsGone) = (page, view, depth, false);
        if (!Motion.On || before is null)
        {
            foreach (var (other, kept) in pages)
                kept.IsVisible = other == page;
            if (forGood && before is not null)
                Drop(before);
            return;
        }
        // A screen opened comes from the right and Back brings the one before from the left; tabs only fade.
        var takes = back ? Motion.Back : deeper ? Motion.Screen : Motion.Tab;
        var from = back ? -ScreenChange.Slide : deeper ? ScreenChange.Slide : 0;
        view.IsVisible = true;
        view.ZIndex = 1;
        before.ZIndex = 0;
        // Neither takes a tap while they change: a second quick tap was meant for the screen before, not for whatever
        // comes to lie under the finger.
        before.IsHitTestVisible = false;
        view.IsHitTestVisible = false;
        (leaving, leavingForGood) = (before, forGood);
        (movingTakes, movingFrom) = (takes, from);
        moving.Restart();
        Leave(before, seen, at, at - from, takes);
        Arrive(view, from, takes);
        SetMove(before, new ScreenMove(false, at - from, takes));
        SetMove(view, new ScreenMove(true, from, takes));
        var mine = ++move;
        TimeSpan? began = null;
        if (TopLevel.GetTopLevel(this) is { } screen)
            screen.RequestAnimationFrame(Frame);
        else
            Finish();

        // Counted in the frames the phone draws, so a slow one isn't cut short.
        void Frame(TimeSpan now)
        {
            if (mine != move)
                return;
            began ??= now;
            if (now - began.Value >= takes)
                Finish();
            else
                screen.RequestAnimationFrame(Frame);
        }
    }

    private PhonePage? showing;
    private Control? shown;
    // Let go of by the shell a moment before the next one is shown: it still has to fade out.
    private bool shownIsGone;
    private int shownDepth;
    private Control? leaving;
    private bool leavingForGood;
    // Counts up with each move, so the frames of one that was cut short do nothing.
    private int move;
    // The change under way: since when, how long it takes and where the new screen came from.
    private readonly System.Diagnostics.Stopwatch moving = new();
    private TimeSpan movingTakes = Motion.Screen;
    private double movingFrom;

    // Out of sight by the time the next one shows (ScreenChange.Through), from however much of it was in sight.
    private static void Leave(Control view, double seen, double fromX, double toX, TimeSpan takes)
    {
        if (ElementComposition.GetElementVisual(view) is not { } visual)
            return;
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, (float)seen);
        fade.InsertKeyFrame((float)ScreenChange.Through, 0, ScreenChange.Out);
        fade.InsertKeyFrame(1, 0);
        fade.Duration = takes;
        visual.StartAnimation("Opacity", fade);
        Slide(visual, fromX, toX, takes);
    }

    private static void Arrive(Control view, double fromX, TimeSpan takes)
    {
        if (ElementComposition.GetElementVisual(view) is not { } visual)
            return;
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame((float)ScreenChange.Through, 0);
        fade.InsertKeyFrame(1, 1, ScreenChange.In);
        fade.Duration = takes;
        visual.StartAnimation("Opacity", fade);
        Slide(visual, fromX, 0, takes);
    }

    private static void Slide(CompositionVisual visual, double fromX, double toX, TimeSpan takes)
    {
        if (fromX == toX)
        {
            visual.StopAnimation("Translation");
            visual.Translation = new Vector3D(toX, 0, 0);
            return;
        }
        var slide = visual.Compositor.CreateVector3DKeyFrameAnimation();
        slide.InsertKeyFrame(0, new Vector3D(fromX, 0, 0));
        slide.InsertKeyFrame(1, new Vector3D(toX, 0, 0), ScreenChange.Along);
        slide.Duration = takes;
        visual.StartAnimation("Translation", slide);
    }

    private void Finish()
    {
        move++;
        if (leaving is not { } gone)
            return;
        leaving = null;
        moving.Reset();
        gone.IsHitTestVisible = true;
        gone.IsVisible = false;
        SetMove(gone, null);
        if (shown is not null)
        {
            shown.IsHitTestVisible = true;
            SetMove(shown, null);
        }
        // Put back for when it's shown again.
        if (ElementComposition.GetElementVisual(gone) is { } visual)
        {
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Translation");
            visual.Opacity = 1;
            visual.Translation = default;
        }
        if (leavingForGood)
            Drop(gone);
        leavingForGood = false;
    }

    private void LetGo(PhonePage page)
    {
        if (!pages.Remove(page, out var view))
            return;
        // Still showing, or still sliding off: dropped once it's out of sight.
        if (view == shown)
            shownIsGone = true;
        else if (view == leaving)
            leavingForGood = true;
        else
            Drop(view);
    }

    private void Drop(Control view)
    {
        Children.Remove(view);
        view.DataContext = null;
    }
}

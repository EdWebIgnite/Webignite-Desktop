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
/// A screen the shell lets go of (<see cref="PhoneShell.Gone"/>) goes from here too. A screen opened slides in over the
/// one it came from and slides off again on Back; tabs fade. The thread that paints does the moving, so it stays even
/// while the new screen is still being filled.
/// </summary>
public sealed class PageHost : Panel
{
    public static readonly StyledProperty<PhoneShell?> ShellProperty = AvaloniaProperty.Register<PageHost, PhoneShell?>(nameof(Shell));

    /// <summary>
    /// On a screen while it moves, and everything in it: the phone's mail viewer is painted over Ignis rather than by it,
    /// so it can't move along and is out of sight until the screen lies still (<see cref="MailBodyHost"/>).
    /// </summary>
    public static readonly AttachedProperty<bool> IsMovingProperty =
        AvaloniaProperty.RegisterAttached<PageHost, Control, bool>("IsMoving", inherits: true);

    public static bool GetIsMoving(Control on) => on.GetValue(IsMovingProperty);

    public static void SetIsMoving(Control on, bool moving) => on.SetValue(IsMovingProperty, moving);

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
        // Whatever was still moving is put where it was going first.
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
        view.IsVisible = true;
        // The one moving is on top; the other lies still under it until it's done.
        view.ZIndex = back ? 0 : 1;
        before.ZIndex = back ? 1 : 0;
        before.IsHitTestVisible = false;
        SetIsMoving(before, true);
        SetIsMoving(view, true);
        (leaving, leavingForGood) = (before, forGood);
        if (back)
            Move(before, 0, Slide, 1, 0, Motion.Screen);
        else
            Move(view, deeper ? Slide : 0, 0, 0, 1, deeper ? Motion.Screen : Motion.Tab);
        var takes = back || deeper ? Motion.Screen : Motion.Tab;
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

    /// <summary>How far a screen slides; it fades too, so it needn't cross the whole phone.</summary>
    private const double Slide = 64;

    private PhonePage? showing;
    private Control? shown;
    // Let go of by the shell a moment before the next one is shown: it still has to slide off.
    private bool shownIsGone;
    private int shownDepth;
    private Control? leaving;
    private bool leavingForGood;
    // Counts up with each move, so the frames of one that was cut short do nothing.
    private int move;

    private static void Move(Control view, double fromX, double toX, float from, float to, TimeSpan takes)
    {
        if (ElementComposition.GetElementVisual(view) is not { } visual)
            return;
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, from);
        fade.InsertKeyFrame(1, to, Motion.Settle);
        fade.Duration = takes;
        visual.StartAnimation("Opacity", fade);
        if (fromX == toX)
            return;
        var slide = visual.Compositor.CreateVector3DKeyFrameAnimation();
        slide.InsertKeyFrame(0, new Vector3D(fromX, 0, 0));
        slide.InsertKeyFrame(1, new Vector3D(toX, 0, 0), Motion.Settle);
        slide.Duration = takes;
        visual.StartAnimation("Translation", slide);
    }

    private void Finish()
    {
        move++;
        if (leaving is not { } gone)
            return;
        leaving = null;
        if (shown is not null)
            SetIsMoving(shown, false);
        SetIsMoving(gone, false);
        gone.IsHitTestVisible = true;
        gone.IsVisible = false;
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

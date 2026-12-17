using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Showcase;
using Webignite.Data;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Showcase;

/// <summary>How the tour waits: the real clock in the app, a fast one in tests and the screenshot tool.</summary>
public class TourClock
{
    public static readonly TourClock Real = new();

    /// <summary>Every wait over almost at once, counted as if it had taken its time.</summary>
    public static readonly TourClock Fast = new FastClock();

    public virtual Task Delay(TimeSpan time) => Task.Delay(time);

    private sealed class FastClock : TourClock
    {
        public override Task Delay(TimeSpan time) => Task.Delay(1);
    }
}

/// <summary>
/// The showcase tour, played on the demo for a screen recording: each step of <see cref="TourScript"/> opens its
/// page through the app's own navigation, does its action, outlines what it talks about and shows its caption for
/// as long as it takes to read. Space pauses, the arrows go on and back, Esc stops, H hides the keys. It only
/// runs on demo data, and only shows: nothing is sent, paid, booked or written anywhere real. Made when the tour
/// starts and let go when it ends; the app never touches it at start-up.
/// </summary>
public sealed partial class ShowcaseTour : ObservableObject
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    /// <summary>How long a page built on demand is given to show what a step outlines.</summary>
    private static readonly TimeSpan LoadWait = TimeSpan.FromSeconds(3);

    private readonly MainViewModel main;
    private readonly AppServices services;
    private readonly TourClock clock;
    private readonly Func<Visual?> screen;
    private readonly List<(string Key, Action Undo)> putBack = [];
    private Control? target;
    private int? jump;
    private bool stopped;

    /// <param name="waits">
    /// The demo walkthrough: each step stays until Next is clicked (or Play lets it run on by itself), for
    /// someone showing the app while they talk.
    /// </param>
    public ShowcaseTour(MainViewModel main, AppServices services, TourClock clock, Func<Visual?> screen, IReadOnlyList<TourStep>? steps = null, bool waits = false)
    {
        Waits = waits;
        this.main = main;
        this.services = services;
        this.clock = clock;
        this.screen = screen;
        Steps = steps ?? TourScript.Steps;
        ShowKeys = services.Settings.TourShowsKeys;
    }

    public IReadOnlyList<TourStep> Steps { get; }

    /// <summary>Each step waits for Next (the demo walkthrough), unless <see cref="IsPlaying"/>.</summary>
    public bool Waits { get; }

    /// <summary>The walkthrough runs on by itself, a step at a time, until Play is clicked again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayText))]
    public partial bool IsPlaying { get; private set; }

    public string PlayText => IsPlaying ? "Pause" : "Play";

    /// <summary>The keys, faintly in a corner while <see cref="ShowKeys"/>.</summary>
    public string KeysText => Waits
        ? "Right or Page Down next   Left back   Space play   Esc stop   H hide this"
        : "Space pause   Right next   Left back   Esc stop   H hide this";

    /// <summary>Why the tour won't play here, or null: only ever on demo data.</summary>
    public static string? Refusal(AppServices services) => services.IsDemo
        ? null
        : "The showcase tour plays only on demo data, so nothing real is shown. Switch to it in Settings, Demo data, then play the tour.";

    /// <summary>The targets that weren't on screen when their step came, for the log and the tests.</summary>
    public List<string> Missed { get; } = [];

    /// <summary>The steps shown so far, in order, as each one's caption was put up.</summary>
    public List<int> Shown { get; } = [];

    [ObservableProperty] public partial int Index { get; private set; }
    [ObservableProperty] public partial bool IsRunning { get; private set; }
    [ObservableProperty] public partial bool IsCard { get; private set; }
    [ObservableProperty] public partial bool IsStep { get; private set; }
    [ObservableProperty] public partial string Heading { get; private set; } = "";
    [ObservableProperty] public partial string Caption { get; private set; } = "";
    [ObservableProperty] public partial string Progress { get; private set; } = "";
    [ObservableProperty] public partial double Fraction { get; private set; }
    [ObservableProperty] public partial Rect? Hole { get; private set; }
    [ObservableProperty] public partial bool CaptionAtTop { get; private set; }
    [ObservableProperty] public partial bool IsPaused { get; private set; }
    [ObservableProperty] public partial bool ShowKeys { get; private set; }
    [ObservableProperty] public partial bool IsCounting { get; private set; }
    [ObservableProperty] public partial string Countdown { get; private set; } = "";

    public bool CaptionAtBottom => !CaptionAtTop;
    public bool HasCardLine => IsCard && Caption.Length > 0;

    partial void OnCaptionAtTopChanged(bool value) => OnPropertyChanged(nameof(CaptionAtBottom));
    partial void OnCaptionChanged(string value) => OnPropertyChanged(nameof(HasCardLine));
    partial void OnIsCardChanged(bool value) => OnPropertyChanged(nameof(HasCardLine));

    /// <summary>Told once the tour has ended, stopped or finished.</summary>
    public event Action? Ended;

    /// <summary>Plays the tour from the first step, after a 3, 2, 1 when asked (to start recording first).</summary>
    public async Task RunAsync(bool countdown = false)
    {
        if (Refusal(services) is not null)
            return;
        IsRunning = true;
        try
        {
            if (countdown)
            {
                IsCounting = true;
                for (var n = TourTiming.Countdown; n > 0 && !stopped; n--)
                {
                    Countdown = n.ToString(System.Globalization.CultureInfo.CurrentCulture);
                    for (var waited = TimeSpan.Zero; waited < TimeSpan.FromSeconds(1) && !stopped; waited += Tick)
                        await clock.Delay(Tick);
                }
                IsCounting = false;
            }
            Index = 0;
            while (!stopped && Index < Steps.Count)
            {
                jump = null;
                await ShowAsync(Steps[Index]);
                var left = TourTiming.Hold(Steps[Index]);
                while ((left > TimeSpan.Zero || (Waits && !IsPlaying)) && jump is null && !stopped)
                {
                    await clock.Delay(Tick);
                    if (!IsPaused && (!Waits || IsPlaying))
                        left -= Tick;
                    PlaceHole();
                }
                Index = Math.Clamp(jump ?? Index + 1, 0, Steps.Count);
            }
        }
        finally
        {
            Finish();
        }
    }

    public void TogglePause() => IsPaused = !IsPaused;

    /// <summary>The walkthrough's Play: runs on by itself; again, it waits for Next once more.</summary>
    public void TogglePlay() => IsPlaying = !IsPlaying;

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void NextStep() => Next();

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void BackStep() => Back();

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void Play() => TogglePlay();

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void StopTour() => Stop();

    public void Next() => GoTo(Index + 1);

    public void Back() => GoTo(Math.Max(0, Index - 1));

    /// <summary>Goes straight to a step; past the last one ends the tour.</summary>
    public void GoTo(int index) => jump = index;

    public void Stop() => stopped = true;

    public void ToggleKeys() => ShowKeys = !ShowKeys;

    /// <summary>The keys the tour answers to while it plays; the page under it gets none of them.</summary>
    public bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Space when Waits: TogglePlay(); return true;
            case Key.Space: TogglePause(); return true;
            // A presenter's clicker sends Page Down and Page Up.
            case Key.Right or Key.PageDown or Key.Enter: Next(); return true;
            case Key.Left or Key.PageUp: Back(); return true;
            case Key.Escape: Stop(); return true;
            case Key.H: ToggleKeys(); return true;
            default: return false;
        }
    }

    private async Task ShowAsync(TourStep step)
    {
        target = null;
        Hole = null;
        Progress = TourScript.Progress(Steps, Index);
        Fraction = Steps.Count <= 1 ? 1 : 100.0 * Index / (Steps.Count - 1);
        if (step.IsCard)
        {
            IsStep = false;
            Heading = step.Heading!;
            Caption = step.Caption;
            IsCard = true;
            Shown.Add(Index);
            return;
        }
        // The caption goes while the page changes, so the old words never sit over the new page.
        IsStep = false;
        Caption = "";
        if (step.Page is { } name && Enum.TryParse<Page>(name, out var page))
            main.GoTo(page);
        await Settle();
        IsCard = false;
        // What earlier steps opened is put back once the tour moves on to something else, so pages stay tidy.
        PutBack(keep: step.Do);
        if (step.Do is { } key && !putBack.Any(p => p.Key == key))
        {
            try
            {
                if (TourActions.All.TryGetValue(key, out var act) && await act(new TourContext(main, services, WaitFor)) is { } undo)
                    putBack.Add((key, undo));
            }
            catch (Exception e)
            {
                AppLog.Write($"The showcase tour couldn't do {key}", e);
            }
            await Settle();
        }
        if (step.Target is { } wanted)
            await FindTarget(wanted, step.Page ?? "");
        Caption = step.Caption;
        IsStep = true;
        Shown.Add(Index);
    }

    private async Task FindTarget(string wanted, string page)
    {
        // Looked for in the whole window; the outline is placed over the overlay, which covers it.
        var root = screen() is { } over ? TopLevel.GetTopLevel(over) : null;
        Control? found = null;
        for (var waited = TimeSpan.Zero; root is not null && waited <= LoadWait && !stopped && jump is null; waited += Tick)
        {
            found = TourTargets.Find(root, wanted);
            if (found is not null)
                break;
            await clock.Delay(Tick);
        }
        if (found is null)
        {
            // The caption still shows, without the outline.
            Missed.Add(wanted);
            AppLog.Write($"The showcase tour couldn't find {wanted} on {page}");
            return;
        }
        found.BringIntoView();
        await Settle();
        target = found;
        PlaceHole();
    }

    // Where the outlined part is now: it may have moved as the window grew or the page scrolled.
    private void PlaceHole()
    {
        if (target is null || screen() is not { } root)
            return;
        if (!target.IsEffectivelyVisible || target.TranslatePoint(default, root) is not { } at)
        {
            Hole = null;
            return;
        }
        var hole = new Rect(at, target.Bounds.Size).Intersect(new Rect(root.Bounds.Size));
        if (hole != Hole)
            Hole = hole.Width > 0 && hole.Height > 0 ? hole : null;
        // The caption goes on whichever side leaves more of the outlined part clear.
        CaptionAtTop = Hole is { } h && h.Top > root.Bounds.Height - h.Bottom;
    }

    private async Task<bool> WaitFor(Func<bool> done)
    {
        for (var waited = TimeSpan.Zero; waited <= LoadWait; waited += Tick)
        {
            if (done())
                return true;
            await clock.Delay(Tick);
        }
        return done();
    }

    // Lets the page build and lay itself out before anything on it is looked for.
    private async Task Settle()
    {
        for (var i = 0; i < 4; i++)
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
            await clock.Delay(TimeSpan.FromMilliseconds(60));
        }
    }

    private void PutBack(string? keep)
    {
        for (var i = putBack.Count - 1; i >= 0; i--)
        {
            if (putBack[i].Key == keep)
                continue;
            try
            {
                putBack[i].Undo();
            }
            catch (Exception e)
            {
                AppLog.Write("The showcase tour couldn't put a page back", e);
            }
            putBack.RemoveAt(i);
        }
    }

    private void Finish()
    {
        PutBack(keep: null);
        target = null;
        Hole = null;
        IsCard = IsStep = IsCounting = false;
        IsRunning = false;
        if (Missed.Count > 0)
            AppLog.Write("The showcase tour ran without an outline on: " + string.Join(", ", Missed));
        main.GoTo(Page.Overview);
        Ended?.Invoke();
    }
}

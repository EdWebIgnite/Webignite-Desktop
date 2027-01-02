using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Tools;

namespace Webignite.Desktop;

/// <summary>
/// The alarms, the countdown and the stopwatch. They live here rather than on the Clock tool, so they go on while it is
/// closed. Alarms and the countdown are kept in the settings and go on after Ignis was closed; one whose time came
/// meanwhile is said to have been missed. Nothing ticks unless an alarm or a countdown is set.
/// </summary>
public sealed partial class AlarmClock : ObservableObject, IDisposable
{
    private readonly AppServices services;
    private readonly DispatcherTimer watch = new();
    private readonly DispatcherTimer ring = new() { Interval = TimeSpan.FromSeconds(3) };
    private int ringsLeft;
    private bool gone;

    public AlarmClock(AppServices services)
    {
        this.services = services;
        watch.Tick += (_, _) => Look();
        ring.Tick += (_, _) =>
        {
            if (--ringsLeft <= 0)
                ring.Stop();
            else
                Sound();
        };
    }

    /// <summary>The time, for tests to move.</summary>
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;

    /// <summary>The sound an alarm makes, over and over for a minute or until it is stopped.</summary>
    internal Action Sound { get; set; } = IdleClock.Chime;

    /// <summary>An alarm, the countdown, the stopwatch or a place changed.</summary>
    public event Action? Changed;

    public ClockSettings Settings => services.Settings.Clock;

    /// <summary>What is going off now, "07:30, Stand-up", until it is stopped; null when quiet.</summary>
    [ObservableProperty] public partial string? Ringing { get; private set; }

    /// <summary>
    /// Called once as the app starts: says what was missed and waits for what is next. It waits for the window, which
    /// shows the notes.
    /// </summary>
    public void Start() => Dispatcher.UIThread.Post(Look, DispatcherPriority.Background);

    public void Change(Func<ClockSettings, ClockSettings> change)
    {
        services.Settings.Clock = change(Settings);
        Look();
        Changed?.Invoke();
    }

    /// <summary>Sounds what is due, and sets the timer for the next. Half a minute at most, so a PC that slept catches up soon after it wakes.</summary>
    internal void Look()
    {
        if (gone)
            return;
        var now = Now();
        ClockSettings settings;
        try
        {
            settings = Settings;
        }
        catch (ObjectDisposedException)
        {
            // The app is closing and its data is already shut, so there is nothing left to wait for.
            Dispose();
            return;
        }
        var (after, rings) = Alarms.Due(settings.Alarms, now.LocalDateTime);
        var ended = settings.CountdownEnds is { } ends && ends <= now ? settings.CountdownEnds : null;
        if (rings.Count > 0 || ended is not null)
        {
            // Kept before it is said, so nothing goes off twice.
            settings = settings with { Alarms = after, CountdownEnds = ended is null ? settings.CountdownEnds : null };
            services.Settings.Clock = settings;
            foreach (var one in rings)
                Say(Named(one.Alarm), one.Missed, one.Missed ? $"It was set for {one.At:ddd d MMM, HH:mm}." : "Click to stop it.");
            if (ended is { } was)
            {
                var late = now - was > Alarms.LateAfter;
                Say("Countdown done", late, late ? "It ended while Ignis was closed or the PC asleep." : "Click to stop it.");
            }
            Changed?.Invoke();
        }
        watch.Stop();
        DateTime? next = settings.Alarms.Select(Alarms.Next).Min();
        if (settings.CountdownEnds is { } end && (next is null || end.LocalDateTime < next))
            next = end.LocalDateTime;
        if (next is not { } at)
            return;
        watch.Interval = TimeSpan.FromMilliseconds(Math.Clamp((at - now.LocalDateTime).TotalMilliseconds, 50, 30_000));
        watch.Start();
    }

    private static string Named(Alarm alarm) => alarm.Time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) + (alarm.Label.Length > 0 ? ", " + alarm.Label : "");

    private void Say(string what, bool missed, string text)
    {
        services.Notify(missed ? "Missed: " + what : what, text, () =>
        {
            StopRinging();
            services.Go.Tool(ViewModels.ToolKind.Clock);
        });
        if (missed)
            return;
        Ringing = what;
        ringsLeft = 20;
        Sound();
        ring.Stop();
        ring.Start();
    }

    public void StopRinging()
    {
        ring.Stop();
        Ringing = null;
    }

    // Countdown

    public void StartCountdown(TimeSpan length)
    {
        StopRinging();
        Change(c => c with { CountdownEnds = Now() + length, CountdownLeft = 0 });
    }

    public void PauseCountdown() => Change(c => c.CountdownEnds is { } ends
        ? c with { CountdownEnds = null, CountdownLeft = Math.Max(1, (int)Math.Ceiling((ends - Now()).TotalSeconds)) } : c);

    public void ClearCountdown() => Change(c => c with { CountdownEnds = null, CountdownLeft = 0 });

    public TimeSpan CountdownLeft => Settings is { CountdownEnds: { } ends } ? ends - Now() : TimeSpan.FromSeconds(Settings.CountdownLeft);

    // Stopwatch: only while Ignis is open.

    private DateTimeOffset? started;
    private TimeSpan before;
    private readonly List<TimeSpan> laps = [];

    public bool StopwatchRuns => started is not null;
    public TimeSpan StopwatchTime => before + (started is { } from ? Now() - from : TimeSpan.Zero);

    /// <summary>The stopwatch's time at each lap, first lap first.</summary>
    public IReadOnlyList<TimeSpan> Laps => laps;

    public void StartOrStopStopwatch()
    {
        before = StopwatchTime;
        started = started is null ? Now() : null;
        Changed?.Invoke();
    }

    public void Lap()
    {
        laps.Add(StopwatchTime);
        Changed?.Invoke();
    }

    public void ResetStopwatch()
    {
        started = null;
        before = TimeSpan.Zero;
        laps.Clear();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        gone = true;
        watch.Stop();
        ring.Stop();
    }
}

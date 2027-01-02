using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Tools;

namespace Webignite.Desktop.ViewModels;

public enum ClockPart { Alarms, Countdown, Stopwatch, Places }

public sealed record ZoneChoice(string Zone)
{
    public string Label => TimeZones.Label(Zone);
}

/// <summary>
/// The clock: alarms, a countdown, a stopwatch and the time in other countries. What runs is kept by
/// <see cref="AlarmClock"/>; this only shows it, and ticks only while it is on screen.
/// </summary>
public sealed partial class ClockToolViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices services;
    private readonly AlarmClock clock;
    private readonly DispatcherTimer tick = new();
    private int shown;

    public ClockToolViewModel(AppServices services)
    {
        this.services = services;
        clock = services.AlarmClock;
        clock.Changed += Show;
        clock.PropertyChanged += ClockSaid;
        tick.Tick += (_, _) => Tick();
        NewDays = [.. Alarms.Week.Select(d => new DayChoice(d))];
        Show();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAlarms), nameof(IsCountdown), nameof(IsStopwatch), nameof(IsPlaces))]
    public partial ClockPart Part { get; set; }

    public bool IsAlarms => Part == ClockPart.Alarms;
    public bool IsCountdown => Part == ClockPart.Countdown;
    public bool IsStopwatch => Part == ClockPart.Stopwatch;
    public bool IsPlaces => Part == ClockPart.Places;

    [RelayCommand]
    private void ShowPart(ClockPart part)
    {
        Part = part;
        Message = "";
        Tick();
        SetPace();
    }

    [ObservableProperty] public partial string Message { get; private set; } = "";

    public string? Ringing => clock.Ringing;
    public bool IsRinging => Ringing is not null;

    [RelayCommand]
    private void StopRinging() => clock.StopRinging();

    private void ClockSaid(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(Ringing));
        OnPropertyChanged(nameof(IsRinging));
    }

    /// <summary>The screen is shown (true) or gone: it ticks only while at least one is.</summary>
    public void Showing(bool now)
    {
        shown = Math.Max(0, shown + (now ? 1 : -1));
        Tick();
        SetPace();
    }

    private void SetPace()
    {
        tick.Stop();
        var runs = IsStopwatch ? clock.StopwatchRuns : IsCountdown ? clock.Settings.CountdownEnds is not null : IsPlaces;
        if (shown == 0 || !runs)
            return;
        tick.Interval = TimeSpan.FromMilliseconds(IsStopwatch ? 100 : IsCountdown ? 250 : 1000);
        tick.Start();
    }

    private void Tick()
    {
        CountdownText = Alarms.Clock(TimeSpan.FromSeconds(Math.Ceiling(clock.CountdownLeft.TotalSeconds)));
        StopwatchText = Alarms.Clock(clock.StopwatchTime, tenths: true);
        foreach (var place in Places)
            place.Show(DateTime.Now);
    }

    private void Show()
    {
        var settings = clock.Settings;
        AlarmRows.Clear();
        foreach (var alarm in settings.Alarms.OrderBy(a => a.Time))
            AlarmRows.Add(new AlarmRow(alarm, this));
        if (!Places.Select(p => p.Zone).SequenceEqual(settings.Places))
        {
            Places.Clear();
            foreach (var zone in settings.Places.Where(z => TimeZones.Find(z) is not null))
                Places.Add(new PlaceRow(zone, this));
        }
        Laps.Clear();
        for (var i = clock.Laps.Count - 1; i >= 0; i--)
            Laps.Add(new LapRow($"Lap {i + 1}", Alarms.Clock(clock.Laps[i] - (i == 0 ? TimeSpan.Zero : clock.Laps[i - 1]), tenths: true), Alarms.Clock(clock.Laps[i], tenths: true)));
        OnPropertyChanged(nameof(NoAlarms));
        OnPropertyChanged(nameof(CountdownRuns));
        OnPropertyChanged(nameof(CountdownPaused));
        OnPropertyChanged(nameof(CountdownSet));
        OnPropertyChanged(nameof(CountdownButton));
        OnPropertyChanged(nameof(StopwatchRuns));
        OnPropertyChanged(nameof(StopwatchButton));
        OnPropertyChanged(nameof(StopwatchStarted));
        Tick();
        SetPace();
    }

    // Alarms

    public ObservableCollection<AlarmRow> AlarmRows { get; } = [];
    public bool NoAlarms => AlarmRows.Count == 0;
    public IReadOnlyList<DayChoice> NewDays { get; }

    [ObservableProperty] public partial string NewTime { get; set; } = "";
    [ObservableProperty] public partial string NewLabel { get; set; } = "";

    [RelayCommand]
    private void AddAlarm()
    {
        if (Alarms.Read(NewTime) is not { } time)
        {
            Message = "Type a time, such as 07:30.";
            return;
        }
        var alarm = new Alarm
        {
            Id = Guid.NewGuid().ToString("N")[..12], Time = time, Label = NewLabel.Trim(), Days = [.. NewDays.Where(d => d.On).Select(d => d.Day)],
            Since = clock.Now().LocalDateTime,
        };
        clock.Change(c => c with { Alarms = [.. c.Alarms, alarm] });
        Message = Alarms.Next(alarm) is { } next ? $"Set for {Core.Wording.Day(DateOnly.FromDateTime(next), DateOnly.FromDateTime(alarm.Since))} at {next:HH:mm}." : "";
        NewTime = NewLabel = "";
        foreach (var day in NewDays)
            day.On = false;
    }

    internal void Switch(Alarm alarm, bool on) =>
        clock.Change(c => c with { Alarms = [.. c.Alarms.Select(a => a.Id == alarm.Id ? a with { On = on, Since = clock.Now().LocalDateTime } : a)] });

    internal void Remove(Alarm alarm)
    {
        clock.Change(c => c with { Alarms = [.. c.Alarms.Where(a => a.Id != alarm.Id)] });
        // Put back as if set now, so a time that passed meanwhile doesn't go off at once.
        services.OfferUndo("Removed an alarm", () =>
            clock.Change(c => c.Alarms.Any(a => a.Id == alarm.Id) ? c : c with { Alarms = [.. c.Alarms, alarm with { Since = clock.Now().LocalDateTime }] }));
    }

    // Countdown

    [ObservableProperty] public partial string CountdownLength { get; set; } = "";
    [ObservableProperty] public partial string CountdownText { get; private set; } = "00:00";

    public bool CountdownRuns => clock.Settings.CountdownEnds is not null;
    public bool CountdownPaused => !CountdownRuns && clock.Settings.CountdownLeft > 0;
    public bool CountdownSet => CountdownRuns || CountdownPaused;
    public string CountdownButton => CountdownRuns ? "Pause" : CountdownPaused ? "Carry on" : "Start";

    [RelayCommand]
    private void StartMinutes(string minutes) => Begin(minutes);

    [RelayCommand]
    private void RunCountdown()
    {
        if (CountdownRuns)
            clock.PauseCountdown();
        else if (CountdownPaused)
            clock.StartCountdown(clock.CountdownLeft);
        else
            Begin(CountdownLength);
    }

    private void Begin(string typed)
    {
        if (Alarms.ReadLength(typed) is not { } length)
        {
            Message = "Type the minutes, such as 25, or 1:30 for a minute and a half.";
            return;
        }
        Message = "";
        clock.StartCountdown(length);
    }

    [RelayCommand]
    private void ClearCountdown() => clock.ClearCountdown();

    // Stopwatch

    [ObservableProperty] public partial string StopwatchText { get; private set; } = "00:00.0";
    public ObservableCollection<LapRow> Laps { get; } = [];
    public bool StopwatchRuns => clock.StopwatchRuns;
    public bool StopwatchStarted => clock.StopwatchRuns || clock.StopwatchTime > TimeSpan.Zero;
    public string StopwatchButton => StopwatchRuns ? "Stop" : StopwatchStarted ? "Carry on" : "Start";

    [RelayCommand]
    private void RunStopwatch() => clock.StartOrStopStopwatch();

    [RelayCommand]
    private void Lap() => clock.Lap();

    [RelayCommand]
    private void ResetStopwatch() => clock.ResetStopwatch();

    // The time in other countries

    public ObservableCollection<PlaceRow> Places { get; } = [];

    public IReadOnlyList<ZoneChoice> Zones { get; } = [.. TimeZones.Common.Where(z => TimeZones.Find(z) is not null).Select(z => new ZoneChoice(z)).OrderBy(z => z.Label, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Picking a place adds it, and the box is empty again for the next.</summary>
    [ObservableProperty] public partial ZoneChoice? NewPlace { get; set; }

    partial void OnNewPlaceChanged(ZoneChoice? value)
    {
        if (value is null)
            return;
        clock.Change(c => c.Places.Contains(value.Zone) ? c : c with { Places = [.. c.Places, value.Zone] });
        Dispatcher.UIThread.Post(() => NewPlace = null);
    }

    internal void Remove(PlaceRow place)
    {
        var at = clock.Settings.Places.ToList().IndexOf(place.Zone);
        clock.Change(c => c with { Places = [.. c.Places.Where(p => p != place.Zone)] });
        services.OfferUndo($"Removed {place.Name}", () => clock.Change(c =>
        {
            if (c.Places.Contains(place.Zone))
                return c;
            var places = c.Places.ToList();
            places.Insert(Math.Clamp(at, 0, places.Count), place.Zone);
            return c with { Places = places };
        }));
    }

    public void Dispose()
    {
        tick.Stop();
        clock.Changed -= Show;
        clock.PropertyChanged -= ClockSaid;
    }
}

/// <summary>A weekday a new alarm can repeat on.</summary>
public sealed partial class DayChoice(DayOfWeek day) : ObservableObject
{
    public DayOfWeek Day => day;
    public string Name => day.ToString()[..3];

    [ObservableProperty] public partial bool On { get; set; }

    [RelayCommand]
    private void Flip() => On = !On;
}

public sealed partial class AlarmRow(Alarm alarm, ClockToolViewModel owner) : ObservableObject
{
    public string Time => alarm.Time.ToString("HH:mm", CultureInfo.InvariantCulture);
    public string About => alarm.Label.Length > 0 ? $"{alarm.Label} · {Alarms.DaysText(alarm.Days)}" : Alarms.DaysText(alarm.Days);

    public bool On
    {
        get => alarm.On;
        set
        {
            if (value != alarm.On)
                owner.Switch(alarm, value);
        }
    }

    [RelayCommand]
    private void Remove() => owner.Remove(alarm);
}

public sealed record LapRow(string Name, string Time, string Total);

/// <summary>A place: its time now, and how far it is from here.</summary>
public sealed partial class PlaceRow(string zone, ClockToolViewModel owner) : ObservableObject
{
    public string Zone => zone;
    public string Name => TimeZones.Label(zone);

    [ObservableProperty] public partial string Time { get; private set; } = "";
    [ObservableProperty] public partial string Away { get; private set; } = "";

    public void Show(DateTime here)
    {
        if (TimeZones.Find(zone) is not { } there)
            return;
        var now = TimeZones.Shift(here, TimeZoneInfo.Local, there);
        Time = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        Away = TimeZones.Apart(here, now);
    }

    [RelayCommand]
    private void Remove() => owner.Remove(this);
}

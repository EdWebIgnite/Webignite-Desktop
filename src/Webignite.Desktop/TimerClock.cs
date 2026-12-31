using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Time;

namespace Webignite.Desktop;

/// <summary>
/// The time-tracking timer that is running, if any, and its clock. It is kept in the database, so it survives
/// closing the app, and lives here rather than on the Time page so the sidebar can show it without that page
/// being open. The clock only ticks while a timer runs.
/// </summary>
public sealed partial class TimerClock : ObservableObject
{
    private readonly AppServices services;
    private readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) };

    public TimerClock(AppServices services)
    {
        this.services = services;
        tick.Tick += (_, _) => UpdateClock();
        Running = services.Store.RunningTimer;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(RunningFor))]
    public partial RunningTimer? Running { get; private set; }

    [ObservableProperty] public partial string Clock { get; private set; } = "0:00:00";

    public bool IsRunning => Running is not null;

    /// <summary>"Karoo Coffee Roasters: New website" for the running timer, or its note.</summary>
    public string RunningFor => Running is not { } running ? ""
        : running.Note is { Length: > 0 } note ? note
        : TimeRules.Describe(new TimeEntry { Id = "", Date = DateOnly.FromDateTime(DateTime.Today), Minutes = 0, ClientId = running.ClientId, ProjectId = running.ProjectId },
            services.Clients.ForTime());

    public void Start(RunningTimer timer)
    {
        services.Store.SetRunningTimer(timer);
        Running = timer;
    }

    /// <summary>Who the running timer is for, picked or changed while it runs. It is kept at once, so it counts wherever Stop is clicked.</summary>
    public void ChangeWho(string? clientId, string? projectId)
    {
        if (Running is not { } running || running.ClientId == clientId && running.ProjectId == projectId)
            return;
        Start(running with { ClientId = clientId, ProjectId = clientId is null ? null : projectId });
    }

    public void Stop()
    {
        services.Store.SetRunningTimer(null);
        Running = null;
    }

    /// <summary>
    /// Stops the timer and keeps the time as an entry, with the note given when it started or, failing that, this
    /// one. Null when nothing ran or it ran under half a minute, so nothing was kept.
    /// </summary>
    /// <param name="noteIsLatest">The note was changed after the timer started, so it goes before the one it started with.</param>
    public TimeEntry? StopAndKeep(string note, bool noteIsLatest = false)
    {
        if (Running is not { } running)
            return null;
        var ran = DateTimeOffset.Now - running.Started;
        var entry = TimeRules.Stop(running with { Note = noteIsLatest && note.Length > 0 || running.Note.Length == 0 ? note : running.Note }, DateTimeOffset.Now);
        Stop();
        if (entry is not null)
        {
            services.Store.SaveTime(entry);
            if (TimeRules.LeftRunning(ran, entry.Minutes) is { } said)
                services.ShowNote?.Invoke("Was the timer left running?", said, () => services.Go.To(Page.Time));
        }
        return entry;
    }

    partial void OnRunningChanged(RunningTimer? value)
    {
        if (value is null)
            tick.Stop();
        else
            tick.Start();
        UpdateClock();
    }

    private void UpdateClock() =>
        Clock = Running is { } running ? TimeRules.Clock(DateTimeOffset.Now - running.Started) : "0:00:00";
}

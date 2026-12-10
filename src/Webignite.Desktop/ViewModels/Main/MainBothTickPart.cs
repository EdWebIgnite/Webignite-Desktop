using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Both-tick to-dos (<see cref="BothTick"/>): each minute, whatever waits on this person is said again once its interval
/// has passed, on weekdays within their working hours (Settings, Diaries and hours): a note in the corner, a Windows
/// notification when Ignis is behind other windows, and Windows' notification sound. Clicking it opens the to-do in
/// My tasks. When each was last said is kept while Ignis is open.
/// </summary>
public partial class MainViewModel
{
    private readonly Dictionary<string, DateTimeOffset> bothTickSaid = new(StringComparer.Ordinal);

    /// <summary>Says the both-tick to-dos due a reminder now. Returns them, for trying it without a clock.</summary>
    public IReadOnlyList<ProjectTask> NagBothTicks(DateTimeOffset now)
    {
        var me = services.Me().Id;
        var due = BothTick.Due(services.Projects.AllTasks(Everyday.Id), me, now,
            BothTick.InWorkingHours(services.Settings.Diaries, now), bothTickSaid);
        if (due.Count == 0)
            return due;
        var team = services.Team();
        foreach (var task in due)
        {
            bothTickSaid[task.Id] = now;
            var (title, text) = BothTick.Reminder(task, team.NameOf);
            var id = task.Id;
            services.Notify(title, text, () => services.Go.ProjectTask(id));
        }
        IdleClock.Chime();
        if (WindowIsActive?.Invoke() != true)
            FlashTaskbar?.Invoke();
        return due;
    }
}

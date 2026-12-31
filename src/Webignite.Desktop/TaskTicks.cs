using System.Globalization;
using Webignite.Core.Projects;

namespace Webignite.Desktop;

/// <summary>
/// Ticking a project task wherever it shows: its project, My day, the tasks drawer, the diary, Overview or a reminder.
/// A repeating one stays the one task, done for now, so what that did is said the same way everywhere, with Undo. For
/// any other task the change itself offers it (<see cref="Services.ProjectService.ChangeTask"/>).
/// </summary>
public static class TaskTicks
{
    /// <summary>Ticks a task or opens it again. <paramref name="undone"/> runs after an Undo of a repeating one.</summary>
    public static (ProjectTask? Saved, IReadOnlyList<string> Problems) Tick(AppServices services, string id, bool done, Action? undone = null)
    {
        var before = done && services.Projects.GetTask(id) is { } task ? Before(services, task) : [];
        var (saved, problems) = services.Projects.ChangeTask(id, t => t with { Done = done });
        if (before.Count > 0 && saved?.BackOn is not null)
            Say(services, before, saved, back =>
            {
                back();
                undone?.Invoke();
            });
        return (saved, problems);
    }

    /// <summary>A repeating task and its subtasks as they stand before a tick, to put back if the tick is undone; empty for any other task.</summary>
    public static IReadOnlyList<ProjectTask> Before(AppServices services, ProjectTask task) =>
        task.Repeat == TaskRepeat.None || task.Done || task.ParentId is not null
            ? []
            : [task, .. services.Projects.AllTasks(task.ProjectId).Where(t => t.ParentId == task.Id)];

    /// <summary>
    /// Says what ticking a repeating task did: it is done for this time and comes back onto the lists on a day
    /// shortly before it is next due, with a way back. Undo puts the task and its subtasks back as they were; the
    /// line in its history stays. <paramref name="undo"/> is given the putting back, to run as its page needs.
    /// </summary>
    public static void Say(AppServices services, IReadOnlyList<ProjectTask> before, ProjectTask saved, Action<Action> undo)
    {
        var culture = CultureInfo.CurrentCulture;
        var doneFor = before[0].Due is { } was ? $" for {was.ToString("d MMMM", culture)}" : "";
        var back = saved.BackOn is { } on ? $" Back on {on.ToString("d MMMM", culture)}." : "";
        services.OfferUndo($"Done{doneFor}.{back}", () => undo(() =>
        {
            foreach (var old in before)
                services.Projects.ChangeTask(old.Id, t => t with { Done = old.Done, Due = old.Due, Start = old.Start, RepeatFrom = old.RepeatFrom, BackOn = old.BackOn });
        }));
    }
}

using Webignite.Core.Projects;

namespace Webignite.Core.Tasks;

/// <summary>One task in the tasks drawer: a to-do in My tasks or a task in a project, with where it lives.</summary>
public sealed record DayTask(TaskItem? Todo, ProjectTask? Task, string Where)
{
    public string Id => Task?.Id ?? Todo!.Id;
    public string Title => Task?.Title ?? Todo!.Title;
    public DateOnly? Due => Task?.Due ?? Todo!.Due;
    public TimeOnly? DueTime => Task is not null ? Task.DueTime : Todo!.DueTime;
    public int? RemindBefore => Task is not null ? Task.RemindBefore : Todo!.RemindBefore;
    public string Notes => Task?.Notes ?? Todo!.Notes ?? "";
    public TaskPriority Priority => Task?.Priority ?? TaskPriority.Normal;
    public bool InProject => Task is not null;
}

/// <summary>
/// What the tasks drawer lists for a day: my to-dos and the project tasks given to me or to nobody, due that day, and
/// on today also everything late. Done tasks, and tasks in projects that are done or deleted, are left out.
/// </summary>
public static class TaskDays
{
    public static (IReadOnlyList<DayTask> Late, IReadOnlyList<DayTask> OnDay) For(DateOnly day, DateOnly today,
        IEnumerable<TaskItem> todos, IEnumerable<ProjectTask> tasks, IEnumerable<Project> projects, string meId)
    {
        var running = projects.Where(p => p.Deleted is null && p.Status != ProjectStatus.Done).ToDictionary(p => p.Id);
        var all = todos.Where(t => !t.Done && t.Due is not null).Select(t => new DayTask(t, null, TaskPlace.MyTasks.Name))
            .Concat(tasks.Where(t => t.Deleted is null && !t.Done && t.Due is not null && (t.AssignedTo is null || t.AssignedTo == meId)
                    && running.ContainsKey(t.ProjectId))
                .Select(t => new DayTask(null, t, running[t.ProjectId].Name)))
            .ToList();
        var late = day == today ? Ordered(all.Where(t => t.Due < today)) : [];
        return (late, Ordered(all.Where(t => t.Due == day)));
    }

    // Timed ones first by time, then high priority, then by name.
    private static List<DayTask> Ordered(IEnumerable<DayTask> tasks) =>
        [.. tasks.OrderBy(t => t.Due).ThenBy(t => t.DueTime ?? TimeOnly.MaxValue)
            .ThenBy(t => t.Priority switch { TaskPriority.High => 0, TaskPriority.Normal => 1, _ => 2 })
            .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The line under the day's heading: "3 tasks", "1 task, 2 late", or that nothing is due.</summary>
    public static string Summary(int onDay, int late, bool isToday)
    {
        if (onDay == 0 && late == 0)
            return isToday ? "Nothing due today." : "Nothing due on this day.";
        var due = onDay == 1 ? "1 task" : $"{onDay} tasks";
        return late == 0 ? due : $"{due}, {late} late";
    }
}

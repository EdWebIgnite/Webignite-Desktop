namespace Webignite.Core.Projects;

/// <summary>
/// Dependencies, as Asana's: a task can wait on others in its project ("blocked by"), and the ones it holds up
/// are "blocking". A task can't wait on itself, nor on one that is already waiting on it, however far round.
/// </summary>
public static class TaskDependencies
{
    /// <summary>
    /// The tasks it's waiting on that are still in the project. A circle (each PC made one wait on the other before
    /// hearing of it, or a task was put back) is read with one of its links left out, the same one on every PC, so
    /// no two tasks wait on each other for ever: see <see cref="Counted"/>.
    /// </summary>
    public static IReadOnlyList<ProjectTask> BlockedBy(ProjectTask task, IEnumerable<ProjectTask> tasks)
    {
        var byId = Live(tasks, task.ProjectId).ToDictionary(t => t.Id);
        var counted = Counted(task, byId);
        return [.. task.BlockedBy.Where(counted.Contains).Select(id => byId.GetValueOrDefault(id)).OfType<ProjectTask>()];
    }

    /// <summary>The tasks waiting on it.</summary>
    public static IReadOnlyList<ProjectTask> Blocking(ProjectTask task, IEnumerable<ProjectTask> tasks)
    {
        var byId = Live(tasks, task.ProjectId).ToDictionary(t => t.Id);
        return [.. byId.Values.Where(t => t.BlockedBy.Contains(task.Id) && Counted(t, byId).Contains(task.Id)).OrderBy(t => t.Order)];
    }

    // Which of a task's links count. All of them, unless one closes a circle; then the project's links are gone
    // through in a fixed order (tasks by id, each one's links as kept) and one that would close a circle is left out.
    // Taking a counted link off the circle brings the one left out back, so nothing is hidden for good.
    private static HashSet<string> Counted(ProjectTask task, Dictionary<string, ProjectTask> all)
    {
        if (!task.BlockedBy.Any(id => id != task.Id && Reaches(id, task.Id, all)))
            return task.BlockedBy.Where(id => id != task.Id).ToHashSet();
        var kept = all.Keys.ToDictionary(id => id, _ => new List<string>());
        foreach (var waiting in all.Values.OrderBy(t => t.Id, StringComparer.Ordinal))
        {
            foreach (var on in waiting.BlockedBy.Where(id => id != waiting.Id && all.ContainsKey(id)))
            {
                if (!Reaches(on, waiting.Id, kept))
                    kept[waiting.Id].Add(on);
            }
        }
        return kept.TryGetValue(task.Id, out var mine) ? [.. mine] : [];
    }

    /// <summary>Still waiting: one of the tasks it's waiting on isn't done yet.</summary>
    public static bool IsWaiting(ProjectTask task, IEnumerable<ProjectTask> tasks) => BlockedBy(task, tasks).Any(t => !t.Done);

    /// <summary>The open tasks it's still waiting on, by name, for its tip: "Wireframes, Copy".</summary>
    public static string WaitingOn(ProjectTask task, IEnumerable<ProjectTask> tasks) =>
        string.Join(", ", BlockedBy(task, tasks).Where(t => !t.Done).Select(t => t.Title));

    /// <summary>What's wrong with making a task wait on another, or empty when it can.</summary>
    public static string Problem(ProjectTask task, string blockerId, IEnumerable<ProjectTask> tasks)
    {
        var all = Live(tasks, task.ProjectId).ToDictionary(t => t.Id);
        if (blockerId == task.Id)
            return "A task can't wait on itself.";
        if (!all.ContainsKey(blockerId))
            return "That task isn't in this project.";
        if (task.BlockedBy.Contains(blockerId))
            return "It's already waiting on that task.";
        if (Reaches(blockerId, task.Id, all))
            return "That task is already waiting on this one, so this one can't wait on it.";
        return "";
    }

    /// <summary>The tasks in its project it could wait on, in their order: not itself, not one already picked, none that would go round in a circle.</summary>
    public static IReadOnlyList<ProjectTask> Choices(ProjectTask task, IEnumerable<ProjectTask> tasks)
    {
        var list = tasks.ToList();
        return [.. Live(list, task.ProjectId).Where(t => Problem(task, t.Id, list).Length == 0).OrderBy(t => t.ParentId is not null).ThenBy(t => t.Order)];
    }

    public static ProjectTask Add(ProjectTask task, string blockerId) => task.BlockedBy.Contains(blockerId) ? task : task with { BlockedBy = [.. task.BlockedBy, blockerId] };

    public static ProjectTask Remove(ProjectTask task, string blockerId) => task with { BlockedBy = [.. task.BlockedBy.Where(id => id != blockerId)] };

    /// <summary>
    /// The ids of what goes when a task moves to another project: the task, and its subtasks when it's a task
    /// (a subtask moved on its own goes alone).
    /// </summary>
    public static IReadOnlySet<string> Going(ProjectTask moving, IEnumerable<ProjectTask> tasks) =>
        new HashSet<string>(tasks.Where(t => t.Deleted is null && (t.Id == moving.Id || (moving.ParentId is null && t.ParentId == moving.Id))).Select(t => t.Id).Append(moving.Id));

    /// <summary>
    /// A task in a project some tasks are leaving, since waiting only works within a project: one that's going
    /// waits on nothing, and one staying stops waiting on those going. The same task when nothing changes.
    /// </summary>
    public static ProjectTask Unhooked(ProjectTask task, IReadOnlySet<string> going)
    {
        if (going.Contains(task.Id))
            return task.BlockedBy.Count == 0 ? task : task with { BlockedBy = [] };
        return task.BlockedBy.Any(going.Contains) ? task with { BlockedBy = [.. task.BlockedBy.Where(id => !going.Contains(id))] } : task;
    }

    private static IEnumerable<ProjectTask> Live(IEnumerable<ProjectTask> tasks, string projectId) =>
        tasks.Where(t => t.Deleted is null && t.ProjectId == projectId);

    // Whether "from" waits on "to", directly or through others.
    private static bool Reaches(string from, string to, Dictionary<string, ProjectTask> all) =>
        Reaches(from, to, id => all.TryGetValue(id, out var task) ? task.BlockedBy : null);

    private static bool Reaches(string from, string to, Dictionary<string, List<string>> links) =>
        Reaches(from, to, id => links.GetValueOrDefault(id));

    private static bool Reaches(string from, string to, Func<string, IEnumerable<string>?> waitsOn)
    {
        var seen = new HashSet<string>();
        var stack = new Stack<string>([from]);
        while (stack.TryPop(out var id))
        {
            if (id == to)
                return true;
            if (!seen.Add(id) || waitsOn(id) is not { } next)
                continue;
            foreach (var on in next)
                stack.Push(on);
        }
        return false;
    }
}

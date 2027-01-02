namespace Webignite.Core.Projects;

/// <summary>
/// Dependencies, as Asana's: a task can wait on others ("blocked by"), in its project or another, and the ones it holds
/// up are "blocking". A task can't wait on itself, nor on one that is already waiting on it, however far round. Every
/// method takes the tasks of all the live projects; given one project's only, links to the others are left out
/// (that is how the feature switched off reads, <see cref="Webignite.Core.Layout.Feature.ProjectLinks"/>).
/// </summary>
public static class TaskDependencies
{
    /// <summary>
    /// The tasks it's waiting on that are still there. A circle (each PC made one wait on the other before
    /// hearing of it, or a task was put back) is read with one of its links left out, the same one on every PC, so
    /// no two tasks wait on each other for ever: see <see cref="Counted"/>.
    /// </summary>
    public static IReadOnlyList<ProjectTask> BlockedBy(ProjectTask task, IEnumerable<ProjectTask> tasks)
    {
        if (task.BlockedBy.Count == 0)
            return [];
        var byId = Live(tasks);
        var counted = Counted(task, byId);
        return [.. task.BlockedBy.Where(counted.Contains).Select(id => byId.GetValueOrDefault(id)).OfType<ProjectTask>()];
    }

    /// <summary>The tasks waiting on it.</summary>
    public static IReadOnlyList<ProjectTask> Blocking(ProjectTask task, IEnumerable<ProjectTask> tasks)
    {
        var byId = Live(tasks);
        return [.. byId.Values.Where(t => t.BlockedBy.Contains(task.Id) && Counted(t, byId).Contains(task.Id))
            .OrderBy(t => t.ProjectId != task.ProjectId).ThenBy(t => t.Order)];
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

    /// <summary>The open tasks it's still waiting on, by name, for its tip: "Wireframes, Copy (Brochure)", with the project of one elsewhere.</summary>
    public static string WaitingOn(ProjectTask task, IEnumerable<ProjectTask> tasks, Func<string, string?>? projectName = null) =>
        string.Join(", ", BlockedBy(task, tasks).Where(t => !t.Done).Select(t => Named(t, task, projectName)));

    /// <summary>A task by name beside another: with its project in brackets when that isn't the other's.</summary>
    public static string Named(ProjectTask task, ProjectTask beside, Func<string, string?>? projectName = null) =>
        task.ProjectId != beside.ProjectId && projectName?.Invoke(task.ProjectId) is { Length: > 0 } project ? $"{task.Title} ({project})" : task.Title;

    /// <summary>
    /// What's wrong with making a task wait on another, or empty when it can. A task in a shared project can't wait on one
    /// in a project that isn't shared, as your partner wouldn't see what it waits for.
    /// </summary>
    public static string Problem(ProjectTask task, string blockerId, IEnumerable<ProjectTask> tasks, IEnumerable<Project> projects) =>
        Problem(task, blockerId, Live(tasks), projects.ToDictionary(p => p.Id));

    private static string Problem(ProjectTask task, string blockerId, Dictionary<string, ProjectTask> all, Dictionary<string, Project> projects)
    {
        if (blockerId == task.Id)
            return "A task can't wait on itself.";
        if (!all.TryGetValue(blockerId, out var blocker))
            return "That task isn't there any more.";
        if (task.BlockedBy.Contains(blockerId))
            return "It's already waiting on that task.";
        if (!CanSee(projects.GetValueOrDefault(task.ProjectId), projects.GetValueOrDefault(blocker.ProjectId)))
            return $"{projects[blocker.ProjectId].Name} is only on this PC, and this task is in a shared project, so your partner couldn't see what it waits for. Share {projects[blocker.ProjectId].Name} first.";
        if (Reaches(blockerId, task.Id, all))
            return "That task is already waiting on this one, so this one can't wait on it.";
        return "";
    }

    private static bool CanSee(Project? waiting, Project? on) => waiting is not { Shared: true } || on is not { Shared: false };

    /// <summary>
    /// The tasks it could wait on: those in its own project in their order, then those in the other projects given, by
    /// project. Not itself, not one already picked, none that would go round in a circle, and of the other projects only
    /// what is still open. <paramref name="words"/> narrows them by the task's and the project's name.
    /// </summary>
    public static IReadOnlyList<ProjectTask> Choices(ProjectTask task, IEnumerable<ProjectTask> tasks, IReadOnlyList<Project> projects, string words = "")
    {
        var all = Live(tasks);
        var byId = projects.ToDictionary(p => p.Id);
        var place = projects.Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var typed = words.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // What waits on it, however far round: none of those can be waited on. Gone through once, for all of them.
        var after = new HashSet<string> { task.Id };
        var waitedOn = all.Values.SelectMany(t => t.BlockedBy.Select(on => (On: on, t.Id))).ToLookup(x => x.On, x => x.Id);
        var next = new Stack<string>([task.Id]);
        while (next.TryPop(out var id))
            foreach (var waiting in waitedOn[id].Where(after.Add))
                next.Push(waiting);
        bool Fits(ProjectTask t) => !after.Contains(t.Id) && !task.BlockedBy.Contains(t.Id)
            && (t.ProjectId == task.ProjectId || (!t.Done && byId.TryGetValue(t.ProjectId, out var project) && CanSee(byId.GetValueOrDefault(task.ProjectId), project)))
            && typed.All(w => t.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                || (t.ProjectId != task.ProjectId && byId[t.ProjectId].Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
        return [.. all.Values.Where(Fits).OrderBy(t => t.ProjectId != task.ProjectId).ThenBy(t => place.GetValueOrDefault(t.ProjectId, int.MaxValue))
            .ThenBy(t => t.ParentId is not null).ThenBy(t => t.Order)];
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
    /// A task when some are moved to another project: it keeps what it waits on, except where that would leave a task in a
    /// shared project waiting on one only on this PC. <paramref name="shared"/> says whether a task is in a shared project
    /// now. The same task when nothing changes.
    /// </summary>
    public static ProjectTask Unhooked(ProjectTask task, IReadOnlySet<string> going, bool toShared, Func<string, bool> shared)
    {
        bool After(string id) => going.Contains(id) ? toShared : shared(id);
        return task.BlockedBy.Count == 0 || !After(task.Id) || task.BlockedBy.All(After) ? task : task with { BlockedBy = [.. task.BlockedBy.Where(After)] };
    }

    private static Dictionary<string, ProjectTask> Live(IEnumerable<ProjectTask> tasks) => tasks.Where(t => t.Deleted is null).ToDictionary(t => t.Id);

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

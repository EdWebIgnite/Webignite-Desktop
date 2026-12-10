namespace Webignite.Core.Projects;

/// <summary>
/// Where a to-do goes when it's given to your partner: one shared project with a fixed id, so both PCs have it and
/// make the same one. It is never shown as a project (no list, picker, sidebar or assistant listing); its tasks show in
/// each person's own My tasks, My day and the tasks drawer, as any task given to them does. A to-do kept for yourself
/// stays on your PC.
/// </summary>
public static class Everyday
{
    public const string Id = "everyday";

    public const string Name = "Everyday";

    /// <summary>How long a task you gave stays under Given to … once it's been finished, so you see it ticked.</summary>
    public static readonly TimeSpan ShownDoneFor = TimeSpan.FromDays(7);

    public static bool Is(Project project) => Is(project.Id);

    public static bool Is(string? projectId) => projectId == Id;

    /// <summary>The project as either PC makes it: shared, as only a shared project leaves the PC.</summary>
    public static Project Make() => new() { Id = Id, Name = Name, Shared = true };

    /// <summary>Projects as a person sees them in lists and pickers: everything but this one.</summary>
    public static IEnumerable<Project> Hidden(IEnumerable<Project> projects) => projects.Where(p => !Is(p));

    /// <summary>
    /// The to-do as a task in this project, given to <paramref name="partnerId"/>: what <see cref="MyWork.ToTask"/>
    /// keeps (title, notes, due date and time, client), assigned to them.
    /// </summary>
    public static ProjectTask Give(Tasks.TaskItem todo, string partnerId, string? clientId, string newId) =>
        MyWork.ToTask(todo, Id, partnerId, clientId, newId);

    /// <summary>
    /// The tasks I gave my partner here, for Given to … in My tasks: the open ones, soonest due first, then those they
    /// finished in the last week, so I see them ticked.
    /// </summary>
    public static IReadOnlyList<ProjectTask> GivenBy(IEnumerable<ProjectTask> tasks, string meId, DateTimeOffset now) =>
        [.. tasks.Where(t => Is(t.ProjectId) && t.Deleted is null && t.ParentId is null && t.Created.By == meId
                && t.AssignedTo is { } to && to != meId
                && (!t.Done || t.Fields.TryGetValue("done", out var done) && now - done.At <= ShownDoneFor))
            .OrderBy(t => t.Done).ThenBy(t => t.Due ?? DateOnly.MaxValue).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)];
}

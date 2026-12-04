using System.Globalization;
using System.Text.Json.Nodes;

namespace Webignite.Core.Projects;

/// <summary>Where ClickUp tasks go both ways: the workspace, the list tasks are sent to, and who the person is there.</summary>
public sealed record ClickUpSettings
{
    public string? TeamId { get; init; }
    public string? TeamName { get; init; }

    /// <summary>The list tasks sent from here go into.</summary>
    public string? ListId { get; init; }
    public string? ListName { get; init; }

    /// <summary>The person's own ClickUp user id: tasks assigned to them come into the Planner.</summary>
    public long? UserId { get; init; }

    /// <summary>The Planner project new tasks from ClickUp go into, so renaming it doesn't make another.</summary>
    public string? ProjectId { get; init; }
}

/// <summary>A task in ClickUp, as much of it as the Planner keeps.</summary>
public sealed record ClickUpTask(string Id, string Name, string? Description, DateOnly? Due, bool Closed, string Url, int? Priority);

/// <summary>
/// ClickUp both ways: tasks assigned to the person there come into a ClickUp project in the Planner, and a task here
/// goes to ClickUp only when its Send to ClickUp is clicked. Ticking one off here offers to tick it in ClickUp too;
/// nothing is created or changed in ClickUp without a click.
/// </summary>
public static class ClickUp
{
    /// <summary>The Planner project the incoming tasks are kept in.</summary>
    public const string ProjectName = "ClickUp";

    /// <summary>A task from ClickUp's list of tasks; null when it has no id.</summary>
    public static ClickUpTask? Read(JsonNode? node)
    {
        if (node is not JsonObject t || (string?)t["id"] is not { Length: > 0 } id)
            return null;
        DateOnly? due = (string?)t["due_date"] is { } ms && long.TryParse(ms, NumberStyles.Integer, CultureInfo.InvariantCulture, out var millis)
            ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(millis).LocalDateTime) : null;
        var closed = (string?)t["status"]?["type"] is "closed" or "done";
        int? priority = t["priority"] is JsonObject p && int.TryParse((string?)p["id"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var level) ? level : null;
        return new ClickUpTask(id, (string?)t["name"] ?? "(No name)", (string?)t["text_content"] ?? (string?)t["description"], due, closed, (string?)t["url"] ?? "", priority);
    }

    /// <summary>
    /// What reading ClickUp changes in the Planner: a new task in the ClickUp project for each one not seen before,
    /// and the name, notes, due date and done of one seen before brought up to date, in whichever project it is now.
    /// <paramref name="existing"/> is every task linked to ClickUp, deleted ones too: one sent from another project,
    /// or moved out, is still known, and one deleted here stays deleted. A task worked on here keeps its person,
    /// company and priority; one no longer assigned is left as it is.
    /// </summary>
    public static IReadOnlyList<ProjectTask> Merge(IReadOnlyList<ProjectTask> existing, IReadOnlyList<ClickUpTask> read, string projectId, Func<string> newId)
    {
        // A task deleted and made again here can share an id with its old copy: the live one counts.
        var byClickUp = existing.Where(t => t.ClickUpId is not null)
            .GroupBy(t => t.ClickUpId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(t => t.Deleted is null ? 0 : 1).First(), StringComparer.Ordinal);
        var changed = new List<ProjectTask>();
        foreach (var task in read)
        {
            if (byClickUp.TryGetValue(task.Id, out var have))
            {
                if (have.Deleted is not null)
                    continue;
                var due = task.Due ?? have.Due;
                // A due date moved before the start here brings the start with it; the Planner turns it down otherwise.
                var start = have.Start is { } s && due is { } d && d < s ? d : have.Start;
                var updated = have with { Title = task.Name, Notes = task.Description ?? have.Notes, Due = due, Start = start, Done = task.Closed || have.Done, ClickUpUrl = task.Url };
                if (updated != have)
                    changed.Add(updated);
            }
            else if (!task.Closed)
                changed.Add(new ProjectTask
                {
                    Id = newId(), ProjectId = projectId, Title = task.Name, Notes = task.Description ?? "", Due = task.Due,
                    ClickUpId = task.Id, ClickUpUrl = task.Url, Priority = PriorityOf(task.Priority),
                });
        }
        return changed;
    }

    // ClickUp's priorities: 1 urgent, 2 high, 3 normal, 4 low.
    private static TaskPriority PriorityOf(int? level) => level switch
    {
        1 or 2 => TaskPriority.High,
        4 => TaskPriority.Low,
        _ => TaskPriority.Normal,
    };

    private static int? LevelOf(TaskPriority priority) => priority switch
    {
        TaskPriority.High => 2,
        TaskPriority.Low => 4,
        _ => null,
    };

    /// <summary>The body for a new ClickUp task made from a Planner task: its name, notes, due date and priority.</summary>
    public static JsonObject NewTask(ProjectTask task, long? assignee)
    {
        var body = new JsonObject { ["name"] = task.Title, ["description"] = task.Notes };
        if (task.Due is { } due)
        {
            body["due_date"] = new DateTimeOffset(due.ToDateTime(task.DueTime ?? new TimeOnly(17, 0))).ToUnixTimeMilliseconds();
            body["due_date_time"] = task.DueTime is not null;
        }
        if (LevelOf(task.Priority) is { } level)
            body["priority"] = level;
        if (assignee is { } user)
            body["assignees"] = new JsonArray(user);
        return body;
    }
}

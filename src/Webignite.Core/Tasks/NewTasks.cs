using Webignite.Core.Clients;
using Webignite.Core.Projects;

namespace Webignite.Core.Tasks;

/// <summary>
/// What a new task starts with, from wherever it was asked for: a mail, a client, a renewal, a picture. The person
/// sees it in the New task panel, can change the words, the day and where it goes, and only then is it saved.
/// </summary>
public sealed record TaskStart
{
    public string Title { get; init; } = "";
    public string? Notes { get; init; }
    public DateOnly? Due { get; init; }

    /// <summary>The client it's about, by id, when known.</summary>
    public string? ClientId { get; init; }

    /// <summary>The client's name, as a to-do keeps it.</summary>
    public string? Customer { get; init; }

    /// <summary>The quote or invoice it's about.</summary>
    public string? DocumentId { get; init; }

    /// <summary>The mail it's about. A project task links to it; a to-do in My tasks names it in its notes.</summary>
    public TaskMail? Mail { get; init; }

    /// <summary>The project it was asked for from, when it was; it is then where the task goes unless changed.</summary>
    public string? ProjectId { get; init; }

    /// <summary>Who it is done for and which company it belongs to, by id.</summary>
    public string? For { get; init; }

    public string? CompanyId { get; init; }

    /// <summary>What it came from, for the line under the panel's heading: "From a mail from Thandi Mokoena".</summary>
    public string From { get; init; } = "";

    /// <summary>For a reminder the app made (a renewal's), what raised it, kept on a to-do so it isn't made twice.</summary>
    public string? AutoKey { get; init; }

    /// <summary>A to-do made the old way (a renewal's, a diary entry's) as what the panel opens with.</summary>
    public static TaskStart Of(TaskItem todo, string? clientId, string from) => new()
    {
        Title = todo.Title,
        Notes = todo.Notes,
        Due = todo.Due,
        ClientId = clientId,
        Customer = todo.Customer,
        DocumentId = todo.DocumentId,
        For = todo.For,
        CompanyId = todo.CompanyId,
        AutoKey = todo.AutoKey,
        From = from,
    };
}

/// <summary>Where a new task can go: My tasks (no project), or a project.</summary>
public sealed record TaskPlace(string? ProjectId, string Name, string Detail)
{
    public static TaskPlace MyTasks { get; } = new(null, "My tasks", "Your own list, in no project");

    public bool IsMyTasks => ProjectId is null;
}

/// <summary>
/// The rules for adding a task from anywhere in the app. Every place that makes one says where it goes before it is
/// saved, and the person can change it: My tasks, or a project. The client's own project is picked when there is
/// just one; otherwise My tasks, with the client's projects listed first.
/// </summary>
public static class NewTasks
{
    /// <summary>
    /// My tasks first, then the client's running projects, then every other running project in its order. Projects
    /// that are done or deleted are left out.
    /// </summary>
    public static IReadOnlyList<TaskPlace> Places(IEnumerable<Project> projects, IEnumerable<Client> clients, string? clientId = null)
    {
        var names = new Dictionary<string, string>();
        foreach (var client in clients)
            names.TryAdd(client.Id, client.Name);
        var running = ProjectRules.Listed(projects, false);
        var theirs = clientId is null ? [] : running.Where(p => p.ClientId == clientId).ToList();
        var rest = running.Where(p => !theirs.Contains(p));
        return [TaskPlace.MyTasks, .. theirs.Concat(rest).Select(p => new TaskPlace(p.Id, p.Name, Detail(p, names)))];
    }

    private static string Detail(Project project, Dictionary<string, string> clients)
    {
        var client = project.ClientId is { } id && clients.TryGetValue(id, out var name) ? name : null;
        var on = project.Status == ProjectStatus.OnHold ? "On hold" : null;
        return string.Join(" · ", new[] { "Project", client, on }.OfType<string>());
    }

    /// <summary>
    /// Where a new task goes unless the person changes it: the project it was asked for from; else the client's
    /// project when they have just one running; else My tasks.
    /// </summary>
    public static TaskPlace Suggest(TaskStart start, IReadOnlyList<TaskPlace> places, IEnumerable<Project> projects)
    {
        if (start.ProjectId is { } asked && places.FirstOrDefault(p => p.ProjectId == asked) is { } there)
            return there;
        if (start.ClientId is { } clientId)
        {
            var theirs = ProjectRules.Listed(projects, false).Where(p => p.ClientId == clientId).ToList();
            if (theirs.Count == 1 && places.FirstOrDefault(p => p.ProjectId == theirs[0].Id) is { } only)
                return only;
        }
        return places.FirstOrDefault(p => p.IsMyTasks) ?? TaskPlace.MyTasks;
    }

    /// <summary>What is wrong with the words before it can be saved, or null.</summary>
    public static string? Problem(string title) => title.Trim().Length == 0 ? "Say what the task is." : null;

    /// <summary>A to-do in My tasks, from what the panel holds.</summary>
    public static TaskItem ToTodo(TaskStart start, string title, DateOnly? due, string? notes, DateTimeOffset now, string id) => new()
    {
        Id = id,
        Title = title.Trim(),
        Notes = Blank(notes),
        Due = due,
        Customer = start.Customer,
        DocumentId = start.DocumentId,
        For = start.For,
        CompanyId = start.CompanyId,
        AutoKey = start.AutoKey,
        Created = now,
    };

    /// <summary>A task in a project, from what the panel holds: under no heading, given to me, linked to its mail.</summary>
    public static ProjectTask ToProjectTask(TaskStart start, string title, DateOnly? due, string? notes, string projectId, string meId, string id) => new()
    {
        Id = id,
        ProjectId = projectId,
        Title = title.Trim(),
        Notes = Blank(notes) ?? "",
        Due = due,
        AssignedTo = meId,
        ClientId = start.ClientId,
        DocumentId = start.DocumentId,
        Mail = start.Mail,
        For = start.For,
        CompanyId = start.CompanyId,
    };

    /// <summary>The note once it's saved: "Added Call Thandi to Bosveld website, due Friday".</summary>
    public static string Said(string title, DateOnly? due, TaskPlace place, DateOnly today, TimeOnly? time = null) =>
        $"Added {title.Trim()} to {place.Name}" + (due is { } d ? $", due {Wording.Day(d, today)}" : "")
        + (due is not null && time is { } t ? " at " + t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "");

    /// <summary>The note once a task has moved: "Moved Call Thandi to My tasks".</summary>
    public static string Moved(string title, string placeName) => $"Moved {title.Trim()} to {placeName}";

    /// <summary>
    /// Why a project task can't become a to-do in My tasks, or null when it can. A to-do holds only words, a day,
    /// notes and who it's for, so a task with more than that stays where it is.
    /// </summary>
    public static string? CannotMoveToMyTasks(ProjectTask task, bool hasSubtasks, bool hasComments)
    {
        if (task.ParentId is not null)
            return "It's a subtask. Move the task it belongs to instead.";
        if (hasSubtasks)
            return "It has subtasks, which My tasks can't hold.";
        if (task.Attachments.Count > 0)
            return "It has files attached, which My tasks can't hold.";
        if (hasComments)
            return "It has comments, which My tasks can't hold.";
        if (task.Repeat != TaskRepeat.None)
            return "It repeats, which My tasks can't do.";
        return null;
    }

    /// <summary>
    /// What a to-do in My tasks can't hold of a task, to say when it moves there: "Its priority and tags didn't come
    /// along." Empty when everything did.
    /// </summary>
    public static string LeftBehind(ProjectTask task)
    {
        var lost = new List<string>();
        if (task.Priority != TaskPriority.Normal || task.Urgent)
            lost.Add("priority");
        if (task.Tags.Count > 0)
            lost.Add("tags");
        if (task.Start is not null)
            lost.Add("start date");
        if (task.Minutes is not null)
            lost.Add("time planned");
        if (!string.IsNullOrWhiteSpace(task.WaitingFor) || task.BlockedBy.Count > 0)
            lost.Add("what it waits on");
        if (task.Values.Count > 0)
            lost.Add("the project's own fields");
        if (task.Milestone)
            lost.Add("milestone mark");
        if (!string.IsNullOrEmpty(task.NotesHtml))
            lost.Add("the formatting of its notes");
        return lost.Count == 0 ? "" : $"Left behind, as a to-do can't hold them: {Calendar.FindTime.Names(lost)}.";
    }

    /// <summary>A project task as a to-do in My tasks: its words, day and time with its reminder, notes, who it's for and the client by name.</summary>
    public static TaskItem ToTodo(ProjectTask task, string? customer, DateTimeOffset now, string id) => new()
    {
        Id = id,
        Title = task.Title,
        Notes = Blank(MailLine(task.Notes, task.Mail)),
        Due = task.Due,
        DueTime = task.Due is null ? null : task.DueTime,
        RemindBefore = task.RemindBefore,
        Done = task.Done,
        Customer = customer,
        DocumentId = task.DocumentId,
        For = task.For,
        CompanyId = task.CompanyId,
        Created = now,
    };

    // A to-do can't link to a mail, so the mail it was about is named in its notes.
    private static string MailLine(string notes, TaskMail? mail)
    {
        if (mail is null)
            return notes;
        var line = $"Mail from {mail.From ?? "someone"}: \"{(string.IsNullOrWhiteSpace(mail.Subject) ? "(no subject)" : mail.Subject)}\".";
        return notes.Contains(line, StringComparison.Ordinal) ? notes : string.Join("\n", new[] { notes.Trim(), line }.Where(s => s.Length > 0));
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

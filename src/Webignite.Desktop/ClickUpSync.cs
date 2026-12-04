using Webignite.Core.Projects;
using Webignite.Services.ClickUp;

namespace Webignite.Desktop;

/// <summary>
/// ClickUp both ways (<see cref="ClickUp"/>): every 15 minutes the tasks assigned to the person in ClickUp come into
/// the Planner's ClickUp project; Send to ClickUp on a task makes it there; ticking a ClickUp task off here offers to
/// tick it in ClickUp too. Nothing is made or changed in ClickUp without a click. Off in the demo.
/// </summary>
public sealed class ClickUpSync(AppServices services)
{
    public const string TokenName = "clickup-token";
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    private DateTimeOffset lastRead = DateTimeOffset.MinValue;
    private Task? reading;

    public DateTimeOffset? LastRead { get; private set; }
    public string? Problem { get; private set; }

    /// <summary>ClickUp's API with the saved token; null in the demo or before a token is saved.</summary>
    public ClickUpClient? Client => !services.IsDemo && services.Secrets.Read(TokenName) is { Length: > 0 } token ? new ClickUpClient(token, services.XeroHttp) : null;

    public bool IsOn => Client is not null && services.Settings.ClickUp is { TeamId: not null, UserId: not null };

    public void Tick(DateTimeOffset now)
    {
        if (!IsOn || now - lastRead < Every || reading is { IsCompleted: false })
            return;
        lastRead = now;
        reading = ReadAsync(CancellationToken.None);
        reading.Forget("Reading tasks from ClickUp");
    }

    /// <summary>Brings in the tasks assigned to the person. Returns a problem to show, or null.</summary>
    public async Task<string?> ReadAsync(CancellationToken cancel)
    {
        if (Client is not { } client || services.Settings.ClickUp is not { TeamId: { } team, UserId: { } user })
            return "Set up ClickUp in Settings first.";
        try
        {
            var read = await client.AssignedAsync(team, user, cancel);
            var project = Project();
            var changed = ClickUp.Merge(services.Projects.LinkedToClickUp(), read, project.Id, ProjectRules.NewId);
            foreach (var task in changed)
            {
                var problems = services.Projects.GetTask(task.Id) is not null
                    ? services.Projects.ChangeTask(task.Id, _ => task).Problems
                    : services.Projects.AddTask(task).Problems;
                if (problems.Count > 0)
                    Webignite.Data.AppLog.Write($"A task from ClickUp wasn't taken in, \"{task.Title}\": {string.Join(" ", problems)}");
            }
            LastRead = DateTimeOffset.Now;
            Problem = null;
        }
        catch (Exception e) when (e is ClickUpException or HttpRequestException)
        {
            Problem = e is HttpRequestException ? "ClickUp couldn't be reached. It will try again in 15 minutes." : e.Message;
            Webignite.Data.AppLog.Write("Reading tasks from ClickUp", e);
        }
        return Problem;
    }

    // The Planner project ClickUp's tasks are kept in, made the first time. Known by its id once made, so a project
    // renamed is still the one (by name only for one made before the id was kept).
    private Project Project()
    {
        var all = services.Projects.Projects();
        var settings = services.Settings.ClickUp;
        var project = all.FirstOrDefault(p => p.Id == settings.ProjectId)
            ?? all.FirstOrDefault(p => p.Name == ClickUp.ProjectName)
            ?? services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = ClickUp.ProjectName }).Saved!;
        if (settings.ProjectId != project.Id)
            services.Settings.ClickUp = services.Settings.ClickUp with { ProjectId = project.Id };
        return project;
    }

    /// <summary>Makes the task in ClickUp, in the list picked in Settings, and links it. Returns a problem, or null.</summary>
    public async Task<string?> SendAsync(ProjectTask task)
    {
        if (task.ClickUpId is not null)
            return "It is in ClickUp already.";
        if (Client is not { } client || services.Settings.ClickUp is not { ListId: { } list } settings)
            return "Pick the ClickUp list tasks go to in Settings, ClickUp, first.";
        try
        {
            var made = await client.CreateAsync(list, ClickUp.NewTask(task, settings.UserId), CancellationToken.None);
            services.Projects.ChangeTask(task.Id, t => t with { ClickUpId = made.Id, ClickUpUrl = made.Url });
            return null;
        }
        catch (Exception e) when (e is ClickUpException or HttpRequestException)
        {
            Webignite.Data.AppLog.Write("Sending a task to ClickUp", e);
            return e is HttpRequestException ? "ClickUp couldn't be reached, so nothing was sent." : e.Message;
        }
    }

    /// <summary>
    /// After a ClickUp task is ticked off here: a note offering to tick it in ClickUp too. Clicking the note does it.
    /// </summary>
    public void OfferClose(ProjectTask task)
    {
        if (task.ClickUpId is not { } id || Client is not { } client)
            return;
        services.ShowNote?.Invoke("Done here", $"Click to tick \"{task.Title}\" off in ClickUp too.", () => Close(client, id, task.Title).Forget("Ticking a task off in ClickUp", tell: true));
    }

    private async Task Close(ClickUpClient client, string id, string title)
    {
        try
        {
            await client.CloseAsync(id, CancellationToken.None);
            services.ShowNote?.Invoke("Ticked off in ClickUp", title, null);
        }
        catch (ClickUpException e)
        {
            services.ShowNote?.Invoke("ClickUp didn't tick it off", e.Message, null);
        }
    }
}

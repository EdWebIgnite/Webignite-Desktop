using Webignite.Core;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Desktop;

/// <summary>
/// Saves a line typed in an add box (<see cref="TaskTyping"/>): with a #project a task there, dated, timed and given;
/// otherwise a task of my own in no project. Used by My day and by a day in the Calendar's week, which passes its
/// day for a line that names none. A note says what was added, with Undo.
/// </summary>
public static class TypedTasks
{
    public static (bool Added, string? Problem) Add(AppServices services, string line, DateOnly? day, Action? undone = null)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var team = services.Team();
        var people = new[] { team.Me, team.Partner }.OfType<Teammate>().Select(p => (p.Id, p.Name)).ToList();
        var projects = Webignite.Core.Projects.Everyday.Hidden(services.Projects.Projects()).Select(p => (p.Id, p.Name)).ToList();
        var typed = TaskTyping.Read(line, today, people, projects,
            [.. team.People.Select(p => (p.Id, p.Name))], [.. services.Settings.Companies.Companies.Select(c => (c.Id, c.Name))]);
        if (typed.Title.Length == 0)
            return (false, line.Trim().Length == 0 ? null : "Say what the task is, as well as when.");
        if (typed.Due is null && day is not null)
            typed = typed with { Due = day };
        if (typed.ProjectId is { } projectId)
        {
            var (saved, problems) = services.Projects.AddTask(new ProjectTask
            {
                Id = ProjectRules.NewId(), ProjectId = projectId, Title = typed.Title, Due = typed.Due, DueTime = typed.DueTime,
                AssignedTo = typed.AssignedTo, For = typed.For, CompanyId = typed.CompanyId, Priority = typed.Priority, Tags = typed.Tags,
            }, first: true);
            if (saved is null)
                return (false, string.Join(" ", problems));
            services.OfferUndo(Added(saved.Title, typed.Due, today, services.Projects.Get(projectId)?.Name), () =>
            {
                services.Projects.DeleteTask(saved.Id);
                undone?.Invoke();
            });
            return (true, null);
        }
        var todo = new TaskItem
        {
            Id = TaskItem.NewId(), Title = TaskTyping.TitleWithoutProject(typed), Due = typed.Due, DueTime = typed.DueTime,
            For = typed.For, CompanyId = typed.CompanyId, Created = DateTimeOffset.UtcNow,
        };
        services.Store.SaveTask(todo);
        services.TodayChanged();
        services.OfferUndo(Added(todo.Title, typed.Due, today, null) + TaskTyping.LeftOut(typed, team), () =>
        {
            services.Store.DeleteTask(todo.Id);
            services.TodayChanged();
            undone?.Invoke();
        });
        return (true, null);
    }

    // "Added Call the school to Family, due tomorrow", or to My tasks: where it went is always said.
    private static string Added(string title, DateOnly? due, DateOnly today, string? project) =>
        NewTasks.Said(title, due, project is null ? TaskPlace.MyTasks : new TaskPlace("", project, ""), today);
}

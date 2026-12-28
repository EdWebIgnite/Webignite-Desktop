using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Desktop;

/// <summary>
/// Moving a task to where it belongs, wherever it shows: a project task to another project or to My tasks, a to-do in
/// My tasks into a project. Each move says where it went in a note that opens it, and Ctrl+Z puts it back.
/// </summary>
public static class TaskMoving
{
    /// <summary>"Move to" for a project task's right-click: My tasks, then the other running projects.</summary>
    public static MenuLine MenuFor(AppServices services, ProjectTask task)
    {
        var others = ProjectRules.Listed(services.Projects.Projects(), false).Where(p => p.Id != task.ProjectId)
            .Select(p => new MenuLine(p.Name, () => ToProject(services, task, p)));
        return MenuLine.Sub("Move to", [new MenuLine("My tasks", () => ToMyTasks(services, task)) { Tip = "Your own list, in no project" }, MenuLine.Separator, .. others],
            "Nowhere else to go");
    }

    /// <summary>A project task into another project, under no heading there, its subtasks with it.</summary>
    public static void ToProject(AppServices services, ProjectTask task, Project target)
    {
        var from = services.Projects.PlaceOf(task.Id);
        var (moved, problems) = services.Projects.MoveTask(task.Id, target.Id);
        if (moved is null)
        {
            services.ShowNote?.Invoke("It couldn't move", string.Join(" ", problems), null);
            return;
        }
        services.OfferOpen(NewTasks.Moved(moved.Title, target.Name), () => services.Go.ProjectTask(moved.Id),
            () => services.Projects.MoveBack(from!));
    }

    /// <summary>
    /// A project task as a to-do in My tasks, when it holds nothing a to-do can't (<see cref="NewTasks.CannotMoveToMyTasks"/>);
    /// otherwise a note says why it stays.
    /// </summary>
    public static void ToMyTasks(AppServices services, ProjectTask task)
    {
        if (services.Projects.GetTask(task.Id) is not { } current)
            return;
        var hasSubtasks = services.Projects.AllTasks(current.ProjectId).Any(t => t.ParentId == current.Id);
        var hasComments = services.Projects.Comments(current.Id).Count > 0;
        if (NewTasks.CannotMoveToMyTasks(current, hasSubtasks, hasComments) is { } why)
        {
            services.ShowNote?.Invoke($"{current.Title} stays in its project", why, null);
            return;
        }
        var customer = TaskMenus.ClientOf(services, current)?.Name;
        var todo = services.Store.SaveTask(NewTasks.ToTodo(current, customer, DateTimeOffset.UtcNow, TaskItem.NewId()));
        var gone = services.Projects.DeleteTask(current.Id);
        TodosChanged(services);
        var left = NewTasks.LeftBehind(current);
        services.OfferOpen(NewTasks.Moved(current.Title, "My tasks") + (left.Length > 0 ? ". " + left : ""), () => services.Go.MyTasks(), () =>
        {
            services.Store.DeleteTask(todo.Id);
            if (gone is not null)
                services.Projects.Restore(gone);
            TodosChanged(services);
        });
    }

    /// <summary>A to-do in My tasks into a project: a task there, given to me; the to-do goes.</summary>
    public static ProjectTask? TodoToProject(AppServices services, TaskItem todo, Project target)
    {
        todo = services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) ?? todo;
        var task = MyWork.ToTask(todo, target.Id, services.Me().Id, services.Clients.Find(todo.Customer)?.Id, ProjectRules.NewId());
        var (saved, problems) = services.Projects.AddTask(task);
        if (saved is null)
        {
            services.ShowNote?.Invoke("It couldn't move", string.Join(" ", problems), null);
            return null;
        }
        services.Store.DeleteTask(todo.Id);
        TodosChanged(services);
        services.OfferOpen(NewTasks.Moved(todo.Title, target.Name), () => services.Go.ProjectTask(saved.Id), () =>
        {
            services.Projects.DeleteTask(saved.Id);
            services.Store.SaveTask(todo);
            TodosChanged(services);
        });
        return saved;
    }

    /// <summary>
    /// Your partner, when to-dos can be given to them: signed in to a workspace (so it reaches their PC) and with a
    /// real name rather than the made-up "Partner". Null otherwise, and Give to isn't offered.
    /// </summary>
    public static Teammate? GiveTo(AppServices services) =>
        services.MaySync && services.Team().Partner is { } partner && !PeopleRules.IsDefault(partner) ? partner : null;

    /// <summary>
    /// A to-do in My tasks given to your partner: it becomes a task given to them in the shared Everyday list, so it
    /// reaches their PC and shows in their My tasks; it shows in yours under Given to … until a week after they
    /// finish it. The to-do goes; Undo brings it back.
    /// </summary>
    public static ProjectTask? TodoToPartner(AppServices services, TaskItem todo)
    {
        if (GiveTo(services) is not { } partner)
            return null;
        todo = services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) ?? todo;
        services.Projects.Everyday();
        var task = Everyday.Give(todo, partner.Id, services.Clients.Find(todo.Customer)?.Id, ProjectRules.NewId());
        var (saved, problems) = services.Projects.AddTask(task);
        if (saved is null)
        {
            services.ShowNote?.Invoke("It couldn't be given", string.Join(" ", problems), null);
            return null;
        }
        services.Store.DeleteTask(todo.Id);
        TodosChanged(services);
        services.OfferUndo($"Gave {todo.Title} to {partner.Name}", () =>
        {
            services.Projects.DeleteTask(saved.Id);
            services.Store.SaveTask(todo);
            TodosChanged(services);
        });
        return saved;
    }

    /// <summary>
    /// A to-do made into a both-tick one with your partner (<see cref="BothTick"/>): in both your lists, you tick it,
    /// they confirm it, and whoever it waits on is reminded every <paramref name="nagMinutes"/>. The to-do goes; Undo
    /// brings it back.
    /// </summary>
    public static ProjectTask? TodoToBothTick(AppServices services, TaskItem todo, int nagMinutes)
    {
        if (GiveTo(services) is not { } partner)
            return null;
        todo = services.Store.ListTasks().FirstOrDefault(t => t.Id == todo.Id) ?? todo;
        services.Projects.Everyday();
        var task = BothTick.Make(todo, partner.Id, nagMinutes, services.Clients.Find(todo.Customer)?.Id, ProjectRules.NewId());
        var (saved, problems) = services.Projects.AddTask(task);
        if (saved is null)
        {
            services.ShowNote?.Invoke("It couldn't be made", string.Join(" ", problems), null);
            return null;
        }
        services.Store.DeleteTask(todo.Id);
        TodosChanged(services);
        services.OfferUndo($"{todo.Title} is both tick with {partner.Name}", () =>
        {
            services.Projects.DeleteTask(saved.Id);
            services.Store.SaveTask(todo);
            TodosChanged(services);
        });
        return saved;
    }

    /// <summary>A to-do was added, ticked or moved: My day, Overview and the pages that list to-dos read again.</summary>
    internal static void TodosChanged(AppServices services)
    {
        services.TodayChanged();
        services.AreasChanged?.Invoke(["todos"]);
    }
}

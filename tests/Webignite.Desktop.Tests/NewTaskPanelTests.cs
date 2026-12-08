using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The New task panel says where a task goes before it's saved, and a task can move between My tasks and projects.</summary>
public sealed class NewTaskPanelTests
{
    private static (AppServices Services, List<string> Notes, Project Project, Webignite.Core.Clients.Client Client) Setup(TestApp app)
    {
        var services = app.Services;
        var notes = new List<string>();
        services.ShowNote = (title, _, _) => notes.Add(title);
        var client = services.Clients.Add("Bosveld Builders");
        var project = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Bosveld website", ClientId = client.Id }).Saved!;
        return (services, notes, project, client);
    }

    [Fact]
    public Task A_task_for_a_client_goes_to_their_only_project_and_says_so() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (services, notes, project, client) = Setup(app);
        var part = new NewTaskPart(services, new TaskStart { Title = "Send the sitemap", ClientId = client.Id, Customer = client.Name });

        Assert.Equal(project.Id, part.Place.ProjectId);
        Assert.Equal(["My tasks", "Bosveld website"], part.Places.Select(p => p.Name));
        part.Due = DateTime.Today;
        part.Save();

        var task = Assert.Single(services.Projects.AllTasks(project.Id));
        Assert.Equal(("Send the sitemap", client.Id, services.Me().Id), (task.Title, task.ClientId, task.AssignedTo));
        Assert.Equal("Added Send the sitemap to Bosveld website, due today", notes[^1]);
        Assert.True(services.UndoLast());
        Assert.Empty(services.Projects.AllTasks(project.Id));
    });

    [Fact]
    public Task Picking_my_tasks_makes_a_todo_and_an_empty_title_is_refused() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (services, notes, project, client) = Setup(app);
        var finished = 0;
        var part = new NewTaskPart(services, new TaskStart { ClientId = client.Id, Customer = client.Name });
        part.Finished += () => finished++;

        part.Save();
        Assert.Equal("Say what the task is.", part.Problem);
        Assert.Equal(0, finished);

        part.Title = "Phone about the deposit";
        part.Place = part.Places[0];
        part.Save();

        Assert.Equal(1, finished);
        Assert.Empty(services.Projects.AllTasks(project.Id));
        Assert.Equal(client.Name, Assert.Single(app.Store.ListTasks()).Customer);
        Assert.Equal("Added Phone about the deposit to My tasks", notes[^1]);
    });

    [Fact]
    public Task Cancel_saves_nothing() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (services, _, project, _) = Setup(app);
        var part = new NewTaskPart(services, new TaskStart { Title = "Not this one", ProjectId = project.Id });

        part.Cancel();

        Assert.Null(part.Saved);
        Assert.Empty(services.Projects.AllTasks(project.Id));
        Assert.Empty(app.Store.ListTasks());
    });

    [Fact]
    public Task A_project_task_moves_to_my_tasks_and_back_with_undo_unless_it_has_comments() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (services, notes, project, client) = Setup(app);
        var task = services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Logo files", Due = DateOnly.FromDateTime(DateTime.Today) }).Saved!;

        TaskMoving.ToMyTasks(services, task);

        var todo = Assert.Single(app.Store.ListTasks());
        Assert.Equal(("Logo files", client.Name), (todo.Title, todo.Customer));
        Assert.Empty(services.Projects.AllTasks(project.Id));
        Assert.Equal("Moved Logo files to My tasks", notes[^1]);
        Assert.True(services.UndoLast());
        Assert.Empty(app.Store.ListTasks());
        Assert.NotNull(services.Projects.GetTask(task.Id));

        services.Projects.AddComment(task.Id, "Waiting on the vector file");
        TaskMoving.ToMyTasks(services, task);
        Assert.Equal("Logo files stays in its project", notes[^1]);
        Assert.Empty(app.Store.ListTasks());
    });

    [Fact]
    public Task A_todo_moves_into_a_project_and_a_project_task_to_another_project() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (services, notes, project, _) = Setup(app);
        var admin = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Admin" }).Saved!;
        var todo = app.Store.SaveTask(new TaskItem { Id = TaskItem.NewId(), Title = "Renew the domain" });

        var moved = TaskMoving.TodoToProject(services, todo, project)!;
        Assert.Empty(app.Store.ListTasks());
        Assert.Equal("Moved Renew the domain to Bosveld website", notes[^1]);

        TaskMoving.ToProject(services, moved, admin);
        Assert.Equal(admin.Id, services.Projects.GetTask(moved.Id)!.ProjectId);
        Assert.True(services.UndoLast());
        Assert.Equal(project.Id, services.Projects.GetTask(moved.Id)!.ProjectId);

        var menu = TaskMoving.MenuFor(services, services.Projects.GetTask(moved.Id)!);
        Assert.Equal(["My tasks", "-", "Admin"], menu.Items.Select(l => l.Header));
    });

    [Fact]
    public Task A_clients_page_shows_tasks_in_their_project_with_where_each_lives() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (services, _, project, client) = Setup(app);
        services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Homepage copy" });
        app.Store.SaveTask(new TaskItem { Id = TaskItem.NewId(), Title = "Phone them", Customer = client.Name });

        var page = new ClientDetailViewModel(client, isNew: false, services, () => { });

        Assert.Equal([("Phone them", "My tasks"), ("Homepage copy", "Bosveld website")], page.Tasks.Select(t => (t.Title, t.Where)));
        page.Tasks[1].FinishCommand.Execute(null);
        Assert.True(services.Projects.AllTasks(project.Id).Single().Done);
        Assert.Equal(["Phone them"], page.Tasks.Select(t => t.Title));
    });
}

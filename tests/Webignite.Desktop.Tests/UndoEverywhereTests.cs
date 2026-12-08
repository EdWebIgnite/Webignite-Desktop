using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Undo after every change to a task, from the note or Ctrl+Z, putting back only what that change did.</summary>
public sealed class UndoEverywhereTests
{
    private static ProjectTask NewTask(AppServices services, string title)
    {
        var project = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Errands" }).Saved!;
        return services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = title }).Saved!;
    }

    [Fact]
    public Task Ticking_off_and_moving_a_task_can_each_be_undone_newest_first() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var notes = new List<string>();
        services.ShowNote = (title, _, _) => notes.Add(title);
        var task = NewTask(services, "Book the train");
        var friday = DateOnly.FromDateTime(DateTime.Today).AddDays(3);

        services.Projects.ChangeTask(task.Id, t => t with { Due = friday });
        services.Projects.ChangeTask(task.Id, t => t with { Done = true });

        Assert.Contains("Ticked off Book the train", notes);
        Assert.Equal(2, services.Undo.Count);
        Assert.True(services.UndoLast());
        Assert.False(services.Projects.GetTask(task.Id)!.Done);
        Assert.Equal(friday, services.Projects.GetTask(task.Id)!.Due);
        Assert.True(services.UndoLast());
        Assert.Null(services.Projects.GetTask(task.Id)!.Due);
        Assert.False(services.UndoLast());
    });

    [Fact]
    public Task Undoing_offers_no_undo_of_its_own_and_renames_offer_none() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        services.ShowNote = (_, _, _) => { };
        var task = NewTask(services, "Call the school");

        services.Projects.ChangeTask(task.Id, t => t with { Title = "Call the school office" });
        Assert.Equal(0, services.Undo.Count);
        services.Projects.ChangeTask(task.Id, t => t with { Priority = TaskPriority.High });
        services.UndoLast();
        Assert.Equal(0, services.Undo.Count);
        Assert.Equal(TaskPriority.Normal, services.Projects.GetTask(task.Id)!.Priority);
    });

    [Fact]
    public Task Adding_and_finishing_a_task_on_a_client_page_can_each_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var notes = new List<string>();
        services.ShowNote = (title, _, _) => notes.Add(title);
        var client = services.Clients.Add("Mercer Studio Ltd");
        var page = new ClientDetailViewModel(client, isNew: false, services, () => { }) { NewTask = "Send the lease" };

        page.AddTaskCommand.Execute(null);
        Assert.Contains("Added Send the lease to My tasks", notes);
        Assert.Single(page.Tasks);
        Assert.True(services.UndoLast());
        Assert.Empty(page.Tasks);
        Assert.DoesNotContain(app.Store.ListTasks(), t => t.Title == "Send the lease");

        page.NewTask = "Send the lease";
        page.AddTaskCommand.Execute(null);
        page.Tasks[0].FinishCommand.Execute(null);
        Assert.Contains("Ticked off Send the lease", notes);
        Assert.Empty(page.Tasks);
        Assert.True(services.UndoLast());
        Assert.Single(page.Tasks);
        Assert.False(app.Store.ListTasks().Single(t => t.Title == "Send the lease").Done);
    });

    [Fact]
    public Task Got_it_on_a_waiting_task_says_so_and_can_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var notes = new List<string>();
        services.ShowNote = (title, _, _) => notes.Add(title);
        var task = NewTask(services, "Signed lease");
        services.Projects.ChangeTask(task.Id, t => t with { WaitingFor = "Leah", WaitingSince = DateOnly.FromDateTime(DateTime.Today) });

        services.Projects.ChangeTask(task.Id, t => t with { WaitingFor = null, WaitingSince = null });
        Assert.Contains("Got it: Signed lease isn't waiting any more", notes);
        Assert.True(services.UndoLast());
        Assert.Equal("Leah", services.Projects.GetTask(task.Id)!.WaitingFor);
    });
}

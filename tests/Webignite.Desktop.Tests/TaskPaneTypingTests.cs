using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>What is typed in the task pane isn't lost when another field there is changed before it is saved.</summary>
public sealed class TaskPaneTypingTests
{
    [Fact]
    public Task A_rename_survives_a_tick_or_a_priority_picked_straight_after() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Karoo Coffee site" }).Saved!;
        var task = app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Send proofs" }).Saved!;
        var page = new ProjectsViewModel(app.Services);
        page.OpenProject(project.Id);
        page.OpenTaskById(task.Id);
        var detail = page.Detail!;

        detail.Title = "Send the final proofs";
        detail.Priority = ProjectsViewModel.Priorities.First(p => p.Value == TaskPriority.High);

        Assert.Equal("Send the final proofs", detail.Title);
        Assert.Equal(TaskPriority.High, app.Services.Projects.GetTask(task.Id)!.Priority);
        page.Keep();
        Assert.Equal("Send the final proofs", app.Services.Projects.GetTask(task.Id)!.Title);
        page.Dispose();
    });
}

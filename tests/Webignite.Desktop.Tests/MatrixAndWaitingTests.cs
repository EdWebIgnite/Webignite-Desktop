using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 6: the priority matrix and waiting on, on My day and in a project.</summary>
public sealed class MatrixAndWaitingTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public Task A_task_dragged_to_another_box_changes_priority_and_undo_puts_it_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Action? undo = null;
        app.Services.ShowNote = (_, _, action) => undo = action;
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Errands" }).Saved!;
        var task = app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Renew the insurance", Due = Today.AddDays(10) }).Saved!;
        using var page = new ProjectsViewModel(app.Services, myDay: true);
        page.MyDayMatrixCommand.Execute(null);

        Assert.Equal("Renew the insurance", page.MatrixBoxes.Single(b => b.Box == MatrixBox.Later).Tasks.Single().Title);
        page.MoveToBox(task, MatrixBox.DoNow);

        var moved = app.Services.Projects.GetTask(task.Id)!;
        Assert.Equal((TaskPriority.High, true), (moved.Priority, moved.Urgent));
        Assert.Single(page.MatrixBoxes.Single(b => b.Box == MatrixBox.DoNow).Tasks);
        undo!();
        Assert.Equal(TaskPriority.Normal, app.Services.Projects.GetTask(task.Id)!.Priority);
    });

    [Fact]
    public Task Waiting_tasks_show_on_My_day_with_a_chase_after_three_days_and_Got_it_stops_waiting() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var notes = new List<string>();
        app.Services.ShowNote = (title, _, _) => notes.Add(title);
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Books" }).Saved!;
        app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Receipts for October", WaitingFor = "Hannah Lowe", WaitingSince = Today.AddDays(-4) });
        app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Signed form", WaitingFor = "Tom", WaitingSince = Today });
        using var page = new ProjectsViewModel(app.Services, myDay: true);

        Assert.Equal(["Receipts for October", "Signed form"], page.WaitingRows.Select(w => w.Title));
        Assert.True(page.WaitingRows[0].DueANudge);
        Assert.False(page.WaitingRows[1].DueANudge);
        Assert.Equal("Waiting on Hannah Lowe for 4 days", page.WaitingRows[0].Line);

        page.WaitingRows[0].ChaseCommand.Execute(null);
        Assert.Contains("No mailbox yet", notes);

        page.WaitingRows[0].ReceivedCommand.Execute(null);
        Assert.Equal(["Signed form"], page.WaitingRows.Select(w => w.Title));
    });
}

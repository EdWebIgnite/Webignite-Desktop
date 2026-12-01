using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>My day's one add box reads the day, the person, the project and the priority from the line typed.</summary>
public sealed class AddBoxTests
{
    [Fact]
    public Task A_line_with_a_project_makes_a_task_there_dated_and_given_and_undo_takes_it_away() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var notes = new List<(string What, Action? Undo)>();
        app.Services.ShowNote = (what, _, undo) => notes.Add((what, undo));
        var family = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Family" }).Saved!;
        using var page = new ProjectsViewModel(app.Services, myDay: true);

        page.MyTodosPart.NewTodo = "Call the school tomorrow at 15:00 #Family !";
        page.MyTodosPart.AddTodoCommand.Execute(null);

        var task = Assert.Single(app.Services.Projects.AllTasks(family.Id));
        var tomorrow = DateOnly.FromDateTime(DateTime.Today).AddDays(1);
        Assert.Equal(("Call the school", tomorrow, new TimeOnly(15, 0), TaskPriority.High), (task.Title, task.Due!.Value, task.DueTime!.Value, task.Priority));
        Assert.Equal("", page.MyTodosPart.NewTodo);
        Assert.Equal("Added Call the school, due tomorrow, in Family", notes[^1].What);

        notes[^1].Undo!();
        Assert.Empty(app.Services.Projects.AllTasks(family.Id));
    });

    [Fact]
    public Task A_line_with_no_project_is_a_task_of_my_own_with_its_day_and_nothing_typed_is_lost() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        using var page = new ProjectsViewModel(app.Services, myDay: true);

        page.MyTodosPart.NewTodo = "Order flowers Friday #gifts";
        page.MyTodosPart.AddTodoCommand.Execute(null);

        var todo = Assert.Single(app.Store.ListTasks(), t => t.Title.StartsWith("Order flowers", StringComparison.Ordinal));
        Assert.Equal("Order flowers #gifts", todo.Title);
        Assert.Equal(DayOfWeek.Friday, todo.Due!.Value.DayOfWeek);
    });
}

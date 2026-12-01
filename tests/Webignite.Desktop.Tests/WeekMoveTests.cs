using Webignite.Core.Calendar;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Dragging in the week: to another day or to a time, each move undone from its note.</summary>
public sealed class WeekMoveTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public Task A_meeting_dropped_at_a_time_on_another_day_keeps_its_length_and_undo_puts_it_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Action? undo = null;
        app.Services.ShowNote = (_, _, action) => undo = action;
        app.Store.SaveEvent(new CalendarEvent { Id = "e1", Title = "Call with the bank", Date = Today, Start = new TimeOnly(9, 30), End = new TimeOnly(10, 30) });
        var week = new PlannerViewModel(app.Services);
        var item = week.Days[0].Timed.Single(t => t.Item.Title == "Call with the bank").Item.Item;

        week.Move(item, Today.AddDays(2), new TimeOnly(14, 0));

        var moved = app.Store.ListEvents(Today.AddDays(2), Today.AddDays(2)).Single();
        Assert.Equal((new TimeOnly(14, 0), new TimeOnly(15, 0)), (moved.Start!.Value, moved.End!.Value));
        undo!();
        var back = app.Store.ListEvents(Today, Today).Single();
        Assert.Equal(new TimeOnly(9, 30), back.Start);
    });

    [Fact]
    public Task A_task_dropped_on_another_day_is_due_then() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Store.SaveTask(new TaskItem { Id = "t1", Title = "Order flowers", Due = Today });
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Family" }).Saved!;
        var homework = app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Book the dentist", Due = Today }).Saved!;
        var week = new PlannerViewModel(app.Services);

        week.Move(week.Days[0].AllDay.Single(i => i.Title == "Order flowers").Item, Today.AddDays(3), null);
        week.Move(new AgendaItem(Today, AgendaKind.ProjectTask, homework.Title, null, homework.Id), Today.AddDays(1), new TimeOnly(16, 0));

        Assert.Equal(Today.AddDays(3), app.Store.ListTasks().Single(t => t.Id == "t1").Due);
        var moved = app.Services.Projects.GetTask(homework.Id)!;
        Assert.Equal((Today.AddDays(1), new TimeOnly(16, 0)), (moved.Due!.Value, moved.DueTime!.Value));
    });

    [Fact]
    public Task A_meeting_dragged_to_another_day_in_the_month_keeps_its_time() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Store.SaveEvent(new CalendarEvent { Id = "e2", Title = "Dentist", Date = Today, Start = new TimeOnly(11, 0), End = new TimeOnly(11, 30) });
        var calendar = new CalendarViewModel(app.Services);

        calendar.MoveTo(new AgendaItem(Today, AgendaKind.Event, "Dentist", new TimeOnly(11, 0), "e2"), Today.AddDays(5));

        var moved = app.Store.ListEvents(Today.AddDays(5), Today.AddDays(5)).Single();
        Assert.Equal((new TimeOnly(11, 0), new TimeOnly(11, 30)), (moved.Start!.Value, moved.End!.Value));
    });
}

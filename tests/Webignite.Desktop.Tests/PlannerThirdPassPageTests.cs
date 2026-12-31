using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Data;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The third pass over Planner in docs/bug-review.md, on the pages; each test names its finding.</summary>
public sealed class PlannerThirdPassPageTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static (Project Project, ProjectTask Task) Task(AppServices services, string title, Func<ProjectTask, ProjectTask>? with = null)
    {
        var project = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Karoo website" }).Saved!;
        var task = new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = title };
        return (project, services.Projects.AddTask(with?.Invoke(task) ?? task).Saved!);
    }

    [Fact] // P79
    public Task A_tasks_time_is_saved_when_its_box_is_left() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (_, task) = Task(app.Services, "Homepage", t => t with { Due = Today });
        var page = new ProjectsViewModel(app.Services);
        page.OpenTaskById(task.Id);
        var pane = page.Detail!;
        TimeOnly? Stored() => app.Services.Projects.GetTask(task.Id)!.DueTime;
        for (var letters = 1; letters <= 5; letters++)
        {
            var typed = "14:30"[..letters];
            pane.DueTimeText = typed;
            // Another change meanwhile leaves what is typed alone.
            app.Services.Projects.ChangeTask(task.Id, t => t with { Priority = t.Priority == TaskPriority.High ? TaskPriority.Normal : TaskPriority.High });
            pane.Reload();
            Assert.Equal((typed, null), (pane.DueTimeText, Stored()));
        }
        pane.SaveDueTime();
        Assert.Equal(new TimeOnly(14, 30), Stored());
        pane.DueTimeText = "soon";
        pane.SaveDueTime();
        Assert.Equal(("A time like 14:00.", new TimeOnly(14, 30)), (pane.DueTimeProblem, Stored()!.Value));
        // Closing the task saves it as well.
        pane.DueTimeText = "15:00";
        page.CloseTaskCommand.Execute(null);
        Assert.Equal(new TimeOnly(15, 0), Stored());
    });

    [Fact] // P80
    public Task The_add_box_says_why_it_didnt_add() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var page = new ProjectsViewModel(app.Services, myDay: true);
        page.MyTodosPart.NewTodo = "tomorrow at 3pm";
        page.MyTodosPart.AddTodoCommand.Execute(null);
        Assert.Equal(("tomorrow at 3pm", "Say what the task is, as well as when."), (page.MyTodosPart.NewTodo, page.MyTodosPart.MyMessage));
        page.MyTodosPart.NewTodo = "Phone the bank tomorrow at 3pm";
        page.MyTodosPart.AddTodoCommand.Execute(null);
        Assert.Equal(("", ""), (page.MyTodosPart.NewTodo, page.MyTodosPart.MyMessage));
    });

    [Fact] // P81
    public Task A_repeating_task_ticked_outside_its_project_says_when_it_is_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var said = new List<string>();
        services.ShowNote = (title, text, _) => said.Add(title + " " + text);
        var (_, task) = Task(services, "Backups", t => t with { Due = Today, Repeat = TaskRepeat.Weekly });
        TaskTicks.Tick(services, task.Id, true);
        Assert.NotNull(services.Projects.GetTask(task.Id)!.BackOn);
        Assert.Contains(said, s => s.Contains("Back on", StringComparison.Ordinal));
        Assert.True(services.UndoLast());
        var back = services.Projects.GetTask(task.Id)!;
        Assert.Equal((false, Today, null), (back.Done, back.Due!.Value, back.BackOn));
    });

    [Fact] // P82
    public Task The_matrix_stays_when_something_changes_elsewhere_and_is_there_again() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (project, task) = Task(app.Services, "Homepage");
        var page = new ProjectsViewModel(app.Services);
        page.Show(project);
        page.MatrixViewCommand.Execute(null);
        page.Refresh();
        Assert.True(page.IsMatrix);
        var again = new ProjectsViewModel(app.Services);
        again.Show(project);
        Assert.True(again.IsMatrix);
        Assert.Contains(again.MatrixBoxes, b => b.Tasks.Any(t => t.Task.Id == task.Id));
    });

    [Fact] // P83
    public Task A_task_half_typed_on_a_day_stays_and_its_time_is_read() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (project, task) = Task(app.Services, "Homepage", t => t with { Due = Today });
        var page = new ProjectsViewModel(app.Services);
        page.Show(project);
        page.CalendarViewCommand.Execute(null);
        var cell = page.TimelinePart.CalendarCells.Single(c => c.Day == Today);
        cell.NewTitle = "Call Sam at 3pm";
        app.Services.Projects.ChangeTask(task.Id, t => t with { Title = "Home page" });
        page.Refresh();
        Assert.Same(cell, page.TimelinePart.CalendarCells.Single(c => c.Day == Today));
        Assert.Equal(("Call Sam at 3pm", "Home page"), (cell.NewTitle, Assert.Single(cell.Tasks).Task.Title));
        cell.AddCommand.Execute(null);
        var added = app.Services.Projects.AllTasks(project.Id).Single(t => t.Id != task.Id);
        Assert.Equal(("Call Sam", Today, new TimeOnly(15, 0)), (added.Title, added.Due!.Value, added.DueTime!.Value));
        Assert.Equal(2, cell.Tasks.Count);
    });

    [Fact] // P84
    public Task A_comment_being_written_is_back_after_an_earlier_one_is_changed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (_, task) = Task(app.Services, "Homepage");
        var page = new ProjectsViewModel(app.Services);
        page.OpenTaskById(task.Id);
        var pane = page.Detail!;
        pane.NewComment = "First draft is in";
        pane.PostCommentCommand.Execute(null);
        pane.NewComment = "And the second";
        pane.EditComment(pane.Feed.Single(f => f.IsMine));
        Assert.Equal("First draft is in", pane.NewComment);
        pane.CancelEditCommand.Execute(null);
        Assert.Equal("And the second", pane.NewComment);
        pane.EditComment(pane.Feed.Single(f => f.IsMine));
        pane.NewComment = "First draft is in the folder";
        pane.PostCommentCommand.Execute(null);
        Assert.Equal(("And the second", null), (pane.NewComment, pane.EditingCommentId));
        pane.PostCommentCommand.Execute(null);
        Assert.Equal("", pane.NewComment);
    });

    [Fact] // P85
    public Task Someone_on_the_project_already_isnt_made_a_contact_again() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        services.Contacts.Save(new Person { Id = "p", Name = "Thandi Mokoena" });
        var (project, _) = Task(services, "Homepage");
        services.Projects.Change(project.Id, p => ProjectPeople.Add(p, "p", "Owner", true));
        var page = new ProjectsViewModel(services);
        page.Show(services.Projects.Get(project.Id)!);
        page.PeoplePart.StartAddCommand.Execute(null);
        page.PeoplePart.NewPerson = "thandi mokoena";
        Assert.False(page.PeoplePart.IsNewContact);
        page.PeoplePart.AddCommand.Execute(null);
        Assert.Contains("already on this project", page.Message, StringComparison.Ordinal);
        Assert.Single(services.Contacts.List());
    });

    [Fact] // P86
    public Task My_days_matrix_says_what_it_leaves_out() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveTask(new TaskItem { Id = "t1", Title = "Phone the bank" });
        var page = new ProjectsViewModel(app.Services, myDay: true);
        page.MyDayMatrixCommand.Execute(null);
        Assert.StartsWith("1 of your own to-dos isn't in the boxes", page.MatrixLeavesOut, StringComparison.Ordinal);
        page.MyDayListCommand.Execute(null);
        Assert.Equal("", page.MatrixLeavesOut);
    });

    [Fact] // P75
    public Task A_reminders_card_goes_when_its_meeting_is_deleted() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Services.ShowWindowsNote = (_, _, _) => { };
        var now = new DateTime(2026, 11, 16, 13, 55, 0);
        app.Store.SaveEvent(new CalendarEvent { Id = "e1", Title = "Site visit", Date = DateOnly.FromDateTime(now), Start = new TimeOnly(14, 0) });
        app.Services.Settings.Diaries = app.Services.Settings.Diaries with { TheirZone = TimeZoneInfo.Local.Id };
        var main = new MainViewModel(app.Services);
        main.Remind(now);
        Assert.Single(main.ReminderCards);
        app.Store.DeleteEvent("e1");
        main.Remind(now.AddMinutes(1));
        Assert.Empty(main.ReminderCards);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    });

    [Fact] // P71
    public Task Nothing_is_put_in_a_google_diary_while_google_isnt_connected() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var google = new FakeGoogle();
        var services = google.Services(app);
        services.Secrets.Delete("google-sign-in");
        var entry = new CalendarEvent { Id = "e1", Title = "Handover", Date = Today, Start = new TimeOnly(9, 0), Calendar = "sam" };
        var (made, problem) = await services.GoogleDiaries.AddAsync([entry], ["thandi@karoo.example"], "Booked");
        Assert.Empty(made);
        Assert.StartsWith("Sam is kept in Google Calendar, and Google isn't connected", problem, StringComparison.Ordinal);
        Assert.Null(app.Store.GetEvent("e1"));
        Assert.Single((await services.GoogleDiaries.AddAsync([entry with { Calendar = "annelie" }], [], "Booked")).Made);
    });

    [Fact] // P69, P72
    public Task An_invite_that_began_long_ago_comes_in_from_today_on_with_undo() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var first = Today.AddDays(-7 * 60);
        var invite = new MeetingInvite { Title = "Stand-up", Date = first, Start = new TimeOnly(9, 0), Repeats = "FREQ=WEEKLY", InviteId = "standup" };
        CalendarEvent On(DateOnly day) => new() { Id = CalendarEvent.NewId(), Title = "Stand-up", Date = day, Start = new TimeOnly(9, 0), InviteId = "standup" };
        var (made, _) = await services.GoogleDiaries.PutInviteAsync(invite, [On(first), On(Today), On(Today.AddDays(7))], null, null);
        Assert.Equal([Today, Today.AddDays(7)], made.Select(e => e.Date));

        var (one, _) = await services.GoogleDiaries.PutInviteAsync(invite with { Repeats = null, InviteId = "once" }, [On(Today.AddDays(1)) with { InviteId = "once" }], null, null);
        Assert.True(services.UndoLast());
        Assert.Null(app.Store.GetEvent(one[0].Id));
        Assert.NotNull(app.Store.GetEvent(made[0].Id));
    });
}

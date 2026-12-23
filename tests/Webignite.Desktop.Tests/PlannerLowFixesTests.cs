using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The Low findings for Planner in the bug review, on the pages.</summary>
public sealed class PlannerLowFixesTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static DiaryPageViewModel PageFor(DiaryViewModel diary, DateOnly day) => diary.Left.Date == day ? diary.Left : diary.Right;

    private static (Project Project, ProjectTask Task) Task(AppServices services, string title, Func<ProjectTask, ProjectTask>? with = null, string? clientId = null)
    {
        var project = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Bosveld website", ClientId = clientId, HourlyRate = clientId is null ? null : 900 }).Saved!;
        var task = new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = title };
        return (project, services.Projects.AddTask(with?.Invoke(task) ?? task).Saved!);
    }

    [Fact] // P28
    public Task What_is_half_typed_in_the_diary_is_there_again_after_turning_the_pages() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var diary = new DiaryViewModel(app.Services);
        PageFor(diary, Today).NewTodo = "Phone the bank";
        PageFor(diary, Today).Lines.Single(l => l.Hour.Hour == 9).NewText = "Stand-up";

        diary.NextPagesCommand.Execute(null);
        Assert.Equal("", diary.Left.NewTodo + diary.Right.NewTodo);
        Assert.True(diary.HoldsWork);
        diary.Refresh();
        diary.GoToTodayCommand.Execute(null);
        var page = PageFor(diary, Today);
        Assert.Equal(("Phone the bank", "Stand-up"), (page.NewTodo, page.Lines.Single(l => l.Hour.Hour == 9).NewText));

        // Writing one in leaves the other as typed.
        page.AddTodoCommand.Execute(null);
        page = PageFor(diary, Today);
        Assert.Equal(("", "Stand-up"), (page.NewTodo, page.Lines.Single(l => l.Hour.Hour == 9).NewText));
        page.Lines.Single(l => l.Hour.Hour == 9).AddCommand.Execute(null);
        Assert.False(diary.HoldsWork);
    });

    [Fact] // P31, P33
    public Task A_to_do_ticked_in_the_diary_tells_the_other_pages_and_can_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var told = 0;
        services.RepliesChanged += () => told++;
        var diary = new DiaryViewModel(services);
        PageFor(diary, Today).NewTodo = "Phone the bank";
        PageFor(diary, Today).AddTodoCommand.Execute(null);
        Assert.Equal(1, told);

        PageFor(diary, Today).Untimed.Single(e => e.Title == "Phone the bank").IsDone = true;
        Assert.True(app.Store.ListTasks().Single().Done);
        Assert.Equal(2, told);
        Assert.True(services.UndoLast());
        Assert.False(app.Store.ListTasks().Single().Done);

        var line = PageFor(diary, Today).Lines[0];
        line.NewText = "23:30 Server move";
        line.AddCommand.Execute(null);
        Assert.Equal(new TimeOnly(23, 59), app.Store.ListEvents(Today, Today).Single().End);
    });

    [Fact] // P28
    public Task What_is_half_typed_on_a_day_of_the_week_survives_a_refresh_and_another_week() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        var week = new PlannerViewModel(app.Services);
        week.Days[2].StartAddingCommand.Execute(null);
        week.Days[2].NewTask = "Call Sam";
        week.Refresh();
        Assert.Equal((true, "Call Sam"), (week.Days[2].IsAdding, week.Days[2].NewTask));

        week.NextWeekCommand.Execute(null);
        Assert.True(week.HoldsWork);
        Assert.DoesNotContain(week.Days, d => d.IsAdding);
        week.PreviousWeekCommand.Execute(null);
        week.Days[2].AddCommand.Execute(null);
        Assert.Equal(("Call Sam", Today.AddDays(2)), (app.Store.ListTasks().Single().Title, app.Store.ListTasks().Single().Due));
        Assert.False(week.HoldsWork);
        Assert.False(week.Days[2].IsAdding);
    });

    [Fact] // P28, P30
    public Task A_click_beside_the_tasks_drawer_keeps_what_is_typed_and_undo_puts_the_time_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        services.ShowNote = (_, _, _) => { };
        app.Store.SaveTask(new TaskItem { Id = "t", Title = "Phone the bank", Due = Today, DueTime = new(14, 0) });
        var closed = 0;
        using var drawer = new TasksDrawerPart(services, () => closed++);

        drawer.Add();
        drawer.Adding!.Title = "Order paper";
        drawer.ClickedAway();
        Assert.Equal((0, "Save it or Cancel first."), (closed, drawer.Adding!.Problem));
        drawer.Back();
        drawer.Edit(drawer.OnDay.Single());
        drawer.Editing!.Notes = "Ask for Lerato";
        drawer.ClickedAway();
        Assert.Equal((0, "Save it or Cancel first."), (closed, drawer.Editing!.Problem));
        drawer.Back();

        drawer.SetDue(drawer.OnDay.Single().Task, null);
        Assert.Null(app.Store.ListTasks().Single().DueTime);
        Assert.True(services.UndoLast());
        Assert.Equal((Today, new TimeOnly(14, 0)), (app.Store.ListTasks().Single().Due, app.Store.ListTasks().Single().DueTime));

        // With nothing typed the click closes it, a panel open or not.
        drawer.Add();
        drawer.ClickedAway();
        Assert.Equal(1, closed);
    });

    [Fact] // P25
    public Task A_time_typed_with_a_to_do_is_its_time_and_the_note_says_what_was_left_out() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var notes = new List<string>();
        services.ShowNote = (title, _, _) => notes.Add(title);
        Assert.Equal((true, null), TypedTasks.Add(services, $"Call the bank tomorrow at 3pm @{services.Team().Partner!.Name} !", null));

        var todo = app.Store.ListTasks().Single();
        Assert.Equal(("Call the bank", Today.AddDays(1), new TimeOnly(15, 0)), (todo.Title, todo.Due!.Value, todo.DueTime!.Value));
        Assert.Contains("isn't given to", Assert.Single(notes), StringComparison.Ordinal);
    });

    [Fact] // P16
    public Task A_timer_started_on_a_clients_project_task_goes_under_that_project_at_its_rate() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        services.ShowNote = (_, _, _) => { };
        app.Store.SaveClient(new Client { Id = "c", Name = "Bosveld", HourlyRate = 650 });
        var (project, task) = Task(services, "Homepage", clientId: "c");
        using var page = new ProjectsViewModel(services);
        page.StartTimer(task);

        var running = services.Timer.Running!;
        Assert.Equal(("c", project.Id), (running.ClientId, running.ProjectId));
        var entry = new Webignite.Core.Time.TimeEntry { Id = "e", Date = Today, Minutes = 60, ClientId = running.ClientId, ProjectId = running.ProjectId };
        Assert.Equal(900, Webignite.Core.Time.TimeRules.Rate(entry, services.Clients.ForTime()));
    });

    [Fact] // P19, P20
    public Task An_emptied_title_does_not_hold_up_the_notes_and_a_comment_that_cannot_be_saved_stays_typed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        services.ShowNote = (_, _, _) => { };
        var (_, task) = Task(services, "Homepage");
        using var page = new ProjectsViewModel(services);
        page.OpenTaskById(task.Id);
        var pane = page.Detail!;

        pane.TagsText = "copy";
        pane.Title = "";
        pane.SaveTyped();
        var saved = services.Projects.GetTask(task.Id)!;
        Assert.Equal("Homepage", saved.Title);
        Assert.Equal(["copy"], saved.Tags);
        Assert.Equal("Give the task a title.", pane.Problem);
        pane.Title = "Homepage copy";
        pane.SaveTyped();
        Assert.Equal("Homepage copy", services.Projects.GetTask(task.Id)!.Title);

        pane.NewComment = "First draft is in";
        pane.PostCommentCommand.Execute(null);
        pane.EditComment(pane.Feed.Single(f => f.IsMine));
        services.Projects.DeleteComment(pane.EditingCommentId!);
        pane.NewComment = "First draft is in the folder";
        pane.PostCommentCommand.Execute(null);
        Assert.Equal("First draft is in the folder", pane.NewComment);
        Assert.StartsWith("That comment is gone", pane.Problem, StringComparison.Ordinal);
    });

    [Fact] // P23
    public Task Replacing_a_template_can_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        services.ShowNote = (_, _, _) => { };
        var (project, _) = Task(services, "Homepage");
        using var page = new ProjectsViewModel(services);
        page.OpenProject(project.Id);
        page.SaveAsTemplateCommand.Execute(null);
        var first = Assert.Single(page.Templates);
        services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Launch" });
        page.SaveAsTemplateCommand.Execute(null);
        Assert.Equal(2, Assert.Single(page.Templates).Tasks.Count);

        Assert.True(services.UndoLast());
        Assert.Equal((first.Id, 1), (Assert.Single(page.Templates).Id, page.Templates[0].Tasks.Count));
    });

    [Fact] // P32
    public void A_renewal_in_the_diary_opens() => Assert.True(AgendaLinks.HasLink(AgendaKind.Renewal));

    [Fact] // P27
    public Task The_agenda_goes_to_the_person_and_not_to_a_name_that_only_starts_the_same() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveContact(new Person { Id = "a", Name = "Samantha Botha", Emails = [new("work", "samantha@botha.co.za")] });
        app.Store.SaveContact(new Person { Id = "b", Name = "Sam Naidoo", Emails = [new("work", "sam@naidoo.co.za")] });
        Assert.Equal("Sam Naidoo", ContactRules.Called(app.Store.ListContacts(), "Sam")!.Name);
    });
}

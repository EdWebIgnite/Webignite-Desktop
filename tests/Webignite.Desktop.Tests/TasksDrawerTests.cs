using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The tasks drawer: a day's tasks to tick off, add, date, move, edit and remove without leaving the page.</summary>
public sealed class TasksDrawerTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static (AppServices Services, Project Project, TasksDrawerPart Drawer, List<int> Closed) Setup(TestApp app)
    {
        var services = app.Services;
        services.ShowNote = (_, _, _) => { };
        var project = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Bosveld website" }).Saved!;
        services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Homepage copy", Due = Today, AssignedTo = services.Me().Id });
        app.Store.SaveTask(new TaskItem { Id = TaskItem.NewId(), Title = "Phone the bank", Due = Today });
        app.Store.SaveTask(new TaskItem { Id = TaskItem.NewId(), Title = "Late invoice check", Due = Today.AddDays(-1) });
        var closed = new List<int>();
        return (services, project, new TasksDrawerPart(services, () => closed.Add(1)), closed);
    }

    [Fact]
    public Task Today_shows_its_tasks_and_the_late_ones_and_other_days_are_a_click_away() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (_, _, drawer, _) = Setup(app);

        Assert.Equal(("Today", "2 tasks, 1 late"), (drawer.DayTitle, drawer.Summary));
        Assert.Equal(["Homepage copy", "Phone the bank"], drawer.OnDay.Select(r => r.Title));
        Assert.Equal(["Bosveld website", "My tasks"], drawer.OnDay.Select(r => r.Line));
        Assert.Equal("Late invoice check", Assert.Single(drawer.Late).Title);

        drawer.NextDayCommand.Execute(null);
        Assert.Equal(("Tomorrow", "Nothing due on this day."), (drawer.DayTitle, drawer.Summary));
        Assert.True(drawer.IsEmpty);
        drawer.GoToTodayCommand.Execute(null);
        Assert.True(drawer.IsToday);
        drawer.Dispose();
    });

    [Fact]
    public Task Ticking_and_dating_and_removing_change_the_task_where_it_lives() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (services, project, drawer, _) = Setup(app);

        drawer.OnDay.Single(r => r.Title == "Homepage copy").Done = true;
        Assert.True(services.Projects.AllTasks(project.Id).Single().Done);

        var bank = drawer.OnDay.Single(r => r.Title == "Phone the bank");
        Click(drawer.MenuFor(bank), "Due", "Tomorrow");
        Assert.Equal(Today.AddDays(1), app.Store.ListTasks().Single(t => t.Title == "Phone the bank").Due);
        Assert.DoesNotContain(drawer.OnDay, r => r.Title == "Phone the bank");
        Assert.True(services.UndoLast());
        Assert.Equal(Today, app.Store.ListTasks().Single(t => t.Title == "Phone the bank").Due);

        drawer.Refresh();
        Click(drawer.MenuFor(drawer.OnDay.Single(r => r.Title == "Phone the bank")), "Remove the task");
        Assert.DoesNotContain(app.Store.ListTasks(), t => t.Title == "Phone the bank");
        Assert.True(services.UndoLast());
        Assert.Contains(app.Store.ListTasks(), t => t.Title == "Phone the bank");
        drawer.Dispose();
    });

    [Fact]
    public Task Adding_uses_new_task_for_the_day_shown_and_esc_closes_inside_first() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (_, project, drawer, closed) = Setup(app);
        drawer.NextDayCommand.Execute(null);

        drawer.Add();
        var adding = Assert.IsType<NewTaskPart>(drawer.Adding);
        Assert.Equal(Today.AddDays(1).ToDateTime(TimeOnly.MinValue), adding.Due);
        Assert.False(drawer.IsListing);
        adding.Title = "Send the sitemap";
        adding.Place = adding.Places.Single(p => p.ProjectId == project.Id);
        adding.SaveCommand.Execute(null);

        Assert.Null(drawer.Adding);
        Assert.Equal(["Send the sitemap"], drawer.OnDay.Select(r => r.Title));

        drawer.Add();
        drawer.Back();
        Assert.Null(drawer.Adding);
        Assert.Empty(closed);
        drawer.Back();
        Assert.Single(closed);
        drawer.Dispose();
    });

    [Fact]
    public Task Edit_details_changes_the_words_and_moves_a_todo_into_a_project() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (services, project, drawer, _) = Setup(app);

        drawer.OnDay.Single(r => r.Title == "Phone the bank").EditCommand.Execute(null);
        var editor = Assert.IsType<DrawerTaskEditor>(drawer.Editing);
        Assert.Equal("My tasks", editor.Place.Name);
        editor.Title = "Phone the bank about the card";
        editor.Notes = "Before 16:00";
        editor.Place = editor.Places.Single(p => p.ProjectId == project.Id);
        editor.SaveCommand.Execute(null);

        Assert.Null(drawer.Editing);
        Assert.DoesNotContain(app.Store.ListTasks(), t => t.Title.StartsWith("Phone the bank", StringComparison.Ordinal));
        var moved = services.Projects.AllTasks(project.Id).Single(t => t.Title == "Phone the bank about the card");
        Assert.Equal(("Before 16:00", Today), (moved.Notes, moved.Due));
        Assert.Contains(drawer.OnDay, r => r.Title == "Phone the bank about the card" && r.Line == "Bosveld website");
        drawer.Dispose();
    });

    [Fact]
    public Task The_main_window_makes_the_drawer_when_opened_and_lets_it_go_when_closed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);

        Assert.True(main.ShowTasksButton);
        main.OpenTasksDrawerCommand.Execute(null);
        var drawer = Assert.IsType<TasksDrawerPart>(main.TasksDrawer);
        Assert.False(main.ShowTasksButton);
        drawer.CloseCommand.Execute(null);
        Assert.Null(main.TasksDrawer);
        Assert.True(main.ShowTasksButton);
    });

    private static void Click(IReadOnlyList<MenuLine> lines, params string[] path)
    {
        var line = lines.Single(l => l.Header == path[0]);
        foreach (var next in path.Skip(1))
            line = line.Items.Single(l => l.Header == next);
        line.Run!();
    }
}

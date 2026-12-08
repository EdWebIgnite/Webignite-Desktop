using Webignite.Core.Clients;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

public sealed class NewTasksTests
{
    private static readonly Client Bosveld = new() { Id = "c1", Name = "Bosveld Builders" };
    private static readonly Client Karoo = new() { Id = "c2", Name = "Karoo Coffee" };
    private static readonly DateOnly Today = new(2026, 12, 8);

    private static Project P(string id, string name, string? client = null, ProjectStatus status = ProjectStatus.Active, double order = 0) =>
        new() { Id = id, Name = name, ClientId = client, Status = status, Order = order };

    [Fact]
    public void My_tasks_comes_first_then_the_clients_projects_then_the_rest_and_done_ones_are_left_out()
    {
        Project[] projects = [P("p1", "Admin", order: 1), P("p2", "Bosveld website", "c1", order: 2), P("p3", "Old job", "c1", ProjectStatus.Done, 3),
            P("p4", "Karoo shop", "c2", ProjectStatus.OnHold, 4)];

        var places = NewTasks.Places(projects, [Bosveld, Karoo], clientId: "c1");

        Assert.Equal(["My tasks", "Bosveld website", "Admin", "Karoo shop"], places.Select(p => p.Name));
        Assert.Equal("Project · Bosveld Builders", places[1].Detail);
        Assert.Equal("Project · Karoo Coffee · On hold", places[3].Detail);
        Assert.True(places[0].IsMyTasks);
    }

    [Fact]
    public void The_clients_only_project_is_picked_for_a_task_about_them()
    {
        Project[] projects = [P("p1", "Admin"), P("p2", "Bosveld website", "c1")];
        var places = NewTasks.Places(projects, [Bosveld], "c1");

        var place = NewTasks.Suggest(new TaskStart { Title = "Call back", ClientId = "c1" }, places, projects);

        Assert.Equal("p2", place.ProjectId);
    }

    [Fact]
    public void With_two_projects_for_the_client_it_goes_to_my_tasks_until_one_is_picked()
    {
        Project[] projects = [P("p1", "Bosveld website", "c1"), P("p2", "Bosveld hosting", "c1")];
        var places = NewTasks.Places(projects, [Bosveld], "c1");

        var place = NewTasks.Suggest(new TaskStart { Title = "Call back", ClientId = "c1" }, places, projects);

        Assert.True(place.IsMyTasks);
    }

    [Fact]
    public void The_project_it_was_asked_from_wins_and_no_client_means_my_tasks()
    {
        Project[] projects = [P("p1", "Admin"), P("p2", "Bosveld website", "c1")];
        var places = NewTasks.Places(projects, [Bosveld]);

        Assert.Equal("p1", NewTasks.Suggest(new TaskStart { ProjectId = "p1", ClientId = "c1" }, places, projects).ProjectId);
        Assert.True(NewTasks.Suggest(new TaskStart(), places, projects).IsMyTasks);
    }

    [Fact]
    public void A_project_task_links_its_mail_and_is_given_to_me_and_a_todo_keeps_the_client_by_name()
    {
        var mail = new TaskMail("acc", "INBOX", 12, "<m@x>", "Site down", "Thandi", DateTimeOffset.UnixEpoch);
        var start = new TaskStart { ClientId = "c1", Customer = "Bosveld Builders", Mail = mail, DocumentId = "d1" };

        var task = NewTasks.ToProjectTask(start, "  Fix the site ", Today, " ", "p2", "me", "t1");
        var todo = NewTasks.ToTodo(start, "Fix the site", Today, "Look at hosting", DateTimeOffset.UnixEpoch, "t2");

        Assert.Equal(("Fix the site", "p2", "me", "c1", "d1", ""), (task.Title, task.ProjectId, task.AssignedTo, task.ClientId, task.DocumentId, task.Notes));
        Assert.Same(mail, task.Mail);
        Assert.Equal(("Fix the site", "Bosveld Builders", "Look at hosting", Today), (todo.Title, todo.Customer, todo.Notes, todo.Due));
    }

    [Fact]
    public void The_note_says_where_it_went_and_when_it_is_due()
    {
        Assert.Equal("Added Call Thandi to My tasks", NewTasks.Said("Call Thandi ", null, TaskPlace.MyTasks, Today));
        Assert.Equal("Added Call Thandi to Bosveld website, due tomorrow",
            NewTasks.Said("Call Thandi", Today.AddDays(1), new TaskPlace("p2", "Bosveld website", ""), Today));
        Assert.Equal("Say what the task is.", NewTasks.Problem("  "));
        Assert.Null(NewTasks.Problem("Call"));
    }

    [Fact]
    public void Only_a_plain_task_can_move_to_my_tasks_and_it_keeps_its_mail_in_the_notes()
    {
        var mail = new TaskMail("acc", "INBOX", 12, null, "Site down", "Thandi", DateTimeOffset.UnixEpoch);
        var task = new ProjectTask { Id = "t1", ProjectId = "p2", Title = "Fix", Notes = "Check DNS", Due = Today, Mail = mail };

        Assert.Null(NewTasks.CannotMoveToMyTasks(task, false, false));
        Assert.NotNull(NewTasks.CannotMoveToMyTasks(task with { ParentId = "t0" }, false, false));
        Assert.NotNull(NewTasks.CannotMoveToMyTasks(task, true, false));
        Assert.NotNull(NewTasks.CannotMoveToMyTasks(task, false, true));
        Assert.NotNull(NewTasks.CannotMoveToMyTasks(task with { Repeat = TaskRepeat.Weekly }, false, false));
        Assert.NotNull(NewTasks.CannotMoveToMyTasks(task with { Attachments = [new TaskAttachment("a", "x.pdf", 1, DateTimeOffset.UnixEpoch, "me")] }, false, false));

        var todo = NewTasks.ToTodo(task, "Bosveld Builders", DateTimeOffset.UnixEpoch, "n1");

        Assert.Equal(("Fix", Today, "Bosveld Builders"), (todo.Title, todo.Due, todo.Customer));
        Assert.Equal("Check DNS\nMail from Thandi: \"Site down\".", todo.Notes);
    }
}

public sealed class ClientOpenTasksTests
{
    [Fact]
    public void A_clients_page_lists_open_tasks_in_their_projects_and_tasks_naming_them_elsewhere()
    {
        Project[] projects =
        [
            new() { Id = "p1", Name = "Bosveld website", ClientId = "c1" },
            new() { Id = "p2", Name = "Admin" },
            new() { Id = "p3", Name = "Old job", ClientId = "c1", Status = ProjectStatus.Done },
        ];
        ProjectTask[] tasks =
        [
            new() { Id = "t1", ProjectId = "p1", Title = "Homepage", Due = new DateOnly(2026, 12, 10) },
            new() { Id = "t2", ProjectId = "p2", Title = "Call Bosveld", ClientId = "c1", Due = new DateOnly(2026, 12, 9) },
            new() { Id = "t3", ProjectId = "p1", Title = "Done already", Done = true },
            new() { Id = "t4", ProjectId = "p3", Title = "In a done project" },
            new() { Id = "t5", ProjectId = "p1", Title = "For another client", ClientId = "c2" },
            new() { Id = "t6", ProjectId = "p2", Title = "Nothing to do with them" },
            new() { Id = "t7", ProjectId = "p1", Title = "Some day" },
        ];

        var open = Webignite.Core.Clients.ClientPlanner.OpenTasks(projects, tasks, "c1");

        Assert.Equal(["t2", "t1", "t7"], open.Select(x => x.Task.Id));
        Assert.Equal("Admin", open[0].Project.Name);
    }
}

public sealed class TaskDaysTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);

    [Fact]
    public void A_day_lists_my_todos_and_my_project_tasks_due_then_and_today_adds_the_late_ones()
    {
        Project[] projects = [new() { Id = "p1", Name = "Bosveld website" }, new() { Id = "p2", Name = "Old", Status = ProjectStatus.Done }];
        TaskItem[] todos =
        [
            new() { Id = "a", Title = "Phone the bank", Due = Today },
            new() { Id = "b", Title = "Late one", Due = Today.AddDays(-2) },
            new() { Id = "c", Title = "Done", Due = Today, Done = true },
            new() { Id = "d", Title = "No date" },
        ];
        ProjectTask[] tasks =
        [
            new() { Id = "t1", ProjectId = "p1", Title = "Homepage", Due = Today, DueTime = new TimeOnly(9, 0) },
            new() { Id = "t2", ProjectId = "p1", Title = "Jaco's", Due = Today, AssignedTo = "jaco" },
            new() { Id = "t3", ProjectId = "p2", Title = "In a done project", Due = Today },
            new() { Id = "t4", ProjectId = "p1", Title = "Mine tomorrow", Due = Today.AddDays(1), AssignedTo = "me" },
        ];

        var (late, onDay) = TaskDays.For(Today, Today, todos, tasks, projects, "me");

        Assert.Equal(["Homepage", "Phone the bank"], onDay.Select(t => t.Title));
        Assert.Equal(["Bosveld website", "My tasks"], onDay.Select(t => t.Where));
        Assert.Equal(["Late one"], late.Select(t => t.Title));

        var (lateTomorrow, tomorrow) = TaskDays.For(Today.AddDays(1), Today, todos, tasks, projects, "me");
        Assert.Empty(lateTomorrow);
        Assert.Equal(["Mine tomorrow"], tomorrow.Select(t => t.Title));
    }

    [Fact]
    public void The_summary_counts_what_is_due_and_late()
    {
        Assert.Equal("Nothing due today.", TaskDays.Summary(0, 0, true));
        Assert.Equal("Nothing due on this day.", TaskDays.Summary(0, 0, false));
        Assert.Equal("1 task", TaskDays.Summary(1, 0, true));
        Assert.Equal("3 tasks, 2 late", TaskDays.Summary(3, 2, true));
    }
}

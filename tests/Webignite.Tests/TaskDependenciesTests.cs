using Webignite.Core.Projects;

namespace Webignite.Tests;

public class TaskDependenciesTests
{
    private static ProjectTask Task(string id, double order = 0, bool done = false, string project = "p", params string[] blockedBy) =>
        new() { Id = id, ProjectId = project, Title = id, Order = order, Done = done, BlockedBy = blockedBy };

    private static readonly Project[] Projects =
        [new() { Id = "p", Name = "Website", Shared = true }, new() { Id = "brochure", Name = "Brochure", Shared = true }, new() { Id = "own", Name = "My own" }];

    [Fact]
    public void A_task_waits_on_others_and_the_others_show_what_they_hold_up()
    {
        var wireframes = Task("Wireframes", 1, done: true);
        var copy = Task("Copy", 2);
        var build = Task("Build", 3, blockedBy: ["Wireframes", "Copy", "Gone"]);
        var tasks = new[] { wireframes, copy, build };
        Assert.Equal(["Wireframes", "Copy"], TaskDependencies.BlockedBy(build, tasks).Select(t => t.Id));
        Assert.Equal(["Build"], TaskDependencies.Blocking(copy, tasks).Select(t => t.Id));
        Assert.True(TaskDependencies.IsWaiting(build, tasks));
        Assert.Equal("Copy", TaskDependencies.WaitingOn(build, tasks));
        Assert.False(TaskDependencies.IsWaiting(build, [wireframes, copy with { Done = true }, build]));
    }

    [Fact]
    public void A_task_cant_wait_on_itself_twice_on_one_or_round_in_a_circle()
    {
        var a = Task("A", 1);
        var b = Task("B", 2, blockedBy: ["A"]);
        var c = Task("C", 3, blockedBy: ["B"]);
        var other = Task("Elsewhere", 4, project: "q");
        var tasks = new[] { a, b, c, other };
        Assert.Contains("itself", TaskDependencies.Problem(a, "A", tasks, Projects));
        Assert.Contains("already waiting on that", TaskDependencies.Problem(b, "A", tasks, Projects));
        Assert.Contains("this one can't", TaskDependencies.Problem(a, "C", tasks, Projects));
        Assert.Contains("isn't there any more", TaskDependencies.Problem(a, "Gone", tasks, Projects));
        Assert.Equal("", TaskDependencies.Problem(c, "A", tasks, Projects));
        Assert.Equal(["A"], TaskDependencies.Choices(c, tasks, Projects).Select(t => t.Id));
        Assert.Empty(TaskDependencies.Choices(a, tasks, Projects));
    }

    [Fact]
    public void Adding_and_taking_off_keeps_each_once()
    {
        var task = TaskDependencies.Add(TaskDependencies.Add(Task("Build"), "Copy"), "Copy");
        Assert.Equal(["Copy"], task.BlockedBy);
        Assert.Empty(TaskDependencies.Remove(task, "Copy").BlockedBy);
    }

    [Fact]
    public void A_task_moved_keeps_its_links_unless_a_shared_task_would_wait_on_one_only_on_this_PC()
    {
        var brief = Task("Brief", 1);
        var build = Task("Build", 2, blockedBy: ["Brief"]);
        var pages = Task("Pages", 1, blockedBy: ["Brief"]) with { ParentId = "Build" };
        var launch = Task("Launch", 3, blockedBy: ["Pages", "Brief", "Build"]);
        var tasks = new[] { brief, build, pages, launch };
        var going = TaskDependencies.Going(build, tasks);
        Assert.Equal(["Build", "Pages"], going.Order());
        // A subtask moved on its own goes alone.
        Assert.Equal(["Pages"], TaskDependencies.Going(pages, tasks).Order());

        // Both projects shared, or both only here: nothing changes.
        Assert.All(tasks, t => Assert.Same(t, TaskDependencies.Unhooked(t, going, toShared: true, _ => true)));
        Assert.All(tasks, t => Assert.Same(t, TaskDependencies.Unhooked(t, going, toShared: false, _ => false)));
        // From a shared project to one only here: what stays behind stops waiting on it, and it may still wait.
        Assert.Equal(["Brief"], TaskDependencies.Unhooked(launch, going, toShared: false, _ => true).BlockedBy);
        Assert.Same(build, TaskDependencies.Unhooked(build, going, toShared: false, _ => true));
        // The other way round: it stops waiting on what stays here, and what stays may wait on it.
        Assert.Empty(TaskDependencies.Unhooked(build, going, toShared: true, _ => false).BlockedBy);
        Assert.Same(launch, TaskDependencies.Unhooked(launch, going, toShared: true, _ => false));
    }

    [Fact]
    public void A_task_waits_on_one_in_another_project_and_says_which()
    {
        var copy = Task("Copy", project: "brochure");
        var print = Task("Print", project: "own");
        var build = Task("Build", blockedBy: ["Copy"]);
        var tasks = new[] { copy, print, build };
        string? Name(string id) => Projects.FirstOrDefault(p => p.Id == id)?.Name;
        Assert.Equal("Copy (Brochure)", TaskDependencies.WaitingOn(build, tasks, Name));
        Assert.Equal(["Build"], TaskDependencies.Blocking(copy, tasks).Select(t => t.Id));
        // Given its own project's tasks only, as with the feature off, the link doesn't show.
        Assert.False(TaskDependencies.IsWaiting(build, [build]));
        // Round in a circle, across projects.
        Assert.Contains("this one can't", TaskDependencies.Problem(copy, "Build", tasks, Projects));
        // Your partner can't see what is only on this PC.
        Assert.Contains("Share My own first", TaskDependencies.Problem(build, "Print", tasks, Projects));
        Assert.Equal("", TaskDependencies.Problem(print, "Build", tasks, Projects));
    }

    [Fact]
    public void Choices_give_its_own_project_first_then_open_tasks_elsewhere_found_by_either_name()
    {
        var build = Task("Build", 1);
        var tasks = new[] { build, Task("Wireframes", 2, done: true), Task("Copy", 1, project: "brochure"), Task("Old copy", 2, done: true, project: "brochure"), Task("Print", project: "own"), Task("Lost", project: "gone") };
        Assert.Equal(["Wireframes", "Copy"], TaskDependencies.Choices(build, tasks, Projects).Select(t => t.Id));
        Assert.Equal(["Copy"], TaskDependencies.Choices(build, tasks, Projects, "broch cop").Select(t => t.Id));
        Assert.Equal(["Build", "Copy"], TaskDependencies.Choices(Task("Print", project: "own"), tasks, Projects).Select(t => t.Id));
    }

    [Fact]
    public void A_circle_the_two_PCs_make_across_projects_is_read_with_one_link_left_out()
    {
        var a = Task("A", blockedBy: ["B"]);
        var b = Task("B", project: "brochure", blockedBy: ["A"]);
        Assert.Equal(1, TaskDependencies.BlockedBy(a, [a, b]).Count + TaskDependencies.BlockedBy(b, [a, b]).Count);
        Assert.Equal(TaskDependencies.BlockedBy(a, [a, b]).Select(t => t.Id), TaskDependencies.BlockedBy(a, [b, a]).Select(t => t.Id));
    }
}

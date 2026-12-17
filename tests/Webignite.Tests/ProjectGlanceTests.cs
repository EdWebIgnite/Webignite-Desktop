using Webignite.Core.Projects;

namespace Webignite.Tests;

/// <summary>All projects at a glance: which projects it lists, what each row says, and its sorting, filters and groups.</summary>
public sealed class ProjectGlanceTests
{
    private static readonly DateOnly Today = new(2026, 12, 17);
    private static readonly DateTimeOffset Noon = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Team = ["me", "jaco"];

    private static Project Project(string id, string name, string? client = null, ProjectHealth health = ProjectHealth.None, DateOnly? due = null) =>
        new() { Id = id, Name = name, ClientId = client, Health = health, Due = due, Created = new Stamp("me", Noon) };

    private static ProjectTask Task(string id, string project, bool done = false, DateOnly? due = null, string? assigned = null, bool milestone = false, string? parent = null) =>
        new() { Id = id, ProjectId = project, Title = id, Done = done, Due = due, AssignedTo = assigned, Milestone = milestone, ParentId = parent };

    private static string Client(string? id) => id switch { "c1" => "Acme", "c2" => "Bramble", _ => "" };

    private static IReadOnlyList<GlanceRow> Rows(IEnumerable<Project> projects, params ProjectTask[] tasks) =>
        ProjectGlance.Rows(projects, tasks, Client, Team, Today);

    [Fact]
    public void Only_running_projects_are_listed()
    {
        var rows = Rows([
            Project("a", "Running"),
            Project("b", "Finished") with { Status = ProjectStatus.Done },
            Project("c", "Gone") with { Deleted = new Stamp("me", Noon) },
        ]);

        Assert.Equal(["Running"], rows.Select(r => r.Project.Name));
    }

    [Fact]
    public void A_row_has_the_next_milestone_progress_overdue_and_last_update()
    {
        var project = Project("a", "Site", "c1") with
        {
            Updates = [new StatusUpdate("u1", ProjectHealth.AtRisk, "Waiting", "me", Noon.AddDays(-3)), new StatusUpdate("u2", ProjectHealth.OnTrack, "Fine", "me", Noon.AddDays(-9))],
        };
        var row = Rows([project],
            Task("m1", "a", done: true, due: Today.AddDays(-5), milestone: true),
            Task("m2", "a", due: Today.AddDays(4), milestone: true),
            Task("t1", "a", due: Today.AddDays(-1)),
            Task("t2", "a", due: Today.AddDays(-2)),
            Task("s1", "a", due: Today.AddDays(-2), parent: "t1"))[0];

        Assert.Equal("Acme", row.ClientName);
        Assert.Equal("m2", row.NextMilestone?.Id);
        // Subtasks don't count.
        Assert.Equal((1, 4, 2), (row.Progress.Done, row.Progress.Total, row.Overdue));
        Assert.Equal(Noon.AddDays(-3), row.LastUpdate);
        Assert.Equal("1 of 4", ProjectGlance.ProgressText(row.Progress));
        Assert.Equal("3 days ago", ProjectGlance.UpdatedText(row.LastUpdate, Today, TimeZoneInfo.Utc));
        Assert.Equal("None yet", ProjectGlance.UpdatedText(null, Today, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Whos_on_it_is_the_team_with_open_tasks_then_the_clients_people()
    {
        var project = Project("a", "Site") with
        {
            People = [new ProjectPerson { Id = "x", ContactId = "peter", Role = "Decision maker" }, new ProjectPerson { Id = "y", Role = "Finance" }],
        };
        var row = Rows([project],
            Task("t1", "a", assigned: "jaco"),
            Task("t2", "a", assigned: "jaco"),
            Task("t3", "a", done: true, assigned: "assistant"),
            Task("t4", "a", assigned: "assistant"))[0];

        // The assistant isn't on the team; an empty role slot isn't anyone.
        Assert.Equal(["me", "jaco"], row.Team);
        Assert.Equal(["peter"], row.ClientPeople);
    }

    [Fact]
    public void Status_sorts_worst_first_and_rows_with_nothing_go_last_either_way()
    {
        var rows = Rows([
            Project("a", "Alpha", health: ProjectHealth.OnTrack, due: Today.AddDays(10)),
            Project("b", "Bravo", health: ProjectHealth.OffTrack),
            Project("c", "Charlie", health: ProjectHealth.AtRisk, due: Today.AddDays(2)),
            Project("d", "Delta"),
        ]);

        Assert.Equal(["Bravo", "Charlie", "Alpha", "Delta"], ProjectGlance.Sorted(rows, GlanceSort.Status, false).Select(r => r.Project.Name));
        Assert.Equal(["Delta", "Alpha", "Charlie", "Bravo"], ProjectGlance.Sorted(rows, GlanceSort.Status, true).Select(r => r.Project.Name));
        Assert.Equal(["Charlie", "Alpha", "Bravo", "Delta"], ProjectGlance.Sorted(rows, GlanceSort.Due, false).Select(r => r.Project.Name));
        Assert.Equal(["Alpha", "Charlie", "Bravo", "Delta"], ProjectGlance.Sorted(rows, GlanceSort.Due, true).Select(r => r.Project.Name));
    }

    [Fact]
    public void Overdue_and_last_update_sort_the_way_they_are_read()
    {
        var rows = Rows([
                Project("a", "Alpha") with { Updates = [new StatusUpdate("u", ProjectHealth.OnTrack, "", "me", Noon.AddDays(-10))] },
                Project("b", "Bravo") with { Updates = [new StatusUpdate("u", ProjectHealth.OnTrack, "", "me", Noon.AddDays(-1))] },
                Project("c", "Charlie"),
            ],
            Task("t1", "a", due: Today.AddDays(-1)),
            Task("t2", "a", due: Today.AddDays(-1)),
            Task("t3", "c", due: Today.AddDays(-1)));

        Assert.Equal(["Alpha", "Charlie", "Bravo"], ProjectGlance.Sorted(rows, GlanceSort.Overdue, false).Select(r => r.Project.Name));
        Assert.Equal(["Bravo", "Alpha", "Charlie"], ProjectGlance.Sorted(rows, GlanceSort.Updated, false).Select(r => r.Project.Name));
        Assert.Equal(["Alpha", "Bravo", "Charlie"], ProjectGlance.Sorted(rows, GlanceSort.Updated, true).Select(r => r.Project.Name));
    }

    [Fact]
    public void Filters_narrow_the_rows()
    {
        var rows = Rows([
                Project("a", "Alpha", "c1", ProjectHealth.AtRisk) with { Shared = true },
                Project("b", "Bravo", "c2", ProjectHealth.AtRisk),
                Project("c", "Charlie", "c1", ProjectHealth.OnTrack),
            ],
            Task("t1", "c", due: Today.AddDays(-1)));

        string[] Names(GlanceSettings s) => [.. ProjectGlance.Filter(rows, s).Select(r => r.Project.Name)];

        Assert.Equal(["Alpha", "Bravo", "Charlie"], Names(new GlanceSettings()));
        Assert.Equal(["Alpha", "Charlie"], Names(new GlanceSettings { ClientId = "c1" }));
        Assert.Equal(["Alpha", "Bravo"], Names(new GlanceSettings { Health = ProjectHealth.AtRisk }));
        Assert.Equal(["Alpha"], Names(new GlanceSettings { Shared = GlanceShared.Shared }));
        Assert.Equal(["Bravo", "Charlie"], Names(new GlanceSettings { Shared = GlanceShared.Personal }));
        Assert.Equal(["Charlie"], Names(new GlanceSettings { OverdueOnly = true }));
        Assert.Equal(["Alpha"], Names(new GlanceSettings { ClientId = "c1", Health = ProjectHealth.AtRisk }));
        Assert.False(new GlanceSettings().IsFiltered);
        Assert.True(new GlanceSettings { OverdueOnly = true }.IsFiltered);
        Assert.Equal("1 of 3 projects", ProjectGlance.CountText(1, 3));
        Assert.Equal("3 projects", ProjectGlance.CountText(3, 3));
    }

    [Fact]
    public void Groups_by_status_go_worst_first_and_by_client_go_a_to_z_with_no_client_last()
    {
        var rows = Rows([
            Project("a", "Alpha", "c2", ProjectHealth.OnTrack),
            Project("b", "Bravo", null, ProjectHealth.OffTrack),
            Project("c", "Charlie", "c1"),
        ]);

        Assert.Equal(["Off track", "On track", "No status yet"], ProjectGlance.Groups(rows, GlanceGroup.Status).Select(g => g.Title));
        Assert.Equal(["Acme", "Bramble", "No client"], ProjectGlance.Groups(rows, GlanceGroup.Client).Select(g => g.Title));
        Assert.Equal([""], ProjectGlance.Groups(rows, GlanceGroup.None).Select(g => g.Title));
        Assert.Empty(ProjectGlance.Groups([], GlanceGroup.None));
    }
}

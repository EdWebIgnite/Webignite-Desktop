using System.Globalization;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

/// <summary>To-dos given to your partner: the hidden shared Everyday list, and what each of you sees.</summary>
public sealed class EverydayTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private static ProjectTask Task(string id, string by, string to, bool done = false, DateTimeOffset? doneAt = null, DateOnly? due = null) => new()
    {
        Id = id, ProjectId = Everyday.Id, Title = id, AssignedTo = to, Done = done, Due = due,
        Created = new Stamp(by, Now.AddDays(-10)),
        Fields = doneAt is { } at ? new Dictionary<string, Stamp> { ["done"] = new(to, at) } : new Dictionary<string, Stamp>(),
    };

    [Fact]
    public void It_is_shared_and_never_listed_as_a_project()
    {
        var everyday = Everyday.Make();
        Assert.True(everyday.Shared);
        Assert.Equal("everyday", everyday.Id);

        var listed = ProjectRules.Listed([everyday, new Project { Id = "site", Name = "Karoo site" }], showDone: true);
        Assert.Equal(["site"], listed.Select(p => p.Id));
        Assert.Equal(["site"], Everyday.Hidden([everyday, new Project { Id = "site", Name = "Karoo site" }]).Select(p => p.Id));
    }

    [Fact]
    public void A_given_to_do_keeps_its_details_and_goes_to_the_partner()
    {
        var todo = new TaskItem { Id = "t1", Title = "Phone the printer", Notes = "Ask for the proof", Due = new DateOnly(2026, 12, 11), DueTime = new TimeOnly(10, 0) };

        var task = Everyday.Give(todo, "jaco", "karoo", "new");

        Assert.Equal(Everyday.Id, task.ProjectId);
        Assert.Equal("jaco", task.AssignedTo);
        Assert.Equal(("Phone the printer", "Ask for the proof", "karoo"), (task.Title, task.Notes, task.ClientId));
        Assert.Equal((new DateOnly(2026, 12, 11), new TimeOnly(10, 0)), (task.Due, task.DueTime));
    }

    [Fact]
    public void Given_to_shows_open_ones_first_then_those_finished_this_week()
    {
        ProjectTask[] tasks =
        [
            Task("later", "eddie", "jaco", due: new DateOnly(2026, 12, 20)),
            Task("sooner", "eddie", "jaco", due: new DateOnly(2026, 12, 12)),
            Task("finished", "eddie", "jaco", done: true, doneAt: Now.AddDays(-2)),
            Task("long ago", "eddie", "jaco", done: true, doneAt: Now.AddDays(-8)),
            Task("his to me", "jaco", "eddie"),
            Task("kept for myself", "eddie", "eddie"),
            new() { Id = "elsewhere", ProjectId = "site", Title = "elsewhere", AssignedTo = "jaco", Created = new Stamp("eddie", Now) },
        ];

        Assert.Equal(["sooner", "later", "finished"], Everyday.GivenBy(tasks, "eddie", Now).Select(t => t.Id));
    }

    [Fact]
    public void Nobody_is_told_they_were_added_to_it()
    {
        var everyday = Everyday.Make() with { Created = new Stamp("jaco", Now), Fields = new Dictionary<string, Stamp> { ["shared"] = new("jaco", Now) } };
        var site = new Project { Id = "site", Name = "Karoo site", Shared = true, Created = new Stamp("jaco", Now), Fields = new Dictionary<string, Stamp> { ["shared"] = new("jaco", Now) } };

        var items = InboxRules.Build("eddie", [], [], [], Now.AddDays(-1), id => id ?? "", CultureInfo.InvariantCulture, projects: [everyday, site]);

        var added = Assert.Single(items);
        Assert.Equal("site", added.ProjectId);
    }
}

/// <summary>The Everyday list as the app keeps it: made once, always shared, and its tasks in the right person's My tasks.</summary>
public sealed class EverydayServiceTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-everyday-").FullName;
    private readonly Webignite.Data.LocalStore store;
    private readonly Webignite.Services.ProjectService projects;

    public EverydayServiceTests()
    {
        store = new Webignite.Data.LocalStore(Path.Combine(folder, "webignite.db"), new Webignite.Data.Vault(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
        projects = new Webignite.Services.ProjectService(store, () => "eddie", TimeProvider.System, Path.Combine(folder, "attachments"));
    }

    [Fact]
    public void It_is_made_once_and_comes_back_shared_if_it_was_removed()
    {
        var made = projects.Everyday();
        Assert.True(made.Shared);
        Assert.Equal(made.Created, projects.Everyday().Created);

        projects.Delete(Everyday.Id);
        Assert.Null(projects.Get(Everyday.Id));
        Assert.True(projects.Everyday().Shared);
        Assert.NotNull(projects.Get(Everyday.Id));
    }

    [Fact]
    public void A_to_do_given_to_my_partner_is_in_their_tasks_not_mine()
    {
        projects.Everyday();
        var todo = new TaskItem { Id = "t1", Title = "Phone the printer" };
        projects.AddTask(Everyday.Give(todo, "jaco", null, ProjectRules.NewId()));

        Assert.Equal(["Phone the printer"], projects.Mine("jaco").Select(t => t.Title));
        Assert.Empty(projects.Mine("eddie"));
        Assert.Single(Everyday.GivenBy(projects.AllTasks(Everyday.Id), "eddie", DateTimeOffset.UtcNow));
    }

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }
}

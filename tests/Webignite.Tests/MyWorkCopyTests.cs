using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

/// <summary>My tasks as the PC sends them for the phone (<see cref="MyWorkCopies"/>).</summary>
public class MyWorkCopyTests
{
    private static readonly DateOnly Today = new(2026, 11, 6); // a Friday
    private const string Me = "me";
    private const string Partner = "partner";

    private static readonly Stamp Made = new(Me, DateTimeOffset.UnixEpoch);

    private static Project Project(string id, string name, bool done = false, string? client = null) =>
        new() { Id = id, Name = name, Status = done ? ProjectStatus.Done : ProjectStatus.Active, ClientId = client, Created = Made, Changed = Made };

    private static ProjectTask Task(string id, string project, DateOnly? due = null, string? to = null, bool done = false) =>
        new() { Id = id, ProjectId = project, Title = id, Due = due, AssignedTo = to, Done = done, Created = Made, Changed = Made };

    private static string NameOf(string? id) => id == Partner ? "Hannah" : "Eddie";

    [Fact]
    public void A_reminder_to_chase_an_invoice_goes_to_the_phone_without_what_is_owed()
    {
        TaskItem[] todos =
        [
            new() { Id = "chase", Title = "Chase overdue INV-0042 for Smith, Jones and Co, R 4 500.00", AutoKey = Webignite.Core.Tasks.AutomaticTasks.ReminderKey + "doc:0", DocumentId = "doc" },
            new() { Id = "own", Title = "Buy milk, bread, R 60.00 at most" },
        ];

        var copy = MyWorkCopies.Make(Me, [], [], todos, NameOf);

        // My day, the home screen and the morning's reminder open without the fingerprint.
        Assert.Equal("Chase overdue INV-0042 for Smith, Jones and Co", copy.Lines.Single(l => l.Id == "chase").Title);
        Assert.Equal("doc", copy.Lines.Single(l => l.Id == "chase").DocumentId);
        // What the person typed themselves is theirs to word.
        Assert.Equal("Buy milk, bread, R 60.00 at most", copy.Lines.Single(l => l.Id == "own").Title);
    }

    [Fact]
    public void The_copy_holds_what_my_tasks_shows_and_nothing_else()
    {
        Project[] projects = [Project("own", "Website rebuild", client: "kendal"), Project("shared", "SEO"), Project("finished", "Old site", done: true), Project(Everyday.Id, "Everyday")];
        ProjectTask[] tasks =
        [
            Task("Sitemap", "own", Today), Task("Keywords", "shared", to: Me), Task("Hannah's", "shared", to: Partner),
            Task("Ticked", "own", done: true), Task("In a finished project", "finished"),
            Task("Given to me", Everyday.Id, to: Me) with { Created = new Stamp(Partner, DateTimeOffset.UnixEpoch) },
        ];
        TaskItem[] todos = [new() { Id = "call", Title = "Phone the bank", Customer = " Kendal " }, new() { Id = "old", Title = "Done", Done = true }];

        var copy = MyWorkCopies.Make(Me, tasks, projects, todos, NameOf);

        Assert.Equal(Me, copy.Of);
        Assert.Equal(["Given to me", "Keywords", "Sitemap", "call"], copy.Lines.Select(l => l.Id));
        Assert.Equal("Website rebuild", copy.Lines.Single(l => l.Id == "Sitemap").Where);
        Assert.Equal("kendal", copy.Lines.Single(l => l.Id == "Sitemap").ClientId);
        Assert.Equal("From Hannah", copy.Lines.Single(l => l.Id == "Given to me").Where);
        var todo = copy.Lines.Single(l => l.Id == "call");
        Assert.True(todo.Todo);
        Assert.Equal("Kendal", todo.Customer);
    }

    [Fact]
    public void Long_notes_are_cut_and_a_huge_list_keeps_the_soonest()
    {
        var notes = new string('a', MyWorkCopies.NotesKept + 50);
        var many = Enumerable.Range(0, MyWorkCopies.MostLines + 10)
            .Select(i => Task($"t{i:0000}", "own", Today.AddDays(i)) with { Notes = notes }).ToList();
        var copy = MyWorkCopies.Make(Me, many, [Project("own", "Big")], [], NameOf);
        Assert.Equal(MyWorkCopies.MostLines, copy.Lines.Count);
        Assert.DoesNotContain(copy.Lines, l => l.Id == $"t{MyWorkCopies.MostLines + 5:0000}");
        Assert.EndsWith("…", copy.Lines[0].Notes);
        Assert.True(copy.Lines[0].Notes.Length <= MyWorkCopies.NotesKept + 1);
    }

    [Fact]
    public void The_same_work_makes_the_same_record_whatever_order_it_comes_in()
    {
        Project[] projects = [Project("own", "Website")];
        var one = MyWorkCopies.Make(Me, [Task("b", "own"), Task("a", "own")], projects, [], NameOf);
        var two = MyWorkCopies.Make(Me, [Task("a", "own"), Task("b", "own")], projects, [], NameOf);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(one), System.Text.Json.JsonSerializer.Serialize(two));
    }

    private static MyWorkLine Line(string title, DateOnly? due, TimeOnly? at = null, TaskPriority priority = TaskPriority.Normal) =>
        new() { Id = title, Title = title, Due = due, DueTime = at, Priority = priority };

    [Fact]
    public void The_phone_groups_them_as_my_tasks_does_with_the_earliest_time_first()
    {
        var groups = MyWorkCopies.ByWhen(
        [
            Line("Late", Today.AddDays(-1)), Line("Afternoon", Today, new TimeOnly(15, 0)), Line("Morning", Today, new TimeOnly(9, 0)),
            Line("Any time", Today), Line("Monday", Today.AddDays(3)), Line("Sunday", Today.AddDays(2)), Line("Someday", null),
        ], Today);
        Assert.Equal(["Overdue", "Today", "This week", "Later", "No due date"], groups.Select(g => g.Title));
        Assert.Equal(["Morning", "Afternoon", "Any time"], groups[1].Lines.Select(l => l.Title));
        Assert.Equal(["Sunday"], groups[2].Lines.Select(l => l.Title));
    }

    [Fact]
    public void The_headline_says_what_needs_doing_today()
    {
        Assert.Equal("Nothing on your plate right now.", MyWorkCopies.Headline([], Today));
        Assert.Equal("Nothing due today. 1 task still to do.", MyWorkCopies.Headline([Line("Later", Today.AddDays(5))], Today));
        Assert.Equal("2 due today.", MyWorkCopies.Headline([Line("a", Today), Line("b", Today)], Today));
        Assert.Equal("1 overdue, 1 due today.", MyWorkCopies.Headline([Line("a", Today.AddDays(-2)), Line("b", Today)], Today));
        Assert.Equal("1 overdue.", MyWorkCopies.Headline([Line("a", Today.AddDays(-2))], Today));
    }

    [Fact]
    public void Who_it_waits_on_reads_as_on_the_pc()
    {
        var waiting = Line("Logo", null) with { WaitingFor = "Kendal", WaitingSince = Today.AddDays(-4) };
        Assert.Equal("Waiting on Kendal for 4 days", MyWorkCopies.WaitingLine(waiting, Today));
        Assert.Equal("Waiting on Kendal since today", MyWorkCopies.WaitingLine(waiting with { WaitingSince = Today }, Today));
        Assert.Null(MyWorkCopies.WaitingLine(Line("Logo", null), Today));
    }

    [Fact] // B6
    public void A_tasks_own_reminder_goes_with_it_and_a_copy_from_before_still_reads()
    {
        var day = Today.AddDays(1);
        ProjectTask[] tasks =
        [
            Task("quiet", "own", day, Me) with { DueTime = new TimeOnly(14, 0), RemindBefore = Webignite.Core.Calendar.Reminders.None },
            Task("usual", "own", day, Me) with { DueTime = new TimeOnly(15, 0) },
            Task("no time", "own", day, Me) with { RemindBefore = 30 },
        ];
        TaskItem[] todos = [new() { Id = "early", Title = "early", Due = day, DueTime = new TimeOnly(9, 0), RemindBefore = 60 }];

        var copy = MyWorkCopies.Make(Me, tasks, [Project("own", "Own")], todos, NameOf);

        int? Lead(string id) => copy.Lines.Single(l => l.Id == id).RemindBefore;
        Assert.Equal(Webignite.Core.Calendar.Reminders.None, Lead("quiet"));
        Assert.Null(Lead("usual"));
        Assert.Null(Lead("no time"));
        Assert.Equal(60, Lead("early"));

        // The usual is left out of what travels, so a task with no choice of its own makes the record it always made,
        // and a phone from before this reads the new one.
        var json = System.Text.Json.JsonSerializer.Serialize(copy.Lines.Single(l => l.Id == "usual"), Webignite.Core.Sync.RecordLock.Json);
        Assert.DoesNotContain("emind", json, StringComparison.Ordinal);
        var key = Webignite.Core.Phone.PersonalLock.NewKey();
        var opened = MyWorkCopies.Open(MyWorkCopies.Lock(copy, key), key)!;
        Assert.Equal(60, opened.Lines.Single(l => l.Id == "early").RemindBefore);
        var old = System.Text.Json.JsonSerializer.Deserialize<MyWorkLine>("""{"Id":"a","Title":"From before","Due":"2026-11-07","DueTime":"09:00:00"}""", Webignite.Core.Sync.RecordLock.Json)!;
        Assert.Equal((new TimeOnly(9, 0), null), (old.DueTime, old.RemindBefore));
    }
}

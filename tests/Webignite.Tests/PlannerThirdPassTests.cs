using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Webignite.Core.Assistants;
using Webignite.Core.Calendar;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The rules behind the third pass over Planner in docs/bug-review.md; each test names its finding.</summary>
public sealed class PlannerThirdPassTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 3); // a Tuesday
    private readonly string folder = Directory.CreateTempSubdirectory("webignite-planner-third").FullName;
    private readonly LocalStore store;

    public PlannerThirdPassTests() => store = new LocalStore(Path.Combine(folder, "test.db"), new Vault(RandomNumberGenerator.GetBytes(32)));

    public void Dispose()
    {
        store.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    [Theory] // P70
    [InlineData("Call Thandi at 9am", 15, 4)]
    [InlineData("Call Thandi at 5pm", 15, 3)]
    [InlineData("Call Thandi today at 9am", 15, 3)]
    public void A_time_that_has_passed_is_tomorrows(string typed, int hour, int day)
    {
        Assert.Equal(new DateOnly(2026, 11, day), TaskTyping.Read(typed, Today, [], [], now: new TimeOnly(hour, 0)).Due);
        Assert.Equal(new DateOnly(2026, 11, day), TaskTyping.ReadWhen(typed, Today, new TimeOnly(hour, 0)).Due);
    }

    [Theory] // P70, P83
    [InlineData("Call Thandi at 9am", 6)]
    [InlineData("Call Thandi", 6)]
    [InlineData("Call Thandi tomorrow at 9am", 4)]
    public void A_line_typed_on_a_day_goes_on_that_day_unless_it_names_one(string typed, int day) =>
        Assert.Equal(new DateOnly(2026, 11, day), TaskTyping.Read(typed, Today, [], [], now: new TimeOnly(15, 0), day: new DateOnly(2026, 11, 6)).Due);

    [Fact] // P73
    public void A_yearly_meeting_in_Google_is_kept_as_far_ahead_as_one_on_this_pc()
    {
        Assert.Equal(InviteRepeats.MonthsAheadYearly, InviteRepeats.Ahead(new JsonArray("EXDATE:20271103T090000Z", "RRULE:FREQ=YEARLY")));
        Assert.Equal(InviteRepeats.MonthsAhead, InviteRepeats.Ahead(new JsonArray("RRULE:FREQ=WEEKLY;BYDAY=TU")));
    }

    [Fact] // P74
    public void An_assistant_can_add_the_same_words_for_another_client_or_day()
    {
        var tasks = new AssistantTasks(store, new FixedClock());
        Assert.False(tasks.Add("Send the invoice", TaskSource.Claude, "2026-11-04", "Karoo Coffee").AlreadyThere);
        Assert.False(tasks.Add("Send the invoice", TaskSource.Claude, "2026-11-04", "Fynbos Physio").AlreadyThere);
        Assert.False(tasks.Add("Send the invoice", TaskSource.Claude, "2026-11-11", "Karoo Coffee").AlreadyThere);
        // The same call again, or one that says less, is the one that is there.
        Assert.True(tasks.Add("send the invoice", TaskSource.Claude, "2026-11-04", "Karoo Coffee").AlreadyThere);
        Assert.True(tasks.Add("Send the invoice", TaskSource.Claude).AlreadyThere);
        Assert.Equal(3, store.ListTasks().Count);
    }

    [Fact] // P75
    public void A_description_that_wasnt_changed_isnt_listed_as_replaced()
    {
        var planner = new AssistantPlanner(store, new FixedClock(), Path.Combine(folder, "attachments"));
        var project = planner.CreateProject("Karoo website", description: "The brief");
        var told = AssistantLog.List(store).Count;
        Assert.Throws<ArgumentException>(() => planner.UpdateProject(project.Project.Id, name: "Karoo", description: "Another brief", status: "nonsense"));
        Assert.Equal(told, AssistantLog.List(store).Count);
        planner.UpdateProject(project.Project.Id, description: "Another brief");
        Assert.Contains(AssistantLog.List(store), c => c.What.StartsWith("Replaced the description", StringComparison.Ordinal));
    }

    private static CalendarEvent Entry(string id, int hour, string? calendar, string? taskId = null) => new()
    {
        Id = id, Title = id, Date = Today, Start = new TimeOnly(hour, 0), End = new TimeOnly(hour + 1, 0), Calendar = calendar, TaskId = taskId,
    };

    [Fact] // P76
    public void An_entry_in_nobodys_diary_clashes_with_everyones()
    {
        IReadOnlyList<DiaryFlag> Clashes(params CalendarEvent[] events) => [.. Diaries.Check(events, new DiarySettings(), Today, Today).Where(f => f.Kind == DiaryFlagKind.Clash)];
        Assert.Single(Clashes(Entry("typed", 9, null), Entry("google", 9, "sam")));
        Assert.Empty(Clashes(Entry("hers", 9, "annelie"), Entry("his", 9, "sam")));
        Assert.Single(Clashes(Entry("typed", 9, null), Entry("other", 9, null)));
        // Two of nobody's, with two diaries that day, are one clash.
        Assert.Single(Clashes(Entry("typed", 9, null), Entry("other", 9, null), Entry("hers", 13, "annelie"), Entry("his", 15, "sam")));

        // The free time offered instead is free in both.
        CalendarEvent[] day = [Entry("google", 9, "sam"), Entry("typed", 9, null) with { Start = new TimeOnly(9, 30) }, Entry("next", 11, "sam") with { Start = new TimeOnly(10, 0) }];
        Assert.Equal(new TimeOnly(12, 0), Assert.Single(DiaryProposals.For(Clashes(day), day, new DiarySettings()), p => p.Before.Id == "typed").After.Start);
    }

    [Fact] // P77
    public void Time_set_aside_for_a_task_isnt_a_meeting()
    {
        var items = Agenda.Build(Today, Today, [Entry("Site visit", 9, null), Entry("Homepage", 11, null, "t1"), Entry("Copy", 12, null, "t2")], [], []);
        Assert.Equal("1 meeting, 1 h", Fortnight.Summary(Fortnight.Build(Today, items, new DiarySettings())[0]));
    }

    [Fact] // P78
    public void A_notebook_comes_back_with_what_was_in_its_deleted()
    {
        var notes = new NoteService(store);
        notes.Notebooks();
        var book = notes.AddNotebook();
        var note = notes.Quick("Gate code", book.Id);
        notes.Delete(note.Id);
        var removed = notes.RemoveNotebook(book.Id);
        Assert.Empty(store.ListNotes());
        notes.PutBack(removed!.Value.Notebook, removed.Value.Gone);
        Assert.Contains(store.ListNotebooks(), n => n.Id == book.Id);
        Assert.NotNull(Assert.Single(store.ListNotes()).Deleted);
    }

    [Fact] // P87
    public void A_templates_task_is_under_its_own_heading_where_two_share_a_name()
    {
        var template = new ProjectTemplate { Id = "t", Name = "Launch", Headings = ["Week", "Week"], Tasks = [] };
        Assert.Equal(1, ProjectRules.HeadingAt(template, new TemplateTask { Title = "Go live", Heading = "Week", HeadingIndex = 1 }));
        Assert.Equal(0, ProjectRules.HeadingAt(template, new TemplateTask { Title = "Plan", Heading = "Week" }));
        Assert.Null(ProjectRules.HeadingAt(template, new TemplateTask { Title = "Loose" }));
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 3, 8, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Webignite.Core;
using Webignite.Core.Calendar;
using Webignite.Core.Layout;
using Webignite.Core.Notes;
using Webignite.Core.Projects;
using Webignite.Core.Sync;
using Webignite.Core.Tasks;
using Webignite.Data;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The second pass over Planner in docs/bug-review.md: the rules, the store and the assistants.</summary>
public sealed class PlannerSecondPassTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 11, 5, 7, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 1); // a Tuesday

    private readonly string folder = Directory.CreateTempSubdirectory("webignite-planner-").FullName;
    private readonly LocalStore store;
    private readonly ProjectService projects;

    public PlannerSecondPassTests()
    {
        store = new LocalStore(Path.Combine(folder, "webignite.db"), new Vault(RandomNumberGenerator.GetBytes(32)));
        projects = new ProjectService(store, () => "eddie", null, Path.Combine(folder, "attachments"));
    }

    public void Dispose()
    {
        store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private static Stamp At(string who, int minutes) => new(who, Start.AddMinutes(minutes));

    private static ProjectTask Changed(ProjectTask from, Func<ProjectTask, ProjectTask> change, string who, int minutes) => ProjectRules.Stamped(from, change(from), At(who, minutes));

    [Fact] // P38
    public void What_two_PCs_add_to_the_same_task_is_all_kept()
    {
        var file = new TaskAttachment("f0", "Brief.pdf", 1, Start, "eddie");
        var made = ProjectRules.Stamped(null, new ProjectTask { Id = "t", ProjectId = "p", Title = "Site", Tags = ["web"], Attachments = [file] }, At("eddie", 0));
        var his = Changed(made, t => t with { Tags = ["web", "urgent"], Attachments = [file, file with { Id = "f1", FileName = "Logo.png" }], Values = new Dictionary<string, string> { ["a"] = "1" } }, "eddie", 2);
        var hers = Changed(made, t => t with { Tags = ["web", "print"], Attachments = [file, file with { Id = "f2", FileName = "Photo.jpg" }], Values = new Dictionary<string, string> { ["b"] = "2" } }, "lize", 3);

        foreach (var merged in new[] { RecordMerge.Merge(his, hers), RecordMerge.Merge(hers, his) })
        {
            Assert.Equal(["print", "urgent", "web"], merged.Tags.Order());
            Assert.Equal(["f0", "f1", "f2"], merged.Attachments.Select(a => a.Id).Order());
            Assert.Equal(("1", "2"), (merged.Values["a"], merged.Values["b"]));
        }

        // Taken off on one while the other adds: gone, and the new one there.
        var without = Changed(made, t => t with { Tags = [], Attachments = [] }, "lize", 4);
        var left = RecordMerge.Merge(his, without);
        Assert.Equal(["urgent"], left.Tags);
        Assert.Equal(["f1"], left.Attachments.Select(a => a.Id));
    }

    [Fact] // P38
    public void Links_and_updates_two_PCs_add_to_a_project_are_all_kept()
    {
        var made = ProjectRules.Stamped(null, new Project { Id = "p", Name = "Site" }, At("eddie", 0));
        var his = ProjectRules.Stamped(made, made with { Links = [new ProjectLink("l1", "Figma", "https://a.example")] }, At("eddie", 2));
        var hers = ProjectRules.Stamped(made, made with { Links = [new ProjectLink("l2", "Drive", "https://b.example")] }, At("lize", 3));

        Assert.Equal(["l1", "l2"], RecordMerge.Merge(his, hers).Links.Select(l => l.Id).Order());
        Assert.Equal(["l1", "l2"], RecordMerge.Merge(hers, his).Links.Select(l => l.Id).Order());
    }

    [Fact] // P39
    public void A_meeting_over_several_days_or_past_midnight_keeps_its_length()
    {
        var trip = new CalendarEvent { Id = "trip", Title = "Cape Town", Date = Day };
        var days = EventDays.Of(trip, Day.AddDays(2).ToDateTime(TimeOnly.MinValue), day => EventDays.PartId("trip", day));
        Assert.Equal([Day, Day.AddDays(1), Day.AddDays(2)], days.Select(d => d.Date));

        var move = new CalendarEvent { Id = "move", Title = "Server move", Date = Day, Start = new(22, 0) };
        var night = EventDays.Of(move, Day.AddDays(1).ToDateTime(new(2, 0)), day => EventDays.PartId("move", day));
        Assert.Equal([(new TimeOnly(22, 0), new TimeOnly(23, 59)), (TimeOnly.MinValue, new TimeOnly(2, 0))], night.Select(d => (d.Start!.Value, d.End!.Value)));

        // One day of it moved: all of it moves.
        var later = EventDays.Changed(days[1] with { Date = Day.AddDays(4) });
        Assert.Equal([Day.AddDays(3), Day.AddDays(4), Day.AddDays(5)], later.Select(d => d.Date));
        Assert.Equal("trip", EventDays.Whole(later[2].Id));
    }

    [Theory] // P40
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=4;COUNT=3", 4, "2026-12-04 2027-01-04 2027-02-04")]
    [InlineData("FREQ=MONTHLY;BYDAY=FR;BYSETPOS=1;COUNT=3", 4, "2026-12-04 2027-01-01 2027-02-05")]
    [InlineData("FREQ=YEARLY;BYMONTH=12;BYMONTHDAY=4;COUNT=2", 4, "2026-12-04 2027-12-04")]
    public void Outlook_s_repeating_meetings_go_in_on_every_date(string rule, int first, string expected) =>
        Assert.Equal(expected, string.Join(' ', InviteRepeats.Days(rule, new(2026, 12, first), [], new(2026, 12, first))!.Select(d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))));

    private static readonly TimeOption[] Offered =
    [
        new(new(2026, 12, 1), new(10, 0), new(11, 0)), new(new(2026, 12, 2), new(9, 0), new(10, 0)), new(new(2026, 12, 3), new(15, 0), new(16, 0)),
    ];

    [Theory] // P42
    [InlineData("2 December is good", 1)]
    [InlineData("3 pm on Thursday please", 2)]
    [InlineData("Thursday doesn't work, Tuesday is fine", 0)]
    [InlineData("Option 3 please", 2)]
    [InlineData("Thursday doesn't work for me", null)]
    [InlineData("3 pm on Tuesday", null)]
    public void A_reply_picks_the_time_it_names_or_none(string reply, int? picked) => Assert.Equal(picked, FindTime.Picked(reply, Offered));

    [Fact] // P41
    public void A_time_booked_since_it_was_offered_is_seen()
    {
        CalendarEvent[] since = [new() { Id = "e", Title = "Dentist", Date = Day, Start = new(10, 30), End = new(11, 30), Calendar = "sam" }];
        Assert.Equal("Dentist", FindTime.Taken(Offered[0], ["sam"], since)!.Title);
        Assert.Null(FindTime.Taken(Offered[1], ["sam"], since));
        Assert.Null(FindTime.Taken(Offered[0], ["annelie"], since));
    }

    [Fact] // P45
    public void A_repeating_task_that_needs_two_ticks_needs_both_each_time()
    {
        var task = new ProjectTask { Id = "t", ProjectId = "p", Title = "Backups", Due = Day, Repeat = TaskRepeat.Weekly, Done = true, Checked = true, BackOn = Day.AddDays(6) };
        var back = Assert.Single(ProjectRules.BackToday([task], Day.AddDays(6)));
        Assert.False(back.Done || back.Checked);
    }

    [Fact] // P47
    public void Only_what_changed_goes_to_Google()
    {
        var was = new CalendarEvent { Id = "g", GoogleId = "g1", Title = "Board", Location = "Paarl", Notes = "Bring slides", Date = Day, Start = new(9, 0), End = new(10, 0) };
        var moved = GoogleEvents.Patch(was, was with { Start = new(11, 0), End = new(12, 0) }, "Africa/Johannesburg")!;
        Assert.False(moved.ContainsKey("summary") || moved.ContainsKey("location") || moved.ContainsKey("description"));
        Assert.True(moved.ContainsKey("start") && moved.ContainsKey("end"));
        Assert.Null(GoogleEvents.Patch(was, was with { Customer = "Karoo Coffee" }, "Africa/Johannesburg"));
    }

    [Fact] // P48
    public void A_to_do_s_time_is_on_the_calendar()
    {
        var item = Assert.Single(Agenda.Build(Day, Day, [], [new TaskItem { Id = "x", Title = "Phone the bank", Due = Day, DueTime = new(14, 0) }], []));
        Assert.Equal(new TimeOnly(14, 0), item.Time);
    }

    [Theory] // P54
    [InlineData("Renew licence 4 Dec 2027", "Renew licence", "2027-12-04", null)]
    [InlineData("Meet Sam at 14 Main Road", "Meet Sam at 14 Main Road", null, null)]
    [InlineData("Call Sam tomorrow 14h00", "Call Sam", "2026-12-02", "14:00")]
    [InlineData("Send the quote thurs", "Send the quote", "2026-12-03", null)]
    public void Quick_typing_reads_what_was_meant(string typed, string title, string? due, string? time)
    {
        var read = TaskTyping.Read(typed, Day, [], []);
        Assert.Equal((title, due, time), (read.Title, read.Due?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), read.DueTime?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact] // P57
    public void A_snoozed_meeting_that_was_moved_or_taken_out_is_not_said_again()
    {
        var now = Day.ToDateTime(new(8, 50));
        var meeting = new CalendarEvent { Id = "m", Title = "Board", Date = Day, Start = new(9, 0), End = new(10, 0) };
        SnoozedReminder[] put = [new("k", ReminderKind.Event, "m", "Board", "", Day.ToDateTime(new(9, 0)), now.AddMinutes(5))];
        bool Said(params CalendarEvent[] events) => Reminders.Upcoming([], new Dictionary<string, string>(), events, now, 0, TimeSpan.FromMinutes(6), snoozed: put).Any(r => r.From == now.AddMinutes(5));
        Assert.True(Said(meeting));
        Assert.False(Said());
        Assert.False(Said(meeting with { Start = new(15, 0), End = new(16, 0) }));
    }

    [Fact] // P61
    public void A_task_an_assistant_made_for_nobody_still_reminds_me()
    {
        ProjectTask Task(string id, string? by, string? to = null) => new() { Id = id, ProjectId = "p", Title = id, AssignedTo = to, Created = new Stamp(by!, Start) };
        ProjectTask[] all = [Task("claude's", "claude"), Task("mine", "eddie"), Task("hers", "lize"), Task("given", "lize", "eddie"), Task("not mine", "claude", "lize")];
        Assert.Equal(["claude's", "mine", "given"], Reminders.ForMe(all, "eddie", ["eddie", "lize"]).Select(t => t.Id));
    }

    [Fact] // P62
    public void A_template_keeps_the_formatting_the_minutes_and_the_subtasks_dates_and_notes()
    {
        ProjectTask[] tasks =
        [
            new() { Id = "a", ProjectId = "p", Title = "Design", Notes = "Bold", NotesHtml = "<b>Bold</b>", Minutes = 90, Due = Day },
            new() { Id = "b", ProjectId = "p", ParentId = "a", Title = "Logo", Notes = "Two versions", Minutes = 30, Due = Day.AddDays(3) },
        ];
        var template = ProjectRules.TemplateOf("Site", [], tasks);
        var made = ProjectRules.FromTemplate(template, "New site", new(2027, 2, 1), 1).Tasks;
        var (design, logo) = (made.Single(t => t.Title == "Design"), made.Single(t => t.Title == "Logo"));
        Assert.Equal(("<b>Bold</b>", 90, new DateOnly(2027, 2, 1)), (design.NotesHtml, design.Minutes, design.Due));
        Assert.Equal(("Two versions", 30, new DateOnly(2027, 2, 4), design.Id), (logo.Notes, logo.Minutes, logo.Due, logo.ParentId));

        // One kept before templates held them still makes its subtasks, by name.
        var old = template with { Tasks = [.. template.Tasks.Select(t => t with { SubtaskDetails = [] })] };
        Assert.Contains(ProjectRules.FromTemplate(old, "Old", Day, 1).Tasks, t => t.Title == "Logo" && t.ParentId is not null);
    }

    [Fact]
    public void A_task_put_on_a_day_that_has_been_says_the_date()
    {
        Assert.Equal("28 Nov", Wording.DayPut(new(2026, 11, 28), Day));
        Assert.Equal("tomorrow", Wording.DayPut(Day.AddDays(1), Day));
        Assert.Equal("3 Dec 2025", Wording.DayPut(new(2025, 12, 3), Day));
    }

    [Fact] // P52
    public void What_a_to_do_cannot_hold_is_said()
    {
        var task = new ProjectTask { Id = "t", ProjectId = "p", Title = "Call" };
        Assert.Equal("", NewTasks.LeftBehind(task));
        Assert.Equal("Left behind, as a to-do can't hold them: priority and tags.", NewTasks.LeftBehind(task with { Priority = TaskPriority.High, Tags = ["web"] }));
    }

    [Fact] // P58
    public void Undo_puts_a_task_back_in_its_place_and_a_file_back_on_it()
    {
        var project = projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Site" }).Saved!;
        var task = projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = "Photos" }).Saved!;
        var source = Path.Combine(folder, "Shop.jpg");
        File.WriteAllBytes(source, [0xFF, 0xD8, 0xFF, 1]);
        var file = projects.Attach(task.Id, source).Saved!.Attachments[0];
        projects.Detach(task.Id, file.Id);

        var back = projects.Reattach(task.Id, file, 0, wasCover: true)!;

        Assert.Equal((file.Id, file.Id), (back.Attachments.Single().Id, back.CoverId));
        Assert.True(File.Exists(projects.PathOf(task.Id, file)));
    }

    [Fact] // P43, P59
    public void Half_typed_words_are_kept_by_box_and_let_go_when_emptied()
    {
        var kept = new HalfTyped().With("comment:1", "Tested on").With("comment:2", "Later");
        Assert.Equal(("Tested on", "Later", ""), (kept["comment:1"], kept["comment:2"], kept["comment:3"]));
        Assert.Same(kept, kept.With("comment:1", "Tested on"));
        kept = kept.With("comment:1", " ");
        Assert.Equal("comment:2", Assert.Single(kept.Boxes).Box);
        for (var n = 0; n < HalfTyped.Most; n++)
            kept = kept.With("add:" + n, "x");
        Assert.Equal(HalfTyped.Most, kept.Boxes.Count);
        Assert.Equal("", kept["comment:2"]);

        store.SetSetting("half-typed", kept);
        Assert.Equal("x", store.GetSetting<HalfTyped>("half-typed")!["add:5"]);
    }

    [Fact] // P58
    public void A_widget_put_back_leaves_the_others_as_they_are_now()
    {
        var page = new MyPage { Id = "p", Name = "Page" };
        page = MyPages.SetNote(page with { Widgets = [new Widget { Id = "a", Kind = WidgetKind.Note, Width = 4, Height = 3 }, new Widget { Id = "b", Kind = WidgetKind.Note, Column = 4, Width = 4, Height = 3 }] }, "a", "First", "");
        var gone = page.Widgets.Single(w => w.Id == "b");
        var now = MyPages.SetNote(MyPages.Remove(page, "b"), "a", "Typed since", "");
        var back = MyPages.PutBack(now, gone);
        Assert.Equal(["a", "b"], back.Widgets.Select(w => w.Id).Order());
        Assert.Equal("Typed since", back.Widgets.Single(w => w.Id == "a").Text);
        Assert.Equal((4, 0), (back.Widgets.Single(w => w.Id == "b").Column, back.Widgets.Single(w => w.Id == "b").Row));
        Assert.Same(back, MyPages.PutBack(back, gone));
    }

    [Fact] // P39
    public void An_assistant_changes_every_day_of_a_trip_but_not_its_dates()
    {
        var parts = EventDays.Of(new CalendarEvent { Id = "trip", Title = "Cape Town", Date = Day }, Day.AddDays(2).ToDateTime(TimeOnly.MinValue), day => EventDays.PartId("trip", day));
        foreach (var part in parts)
            store.SaveEvent(part);
        var business = new AssistantBusiness(store);

        business.UpdateEvent("trip", title: "Durban");

        Assert.Equal(["Durban", "Durban", "Durban"], store.ListEvents(Day, Day.AddDays(5)).Select(e => e.Title));
        var refused = Assert.Throws<ArgumentException>(() => business.UpdateEvent("trip", date: "2026-12-20"));
        Assert.Contains("several days", refused.Message, StringComparison.Ordinal);
    }
}

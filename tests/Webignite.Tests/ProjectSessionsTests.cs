using Webignite.Core.Calendar;
using Webignite.Core.Projects;
using Webignite.Core.Sync;
using Webignite.Core.Writing;

namespace Webignite.Tests;

/// <summary>A project's meetings: what is coming up, the actions in the notes, the mail, the brief and two PCs.</summary>
public sealed class ProjectSessionsTests
{
    private static readonly DateOnly Today = new(2027, 1, 12);
    private static readonly DateTime Now = new(2027, 1, 12, 10, 30, 0);

    private static ProjectSession Meeting(string title, int day, int? hour = 10) => new()
    {
        Id = title, Title = title, Date = Today.AddDays(day), Start = hour is { } h ? new TimeOnly(h, 0) : null, End = hour is { } e ? new TimeOnly(e + 1, 0) : null,
    };

    private static RichDocument Notes(string text) => RichText.FromText(text);

    [Fact]
    public void What_is_on_now_still_counts_as_ahead_and_the_next_one_is_named()
    {
        var project = new Project { Id = "p", Name = "Rollout", Sessions = [Meeting("Workshop", 5), Meeting("Kick-off", 0), Meeting("Briefing", -3), Meeting("First call", -9), Meeting("Site day", 0, null)] };
        Assert.Equal(["Site day", "Kick-off", "Workshop"], ProjectSessions.Ahead(project, Now).Select(s => s.Title));
        Assert.Equal(["Briefing", "First call"], ProjectSessions.Past(project, Now).Select(s => s.Title));
        Assert.Equal("Kick-off today at 10:00, and 1 more", ProjectSessions.Summary(project with { Sessions = [project.Sessions[0], project.Sessions[1], project.Sessions[2]] }, Now));
        Assert.Equal("None coming up, 5 meetings so far", ProjectSessions.Summary(project, Now.AddDays(40)));
        Assert.Equal("None yet", ProjectSessions.Summary(new Project { Id = "q", Name = "Empty" }, Now));
    }

    [Fact]
    public void A_diary_entry_becomes_a_meeting_with_names_for_addresses_and_follows_the_diary()
    {
        var entry = new CalendarEvent { Id = "e", Title = "Kick-off", Date = Today, Start = new(9, 0), End = new(10, 0), Attendees = ["thandi@example.com", "Pieter", "pieter"] };
        var session = ProjectSessions.Of(entry, who => who.StartsWith("thandi", StringComparison.Ordinal) ? "Thandi Nkosi" : who);
        Assert.Equal(("Thandi Nkosi, Pieter", "e", new TimeOnly(9, 0)), (session.Who, session.EventId, session.Start));
        Assert.Equal(session, ProjectSessions.WithEvent(session, entry));
        var moved = ProjectSessions.WithEvent(session with { Notes = "Kept" }, entry with { Date = Today.AddDays(1), Location = "Boardroom" });
        Assert.Equal((Today.AddDays(1), "Boardroom", "Kept"), (moved.Date, moved.Place, moved.Notes));
        Assert.Same(ProjectSessions.ProjectOf([new Project { Id = "p", Name = "P", Sessions = [session] }], "e")!.Sessions[0], session);
    }

    [Fact]
    public void Lines_with_an_open_box_are_actions_until_they_are_tasks()
    {
        var notes = Notes("Went well\n[ ] Send the logo\n[x] Book the room\n- A point\n[ ] Order signs\n[ ] send the logo");
        Assert.Equal(["Send the logo", "Order signs"], ProjectSessions.Actions(notes));
        var session = ProjectSessions.WithMade(ProjectSessions.WithNotes(Meeting("Kick-off", 0), notes), ["Send the logo"]);
        // The boxes are still there once the notes were stored and read again.
        Assert.Equal(["Order signs"], ProjectSessions.ActionsLeft(session, ProjectSessions.Notes(session)));
        Assert.Equal(2, ProjectSessions.ActionsLeft(ProjectSessions.WithoutMade(session, ["Send the logo"]), notes).Count);
    }

    [Fact]
    public void The_mail_has_the_notes_then_the_actions_with_who_and_when()
    {
        var session = ProjectSessions.WithMade(ProjectSessions.WithNotes(Meeting("Kick-off", 0), Notes("We start in March.\n[ ] Send the logo\n[ ] Order signs")), ["Send the logo"]);
        ProjectTask[] tasks = [new() { Id = "t", ProjectId = "p", Title = "Send the logo", Due = new(2027, 1, 20), SessionId = "Kick-off", WaitingFor = "Thandi" }, new() { Id = "u", ProjectId = "p", Title = "Other" }];
        var (notes, actions) = ProjectSessions.MailText(session, tasks, t => t.WaitingFor);
        Assert.Equal(("We start in March.", "- Send the logo (Thandi, by 20 January 2027)\n- Order signs"), (notes, actions));
        Assert.Equal("None.", ProjectSessions.MailText(Meeting("Call", 0), [], _ => null).Actions);
    }

    [Fact]
    public void A_brief_says_what_the_last_meeting_left_open()
    {
        var project = new Project { Id = "p", Name = "Rollout", Sessions = [Meeting("First call", -9) with { Who = "Thandi" }, Meeting("Review", 1) with { EventId = "e" }] };
        ProjectTask[] tasks =
        [
            new() { Id = "a", ProjectId = "p", Title = "Order signs", SessionId = "First call" }, new() { Id = "b", ProjectId = "p", Title = "Done one", SessionId = "First call", Done = true },
            new() { Id = "c", ProjectId = "p", Title = "Logo files", ClientNeed = true }, new() { Id = "d", ProjectId = "other", Title = "Elsewhere", SessionId = "First call" },
        ];
        var entry = new CalendarEvent { Id = "e", Title = "Review", Date = Today.AddDays(1), Start = new(10, 0) };
        var sections = ProjectSessions.ForBrief(entry, [project], tasks, Today);
        Assert.Equal(["Last meeting of Rollout", "Still open from earlier meetings", "Still needed from the client"], sections.Select(s => s.Heading));
        Assert.Equal(["Order signs"], sections[1].Lines);
        Assert.Equal(["Logo files"], sections[2].Lines);
        Assert.Empty(ProjectSessions.ForBrief(entry with { Id = "x" }, [project], tasks, Today));
        var pack = MeetingBriefs.Gather(new MeetingPackFacts { Meeting = entry, Today = Today, Projects = [project], Tasks = tasks, WithProject = true });
        Assert.Contains("Last meeting of Rollout", MeetingBriefs.Sections(pack, Today).Select(s => s.Heading));
    }

    [Fact]
    public void Two_PCs_keep_a_meeting_each_and_notes_on_different_ones()
    {
        static Stamp At(string who, int minute) => new(who, new DateTimeOffset(2027, 1, 12, 9, minute, 0, TimeSpan.Zero));
        var made = ProjectRules.Stamped(null, new Project { Id = "p", Name = "Rollout", Sessions = [Meeting("A", 0), Meeting("B", 1)] }, At("x", 0));
        var here = ProjectRules.Stamped(made, made with { Sessions = [made.Sessions[0] with { Notes = "Here" }, made.Sessions[1], Meeting("C", 2)] }, At("x", 1));
        var there = ProjectRules.Stamped(made, made with { Sessions = [made.Sessions[0], made.Sessions[1] with { Notes = "There" }] }, At("y", 2));
        var merged = RecordMerge.Merge(here, there);
        Assert.Equal(["Here", "There", ""], merged.Sessions.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => s.Notes));
    }
}

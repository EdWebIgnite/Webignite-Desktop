using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

/// <summary>Planner picks: Sam's and Alex's lists, Plan my day, meeting prep packs and Find a time.</summary>
public sealed class PlannerPicksTests
{
    private static readonly DateOnly Monday = new(2026, 11, 30);
    private static readonly DateOnly Tuesday = Monday.AddDays(1);

    private static CalendarEvent Meeting(string id, DateOnly day, int h, int m, int minutes, string calendar = "sam", string? where = "Zoom", string[]? who = null) => new()
    {
        Id = id, Title = id, Date = day, Start = new TimeOnly(h, m), End = new TimeOnly(h, m).AddMinutes(minutes), Calendar = calendar,
        Location = where, JoinLink = where == "Zoom" ? "https://zoom.us/j/1" : null, Attendees = who ?? [],
    };

    private static ProjectTask Task(string id, int? dueIn, TaskPriority priority = TaskPriority.Normal, int? minutes = null, string? forId = null,
        bool done = false, string? waitingFor = null, TimeOnly? by = null) => new()
    {
        Id = id, ProjectId = "p", Title = id, Due = dueIn is { } d ? Monday.AddDays(d) : null, Priority = priority, Minutes = minutes, For = forId,
        Done = done, WaitingFor = waitingFor, WaitingSince = waitingFor is null ? null : Monday.AddDays(-4), DueTime = by,
        Changed = new Stamp("me", new DateTimeOffset(Monday.ToDateTime(new TimeOnly(10, 0)))),
    };

    // Free time

    [Fact]
    public void Free_time_is_the_window_less_meetings_with_a_gap_and_travel_around_in_person_ones()
    {
        var busy = FreeTime.Busy([Meeting("call", Monday, 10, 0, 30), Meeting("visit", Monday, 13, 0, 60, where: "Leeds"), Meeting("other day", Tuesday, 9, 0, 60)], Monday, 5, 30);
        var free = FreeTime.Free(DaySpan.Of(new(9, 0), new(17, 0)), busy);

        Assert.Equal(["09:00-09:55", "10:35-12:30", "14:30-17:00"], free.Select(f => $"{f.Start:HH\\:mm}-{f.End:HH\\:mm}"));
    }

    // Plan my day

    [Fact]
    public void Plan_my_day_puts_late_and_urgent_important_tasks_first_into_the_free_time()
    {
        var plan = DayPlan.Suggest(new PlanFacts
        {
            Day = Monday, WorkStart = new(9, 0), WorkEnd = new(12, 30),
            Events = [Meeting("standup", Monday, 9, 30, 30)],
            Tasks =
            [
                Task("later", 3),
                Task("important today", 0, TaskPriority.High, minutes: 60),
                Task("late", -2),
                Task("far off", 10),
                Task("done", 0, done: true),
                Task("waiting", 0, waitingFor: "Leah"),
            ],
        });

        // 09:00 to 09:25 is too short for half an hour, so the first goes after the standup and its gap.
        Assert.Equal(["10:05–10:35 late", "10:35–11:35 important today", "11:35–12:05 later"], plan.Slots.Select(DayPlan.Line));
        Assert.Empty(plan.NoRoom);
    }

    [Fact]
    public void A_task_due_at_a_time_ends_by_then_and_one_that_doesnt_fit_is_said()
    {
        var plan = DayPlan.Suggest(new PlanFacts
        {
            Day = Monday, WorkStart = new(9, 0), WorkEnd = new(10, 0), GapMinutes = 0,
            Tasks = [Task("long", 0, minutes: 90), Task("by 9:30", 0, by: new TimeOnly(9, 30))],
        });

        Assert.Equal(["09:00–09:30 by 9:30"], plan.Slots.Select(DayPlan.Line));
        Assert.Equal(["long"], plan.NoRoom.Select(t => t.Title));
    }

    [Fact]
    public void Planning_today_starts_from_now_and_skips_tasks_already_blocked()
    {
        var block = DayPlan.Block(new PlannedSlot("done already", "done already", Monday, new(9, 0), new(9, 30)));
        var plan = DayPlan.Suggest(new PlanFacts
        {
            Day = Monday, Now = new TimeOnly(10, 7), WorkStart = new(9, 0), WorkEnd = new(17, 0),
            Events = [block], Tasks = [Task("done already", 0), Task("next", 0)],
        });

        Assert.Equal(["10:15–10:45 next"], plan.Slots.Select(DayPlan.Line));
        Assert.True(block.Private);
        Assert.True(DayPlan.IsBlock(block));
        Assert.Equal(30, DayPlan.MinutesOf(Task("x", 0)));
        Assert.Equal(45, DayPlan.MinutesOf(Task("x", 0, minutes: 45)));
    }

    // Find a time

    private static FindTimeAsk Ask(int minutes = 60, int count = 4) => new()
    {
        Diaries = ["sam", "alex"], Minutes = minutes, From = Monday, To = Monday.AddDays(6), DayStarts = new(9, 0), DayEnds = new(17, 0),
        GapMinutes = 15, TravelMinutes = 30, Count = count,
    };

    [Fact]
    public void Find_a_time_needs_both_diaries_free_and_keeps_clear_of_meetings_and_travel()
    {
        var events = new[]
        {
            Meeting("sam call", Monday, 9, 0, 60),
            Meeting("alex site", Monday, 11, 0, 60, "alex", where: "Leeds"),
            Meeting("family", Monday, 10, 15, 60, "family"),
        };
        var found = FindTime.Find(Ask(count: 3), events);

        // 10:15 is clear of Sam's call with its gap; Alex's site visit takes 10:30 to 12:30 with travel; two a day at most, two hours apart.
        Assert.Equal(["Mon 12:30", "Mon 14:30", "Tue 09:00"], found.Select(o => $"{o.Day:ddd} {o.Start:HH\\:mm}"));
        Assert.All(found, o => Assert.Equal(60, (int)(o.End - o.Start).TotalMinutes));
    }

    [Fact]
    public void Find_a_time_skips_weekends_all_day_entries_and_the_past()
    {
        var friday = Monday.AddDays(4);
        var events = new[] { new CalendarEvent { Id = "off", Title = "Day off", Date = Monday, Calendar = "alex" }, new CalendarEvent { Id = "kid", Title = "Inset", Date = Tuesday, Calendar = "family" } };
        var found = FindTime.Find(Ask(count: 5) with { From = Monday, To = friday.AddDays(3), Now = Tuesday.ToDateTime(new TimeOnly(15, 40)) }, events);

        Assert.DoesNotContain(found, o => o.Day == Monday); // Alex's day off
        Assert.Equal(new TimeOnly(15, 45), found[0].Start); // today, from now
        Assert.DoesNotContain(found, o => o.Day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
        Assert.Equal(5, found.Count);
    }

    [Fact]
    public void Find_a_time_mail_offers_the_times_with_the_zone_and_a_reply_picks_one()
    {
        var options = FindTime.Find(Ask(count: 3), []);
        var (subject, body) = FindTime.Mail(options, "Snagging walk-round", "Daniel", FindTime.Names(["Sam", "Alex"]), "Eddie", "UK time", "Times are in UK time, as your time zone isn't known yet.");

        Assert.Equal("Snagging walk-round", subject);
        Assert.StartsWith("Hi Daniel,\n\nSam and Alex would like to find a time for snagging walk-round. Would any of these suit?\n\n1. Monday 30 November, 09:00 to 10:00 (UK time)\n", body, StringComparison.Ordinal);
        Assert.Contains("Times are in UK time", body, StringComparison.Ordinal);
        Assert.EndsWith("Eddie\nfor Sam and Alex", body, StringComparison.Ordinal);
        Assert.Equal("Re: Snags", FindTime.Mail(options, null, null, "Sam", "Eddie", "UK", null, replyTo: "Snags").Subject);

        Assert.Equal(1, FindTime.Picked("Option 2 is perfect, thanks", options));
        Assert.Equal(2, FindTime.Picked("The third one works.\n\n> 1. Monday 30 November", options));
        Assert.Equal(2, FindTime.Picked("Tuesday is good for us", options));
        Assert.Equal(1, FindTime.Picked("Monday at 11am please", options));
        Assert.Null(FindTime.Picked("Can we do next month instead?", options));
    }

    [Fact]
    public void Booking_puts_the_picked_time_in_the_first_diary_with_everyone_invited()
    {
        var option = new TimeOption(Tuesday, new(10, 0), new(10, 30));
        var booked = FindTime.Booking(option, " Lighting plan ", "sam", ["Alex Mercer", "megan@harbourlane.example"], null, null);

        Assert.Equal(("Lighting plan", "sam", Tuesday), (booked.Title, booked.Calendar, booked.Date));
        Assert.Equal(new TimeOnly(10, 30), booked.End);
        Assert.Equal(2, booked.Attendees.Count);
    }

    // Meeting prep packs

    [Fact]
    public void A_brief_gathers_the_people_their_client_mails_tasks_money_and_files()
    {
        var client = new Client { Id = "ashby", Name = "Ashby and Cole Architects", Email = "accounts@ashbycole.example" };
        var daniel = new Person { Id = "p1", Name = "Daniel Ashby", Company = "Ashby and Cole", Role = "Partner", ClientId = "ashby", Notes = "Prefers mornings.", Emails = [new ContactWay("Work", "daniel@ashbycole.example")] };
        var sam = new Person { Id = "p2", Name = "Sam Mercer", Emails = [new ContactWay("Work", "sam@mercerstudio.example")] };
        MailSummary Mail(uint uid, string from, int daysAgo, string subject) => new()
        {
            AccountId = "a", Folder = "INBOX", Uid = uid, From = new MailPerson(null, from), Subject = subject, Date = new DateTimeOffset(Monday.AddDays(-daysAgo).ToDateTime(new TimeOnly(9, 0))),
        };
        var meeting = Meeting("Plot 6 call", Tuesday, 9, 30, 60, who: ["Daniel Ashby", "Sam Mercer", "Someone New"]) with { Notes = "Colour boards\nSnagging" };
        var facts = new MeetingPackFacts
        {
            Meeting = meeting, Today = Monday, Contacts = [daniel, sam], Clients = [client],
            Mail = [Mail(1, "daniel@ashbycole.example", 1, "Snagging list"), Mail(2, "sam@mercerstudio.example", 0, "From Sam"), Mail(3, "accounts@ashbycole.example", 3, "Remittance"),
                Mail(4, "daniel@ashbycole.example", 9, "Old"), Mail(5, "daniel@ashbycole.example", 12, "Older")],
            Projects = [new Project { Id = "p", Name = "Plot 6", ClientId = "ashby" }],
            Tasks = [Task("Order fabrics", 2), Task("Done one", 0, done: true)],
            Todos = [new TaskItem { Id = "t", Title = "Send drawings", Customer = "Ashby and Cole Architects" }],
            Documents = [new StoredDocument
            {
                Id = "d", Status = DocumentStatus.Issued,
                Document = new Document { Kind = DocumentKind.Invoice, Origin = DocumentOrigin.New, Number = "INV-7", Customer = new Customer { Name = "Ashby and Cole Architects" }, DueOrExpiryDate = Monday.AddDays(-3), Currency = "GBP",
                    Lines = [new Line { Description = "Design", Quantity = 1, UnitPrice = 1200m }] },
            }],
            Files = [new BriefFile("/w/Ashby/boards.pdf", new DateTimeOffset(Monday.AddDays(-2).ToDateTime(new TimeOnly(9, 0)))), new BriefFile("/w/Ashby/old.pdf", new DateTimeOffset(Monday.AddDays(-40).ToDateTime(new TimeOnly(9, 0))))],
            PeopleWorkedFor = ["Sam", "Alex"],
        };
        var pack = MeetingBriefs.Gather(facts);

        Assert.Equal(["Daniel Ashby, Partner, Ashby and Cole", "Sam Mercer", "Someone New"], pack.People.Select(p => p.Line));
        Assert.Equal("ashby", pack.Client?.Id);
        Assert.Equal(["Snagging list", "Remittance", "Old"], pack.LastMails.Select(m => m.Subject)); // not Sam's own mail
        Assert.Equal(["Order fabrics (due Wednesday)", "Send drawings"], pack.OpenTasks);
        var money = Assert.Single(pack.Money);
        Assert.StartsWith("INV-7: ", money, StringComparison.Ordinal);
        Assert.Contains("overdue since 3 days ago", money, StringComparison.Ordinal);
        Assert.Equal(["boards.pdf"], pack.Files.Select(f => f.Name));

        var sections = MeetingBriefs.Sections(pack, Monday);
        Assert.Equal(["Who's coming", "Client", "Agenda", "Join", "Last mails", "Open tasks", "Invoices and quotes", "Files changed lately", "Notes on the people"], sections.Select(s => s.Heading));
        Assert.Equal(["Colour boards", "Snagging"], sections.Single(s => s.Heading == "Agenda").Lines);
        var (subject, body) = MeetingBriefs.Draft(pack, Monday, "Sam", "Eddie");
        Assert.Equal("Brief: Plot 6 call, Tue 1 Dec 09:30", subject);
        Assert.StartsWith("Hi Sam,\n\nHere's a short brief for Plot 6 call: Tuesday 1 December, 09:30 to 10:30, Zoom.\n\nWho's coming\n- Daniel Ashby", body, StringComparison.Ordinal);
        Assert.Contains("- Daniel Ashby: Prefers mornings.", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Briefs_are_for_the_next_working_day_s_meetings_with_someone_in_them()
    {
        var friday = Monday.AddDays(4);
        Assert.Equal(Tuesday, MeetingBriefs.NextWorkingDay(Monday));
        Assert.Equal(Monday.AddDays(7), MeetingBriefs.NextWorkingDay(friday));
        var diaries = new DiarySettings { Calendars = [new("sam", "Sam", "blue"), new("family", "Family", "pink", Family: true)] };
        var events = new[]
        {
            Meeting("client call", Tuesday, 9, 0, 30, who: ["Daniel"]),
            Meeting("alone", Tuesday, 10, 0, 30),
            Meeting("parents", Tuesday, 18, 0, 30, "family", who: ["Teacher"]),
            DayPlan.Block(new PlannedSlot("t", "Task block", Tuesday, new(11, 0), new(11, 30))) with { Attendees = ["x"] },
            Meeting("visit", Tuesday, 8, 0, 30) with { Customer = "Greenway Lettings" },
        };
        Assert.Equal(["visit", "client call"], MeetingBriefs.Worth(events, diaries, Tuesday).Select(e => e.Id));

        var result = new MorningResult { Day = Monday, BriefsChecked = true, Briefs = [new BriefMeeting("e", "client call", Tuesday, new(9, 0)), new BriefMeeting("f", "visit", Tuesday, new(8, 0))] };
        Assert.Equal("Briefs ready for 2 meetings tomorrow", MorningLines.Briefs(result));
        Assert.True(MorningLines.HasAnything(result));
        Assert.Null(MorningLines.Briefs(result with { BriefsChecked = false }));
    }

    // Sam's list and Alex's list

    private static PersonListFacts ListFacts()
    {
        MailSummary Mail(uint uid, string from, string subject, string group, int daysAgo = 0, string preview = "", bool answered = false) => new()
        {
            AccountId = "a", Folder = "INBOX", Uid = uid, MessageId = $"<m{uid}>", From = new MailPerson(null, from), Subject = subject, Preview = preview,
            Keywords = [group], Answered = answered, Date = new DateTimeOffset(Monday.AddDays(-daysAgo).ToDateTime(new TimeOnly(9, 0))),
        };
        return new PersonListFacts
        {
            Today = Monday.AddDays(2),
            Person = new Principal("sam", "Sam", "blue"),
            Names = ["Sam Mercer"],
            Addresses = ["sam@mercerstudio.example"],
            Tasks =
            [
                Task("Book the train", 1, forId: "sam"),
                Task("Late one", 0, forId: "sam"),
                Task("Refund form", 5, forId: "sam", waitingFor: "LNER"),
                Task("Ordered samples", null, forId: "sam", done: true),
                Task("Alex's thing", 1, forId: "alex"),
                Task("Sign the lease", 3, forId: "alex", waitingFor: "Sam Mercer"),
                Task("Train task", 2, forId: "sam") with { Mail = new TaskMail("a", "INBOX", 2, "<m2>", "Invoice query", null, default) },
            ],
            Todos = [new TaskItem { Id = "td", Title = "Renew railcard", For = "sam", Due = Monday.AddDays(5) }],
            Inbox =
            [
                Mail(1, "sam@mercerstudio.example", "Train to London", "wants-time", daysAgo: 5),
                Mail(2, "sam@mercerstudio.example", "Invoice query", "wants-money"),
                Mail(3, "sam@mercerstudio.example", "Just so you know", "fyi"),
                Mail(4, "sam@mercerstudio.example", "Answered already", "decision", answered: true),
                Mail(5, "tom@site.example", "Kitchen quotes", "decision", preview: "Sam, I need a yes by Friday"),
                Mail(6, "tom@site.example", "Not for Sam's eyes?", "fyi"),
                Mail(7, "sam@mercerstudio.example", "Lunch with Megan", "wants-time"),
            ],
            Events = [new CalendarEvent { Id = "booked", Title = "Lunch", Date = Monday.AddDays(3), Start = new(12, 30), MailId = "<m7>" }],
        };
    }

    [Fact]
    public void A_person_s_list_has_their_tasks_mail_diary_asks_and_what_waits_on_them()
    {
        var list = PersonLists.Build(ListFacts());
        string Show(PersonSection s) => string.Join(" | ", list.In(s).Select(l => $"{l.Title}: {l.Standing}"));

        Assert.Equal("Sign the lease: Waiting on you for 6 days | Kitchen quotes: tom@site.example needs a decision", Show(PersonSection.NeedFromThem));
        Assert.Equal("Late one: Late: was due 2 days ago | Book the train: Late: was due yesterday | Train to London: Not in the diary yet, asked 7 days ago"
            + " | Train task: Due today | Renew railcard: Due Saturday | Invoice query: Task: Train task", Show(PersonSection.InHand));
        Assert.Equal("Refund form: Waiting on LNER for 6 days", Show(PersonSection.Waiting));
        Assert.Equal("Ordered samples: Done | Lunch with Megan: In the diary for tomorrow at 12:30", Show(PersonSection.Done));
        Assert.DoesNotContain(list.Lines, l => l.Title is "Alex's thing" or "Just so you know" or "Answered already");
    }

    [Fact]
    public void The_update_and_the_agenda_section_are_written_from_the_list()
    {
        var list = PersonLists.Build(ListFacts());
        var (subject, body) = PersonLists.Update(list, Monday.AddDays(2), "Eddie");

        Assert.Equal("Where things stand, 2 December", subject);
        Assert.StartsWith("Hi Sam,\n\nHere's where your things stand.\n\nDone this week\n- Ordered samples\n", body, StringComparison.Ordinal);
        Assert.Contains("In hand\n- Late one (late: was due 2 days ago)\n", body, StringComparison.Ordinal);
        Assert.Contains("Waiting on\n- Refund form (waiting on LNER for 6 days)\n", body, StringComparison.Ordinal);
        Assert.Contains("Need from you\n- Sign the lease (waiting on you for 6 days)\n", body, StringComparison.Ordinal);
        Assert.True(body.IndexOf("Done this week", StringComparison.Ordinal) < body.IndexOf("Need from you", StringComparison.Ordinal));

        var (heading, lines) = PersonLists.Agenda(list);
        Assert.Equal("Sam's list", heading);
        Assert.Equal("Need from you: Sign the lease", lines[0]);
        var agenda = Briefs.Weekly(new BriefFacts { Today = Monday }, "Eddie", Monday, people: [(heading, lines)]).Body;
        Assert.Contains("6. Sam's list\n- Need from you: Sign the lease\n", agenda, StringComparison.Ordinal);
        Assert.Contains("7. Anything else", agenda, StringComparison.Ordinal);
    }

    [Fact]
    public void A_task_block_goes_to_Google_private_with_its_task_and_comes_back_linked()
    {
        var block = DayPlan.Block(new PlannedSlot("task-1", "Chase Ashby invoice", Monday, new(9, 30), new(10, 0)));
        var body = GoogleEvents.New(block, "Europe/London", ["daniel@ashbycole.example"]);

        Assert.Equal("private", (string?)body["visibility"]);
        Assert.Equal("task-1", (string?)body["extendedProperties"]?["private"]?[GoogleEvents.TaskProperty]);
        Assert.Equal("daniel@ashbycole.example", (string?)body["attendees"]?[0]?["email"]);

        body["id"] = "g1";
        var read = GoogleEvents.Read(body, "sam", "cal", TimeZoneInfo.Utc);
        Assert.Equal(("task-1", true), (read?.TaskId, read?.Private ?? false));
    }

    [Fact]
    public void An_offered_time_reads_in_the_diaries_time_and_the_assistant_s()
    {
        var option = new TimeOption(Monday, new(9, 0), new(10, 0));
        var diaries = new DiarySettings { TheirZone = "Europe/London", MyZone = "Africa/Johannesburg" };

        Assert.Equal("09:00 to 10:00 UK · 11:00 to 12:00 SAST", FindTime.Both(option, diaries));
        Assert.Equal("09:00 to 10:00 UK", FindTime.Both(option, diaries with { MyZone = "Europe/London" }));
        var london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var joburg = TimeZoneInfo.FindSystemTimeZoneById("Africa/Johannesburg");
        Assert.Equal(new TimeOnly(11, 0), FindTime.InZone([option], london, joburg)[0].Start);
    }
}

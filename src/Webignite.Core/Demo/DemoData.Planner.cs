using Webignite.Core.Notes;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Core.Demo;

// The Planner side: the PA's routines, each company's admin, Sam's client projects, Alex's book launch, the family
// and the ClickUp tasks from Sam's voice notes, each with its board columns; to-dos, notes and client files.
public static partial class DemoData
{
    private static List<Project> Projects(DateOnly today) =>
    [
        new() { Id = "demo-proj-pa", Name = "PA routines", Colour = "#2A9D8F",
            Notes = "The daily, weekly and monthly routines: inbox, voice notes into ClickUp, reconcile, diaries two weeks ahead, the daily summary, Monday's Zoom and the month-end." },
        new() { Id = "demo-proj-sales", Name = "Mercer Sales Systems admin", For = "sam", Colour = "#324376", Notes = "Everything for Sam and the company that isn't a client project." },
        new() { Id = "demo-proj-books", Name = "Alex Mercer Books admin", For = "alex", Colour = "#F68E5F", Notes = "Everything for Alex and the company: festivals, schools, contracts, royalties." },
        new() { Id = "demo-proj-launch", Name = "The Salt Road: launch", For = "alex", Colour = "#F76C5E", Due = today.AddDays(12), Health = ProjectHealth.AtRisk,
            Notes = "Alex's new novel, out in launch week. Radio, launch night, signings, the podcast and the paperback cover." },
        new() { Id = "demo-proj-brightwater", Name = "Brightwater: sales coaching programme", For = "sam", ClientId = "demo-brightwater", Colour = "#586BA4",
            Notes = "Monthly coaching for Daniel's team of 14, plus the January kick-off." },
        new() { Id = "demo-proj-greenway", Name = "Greenway: CRM and pipeline rebuild", For = "sam", ClientId = "demo-greenway", Colour = "#5E9E6E", Health = ProjectHealth.OnTrack,
            Notes = "Phase 1 (pipeline stages) done; phase 2 (reporting and forecasting) quoted." },
        new() { Id = "demo-proj-family", Name = "Family admin", For = "family", Colour = "#E07AA6", Notes = "School, nursery, clubs, birthdays, bookings and the house." },
        new() { Id = "demo-proj-clickup", Name = ClickUp.ProjectName, Colour = "#8E6CC4", Notes = "Tasks in ClickUp, from Sam's voice notes, kept in step every 15 minutes (off in the demo)." },
    ];

    // The board columns of each project.
    private static List<Heading> Headings()
    {
        var list = new List<Heading>();
        void H(string project, params string[] names)
        {
            foreach (var name in names)
                list.Add(new Heading { Id = $"demo-h-{list.Count + 1:00}", ProjectId = project, Name = name, Order = list.Count });
        }
        H("demo-proj-pa", "Daily", "Weekly", "Monthly");
        H("demo-proj-launch", "Before launch", "Launch week", "After launch");
        H("demo-proj-brightwater", "Planning", "Delivery", "Follow-up");
        H("demo-proj-family", "School and nursery", "Clubs", "Birthdays and gifts", "Bookings and the house");
        H("demo-proj-sales", "Diary and travel", "Money", "Clients");
        H("demo-proj-books", "Events and schools", "Money", "Publisher and agent");
        return list;
    }

    private static List<ProjectTask> Tasks(DateOnly today)
    {
        var list = new List<ProjectTask>();
        // Each task is for one of the people the assistant works for, and belongs to a company (none for the family).
        ProjectTask Add(string project, string title, int? due, string who, TaskPriority priority = TaskPriority.Normal, bool done = false,
            string? waitingFor = null, int waitingDays = 0, int? minutes = null, string? heading = null, string? notes = null, bool urgent = false,
            TaskRepeat repeat = TaskRepeat.None, string? client = null)
        {
            var task = new ProjectTask
            {
                Id = $"demo-t-{list.Count + 1:00}",
                ProjectId = project,
                HeadingId = heading,
                Title = title,
                Notes = notes ?? "",
                Due = due is null ? null : today.AddDays(due.Value),
                For = who,
                CompanyId = who == "sam" ? SalesId : who == "alex" ? BooksId : null,
                Priority = priority,
                Urgent = urgent,
                Done = done,
                WaitingFor = waitingFor,
                WaitingSince = waitingFor is null ? null : today.AddDays(-waitingDays),
                Minutes = minutes,
                Repeat = repeat,
                ClientId = client,
                Order = list.Count,
            };
            list.Add(task);
            return task;
        }
        var toFriday = (5 - (int)today.DayOfWeek + 7) % 7;
        var toMonday = (1 - (int)today.DayOfWeek + 7) % 7;
        var lastDay = Dates.MonthStart(today).AddMonths(1).AddDays(-1).DayNumber - today.DayNumber;

        // The PA's routines.
        Add("demo-proj-pa", "Inbox sweep: Sam's inbox and the Books office", 0, "sam", heading: "demo-h-01", repeat: TaskRepeat.Daily, minutes: 30);
        Add("demo-proj-pa", "Voice notes into ClickUp tasks", 0, "sam", heading: "demo-h-01", repeat: TaskRepeat.Daily, minutes: 15);
        Add("demo-proj-pa", "Review the three diaries, two weeks ahead", 0, "family", heading: "demo-h-01", repeat: TaskRepeat.Daily, minutes: 20);
        Add("demo-proj-pa", "Match receipts to card spends", 0, "sam", heading: "demo-h-01", repeat: TaskRepeat.Daily, minutes: 20);
        Add("demo-proj-pa", "Send the daily summary: done, coming up, needs a decision", 0, "sam", heading: "demo-h-01", repeat: TaskRepeat.Daily, minutes: 10);
        Add("demo-proj-pa", "Friday reconcile: both companies in Xero", toFriday, "sam", heading: "demo-h-02", repeat: TaskRepeat.Weekly, minutes: 60);
        Add("demo-proj-pa", "Agenda for Monday's Zoom", toMonday == 0 ? 7 : toMonday - 1, "sam", heading: "demo-h-02", repeat: TaskRepeat.Weekly, minutes: 20);
        Add("demo-proj-pa", "Chase missing receipts (24-hour rule)", toFriday, "alex", heading: "demo-h-02", repeat: TaskRepeat.Weekly, minutes: 15);
        Add("demo-proj-pa", "Month-end packs to Hannah and Ravi", lastDay + 1, "sam", heading: "demo-h-03", repeat: TaskRepeat.Monthly, minutes: 45);
        Add("demo-proj-pa", "Personal spending sheet to Sam", lastDay + 1, "sam", heading: "demo-h-03", repeat: TaskRepeat.Monthly, minutes: 10);
        Add("demo-proj-pa", "Card budgets: business and family", lastDay, "family", heading: "demo-h-03", repeat: TaskRepeat.Monthly, minutes: 15);

        // Mercer Sales Systems.
        Add("demo-proj-sales", "Book Sam's train to London", 1, "sam", TaskPriority.High, minutes: 20, heading: "demo-h-14", notes: "Partners' day at Pipeline Partners, Farringdon. Back the same evening.");
        Add("demo-proj-sales", "Find a lunch with Grace in January", 7, "sam", heading: "demo-h-14");
        Add("demo-proj-sales", "Book a hotel in Edinburgh near Haymarket", 2, "sam", TaskPriority.High, urgent: true, minutes: 20, heading: "demo-h-14");
        Add("demo-proj-sales", "Send Owen the Zoom link for the discovery call", 0, "sam", TaskPriority.High, minutes: 5, heading: "demo-h-14");
        Add("demo-proj-sales", "Send November receipts to Hannah", 2, "sam", heading: "demo-h-15");
        Add("demo-proj-sales", "Answer Leah's query on MSS-0138", 1, "sam", minutes: 15, heading: "demo-h-15", client: "demo-greenway");
        Add("demo-proj-sales", "Kestrel's payment of MSS-0136", 3, "sam", heading: "demo-h-15", waitingFor: "Kestrel Print Group, accounts", waitingDays: 6, client: "demo-kestrel");
        Add("demo-proj-sales", "Pipeline Partners' Q1 rate: get Sam's answer", toFriday, "sam", TaskPriority.High, heading: "demo-h-16", waitingFor: Sam, waitingDays: 2);
        Add("demo-proj-sales", "HubSpot renewal: annual or monthly", 10, "sam", TaskPriority.Low, heading: "demo-h-16", waitingFor: Sam, waitingDays: 1);
        Add("demo-proj-sales", "Reply to the Northern Sales Summit", 3, "sam", heading: "demo-h-16");
        Add("demo-proj-sales", "Signed refund form for the cancelled TransPennine ticket", 6, "sam", heading: "demo-h-15", waitingFor: "TransPennine Express customer relations", waitingDays: 5);
        Add("demo-proj-sales", "Renew the company's contents insurance", null, "sam", done: true, heading: "demo-h-15");
        Add("demo-proj-sales", "Book Manchester: trains, Hotel Indigo, Hawksmoor", null, "sam", done: true, heading: "demo-h-14");

        // Brightwater.
        Add("demo-proj-brightwater", "Send Daniel the kick-off agenda", 0, "sam", TaskPriority.High, heading: "demo-h-07", client: "demo-brightwater", minutes: 20);
        Add("demo-proj-brightwater", "Lunch quotes for the workshop (no nuts)", 2, "sam", heading: "demo-h-07", client: "demo-brightwater");
        Add("demo-proj-brightwater", "Book the extra session for the new starters", 4, "sam", heading: "demo-h-08", client: "demo-brightwater");
        Add("demo-proj-brightwater", "Session notes as a one-page PDF", 5, "sam", heading: "demo-h-09", client: "demo-brightwater");
        Add("demo-proj-brightwater", "Final headcount for the workshop", 1, "sam", heading: "demo-h-07", client: "demo-brightwater", waitingFor: "Daniel Okafor", waitingDays: 5);

        // Greenway.
        Add("demo-proj-greenway", "Agenda for tomorrow's review to Leah", 0, "sam", TaskPriority.High, client: "demo-greenway", minutes: 15);
        Add("demo-proj-greenway", "Phase 2 quote: follow up", 6, "sam", client: "demo-greenway");
        Add("demo-proj-greenway", "Phase 1 sign-off notes", null, "sam", done: true, client: "demo-greenway");

        // Alex Mercer Books.
        Add("demo-proj-books", "Get Alex's decision on the audiobook offer", 3, "alex", TaskPriority.High, heading: "demo-h-19", waitingFor: Alex, waitingDays: 1);
        Add("demo-proj-books", "Move the coffee with Helen so there's time to drive from York", 1, "alex", TaskPriority.High, heading: "demo-h-17");
        Add("demo-proj-books", "Reply to Oakfield Primary: a Wednesday in February", 4, "alex", heading: "demo-h-17");
        Add("demo-proj-books", "Chase Riverside Library for AMB-0029", 1, "alex", heading: "demo-h-18", minutes: 10);
        Add("demo-proj-books", "Tech sheet and parking pass for Northdale", 3, "alex", heading: "demo-h-17", waitingFor: "Graham Hollis", waitingDays: 4);
        Add("demo-proj-books", "Pay the launch night deposit (£150)", 4, "alex", heading: "demo-h-18");
        Add("demo-proj-books", "Add a Zoom link to the planning call", 2, "alex", heading: "demo-h-19");
        Add("demo-proj-books", "Send Kingsmead invoice AMB-0034", null, "alex", done: true, heading: "demo-h-18");

        // The launch.
        Add("demo-proj-launch", "Pick cover A or B for the paperback", 9, "alex", TaskPriority.High, heading: "demo-h-04", waitingFor: Alex, waitingDays: 4);
        Add("demo-proj-launch", "Launch night running order to Helen", 2, "alex", heading: "demo-h-04");
        Add("demo-proj-launch", "Bunting and table for the launch", 7, "alex", heading: "demo-h-04");
        Add("demo-proj-launch", "Radio York: directions and parking", 1, "alex", heading: "demo-h-04");
        Add("demo-proj-launch", "Launch week: hotel in York for the signing?", 9, "alex", heading: "demo-h-05", priority: TaskPriority.Low);
        Add("demo-proj-launch", "Thank-you notes to the bookshop and Larkspur", 14, "alex", heading: "demo-h-06");
        Add("demo-proj-launch", "Review copies posted to the festivals", null, "alex", done: true, heading: "demo-h-04");

        // The family.
        Add("demo-proj-family", "Order Isla's Lego Friends treehouse for her birthday", 3, "family", TaskPriority.High, heading: "demo-h-12", minutes: 10);
        Add("demo-proj-family", "Present for Maisie's party (unicorns, about £15)", 5, "family", heading: "demo-h-12");
        Add("demo-proj-family", "Childcare for Noah and Isla on the inset day", 3, "family", TaskPriority.High, heading: "demo-h-10", urgent: true);
        Add("demo-proj-family", "Confirm Ella's swimming place for spring", 7, "family", heading: "demo-h-11");
        Add("demo-proj-family", "Pay Noah's football subs and tournament entry", 10, "family", heading: "demo-h-11");
        Add("demo-proj-family", "Book Ella's parents' evening slots", 3, "family", heading: "demo-h-10");
        Add("demo-proj-family", "Nativity tickets: reply to St Anne's", 2, "family", heading: "demo-h-10");
        Add("demo-proj-family", "Ski trip deposit for Ella", 12, "family", heading: "demo-h-10");
        Add("demo-proj-family", "Cornwall: second charge on the drive home", 14, "family", heading: "demo-h-13");
        Add("demo-proj-family", "Grandma Jean's card in the post", 6, "family", heading: "demo-h-12");
        Add("demo-proj-family", "Tell Grandma Jean the Cornwall dates", null, "family", done: true, heading: "demo-h-13");

        // ClickUp, from Sam's voice note.
        ProjectTask Up(ProjectTask task, string id) => task with { ClickUpId = id, ClickUpUrl = "https://app.clickup.example/t/" + id };
        Add("demo-proj-clickup", "Send Fraser the pre-workshop questionnaire", 2, "sam", notes: "From Sam's voice note.");
        list[^1] = Up(list[^1], "86c1a7f2");
        Add("demo-proj-clickup", "Two lunch quotes for the Brightwater workshop", 2, "sam", notes: "From Sam's voice note. Nothing with nuts.");
        list[^1] = Up(list[^1], "86c1a7f3");
        Add("demo-proj-clickup", "Chase Kestrel on MSS-0136 before the Manchester visit", 1, "sam", TaskPriority.High, notes: "From Sam's voice note.");
        list[^1] = Up(list[^1], "86c1a7f4");

        // Labels, each in its own colour on the board, the list and My day (Settings, Colours).
        var labels = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Pick cover A or B for the paperback"] = ["Decision"],
            ["Launch night running order to Helen"] = ["Events"],
            ["Bunting and table for the launch"] = ["Events", "Buy"],
            ["Radio York: directions and parking"] = ["Travel"],
            ["Launch week: hotel in York for the signing?"] = ["Travel", "Decision"],
            ["Order Isla's Lego Friends treehouse for her birthday"] = ["Buy"],
            ["Present for Maisie's party (unicorns, about £15)"] = ["Buy"],
            ["Childcare for Noah and Isla on the inset day"] = ["School"],
            ["Book Ella's parents' evening slots"] = ["School"],
            ["Nativity tickets: reply to St Anne's"] = ["School", "Events"],
            ["Ski trip deposit for Ella"] = ["School", "Pay"],
            ["Pay Noah's football subs and tournament entry"] = ["Pay"],
        };
        for (var i = 0; i < list.Count; i++)
            if (labels.TryGetValue(list[i].Title, out var tags))
                list[i] = list[i] with { Tags = tags };
        return list;
    }

    private static List<TaskItem> Todos(DateOnly today, DateTimeOffset now) =>
    [
        new() { Id = "demo-todo-1", Title = "Morning sweep: mail, diaries, card spends", Due = today, Created = now },
        new() { Id = "demo-todo-2", Title = "Weekly agenda for Monday's Zoom", Due = today.AddDays(2), Created = now },
        new() { Id = "demo-todo-3", Title = "Renew Alex's railcard", Due = today.AddDays(4), For = "alex", CompanyId = BooksId, Created = now },
        new() { Id = "demo-todo-4", Title = "Post Grandma Jean's birthday card", Due = today.AddDays(6), For = "family", Created = now },
        new() { Id = "demo-todo-5", Title = "Personal spending sheet: Boots on Sam's card", Due = today.AddDays(1), For = "sam", Created = now },
    ];

    private static List<Notebook> NotebooksFor(DateTimeOffset now) =>
    [
        new() { Id = "demo-nb-pa", Name = "PA notebook", Folders = ["Sam", "Alex", "Family", "Routines"], Created = now.AddDays(-20) },
    ];

    // The assistant's own notes: how each of them likes things done, the routines, and notes about a client and the launch.
    private static List<Note> NotesFor(DateTimeOffset now)
    {
        Note N(string id, string folder, string title, string text, int daysAgo, string? client = null, string? project = null, bool pinned = false) => new()
        {
            Id = id, NotebookId = "demo-nb-pa", Folder = folder, Title = title, Text = text, ClientId = client, ProjectId = project, Pinned = pinned,
            Created = now.AddDays(-daysAgo - 3), Changed = now.AddDays(-daysAgo),
        };
        return
        [
            N("demo-note-1", "Routines", "Priority matrix: how I say yes or no",
                "Do now: paying clients, the children, anything due in two days.\nPlan it: new business, festivals and schools for Alex.\nQuick or hand over: suppliers, bookings, admin.\nLater: newsletters, nice-to-haves.\n- Never in Alex's launch week unless it's the launch.\n- Never Friday afternoons for Sam.\n- Travel time either side of every visit.", 2, pinned: true),
            N("demo-note-2", "Sam", "Sam: how he likes his diary",
                "No calls before 9:30. Standard class unless the train is over two hours. Quarter-end (last two weeks) is pipeline reviews only. Coffee black.", 6),
            N("demo-note-3", "Alex", "Alex: launch week plan",
                "Radio York 09:00 this week, then launch week: launch night at Ripon Road Books 18:30, BBC Radio Leeds 08:15 the next morning, the York signing at 12:00, the podcast after. Writing mornings stay clear otherwise.", 1, project: "demo-proj-launch"),
            N("demo-note-4", "Family", "School, nursery and clubs",
                "Ella (12): Fairfax Academy, swimming weekly at 17:00, drama club after school.\nNoah (9): St Anne's, football weekly at 10:00, PE kit (My day shows the day).\nIsla (6): St Anne's, ballet weekly at 16:15.\nTheo (3): Little Acorns, four days a week.\nGrandma Jean collects on Wednesdays.", 9),
            N("demo-note-5", "Routines", "Daily summary: the shape",
                "Done today. Coming up (the next two days). Needs a decision (yes or no, with a date). Three lines each at most.", 12),
            N("demo-note-6", "Sam", "Brightwater: what Daniel likes",
                "One-page PDF notes after each session. Nut allergy: check every lunch. Chloe Hart runs his diary.", 4, client: "demo-brightwater"),
            N("demo-note-7", "Routines", "Receipts: which company",
                "Books, festivals, schools, launch: Alex Mercer Books. Clients, CRM, sales travel: Mercer Sales Systems. Kids and gifts: family card. Anything personal on a company card goes on the personal spending sheet.", 15),
        ];
    }

    // A few files in each client's folder, so the client's page, Files and the meeting briefs have something to show.
    private static List<DemoFile> FilesFor() =>
    [
        new("Brightwater Logistics Ltd", "Coaching programme plan.txt", "Brightwater sales coaching programme: monthly sessions, January kick-off, objection handling, pipeline hygiene.", 3),
        new("Brightwater Logistics Ltd", "Session notes, November.txt", "Session notes: role-play on discovery questions; three new starters to onboard.", 6),
        new("Greenway Software Ltd", "Pipeline stages v2.txt", "Greenway pipeline stages: Lead, Qualified, Demo, Proposal, Negotiation, Won, Lost.", 2),
        new("Greenway Software Ltd", "Phase 2 scope.txt", "Phase 2: reporting and forecasting. Four weeks. Quote MSQ-0057.", 12),
        new("Kestrel Print Group", "Sales process audit.txt", "Kestrel audit: findings and the CRM adoption plan.", 20),
        new("Harbour Lane Coffee Roasters", "Playbook outline.txt", "Sales playbook outline for the wholesale team: cafes, delis, offices.", 6),
        new("Thistle Analytics Ltd", "Pre-workshop questionnaire.txt", "Questions for Thistle's team before the kick-off.", 1),
        new("Northdale Book Festival", "Event details.txt", "Talk 14:00 Town Hall, signing after. Green room from 13:00. Authors' entrance on Claypath.", 6),
    ];
}

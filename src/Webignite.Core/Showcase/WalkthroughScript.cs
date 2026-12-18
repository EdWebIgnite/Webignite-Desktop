namespace Webignite.Core.Showcase;

/// <summary>
/// The demo walkthrough: Ignis shown section by section on the made-up South African web studio
/// (<see cref="Demo.StudioDemo"/>), for showing the app to someone. It waits on each step
/// until the presenter clicks Next, so they can talk over it. Started from Settings, Help and what's new; it opens
/// in a copy of Ignis of its own, so the presenter's data is never shown or touched. Captions are short plain South
/// African English. No web tools, and nothing reaches Xero: the demo is never connected to anything.
/// </summary>
public static class WalkthroughScript
{
    public static IReadOnlyList<TourStep> Steps { get; } =
    [
        TourStep.Card("Ignis", "Ignis", "One app for a studio's mail, clients, quotes, invoices and projects. Everything here is a made-up studio."),

        TourStep.Card("Overview", "Overview", "The day at a glance."),
        TourStep.On("Overview", "Overview", "Overview opens every morning: what's due, what's owed and what needs a decision, from every part of the app.",
            "type:OverviewView"),
        TourStep.On("Overview", "Overview", "Claude and ChatGPT can prepare quotes, tasks and replies. Each one waits on Overview until you confirm it.",
            null),

        TourStep.Card("Mail", "Mail", "Every mailbox in one place."),
        TourStep.On("Mail", "Mail", "All the mailboxes in one inbox, sorted into groups such as Wants money and Needs a decision.",
            "type:MailView"),
        TourStep.On("Mail", "Mail", "A mail can become a task, be filed under a project, or be answered from a saved reply. Anything sent waits a few seconds so it can be undone.",
            "type:MailView", "walk.mail.open"),

        TourStep.Card("Clients", "Clients", "Everything about a client on one page."),
        TourStep.On("Clients", "Clients", "Every client, with what they owe. Search finds a client by name, person or email.",
            "type:ClientsView"),
        TourStep.On("Clients", "Clients", "A client's page: their people, quotes, invoices, projects, mail, files and notes together.",
            "type:ClientDetailView", "walk.client"),

        TourStep.Card("Quotes and invoices", "Quotes and invoices", "Made here, in rand, mailed from your own mailbox."),
        TourStep.On("Quotes and invoices", "Quotes", "Quotes, newest first, with where each one stands: draft, sent, accepted or declined.",
            "type:DocumentsView"),
        TourStep.On("Quotes and invoices", "Quotes", "A quote is typed in lines, with products from your list. The PDF and the mail to the client are made from it.",
            "type:DocumentEditorView", "walk.quote"),
        TourStep.On("Quotes and invoices", "Invoices", "An accepted quote becomes an invoice in one click. Unpaid and overdue invoices stand out, ready to chase.",
            "type:DocumentsView"),

        TourStep.Card("Money", "Money and reports", "What came in, and what's still to come."),
        TourStep.On("Money", "Money", "Money: what was paid this month and by whom, matched to the invoices.",
            "type:MoneyView"),
        TourStep.On("Money", "Money", "Reports, under Money: income by month and by client, and what's still owed.",
            null, "walk.reports"),
        TourStep.On("Money", "Retainers", "Recurring: clients billed every month, with the next invoices made for you to check.",
            null),
        TourStep.On("Money", "Renewals", "Renewals: domains, hosting and licences coming up, so none lapses.",
            null),

        TourStep.Card("Projects", "Projects", "Every job from brief to launch."),
        TourStep.On("Projects", "Projects", "All projects: each running job with its client, status, next milestone, progress and who's on it.",
            "text:All projects", "walk.projects.all"),
        TourStep.On("Projects", "Projects", "A project's Overview: the description, its status updates, milestones and the client's people on it.",
            "type:ProjectsView", "walk.project.overview"),
        TourStep.On("Projects", "Projects", "People: who at the client is on the project, their role, and who gets the updates.",
            "text:People", "walk.project.overview"),
        TourStep.On("Projects", "Projects", "The tasks as a board, moved from column to column as the work goes along.",
            "type:ProjectsView", "walk.project.board"),
        TourStep.On("Projects", "Projects", "The timeline: every task and milestone on its dates, to see what has to happen when.",
            "type:ProjectsView", "walk.project.timeline"),

        TourStep.Card("Planner", "Planner", "Your day and the diary."),
        TourStep.On("Planner", "Home", "My day: the tasks given to you across every project, by when they're due.",
            "type:ProjectsView"),
        TourStep.On("Planner", "Calendar", "The calendar: meetings and the tasks that have a day, in a month, a week or a day.",
            "type:CalendarView"),
        TourStep.On("Planner", "FindTime", "Find a time looks at everyone's diaries and offers times that suit, ready to send.",
            "type:FindTimeView"),

        TourStep.Card("Notes and files", "Notes and files", "Kept with the client they belong to."),
        TourStep.On("Notes and files", "Notes", "Notes in notebooks and folders, with checklists, pictures and links to clients.",
            "type:NotesView"),
        TourStep.On("Notes and files", "Files", "Each client's folder on this PC, with tags, previews and search.",
            "type:FilesView"),

        TourStep.Card("Time", "Time", "Hours logged, then invoiced."),
        TourStep.On("Time", "Time", "Log hours with a timer or by hand, see them per client and project, and put them on an invoice.",
            "type:TimeView"),

        TourStep.Card("Assistants", "Assistants and the phone", "Help that never acts on its own."),
        TourStep.On("Assistants", "Overview", "Claude and ChatGPT only draft. They never send, approve, pay or delete anything. You do that.",
            null),
        TourStep.Card("Assistants", "Ignis on Android", "Mail, clients, quotes and invoices on the phone, kept in step with the PC."),

        TourStep.Card("Done", "That's Ignis", "Mail, clients, quotes, invoices and projects, in one place."),
    ];

    /// <summary>"Projects · 22 of 38".</summary>
    public static string Progress(IReadOnlyList<TourStep> steps, int index) =>
        $"{steps[index].Section} · {index + 1} of {steps.Count}";
}

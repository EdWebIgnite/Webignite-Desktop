namespace Webignite.Core.Showcase;

/// <summary>
/// The showcase tour: about three minutes on the demo, the bigger features only, in the order of a PA's day for
/// Sam and Alex Mercer, their two companies and four children. Captions are short, plain British English, and
/// say where something only works once a real account (Google, ClickUp, Xero) is connected.
/// docs/showcase/tour.md is the shot list made from it.
/// </summary>
public static class TourScript
{
    public static IReadOnlyList<TourStep> Steps { get; } =
    [
        TourStep.Card("Webignite", "Webignite", "A PA's desk for two businesses and a family. Everything here is invented demo data."),
        TourStep.On("Webignite", "Overview", "Overview: diary problems, receipts to get in and decisions, across Sam, Alex and both companies.",
            "HeadlineCards"),
        TourStep.On("Webignite", "Overview", "Claude and ChatGPT can prepare tasks and replies, but each one waits here for you to confirm.",
            "card:Waiting for you to confirm"),

        TourStep.Card("Morning", "Morning", "The routine has run before you start."),
        TourStep.On("Morning", "Home", "Your morning: inbox sorted, mail gone quiet with Draft a chase, diary fixes and receipts matched.",
            "type:MorningCardView", "morning.open"),
        TourStep.On("Morning", "Home", "Plan my day fits the tasks due soon into today's free time, clear of meetings and travel.",
            "card:Plan for today", "planday.open"),

        TourStep.Card("Mail", "Mail", "Anyone wanting time or money goes through you."),
        TourStep.On("Mail", "Mail", "One click sorts the inbox into Wants time, Wants money, Needs a decision, Family and FYI.",
            "CategoryList"),
        TourStep.On("Mail", "Mail", "One mail at a time: reply, delegate, snooze or archive with one key until the group is clear.",
            "type:MailFocusView", "mail.focus"),
        TourStep.On("Mail", "Mail", "Make a task reads the deadline in the mail, such as \"by Friday\", and sets the due date.",
            "text:Make a task", "mail.focus"),

        TourStep.Card("Diaries", "Diaries", "Three diaries, two weeks ahead."),
        TourStep.On("Diaries", "Calendar", "Sam, Alex and the family in one week. Clashes are outlined, and a call with no link is flagged.",
            "type:PlannerView", "calendar.week"),
        TourStep.On("Diaries", "Calendar", "Two weeks ahead, a line a day, with the busy peaks named so nothing creeps up.",
            "FortnightList", "calendar.fortnight"),
        TourStep.On("Diaries", "FindTime", "Find a time looks in every diary picked and drafts \"Would any of these suit?\" for you to send.",
            "card:Times to offer", "findtime.start"),

        TourStep.Card("Travel", "Travel", "Booked end to end, in one travel document."),
        TourStep.On("Travel", "Trips", "Christmas in Cornwall, day by day. The long electric drive home has no charge stop yet, so it's flagged.",
            "card:Still to sort", "trip.cornwall"),
        TourStep.On("Travel", "Trips", "Travel document makes the whole trip into one PDF to send or print.",
            "text:Travel document (PDF)", "trip.cornwall"),

        TourStep.Card("Bookkeeping", "Bookkeeping", "Two companies, Capital on Tap cards and Xero."),
        TourStep.On("Bookkeeping", "Money", "Card spends for both companies. Each receipt is on a 24 hour clock, with Draft a chase ready.",
            "card:Receipts to get in", "money.cards"),
        TourStep.On("Bookkeeping", "Money", "A spend at a shop that's usually the other company's is flagged, with Move it and Undo.",
            "card:On the wrong company?", "money.cards"),
        TourStep.On("Bookkeeping", "Money", "Budgets per card and category, with what is left this month.",
            "card:Budgets this month", "money.cards"),
        TourStep.On("Bookkeeping", "Home", "Every Friday the week is reconciled: receipts matched, categories set, one chase per card holder.",
            "type:FridayCardView", "friday.open"),
        TourStep.On("Bookkeeping", "Home", "At month-end each company's receipts are packed and the accountant's mail waits for you to send.",
            "type:MonthEndCardView"),

        TourStep.Card("Family", "Family", "Four children, school and clubs."),
        TourStep.On("Family", "Home", "On the day it's needed, My day says what is still to pack for each child.",
            "text:Kit for today"),
        TourStep.On("Family", "Family", "Isla's birthday is ten days away. The reminder stays until Gift bought is clicked.",
            "card:Reminders"),

        TourStep.Card("ClickUp", "Tasks and ClickUp", "Voice notes into tasks."),
        TourStep.On("ClickUp", "Home", "Sam's voice note becomes one task per request, each ready to send to ClickUp with a tick.",
            "card:Tasks from a voice note", "voice.split"),
        TourStep.On("ClickUp", "Projects", "Projects as boards, lists or the priority matrix. Once connected, ClickUp tasks come in every 15 minutes.",
            "Board", "projects.board"),

        TourStep.Card("Done", "Inbox sorted, diaries checked, receipts matched", "Nothing is sent, paid or booked without you."),
    ];

    /// <summary>What Sam's voice note says, as the phone wrote it out, split into tasks on My day.</summary>
    public const string VoiceNote =
        "Morning Eddie. Send Fraser the pre-workshop questionnaire for Edinburgh. Get me two quotes for the " +
        "Brightwater workshop lunch, nothing with nuts. And chase Kestrel on that invoice, nicely, before I see Ruth. Cheers.";

    /// <summary>The sections in order, each once.</summary>
    public static IReadOnlyList<string> Sections => [.. Steps.Select(s => s.Section).Distinct()];

    /// <summary>"Mail · 9 of 28".</summary>
    public static string Progress(IReadOnlyList<TourStep> steps, int index) =>
        $"{steps[index].Section} · {index + 1} of {steps.Count}";
}

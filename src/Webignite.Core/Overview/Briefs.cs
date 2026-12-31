using System.Globalization;
using System.Text;
using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Core.Overview;

/// <summary>What the daily summary and the weekly agenda are built from.</summary>
public sealed record BriefFacts
{
    /// <summary>How far ahead the diaries are read: to the end of the week of next Monday's call, whatever today is.</summary>
    public const int DaysAhead = 14;

    public required DateOnly Today { get; init; }
    public IReadOnlyList<ProjectTask> Tasks { get; init; } = [];
    public IReadOnlyList<TaskItem> Todos { get; init; } = [];

    /// <summary>The diaries from a week back to the end of the week the next call is in.</summary>
    public IReadOnlyList<CalendarEvent> Events { get; init; } = [];
    public DiarySettings Diaries { get; init; } = new();
    public IReadOnlyList<StoredDocument> Documents { get; init; } = [];
    public IReadOnlyList<MoneyEntry> Entries { get; init; } = [];
    public CardSettings Cards { get; init; } = new();

    /// <summary>Unanswered mail in Needs a decision.</summary>
    public IReadOnlyList<MailSummary> Decisions { get; init; } = [];
    public IReadOnlyList<SweepAlert> Alerts { get; init; } = [];
    public People.CompanySettings Companies { get; init; } = new();
}

/// <summary>
/// The daily summary and the weekly agenda: drafts written from what is in the app, for the assistant to read,
/// change and send to the people they work for. Done today, coming up, needs a decision; and for the weekly Zoom,
/// last week, the week ahead in the diaries, decisions, money and who is being waited on. Text people read uses the
/// invariant culture, so it reads the same from any PC.
/// </summary>
public static class Briefs
{
    private const int Most = 8;

    private static string Day(DateOnly day) => day.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
    private static string Time(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "All day";

    internal static bool DoneOn(ProjectTask t, DateOnly from, DateOnly to) =>
        t.Done && PlannerHome.DoneAt(t) is var at
        && DateOnly.FromDateTime(at.LocalDateTime) is var day && day >= from && day <= to;

    internal static bool DoneOn(TaskItem t, DateOnly from, DateOnly to) =>
        t.Done && t.DoneAt is { } at && DateOnly.FromDateTime(at.LocalDateTime) is var day && day >= from && day <= to;

    private static IEnumerable<string> DoneBetween(BriefFacts facts, DateOnly from, DateOnly to) =>
        facts.Tasks.Where(t => DoneOn(t, from, to)).Select(t => t.Title)
            .Concat(facts.Todos.Where(t => DoneOn(t, from, to)).Select(t => t.Title));

    private static void Section(StringBuilder text, string heading, List<string> lines, string none)
    {
        text.Append(heading).Append('\n');
        if (lines.Count == 0)
            text.Append("- ").Append(none).Append('\n');
        foreach (var line in lines.Take(Most))
            text.Append("- ").Append(line).Append('\n');
        if (lines.Count > Most)
            text.Append(CultureInfo.InvariantCulture, $"- and {lines.Count - Most} more\n");
        text.Append('\n');
    }

    private static string Meeting(CalendarEvent e) => $"{Time(e.Start)} {e.Title}" + (e.Location is { Length: > 0 } where ? $", {where}" : "");

    private static List<string> DecisionLines(BriefFacts facts) =>
        [.. facts.Decisions.Select(m => $"{m.From?.Name ?? m.From?.Address ?? "Someone"}: {m.Subject}"),
            .. facts.Documents.Where(d => d.Status == DocumentStatus.AwaitingApproval).Select(d => $"Approve the {(d.Document.Kind == DocumentKind.Quote ? "quote" : "invoice")} for {d.Document.Customer.Name}, {Money.Show(d.Document.Total ?? 0, d.Document.Currency)}")];

    /// <summary>Today's summary: done today, tomorrow's diary and what is due, and what needs a decision.</summary>
    public static (string Subject, string Body) Daily(BriefFacts facts, string myName)
    {
        var today = facts.Today;
        var tomorrow = today.AddDays(1);
        var text = new StringBuilder($"Hi,\n\nHere's where things stand at the end of {Day(today)}.\n\n");
        var paid = facts.Documents.Where(d => d.Settled?.As == Settlement.Paid && DateOnly.FromDateTime(d.Settled.On.LocalDateTime) == today)
            .Select(d => $"{d.Document.Customer.Name} paid {Money.Show(d.Document.Total ?? 0, d.Document.Currency)}");
        Section(text, "Done today", [.. DoneBetween(facts, today, today), .. paid], "Nothing ticked off yet today.");
        Section(text, $"Tomorrow, {Day(tomorrow)}",
            [.. facts.Events.Where(e => e.Date == tomorrow).OrderBy(e => e.Start ?? TimeOnly.MinValue).Select(Meeting),
                .. facts.Tasks.Where(t => !t.Done && t.Due == tomorrow).Select(t => "Due: " + t.Title)], "Nothing in the diaries or due.");
        Section(text, "Needs a decision", DecisionLines(facts), "Nothing waiting on you.");
        var alerts = facts.Alerts.Where(a => a.Urgent || a.Kind is AlertKind.Diary or AlertKind.Invoice or AlertKind.Budget).Select(a => $"{a.Title}: {a.Text}").ToList();
        if (alerts.Count > 0)
            Section(text, "Worth knowing", alerts, "");
        text.Append("Kind regards,\n").Append(myName);
        return ($"Summary for {Day(today)}", text.ToString());
    }

    /// <summary>
    /// The agenda for the weekly Zoom: last week, the week ahead in the diaries, decisions, money, who is being waited
    /// on, and anything else. The week ahead starts on <paramref name="meeting"/>, the day of the call. With
    /// <paramref name="spends"/> (the Friday reconcile's), a section on the week's card spends follows Money. With
    /// <paramref name="people"/> (each person's list, <see cref="Projects.PersonLists.Agenda"/>), a section each follows Waiting on others.
    /// </summary>
    public static (string Subject, string Body) Weekly(BriefFacts facts, string myName, DateOnly meeting, IReadOnlyList<string>? spends = null,
        IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)>? people = null)
    {
        var text = new StringBuilder($"Hi,\n\nHere's the agenda for our call on {Day(meeting)}.\n\n");
        var lastWeek = DoneBetween(facts, meeting.AddDays(-7), meeting.AddDays(-1)).ToList();
        text.Append(CultureInfo.InvariantCulture, $"1. Last week: {Wording.Count(lastWeek.Count, "thing", "things")} done\n");
        foreach (var done in lastWeek.Take(5))
            text.Append("- ").Append(done).Append('\n');
        text.Append('\n');

        text.Append("2. The week ahead\n");
        var flags = Diaries.Check(facts.Events, facts.Diaries, meeting, meeting.AddDays(6)).Where(f => f.Serious).ToList();
        for (var day = meeting; day < meeting.AddDays(7); day = day.AddDays(1))
        {
            var onDay = facts.Events.Where(e => e.Date == day).OrderBy(e => e.Start ?? TimeOnly.MinValue).ToList();
            if (onDay.Count > 0)
                text.Append(Day(day)).Append(": ").Append(string.Join("; ", onDay.Select(Meeting))).Append('\n');
        }
        foreach (var flag in flags.Take(5))
            text.Append("- To sort: ").Append(flag.Text).Append('\n');
        text.Append('\n');

        Section(text, "3. Decisions needed", DecisionLines(facts), "None this week.");

        var overdue = Receivables.Overdue(facts.Documents, meeting);
        var money = new List<string>
        {
            $"Owed to us: {Money.ShowSum(facts.Documents, Receivables.Outstanding)}" + (overdue > 0 ? $", of which {Money.ShowSum(facts.Documents.Where(d => Receivables.IsOverdue(d, meeting)), Receivables.Outstanding)} is overdue" : ""),
            $"Quotes out: {Money.ShowSum(facts.Documents.Where(d => Receivables.IsOpenQuote(d, meeting)), d => d.Document.Total ?? 0)}",
        };
        money.AddRange(Cards.Budgets(facts.Cards, facts.Entries, meeting, facts.Companies).Where(b => b.Over).Select(b => $"Over budget: {b.Title}, {Money.Show(b.Spent, b.Currency)} of {Money.Show(b.Budget.Monthly, b.Currency)}"));
        var receipts = Cards.ReceiptsDue(facts.Cards, facts.Entries, new DateTimeOffset(meeting.ToDateTime(new TimeOnly(9, 0)))).Count(r => r.Late);
        if (receipts > 0)
            money.Add($"{Wording.Count(receipts, "card receipt", "card receipts")} still to get in");
        Section(text, "4. Money", money, "");

        var next = 5;
        if (spends is { Count: > 0 })
            Section(text, $"{next++}. Card spends this week", [.. spends], "");
        Section(text, $"{next++}. Waiting on others",
            [.. facts.Tasks.Where(Waiting.IsWaiting).OrderByDescending(t => Waiting.DaysWaiting(t, meeting)).Select(t => $"{t.WaitingFor}: {t.Title} ({Waiting.Line(t, meeting).ToLowerInvariant()})")],
            "Nobody.");
        foreach (var (heading, lines) in people ?? [])
            Section(text, $"{next++}. {heading}", [.. lines], "Nothing on it.");
        text.Append(CultureInfo.InvariantCulture, $"{next}. Anything else\n\nKind regards,\n").Append(myName);
        return ($"Agenda for {Day(meeting)}", text.ToString());
    }
}

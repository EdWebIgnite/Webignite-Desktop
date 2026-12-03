using System.Globalization;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Projects;

namespace Webignite.Core.Overview;

/// <summary>Which of Overview's headline figures is open, its list showing under the row.</summary>
public enum FigureKind { None, Owed, Quotes, Tasks, Decisions }

/// <summary>
/// Overview's headline figures for the business: money past its due date, quotes waiting on clients, project tasks
/// past their date and mail that needs a decision. Each has a list behind it, worked out the same way, so a click on
/// the figure shows what it counts and lets it be dealt with there.
/// </summary>
public static class BusinessCards
{
    /// <summary>Invoices past their due date with money still owed, the longest late first.</summary>
    public static IReadOnlyList<StoredDocument> OverdueInvoices(IEnumerable<StoredDocument> documents, DateOnly today) =>
        [.. documents.Where(d => Receivables.IsOverdue(d, today)).OrderBy(d => d.Document.DueOrExpiryDate)];

    /// <summary>"R 2 280.00" past its date, "2 invoices, the oldest 14 days late."; a problem when there is any.</summary>
    public static HeadlineCard MoneyOwed(IEnumerable<StoredDocument> documents, DateOnly today)
    {
        var late = OverdueInvoices(documents, today);
        return late.Count == 0
            ? new(Money.Show(0), "Nothing past its due date.", false)
            : new(Money.Show(late.Sum(Receivables.Outstanding)), OverviewCards.Overdue(late, today), true);
    }

    /// <summary>Quotes the client has and hasn't answered, the one waiting longest first.</summary>
    public static IReadOnlyList<StoredDocument> WaitingQuotes(IEnumerable<StoredDocument> documents, DateOnly today) =>
        [.. documents.Where(d => Receivables.IsOpenQuote(d, today)).OrderBy(d => Sent(d) ?? DateOnly.MaxValue)];

    /// <summary>"3", "2 waiting on clients, the oldest sent 12 days ago."; a problem once one has waited two weeks.</summary>
    public static HeadlineCard QuotesWaiting(IEnumerable<StoredDocument> documents, DateOnly today)
    {
        var open = WaitingQuotes(documents, today);
        if (open.Count == 0)
            return new("0", "No quotes waiting on clients.", false);
        var count = Count(open.Count);
        var line = OverviewCards.QuotesOut(open, today);
        if (Sent(open[0]) is { } sent && today.DayNumber - sent.DayNumber is var days and > 0)
            line = $"{line.TrimEnd('.')}, the oldest sent {Wording.Days(days)} ago.";
        return new(count, line, Sent(open[0]) is { } first && today.DayNumber - first.DayNumber >= QuoteChaseDays);
    }

    /// <summary>How long a quote waits before the figure says it wants chasing.</summary>
    public const int QuoteChaseDays = 14;

    /// <summary>The day a quote reached the client: emailed from here, else its date.</summary>
    public static DateOnly? Sent(StoredDocument d) =>
        d.Delivery.Emailed is { } emailed ? DateOnly.FromDateTime(emailed.LocalDateTime) : d.Document.Date;

    /// <summary>Project tasks not done and past their date, in projects still going; the latest first.</summary>
    public static IReadOnlyList<ProjectTask> OverdueTasks(IEnumerable<ProjectTask> tasks, IEnumerable<Project> projects, DateOnly today)
    {
        var going = projects.Where(p => p.Deleted is null && p.Status != ProjectStatus.Done).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return [.. tasks.Where(t => t.Deleted is null && !t.Done && t.Due is { } due && due < today && going.Contains(t.ProjectId))
            .OrderBy(t => t.Due).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>"4", "Most on Bramley website (3), the oldest 5 days late."</summary>
    public static HeadlineCard TasksOverdue(IReadOnlyList<ProjectTask> overdue, IEnumerable<Project> projects, DateOnly today)
    {
        if (overdue.Count == 0)
            return new("0", "Every project task is on time.", false);
        var names = projects.ToDictionary(p => p.Id, p => p.Name, StringComparer.Ordinal);
        var most = overdue.GroupBy(t => t.ProjectId).OrderByDescending(g => g.Count()).First();
        var late = Wording.Days(today.DayNumber - overdue[0].Due!.Value.DayNumber);
        var where = names.TryGetValue(most.Key, out var name) && name.Length > 0 ? name : "one project";
        var line = overdue.GroupBy(t => t.ProjectId).Count() == 1
            ? $"All on {where}, the oldest {late} late."
            : $"Most on {where} ({most.Count()}), the oldest {late} late.";
        return new(Count(overdue.Count), line, true);
    }

    /// <summary>Mail in the decision group that nobody has answered, newest first: what the Needs a decision figure counts.</summary>
    public static IReadOnlyList<MailSummary> DecisionMail(IEnumerable<MailSummary> inbox, string keyword) =>
        [.. inbox.Where(m => !m.Answered && m.Keywords.Contains(keyword, StringComparer.OrdinalIgnoreCase)).OrderByDescending(m => m.Date)];

    /// <summary>"Invoice INV-0042, Bramley Builders: R 1 500.00, 14 days late."</summary>
    public static string InvoiceLine(StoredDocument d, DateOnly today)
    {
        var late = d.Document.DueOrExpiryDate is { } due ? $", {Wording.Days(today.DayNumber - due.DayNumber)} late" : "";
        return $"{Money.Show(Receivables.Outstanding(d))}{late}";
    }

    /// <summary>"R 12 000.00, sent 12 days ago, expires 30 Jan."</summary>
    public static string QuoteLine(StoredDocument d, DateOnly today)
    {
        var parts = new List<string> { Money.Show(d.Document.Total ?? 0) };
        if (Sent(d) is { } sent)
            parts.Add(sent == today ? "sent today" : $"sent {Wording.Days(today.DayNumber - sent.DayNumber)} ago");
        if (d.Document.DueOrExpiryDate is { } expires)
            parts.Add("expires " + expires.ToString("d MMM", CultureInfo.CurrentCulture));
        return string.Join(", ", parts);
    }

    /// <summary>The heading of a quote or invoice in the lists: its number and who it is for.</summary>
    public static string DocumentTitle(StoredDocument d) =>
        (d.Document.Number is { Length: > 0 } number ? number + ", " : "") + d.Document.Customer.Name;

    private static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);
}

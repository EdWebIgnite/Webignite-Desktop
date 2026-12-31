using Webignite.Core.Documents;
using Webignite.Core.Tasks;

namespace Webignite.Core.Calendar;

public enum AgendaKind
{
    Event,
    Task,
    QuoteExpires,
    InvoiceDue,
    ProjectTask,

    /// <summary>A domain, hosting or licence falling due; only the diary lists these.</summary>
    Renewal,

    /// <summary>The day a retainer's invoice is drafted; only the diary lists these.</summary>
    Retainer,
}

/// <summary>One thing on a day: an event, a task, or a date from a quote or invoice.</summary>
public sealed record AgendaItem(DateOnly Date, AgendaKind Kind, string Title, TimeOnly? Time, string SourceId, bool Done = false)
{
    /// <summary>When an event ends, for the week's hours; null for anything without an end.</summary>
    public TimeOnly? End { get; init; }

    /// <summary>For an entry: the diary it is in (<see cref="DiaryCalendar.Key"/>), for colouring its chip.</summary>
    public string? Calendar { get; init; }

    /// <summary>For an entry: the kind guessed from it before its diary is known (<see cref="Layout.EventKinds.Guess"/>).</summary>
    public Layout.EventKind EventKind { get; init; }

    /// <summary>For an entry: it takes none of the day's time (<see cref="CalendarEvent.Free"/>), so it isn't counted as a meeting.</summary>
    public bool Free { get; init; }

    /// <summary>For an entry: time set aside for a task by Plan my day (<see cref="DayPlan.IsBlock"/>), not a meeting.</summary>
    public bool ForTask { get; init; }

    /// <summary>Timed items first in time order, then all-day items.</summary>
    public (int, TimeOnly, AgendaKind) SortKey => (Time is null ? 1 : 0, Time ?? TimeOnly.MinValue, Kind);
}

/// <summary>Brings events, tasks and document dates together for the calendar and planner.</summary>
public static class Agenda
{
    /// <param name="projectTasks">Project tasks due in the range, already made into items (see <c>ProjectRules.Agenda</c>).</param>
    public static IReadOnlyList<AgendaItem> Build(DateOnly from, DateOnly to, IEnumerable<CalendarEvent> events,
        IEnumerable<TaskItem> tasks, IEnumerable<StoredDocument> documents, IEnumerable<AgendaItem>? projectTasks = null)
    {
        var items = new List<AgendaItem>(projectTasks ?? []);
        bool InRange(DateOnly date) => date >= from && date <= to;

        foreach (var e in events.Where(e => InRange(e.Date)))
            items.Add(new AgendaItem(e.Date, AgendaKind.Event, e.Title, e.Start, e.Id) { End = e.End, Calendar = e.Calendar, Free = e.Free, ForTask = DayPlan.IsBlock(e), EventKind = Layout.EventKinds.Guess(e) });

        foreach (var t in tasks.Where(t => t.Due is { } due && InRange(due)))
            items.Add(new AgendaItem(t.Due!.Value, AgendaKind.Task, t.Title, t.DueTime, t.Id, t.Done));

        // Only documents that went to Xero carry real dates; drafts would just clutter the calendar.
        foreach (var d in documents.Where(d => d.Status is DocumentStatus.InXero or DocumentStatus.Issued && d.Settled is null && d.Document.DueOrExpiryDate is { } date && InRange(date)))
        {
            var doc = d.Document;
            var name = Webignite.Core.Documents.OwnInvoicing.NumberOf(d) ?? (doc.Kind == DocumentKind.Quote ? "Quote" : "Invoice");
            var customer = string.IsNullOrWhiteSpace(doc.Customer.Name) ? "" : $" ({doc.Customer.Name})";
            items.Add(doc.Kind == DocumentKind.Quote
                ? new AgendaItem(doc.DueOrExpiryDate!.Value, AgendaKind.QuoteExpires, $"{name} expires{customer}", null, d.Id)
                : new AgendaItem(doc.DueOrExpiryDate!.Value, AgendaKind.InvoiceDue, $"{name} due{customer}, {Money.Show(d, Receivables.Outstanding(d) is > 0 and var left ? left : doc.Total ?? 0)}", null, d.Id));
        }

        return items.OrderBy(i => i.Date).ThenBy(i => i.SortKey).ToList();
    }

    /// <summary>The Monday-to-Sunday weeks that cover a month, as the month grid shows them.</summary>
    public static (DateOnly First, DateOnly Last) MonthGrid(int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        var start = Dates.WeekStart(first);
        var lastOfMonth = first.AddMonths(1).AddDays(-1);
        var end = lastOfMonth.AddDays((7 - (int)lastOfMonth.DayOfWeek) % 7);
        return (start, end);
    }
}

using System.Globalization;

namespace Webignite.Core.Calendar;

/// <summary>An entry over several days as the calendar keeps it: a part for each day, each knowing the whole (<see cref="EventSpan"/>).</summary>
public static class EventDays
{
    /// <summary>
    /// The parts of an entry between two days: itself when it is on one day. <paramref name="end"/> is when all of it ends:
    /// for all day its last day, for a timed one the moment itself, where midnight belongs to the day before.
    /// </summary>
    /// <param name="id">The id of the part on a later day.</param>
    public static IReadOnlyList<CalendarEvent> Of(CalendarEvent first, DateTime end, Func<DateOnly, string> id, DateOnly? from = null, DateOnly? to = null)
    {
        var allDay = first.Start is null;
        var (ends, endTime) = (DateOnly.FromDateTime(end), TimeOnly.FromDateTime(end));
        var last = !allDay && endTime == TimeOnly.MinValue ? ends.AddDays(-1) : ends;
        if (last <= first.Date)
            return [first.Start is not null && ends > first.Date ? first with { End = new TimeOnly(23, 59) } : first];
        var start = first.Date.ToDateTime(first.Start ?? TimeOnly.MinValue);
        var parts = new List<CalendarEvent>();
        for (var day = from is { } earliest && first.Date < earliest ? earliest : first.Date; day <= last && (to is not { } latest || day <= latest); day = day.AddDays(1))
        {
            // Of a timed one the first day runs from its start, the last to its end, and the days between are whole days.
            var begins = allDay || day != first.Date ? (day == last && !allDay ? TimeOnly.MinValue : (TimeOnly?)null) : first.Start;
            TimeOnly? stops = begins is null ? null : day == last && endTime > TimeOnly.MinValue ? endTime : new TimeOnly(23, 59);
            parts.Add(first with
            {
                Id = day == first.Date ? first.Id : id(day),
                Date = day, Start = begins, End = stops,
                Span = new EventSpan(start, end, allDay, day, begins),
            });
        }
        return parts;
    }

    /// <summary>The id of an entry's part on a later day, for one kept on this PC, and the id of the whole from any part's.</summary>
    public static string PartId(string id, DateOnly day) => $"{id}/{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
    public static string Whole(string id) => id.IndexOf('/', StringComparison.Ordinal) is var at and > 0 ? id[..at] : id;

    /// <summary>All of an entry over several days kept on this PC, as one part of it was changed: every day takes the change, and moving a day moves the whole.</summary>
    public static IReadOnlyList<CalendarEvent> Changed(CalendarEvent part)
    {
        if (part.Span is not { } span)
            return [part];
        var (from, to) = span.Moved(part);
        var id = Whole(part.Id);
        return Of(part with { Id = id, Date = DateOnly.FromDateTime(from), Start = span.AllDay ? null : TimeOnly.FromDateTime(from), End = null, Span = null }, to, day => PartId(id, day));
    }

    /// <summary>When all of an entry starts: its own day and time, or the whole's for one over several days.</summary>
    public static (DateOnly Day, TimeOnly? Time) Starts(CalendarEvent entry) =>
        entry.Span is { } span ? (DateOnly.FromDateTime(span.From), span.AllDay ? null : TimeOnly.FromDateTime(span.From)) : (entry.Date, entry.Start);
}

namespace Webignite.Core.Calendar;

/// <summary>How full a day is in the two weeks ahead.</summary>
public enum DayLoad { Light, Busy, Overloaded }

/// <summary>
/// One day in the two weeks ahead: its meetings and how much of the working window they take, the tasks due,
/// and what clashes (a task due at a time that falls in a meeting, or two meetings at once).
/// </summary>
public sealed record FortnightDay(DateOnly Date, int Meetings, double MeetingHours, int TasksDue, IReadOnlyList<string> Clashes, DayLoad Load)
{
    /// <summary>The share of the working window taken by meetings, 0 to 1 (more than 1 is shown as full).</summary>
    public double Booked { get; init; }
}

/// <summary>
/// The two weeks ahead on one line a day: meetings, tasks due and clashes, with busy and overloaded days marked.
/// A day is busy when meetings take more than half the working window or more than <see cref="BusyTasks"/> tasks
/// are due; overloaded when meetings fill it, or tasks due come to twice that.
/// </summary>
public static class Fortnight
{
    public const int Days = 14;
    public const int BusyTasks = 5;

    public static IReadOnlyList<FortnightDay> Build(DateOnly today, IEnumerable<AgendaItem> items, DiarySettings settings)
    {
        var window = Math.Max(1, (settings.WorkEnd - settings.WorkStart).TotalHours);
        var byDay = items.ToLookup(i => i.Date);
        var days = new List<FortnightDay>();
        for (var d = 0; d < Days; d++)
        {
            var date = today.AddDays(d);
            var onDay = byDay[date].ToList();
            var meetings = onDay.Where(i => i.Kind == AgendaKind.Event && !i.Free && !i.ForTask && i.Time is not null).ToList();
            var hours = meetings.Sum(m => (DayHours.EndOf(m.Time!.Value, m.End) - m.Time.Value).TotalHours);
            var tasks = onDay.Count(i => i.Kind is AgendaKind.Task or AgendaKind.ProjectTask && !i.Done);
            var clashes = new List<string>();
            foreach (var task in onDay.Where(i => i.Kind is AgendaKind.Task or AgendaKind.ProjectTask && !i.Done && i.Time is not null))
                foreach (var meeting in meetings.Where(m => task.Time >= m.Time && task.Time < DayHours.EndOf(m.Time!.Value, m.End)))
                    clashes.Add($"{task.Title} is due during {meeting.Title}");
            var places = DayHours.Place([.. meetings.Select(m => (m.Time!.Value, m.End))]);
            if (places.Any(p => p.Overlaps))
                clashes.Add($"{places.Count(p => p.Overlaps)} meetings overlap");
            var booked = hours / window;
            var load = booked >= 1 || tasks >= BusyTasks * 2 ? DayLoad.Overloaded
                : booked > 0.5 || tasks > BusyTasks ? DayLoad.Busy
                : DayLoad.Light;
            days.Add(new FortnightDay(date, meetings.Count, hours, tasks, clashes, load) { Booked = Math.Min(1, booked) });
        }
        return days;
    }

    /// <summary>"3 meetings, 2.5 h · 4 tasks due", or "Nothing booked".</summary>
    public static string Summary(FortnightDay day)
    {
        var parts = new List<string>();
        if (day.Meetings > 0)
            parts.Add($"{Wording.Count(day.Meetings, "meeting", "meetings")}, {day.MeetingHours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} h");
        if (day.TasksDue > 0)
            parts.Add(Wording.Count(day.TasksDue, "task due", "tasks due"));
        return parts.Count == 0 ? "Nothing booked" : string.Join(" · ", parts);
    }

    /// <summary>The busy peaks: runs of busy or overloaded days, for the headline ("Busy Tue 1 to Thu 3").</summary>
    public static IReadOnlyList<(DateOnly From, DateOnly To)> Peaks(IReadOnlyList<FortnightDay> days)
    {
        var peaks = new List<(DateOnly, DateOnly)>();
        DateOnly? start = null;
        DateOnly last = default;
        foreach (var day in days)
        {
            if (day.Load != DayLoad.Light)
            {
                start ??= day.Date;
                last = day.Date;
            }
            else if (start is { } s)
            {
                peaks.Add((s, last));
                start = null;
            }
        }
        if (start is { } open)
            peaks.Add((open, last));
        return peaks;
    }
}

namespace Webignite.Core.Calendar;

/// <summary>A stretch of one day, in minutes from midnight, so nothing wraps round at the day's end.</summary>
public readonly record struct DaySpan(int From, int To)
{
    public int Minutes => To - From;

    public TimeOnly Start => Clock(From);
    public TimeOnly End => Clock(To);

    public static DaySpan Of(TimeOnly start, TimeOnly end) => new(start.Hour * 60 + start.Minute, end.Hour * 60 + end.Minute);

    /// <summary>A minute of the day as a time; the day's end (24:00) reads as 23:59.</summary>
    public static TimeOnly Clock(int minute) => minute >= 24 * 60 ? new TimeOnly(23, 59) : new TimeOnly(0, 0).AddMinutes(Math.Max(0, minute));
}

/// <summary>
/// Free time in a day, for Plan my day and Find a time: the working window less every meeting, each widened by a
/// short gap either side, and by the travel time around a meeting somewhere real. A meeting with no end is taken to
/// last an hour, as the diary checks take it.
/// </summary>
public static class FreeTime
{
    /// <summary>When a meeting has no end: an hour.</summary>
    public const int NoEndMinutes = 60;

    /// <summary>The busy stretches of a day from its timed events, widened and joined where they meet.</summary>
    public static IReadOnlyList<DaySpan> Busy(IEnumerable<CalendarEvent> events, DateOnly day, int gapMinutes, int travelMinutes)
    {
        var spans = new List<DaySpan>();
        foreach (var e in events)
        {
            if (e.Date != day || e.Free || e.Start is not { } start)
                continue;
            var span = e.End is { } end && end > start ? DaySpan.Of(start, end) : new DaySpan(DaySpan.Of(start, start).From, DaySpan.Of(start, start).From + NoEndMinutes);
            var widen = Diaries.IsInPerson(e) ? Math.Max(gapMinutes, travelMinutes) : gapMinutes;
            spans.Add(new DaySpan(Math.Max(0, span.From - widen), Math.Min(24 * 60, span.To + widen)));
        }
        return Join(spans);
    }

    /// <summary>The free stretches inside a window once the busy ones are taken out, soonest first.</summary>
    public static IReadOnlyList<DaySpan> Free(DaySpan window, IReadOnlyList<DaySpan> busy)
    {
        var free = new List<DaySpan>();
        var at = window.From;
        foreach (var b in Join(busy))
        {
            if (b.To <= at)
                continue;
            if (b.From >= window.To)
                break;
            if (b.From > at)
                free.Add(new DaySpan(at, b.From));
            at = Math.Max(at, b.To);
        }
        if (at < window.To)
            free.Add(new DaySpan(at, window.To));
        return free;
    }

    /// <summary>A time rounded up to the next quarter hour, so suggestions start on the clock's usual marks.</summary>
    public static int UpToQuarter(int minute) => (minute + 14) / 15 * 15;

    private static List<DaySpan> Join(IEnumerable<DaySpan> spans)
    {
        var joined = new List<DaySpan>();
        foreach (var s in spans.Where(s => s.To > s.From).OrderBy(s => s.From))
        {
            if (joined.Count > 0 && s.From <= joined[^1].To)
                joined[^1] = joined[^1] with { To = Math.Max(joined[^1].To, s.To) };
            else
                joined.Add(s);
        }
        return joined;
    }
}

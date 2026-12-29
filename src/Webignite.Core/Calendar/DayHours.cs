namespace Webignite.Core.Calendar;

/// <summary>Where a timed item sits in a day's hours: its lane, out of how many lanes its overlapping group needs.</summary>
public readonly record struct HourPlace(int Lane, int Lanes, TimeOnly Start, TimeOnly End)
{
    /// <summary>It shares time with something else, so it is drawn narrower, side by side, and marked.</summary>
    public bool Overlaps => Lanes > 1;
}

/// <summary>
/// The week's hours: which hours to show, and where each timed item goes, so things at the same time sit side by
/// side and a clash can be seen at once, instead of stacking in a list where they look fine.
/// </summary>
public static class DayHours
{
    /// <summary>How long a timed item with no end (a task due at a time) is drawn.</summary>
    public static readonly TimeSpan NoEnd = TimeSpan.FromMinutes(30);

    /// <summary>The hours shown: the working day, stretched to whatever falls outside it, whole hours.</summary>
    public static (int First, int Last) Shown(IEnumerable<(TimeOnly Start, TimeOnly End)> items, int workFirst = 8, int workLast = 18)
    {
        var first = workFirst;
        var last = workLast;
        foreach (var (start, end) in items)
        {
            first = Math.Min(first, start.Hour);
            last = Math.Max(last, end == TimeOnly.MinValue ? 24 : end.Minute > 0 ? end.Hour + 1 : end.Hour);
        }
        return (Math.Clamp(first, 0, 23), Math.Clamp(last, first + 1, 24));
    }

    /// <summary>Where a drop lands in the hours: the time at that height, to the nearest quarter hour.</summary>
    public static TimeOnly TimeAt(double y, int firstHour, double hourHeight)
    {
        var minutes = firstHour * 60 + y / hourHeight * 60;
        var quarters = (int)Math.Round(minutes / 15);
        return new TimeOnly(0, 0).AddMinutes(Math.Clamp(quarters * 15, firstHour * 60, 23 * 60 + 45));
    }

    /// <summary>A meeting moved to start at another time keeps its length.</summary>
    public static (TimeOnly Start, TimeOnly? End) Moved(TimeOnly? start, TimeOnly? end, TimeOnly to)
    {
        if (start is not { } was || end is not { } finished || finished <= was)
            return (to, end is null ? null : to.Add(TimeSpan.FromHours(1)));
        var length = finished - was;
        var newEnd = to.Add(length, out var wrapped);
        return (to, wrapped > 0 ? new TimeOnly(23, 59) : newEnd);
    }

    /// <summary>When something this long ends: an entry is on one day, so one that would run past midnight stops at the last minute.</summary>
    public static TimeOnly EndAfter(TimeOnly start, int minutes) => start.Add(TimeSpan.FromMinutes(minutes), out var wrapped) is var end && wrapped > 0 ? new TimeOnly(23, 59) : end;

    /// <summary>The end to draw to: its own when it has one after the start, otherwise half an hour on.</summary>
    public static TimeOnly EndOf(TimeOnly start, TimeOnly? end)
    {
        if (end is { } e && e > start)
            return e;
        var on = start.Add(NoEnd, out var wrapped);
        return wrapped > 0 ? new TimeOnly(23, 59) : on;
    }

    /// <summary>
    /// Lanes for one day's timed items, in the order given: each takes the first lane free at its start; items that
    /// overlap, directly or through one another, share the number of lanes their group needed.
    /// </summary>
    public static IReadOnlyList<HourPlace> Place(IReadOnlyList<(TimeOnly Start, TimeOnly? End)> items)
    {
        var spans = items.Select((item, index) => (Index: index, Start: item.Start, End: EndOf(item.Start, item.End)))
            .OrderBy(s => s.Start).ThenByDescending(s => s.End).ToList();
        var places = new HourPlace[items.Count];
        var group = new List<(int Index, int Lane)>();
        var laneEnds = new List<TimeOnly>();
        var groupEnd = TimeOnly.MinValue;

        void Close()
        {
            foreach (var (index, lane) in group)
                places[index] = places[index] with { Lanes = laneEnds.Count };
            group.Clear();
            laneEnds.Clear();
        }

        foreach (var span in spans)
        {
            if (group.Count > 0 && span.Start >= groupEnd)
                Close();
            var lane = laneEnds.FindIndex(end => end <= span.Start);
            if (lane < 0)
            {
                lane = laneEnds.Count;
                laneEnds.Add(span.End);
            }
            else
            {
                laneEnds[lane] = span.End;
            }
            groupEnd = group.Count == 0 || span.End > groupEnd ? span.End : groupEnd;
            group.Add((span.Index, lane));
            places[span.Index] = new HourPlace(lane, 1, span.Start, span.End);
        }
        Close();
        return places;
    }
}

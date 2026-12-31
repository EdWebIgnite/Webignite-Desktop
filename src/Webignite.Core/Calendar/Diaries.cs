using System.Globalization;

namespace Webignite.Core.Calendar;

/// <summary>One diary looked after: whose it is, its short key and the colour it shows in.</summary>
public sealed record DiaryCalendar(string Key, string Name, string Colour, bool Family = false)
{
    /// <summary>The Google calendar this diary is read from (its id, often an address); null for one kept on this PC only.</summary>
    public string? GoogleId { get; init; }

    /// <summary>What to call a Google calendar whose name isn't known yet: its address when it has one, never its code.</summary>
    public static string GoogleNameOf(string id) =>
        id.EndsWith("calendar.google.com", StringComparison.OrdinalIgnoreCase) || !id.Contains('@', StringComparison.Ordinal) ? "A Google calendar" : id;
}

/// <summary>
/// The diaries looked after and the clock they run on. Diaries are kept in their owners' time, this PC's own zone until
/// another is picked (the UK for the PA demo); an assistant may be elsewhere, so times show in both
/// (<see cref="Diaries.Both"/>). The working window is set in the owners' time, so it moves in the assistant's own
/// time when the clocks change in one country only.
/// </summary>
public sealed record DiarySettings
{
    public IReadOnlyList<DiaryCalendar> Calendars { get; init; } = [];

    /// <summary>The time zone the diaries are kept in (IANA name).</summary>
    public string TheirZone { get; init; } = TimeZones.Pc;

    /// <summary>The assistant's own time zone (IANA name).</summary>
    public string MyZone { get; init; } = TimeZones.Pc;

    /// <summary>When the working day starts and ends, in the diaries' time: 08:00 to 17:00 until changed.</summary>
    public TimeOnly WorkStart { get; init; } = new(8, 0);
    public TimeOnly WorkEnd { get; init; } = new(17, 0);

    /// <summary>The least time between two in-person meetings in different places.</summary>
    public int TravelMinutes { get; init; } = 30;
}

public enum DiaryFlagKind { Clash, NoJoinLink, NoOneInvited, NoTravelTime, NoAgenda, OutsideTheirHours }

/// <summary>Something in a diary that needs fixing before it becomes a problem, with the events it is about.</summary>
public sealed record DiaryFlag(DiaryFlagKind Kind, DateOnly Date, string Text, IReadOnlyList<CalendarEvent> Events)
{
    /// <summary>A clash, a missing link or a missing person needs doing; a missing agenda can wait.</summary>
    public bool Serious => Kind is not DiaryFlagKind.NoAgenda;
}

/// <summary>
/// The diary checks: clashes, online meetings with no link to join, meetings with nobody invited, in-person
/// meetings in different places with no time to get between them, and meetings with no agenda. Run over a range
/// of days, so the two weeks ahead are checked as well as today.
/// </summary>
public static class Diaries
{
    private static readonly string[] OnlineWords = ["online", "zoom", "microsoft teams", "teams", "google meet", "webex", "video call", "phone call", "call"];

    /// <summary>Held online: a link to join, or a place that names a call ("Zoom", "Online", "Teams call").</summary>
    public static bool IsOnline(CalendarEvent e) =>
        e.JoinLink is { Length: > 0 } || (e.Location?.Trim() is { Length: > 0 } where
            && OnlineWords.Any(w => where.Equals(w, StringComparison.OrdinalIgnoreCase) || where.StartsWith(w + " ", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Held somewhere real: a place that isn't a call.</summary>
    public static bool IsInPerson(CalendarEvent e) => !IsOnline(e) && !string.IsNullOrWhiteSpace(e.Location);

    private static bool IsTimed(CalendarEvent e) => e.Start is not null;

    private static TimeOnly EndOf(CalendarEvent e) => e.End ?? e.Start!.Value.AddMinutes(60);

    private static bool IsFamily(CalendarEvent e, DiarySettings settings) =>
        settings.Calendars.FirstOrDefault(c => c.Key == e.Calendar) is { Family: true };

    /// <summary>
    /// What needs fixing between two days, soonest first. With people's zones (<see cref="TimeZones.ByAttendee"/>), a
    /// meeting outside 08:00 to 20:00 for someone abroad is flagged too. What is marked free (Google's "Free") takes no time, so it is left out.
    /// </summary>
    public static IReadOnlyList<DiaryFlag> Check(IEnumerable<CalendarEvent> events, DiarySettings settings, DateOnly from, DateOnly to,
        IReadOnlyDictionary<string, string>? zones = null)
    {
        var flags = new List<DiaryFlag>();
        // Two entries in nobody's diary come up with each diary, and are said once.
        var said = new HashSet<(DiaryFlagKind, string, string)>();
        void Flag(DiaryFlag flag)
        {
            if (said.Add((flag.Kind, flag.Events[0].Id, flag.Events[1].Id)))
                flags.Add(flag);
        }
        var inRange = events.Where(e => !e.Free && e.Date >= from && e.Date <= to).ToList();
        // An entry in nobody's diary takes everyone's time, as in Find a time, so it is checked with each diary's own.
        foreach (var (date, sorted) in inRange.Where(IsTimed).GroupBy(e => e.Date).SelectMany(day => OnePersons(day).Select(own => (day.Key, own))))
        {
            for (var i = 0; i < sorted.Count; i++)
            {
                for (var j = i + 1; j < sorted.Count && sorted[j].Start < EndOf(sorted[i]); j++)
                    Flag(new DiaryFlag(DiaryFlagKind.Clash, date, $"{sorted[i].Title} and {sorted[j].Title} overlap", [sorted[i], sorted[j]]));
            }
            var inPerson = sorted.Where(IsInPerson).ToList();
            for (var i = 0; i + 1 < inPerson.Count; i++)
            {
                var (a, b) = (inPerson[i], inPerson[i + 1]);
                if (string.Equals(a.Location?.Trim(), b.Location?.Trim(), StringComparison.OrdinalIgnoreCase) || b.Start < EndOf(a))
                    continue;
                var gap = (int)(b.Start!.Value - EndOf(a)).TotalMinutes;
                if (gap < settings.TravelMinutes)
                    Flag(new DiaryFlag(DiaryFlagKind.NoTravelTime, date,
                        gap == 0 ? $"No time to get from {a.Location} to {b.Location}" : $"Only {gap} minutes to get from {a.Location} to {b.Location}", [a, b]));
            }
        }
        foreach (var e in inRange.Where(IsTimed).Where(e => !IsFamily(e, settings)))
        {
            if (IsOnline(e) && e.JoinLink is not { Length: > 0 })
                flags.Add(new DiaryFlag(DiaryFlagKind.NoJoinLink, e.Date, $"{e.Title} is online but has no link to join", [e]));
            if (e.Attendees.Count == 0 && (IsOnline(e) || IsInPerson(e)))
                flags.Add(new DiaryFlag(DiaryFlagKind.NoOneInvited, e.Date, $"Nobody is invited to {e.Title}", [e]));
            else if (e.Attendees.Count > 0 && string.IsNullOrWhiteSpace(e.Notes))
                flags.Add(new DiaryFlag(DiaryFlagKind.NoAgenda, e.Date, $"{e.Title} has no agenda", [e]));
            foreach (var them in TimeZones.Abroad(e, settings.TheirZone, zones ?? new Dictionary<string, string>()).Where(TimeZones.OutsideTheirDay))
                flags.Add(new DiaryFlag(DiaryFlagKind.OutsideTheirHours, e.Date, TimeZones.OutsideText(e, them), [e]));
        }
        return [.. flags.OrderBy(f => f.Date).ThenBy(f => f.Events[0].Start).ThenBy(f => f.Kind)];
    }

    // A day's entries for each diary in it, in order, with those in nobody's in every one.
    private static IEnumerable<List<CalendarEvent>> OnePersons(IEnumerable<CalendarEvent> day)
    {
        var all = day.OrderBy(e => e.Start).ToList();
        var diaries = all.Select(e => e.Calendar).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return diaries.Count == 0 ? [all] : diaries.Select(d => all.Where(e => e.Calendar is null || e.Calendar == d).ToList());
    }

    /// <summary>
    /// A time in the diaries' zone written in both: "11:00 UK · 13:00 SAST". On a day the zones agree, only one is
    /// written. Times are written the 24-hour way so the two read alike.
    /// </summary>
    public static string Both(DateOnly date, TimeOnly time, DiarySettings settings)
    {
        var mine = InMyTime(date, time, settings);
        var theirs = time.ToString("HH:mm", CultureInfo.InvariantCulture) + " " + Label(settings.TheirZone);
        return settings.TheirZone == settings.MyZone ? theirs : $"{theirs} · {mine.ToString("HH:mm", CultureInfo.InvariantCulture)} {Label(settings.MyZone)}";
    }

    /// <summary>A time in the diaries' zone, as the clock reads in the assistant's own zone that day.</summary>
    public static TimeOnly InMyTime(DateOnly date, TimeOnly time, DiarySettings settings) =>
        TimeOnly.FromDateTime(TimeZones.Shift(date.ToDateTime(time), Zone(settings.TheirZone), Zone(settings.MyZone)));

    /// <summary>"Your hours today: 11:00 to 15:00 UK (13:00 to 17:00 SAST)".</summary>
    public static string WorkingHours(DateOnly date, DiarySettings settings)
    {
        string T(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);
        var theirs = $"{T(settings.WorkStart)} to {T(settings.WorkEnd)} {Label(settings.TheirZone)}";
        if (settings.TheirZone == settings.MyZone)
            return "Your hours today: " + theirs;
        return $"Your hours today: {theirs} ({T(InMyTime(date, settings.WorkStart, settings))} to {T(InMyTime(date, settings.WorkEnd, settings))} {Label(settings.MyZone)})";
    }

    /// <summary>A short name for a zone: UK, SAST and so on, or the place in its name.</summary>
    public static string Label(string zone) => zone switch
    {
        "Europe/London" => "UK",
        "Africa/Johannesburg" => "SAST",
        "Europe/Dublin" => "Ireland",
        "America/New_York" => "New York",
        "Australia/Sydney" => "Sydney",
        _ => zone.Contains('/', StringComparison.Ordinal) ? zone[(zone.LastIndexOf('/') + 1)..].Replace('_', ' ') : zone,
    };

    private static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;
}

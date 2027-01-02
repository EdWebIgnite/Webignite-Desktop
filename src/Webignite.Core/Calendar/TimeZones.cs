using System.Globalization;

namespace Webignite.Core.Calendar;

/// <summary>Someone on a meeting whose clock is not the diaries': who, their zone, and the meeting's start and end in their time.</summary>
public sealed record AbroadTime(string Who, string Zone, TimeOnly Starts, TimeOnly? Ends, int DayShift)
{
    /// <summary>"10:00 New York", with "(next day)" or "(day before)" when the date differs there.</summary>
    public string Text => Starts.ToString("HH:mm", CultureInfo.InvariantCulture) + " " + TimeZones.Label(Zone)
        + DayShift switch { > 0 => " (next day)", < 0 => " (day before)", _ => "" };
}

/// <summary>
/// Time zones for people and meetings. A zone is kept by its IANA name ("America/New_York") or a Windows id ("Eastern
/// Standard Time"); both are read, on Windows and elsewhere. Meetings are kept in the diaries' time, so a meeting
/// with someone abroad shows their time too, and one that falls outside 08:00 to 20:00 for them is flagged.
/// </summary>
public static class TimeZones
{
    /// <summary>The start of a reasonable day for someone, in their own time.</summary>
    public static readonly TimeOnly DayStarts = new(8, 0);

    /// <summary>The end of a reasonable day for someone, in their own time.</summary>
    public static readonly TimeOnly DayEnds = new(20, 0);

    /// <summary>The zones offered where one is picked, by IANA name, west to east.</summary>
    public static IReadOnlyList<string> Common { get; } =
    [
        "America/Los_Angeles", "America/Denver", "America/Chicago", "America/New_York", "America/Toronto", "America/Sao_Paulo",
        "Atlantic/Reykjavik", "Europe/London", "Europe/Dublin", "Europe/Lisbon", "Europe/Paris", "Europe/Berlin", "Europe/Madrid",
        "Europe/Rome", "Europe/Amsterdam", "Europe/Athens", "Africa/Johannesburg", "Africa/Nairobi", "Europe/Istanbul", "Asia/Dubai",
        "Asia/Kolkata", "Asia/Singapore", "Asia/Hong_Kong", "Asia/Shanghai", "Asia/Tokyo", "Australia/Perth", "Australia/Sydney",
        "Pacific/Auckland",
    ];

    /// <summary>
    /// The zone for an IANA name or a Windows id, or null when it isn't known here. Each is tried as it stands, then
    /// turned into the other kind, so "Eastern Standard Time" and "America/New_York" both work on any PC.
    /// </summary>
    public static TimeZoneInfo? Find(string? id)
    {
        var name = (id ?? "").Trim();
        if (name.Length == 0)
            return null;
        if (TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone))
            return zone;
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(name, out var windows) && TimeZoneInfo.TryFindSystemTimeZoneById(windows, out zone))
            return zone;
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(name, out var iana) && TimeZoneInfo.TryFindSystemTimeZoneById(iana, out zone))
            return zone;
        return null;
    }

    /// <summary>The IANA name for a zone given either way, so a Windows id is labelled and compared alike; the id itself when it can't be turned.</summary>
    public static string Iana(string id)
    {
        var name = id.Trim();
        if (name.Contains('/', StringComparison.Ordinal) || name.Equals("UTC", StringComparison.OrdinalIgnoreCase))
            return name;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(name, out var iana) ? iana : name;
    }

    /// <summary>
    /// This PC's own zone, by IANA name, from Windows' region settings: where diaries and the working day are kept until
    /// another zone is picked, so a new install is right wherever it is used.
    /// </summary>
    public static string Pc => Iana(TimeZoneInfo.Local.Id);

    /// <summary>A short name for a zone: UK, New York, Sydney; a Windows id is named by its place too.</summary>
    public static string Label(string zone) => Diaries.Label(Iana(zone));

    /// <summary>
    /// A wall time in one zone as the clock reads in another. A time skipped when the clocks go forward is read as the
    /// hour after, as clocks do; Windows would refuse it.
    /// </summary>
    public static DateTime Shift(DateTime wall, TimeZoneInfo from, TimeZoneInfo to)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTime(from.IsInvalidTime(wall) ? wall.AddHours(1) : wall, from, to);
    }

    /// <summary>How another clock stands to the one here at the same moment: "Same time", "2 h behind, yesterday" or "5 h 30 min ahead".</summary>
    public static string Apart(DateTime here, DateTime there)
    {
        var apart = TimeSpan.FromMinutes(Math.Round((there - here).TotalMinutes));
        if (apart == TimeSpan.Zero)
            return "Same time";
        var size = apart.Duration();
        var hours = (int)size.TotalHours;
        var text = (hours > 0 ? $"{hours} h" : "") + (size.Minutes > 0 ? (hours > 0 ? " " : "") + $"{size.Minutes} min" : "") + (apart > TimeSpan.Zero ? " ahead" : " behind");
        return text + (there.Date > here.Date ? ", tomorrow" : there.Date < here.Date ? ", yesterday" : "");
    }

    /// <summary>
    /// A wall time on a day in one zone, as the clock reads in another, with the days it moves (+1 when it is already
    /// tomorrow there). Null when either zone isn't known.
    /// </summary>
    public static (TimeOnly Time, int DayShift)? Convert(DateOnly date, TimeOnly time, string fromZone, string toZone)
    {
        if (Find(fromZone) is not { } from || Find(toZone) is not { } to)
            return null;
        var there = Shift(date.ToDateTime(time, DateTimeKind.Unspecified), from, to);
        return (TimeOnly.FromDateTime(there), DateOnly.FromDateTime(there).DayNumber - date.DayNumber);
    }

    /// <summary>Whether two zones read the same clock on a day (London and Dublin do; London and New York don't).</summary>
    public static bool SameClock(DateOnly date, TimeOnly time, string a, string b) =>
        Convert(date, time, a, b) is { } c && c.Time == time && c.DayShift == 0;

    /// <summary>
    /// Each person's zone by what an attendee may be written as: their addresses and their name, lower case. Only
    /// those whose zone is known here count.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ByAttendee(IEnumerable<(string Name, IEnumerable<string> Addresses, string? Zone)> people)
    {
        var zones = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, addresses, zone) in people)
        {
            if (string.IsNullOrWhiteSpace(zone) || Find(zone) is null)
                continue;
            foreach (var address in addresses.Where(a => !string.IsNullOrWhiteSpace(a)))
                zones.TryAdd(address.Trim(), zone.Trim());
            if (!string.IsNullOrWhiteSpace(name))
                zones.TryAdd(name.Trim(), zone.Trim());
        }
        return zones;
    }

    // An attendee as written: "Jo Bloggs <jo@example.com>", "jo@example.com" or "Jo Bloggs".
    private static (string Name, string? Address) Read(string attendee)
    {
        var text = attendee.Trim();
        var open = text.IndexOf('<', StringComparison.Ordinal);
        if (open >= 0 && text.EndsWith('>'))
            return (text[..open].Trim().Trim('"'), text[(open + 1)..^1].Trim());
        return text.Contains('@', StringComparison.Ordinal) ? (text, text) : (text, null);
    }

    /// <summary>
    /// Who on a meeting keeps another clock: each attendee whose zone is known and reads a different time from the
    /// diaries', and the zone the invite was sent in when it differs. The meeting's times are in the diaries' zone.
    /// </summary>
    public static IReadOnlyList<AbroadTime> Abroad(CalendarEvent meeting, string diaryZone, IReadOnlyDictionary<string, string> zones)
    {
        if (meeting.Start is not { } start)
            return [];
        var found = new List<AbroadTime>();
        void Add(string who, string zone)
        {
            if (found.Any(f => f.Who == who) || SameClock(meeting.Date, start, diaryZone, zone) || Convert(meeting.Date, start, diaryZone, zone) is not { } at)
                return;
            TimeOnly? ends = meeting.End is { } end && Convert(meeting.Date, end, diaryZone, zone) is { } e ? e.Time : null;
            found.Add(new AbroadTime(who, zone, at.Time, ends, at.DayShift));
        }
        foreach (var attendee in meeting.Attendees)
        {
            var (name, address) = Read(attendee);
            if ((address is not null && zones.TryGetValue(address, out var zone)) || zones.TryGetValue(name, out zone))
                Add(name.Length > 0 ? name : address ?? attendee, zone);
        }
        if (meeting.TimeZone is { Length: > 0 } sent && Find(sent) is not null && !found.Any(f => SameClock(meeting.Date, start, f.Zone, sent)))
            Add(Label(sent), sent);
        return found;
    }

    /// <summary>
    /// The meeting's time in the diaries' zone and in each other clock on it: "15:00 UK · 10:00 New York"; only the
    /// diaries' time when everyone shares it.
    /// </summary>
    public static string Both(CalendarEvent meeting, string diaryZone, IReadOnlyDictionary<string, string> zones)
    {
        if (meeting.Start is not { } start)
            return "All day";
        var here = start.ToString("HH:mm", CultureInfo.InvariantCulture) + " " + Label(diaryZone);
        var abroad = Abroad(meeting, diaryZone, zones).Select(a => a.Text).Distinct().ToList();
        return abroad.Count == 0 ? here : here + " · " + string.Join(" · ", abroad);
    }

    /// <summary>
    /// Only the other clocks, "10:00 New York · 23:00 Sydney", or empty when there are none. One reading the same as
    /// <paramref name="alsoShown"/> (the assistant's own zone, already written) is left out.
    /// </summary>
    public static string Others(CalendarEvent meeting, string diaryZone, IReadOnlyDictionary<string, string> zones, string? alsoShown = null) =>
        string.Join(" · ", Abroad(meeting, diaryZone, zones)
            .Where(a => alsoShown is null || meeting.Start is not { } start || Convert(meeting.Date, start, diaryZone, alsoShown) is not { } mine || mine.Time != a.Starts || mine.DayShift != a.DayShift)
            .Select(a => a.Text).Distinct());

    /// <summary>Whether a meeting falls outside 08:00 to 20:00 for someone abroad: it starts before 08:00 or ends after 20:00 their time.</summary>
    public static bool OutsideTheirDay(AbroadTime them) =>
        them.Starts < DayStarts || them.Starts >= DayEnds || (them.Ends is { } end && (end > DayEnds || end < them.Starts));

    /// <summary>"3am their time" in words a person reads: "03:00 for Jo in Sydney".</summary>
    public static string OutsideText(CalendarEvent meeting, AbroadTime them) =>
        $"{meeting.Title} is at {them.Starts.ToString("HH:mm", CultureInfo.InvariantCulture)} for {them.Who} in {Label(them.Zone)}"
        + (them.DayShift > 0 ? " the next day" : them.DayShift < 0 ? " the day before" : "");
}

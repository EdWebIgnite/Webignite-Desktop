using System.Globalization;
using System.Text.RegularExpressions;

namespace Webignite.Core.Family;

/// <summary>One event read from a school's calendar file.</summary>
public sealed record SchoolEvent(string Uid, string Title, DateOnly Starts, DateOnly? Until, TimeOnly? Time);

/// <summary>What an import did: the family dates as they are now, and how many were added, moved, already there or left out.</summary>
public sealed record SchoolImport(IReadOnlyList<FamilyDate> Dates, int Added, int Updated, int Same, int Skipped)
{
    /// <summary>"Added 6 term dates, updated 1, 2 already there. 4 other school events left out."</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            parts.Add(Added == 0 ? "No new term dates" : "Added " + Wording.Count(Added, "term date"));
            if (Updated > 0)
                parts.Add($"updated {Updated}");
            if (Same > 0)
                parts.Add($"{Same} already there");
            var line = string.Join(", ", parts) + ".";
            return Skipped > 0 ? $"{line} {Wording.Count(Skipped, "other school event")} left out." : line;
        }
    }
}

/// <summary>
/// A school's calendar (an .ics file or its link) read for the dates a family plans around: holidays and half terms,
/// INSET (training) days, and when terms start and end. Other events (sports day, a trip) are left out. Importing again
/// updates what it added before, by each event's UID, and never adds a date already written in by hand.
/// </summary>
public static partial class SchoolCalendar
{
    [GeneratedRegex(@"\b(inset|training day|staff development|teacher day|teacher training|pd day|non[- ]pupil day|school closed|closure day)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InsetWords();

    [GeneratedRegex(@"\b(holiday|holidays|half[- ]term|break|bank holiday|may day|recess|vacation)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HolidayWords();

    [GeneratedRegex(@"\b(term|semester)\b", RegexOptions.IgnoreCase)]
    private static partial Regex TermWords();

    /// <summary>What kind of family date an event is, or null for one to leave out.</summary>
    public static FamilyKind? KindOf(string title) =>
        InsetWords().IsMatch(title) ? FamilyKind.Holiday
        : TermWords().IsMatch(title) && !HolidayWords().IsMatch(title) ? FamilyKind.Term
        : HolidayWords().IsMatch(title) ? FamilyKind.Holiday
        : null;

    /// <summary>A calendar link as typed: webcal:// read as https://; null when it isn't a web address.</summary>
    public static Uri? Link(string typed)
    {
        var text = typed.Trim();
        if (text.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
            text = "https://" + text[9..];
        return Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "https" or "http" ? url : null;
    }

    /// <summary>
    /// Every event in a calendar file. All-day events end the day before their DTEND (the file's end is the morning
    /// after); a timed one keeps its start time as written, read into <paramref name="zone"/> when it is in UTC.
    /// </summary>
    public static IReadOnlyList<SchoolEvent> Read(string calendar, TimeZoneInfo zone)
    {
        var unfolded = Regex.Replace(calendar.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), @"\n[ \t]", "");
        var events = new List<SchoolEvent>();
        Dictionary<string, (string Params, string Value)>? fields = null;
        var depth = 0;
        foreach (var line in unfolded.Split('\n'))
        {
            if (line.StartsWith("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                fields = new(StringComparer.OrdinalIgnoreCase);
                depth = 0;
            }
            else if (fields is not null && line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase))
                depth++;
            else if (fields is not null && line.StartsWith("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (Event(fields, zone, events.Count) is { } read)
                    events.Add(read);
                fields = null;
            }
            else if (fields is not null && line.StartsWith("END:", StringComparison.OrdinalIgnoreCase))
                depth--;
            else if (fields is not null && depth == 0 && line.IndexOf(':') is > 0 and var colon)
            {
                var name = line[..colon];
                var semi = name.IndexOf(';');
                fields.TryAdd(semi < 0 ? name : name[..semi], (semi < 0 ? "" : name[(semi + 1)..], line[(colon + 1)..]));
            }
        }
        return events;
    }

    private static SchoolEvent? Event(Dictionary<string, (string Params, string Value)> fields, TimeZoneInfo zone, int index)
    {
        if (!fields.TryGetValue("DTSTART", out var start) || When(start.Value, zone) is not { } starts)
            return null;
        var title = fields.TryGetValue("SUMMARY", out var summary) ? Unescape(summary.Value) : "";
        if (title.Length == 0)
            return null;
        DateOnly? until = null;
        if (fields.TryGetValue("DTEND", out var end) && When(end.Value, zone) is { } ends)
        {
            var last = ends.Time is null ? ends.Day.AddDays(-1) : ends.Day;
            until = last > starts.Day ? last : null;
        }
        var uid = fields.TryGetValue("UID", out var u) && u.Value.Trim().Length > 0 ? u.Value.Trim()
            : string.Create(CultureInfo.InvariantCulture, $"{title.ToLowerInvariant()}|{starts.Day:yyyy-MM-dd}");
        return new SchoolEvent(uid, title, starts.Day, until, starts.Time);
    }

    private static (DateOnly Day, TimeOnly? Time)? When(string value, TimeZoneInfo zone)
    {
        value = value.Trim();
        if (value.Length == 8 && DateOnly.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return (day, null);
        if (!DateTime.TryParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return null;
        if (value.EndsWith('Z'))
            at = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), zone);
        return (DateOnly.FromDateTime(at), TimeOnly.FromDateTime(at));
    }

    private static string Unescape(string value) => value.Replace("\\n", " ", StringComparison.OrdinalIgnoreCase)
        .Replace("\\,", ",", StringComparison.Ordinal).Replace(@"\;", ";", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal).Trim();

    /// <summary>The key an imported date is found by again.</summary>
    public static string SourceOf(SchoolEvent e) => "ics:" + e.Uid;

    /// <summary>
    /// The family dates with a school's events put in: holidays, INSET days and term dates not over before
    /// <paramref name="today"/>, for <paramref name="who"/> (the child or school). One imported before (same UID) is
    /// updated when its days or title changed; one already written in by hand (same kind, day and title) isn't added
    /// again; everything else is left as it was.
    /// </summary>
    public static SchoolImport Merge(IReadOnlyList<FamilyDate> dates, IEnumerable<SchoolEvent> events, string? who, DateOnly today)
    {
        var result = dates.ToList();
        int added = 0, updated = 0, same = 0, skipped = 0;
        foreach (var e in events)
        {
            if (KindOf(e.Title) is not { } kind)
            {
                skipped++;
                continue;
            }
            if ((e.Until ?? e.Starts) < today)
                continue;
            var source = SourceOf(e);
            var date = new FamilyDate
            {
                Id = FamilyDate.NewId(), Kind = kind, Title = e.Title, Who = string.IsNullOrWhiteSpace(who) ? null : who.Trim(),
                Date = e.Starts, Until = e.Until, Time = e.Time, Source = source,
            };
            var index = result.FindIndex(d => d.Source == source);
            if (index >= 0)
            {
                var there = result[index];
                var moved = there with { Kind = kind, Title = e.Title, Date = e.Starts, Until = e.Until, Time = e.Time };
                if (moved == there)
                    same++;
                else
                {
                    result[index] = moved;
                    updated++;
                }
            }
            else if (result.Any(d => d.Kind == kind && d.Date == e.Starts && string.Equals(d.Title.Trim(), e.Title, StringComparison.OrdinalIgnoreCase)))
                same++;
            else
            {
                result.Add(date);
                added++;
            }
        }
        return new SchoolImport(result, added, updated, same, skipped);
    }
}

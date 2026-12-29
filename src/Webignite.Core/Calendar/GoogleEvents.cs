using System.Globalization;
using System.Text.Json.Nodes;

namespace Webignite.Core.Calendar;

/// <summary>
/// Google Calendar's events as Webignite keeps them: read into a diary in the diaries' own time, merged with what
/// was read before, and a change made here written back as Google expects it. Only the fields Webignite shows are
/// read or written; anything else on the event in Google is left as it is.
/// </summary>
public static class GoogleEvents
{
    /// <summary>The id an event read from Google is kept under here, so reading it again finds the same one.</summary>
    public static string LocalId(string googleCalendarId, string googleId) => "g-" + Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(googleCalendarId + "/" + googleId)))[..24].ToLowerInvariant();

    /// <summary>One event from Google's list, in the diary's keeping; null for one cancelled or with no start.</summary>
    public static CalendarEvent? Read(JsonNode? item, string diaryKey, string googleCalendarId, TimeZoneInfo zone)
    {
        // One the person declined takes none of their day, though Google still lists it.
        if (item is not JsonObject e || Str(e["id"]) is not { Length: > 0 } id || Str(e["status"]) == "cancelled" || Str(Me(e)?["responseStatus"]) == "declined")
            return null;
        var (date, start) = When(e["start"], zone);
        if (date is null)
            return null;
        var (_, end) = When(e["end"], zone);
        var notes = Str(e["description"]);
        var link = Str(e["hangoutLink"])
            ?? (e["conferenceData"]?["entryPoints"] as JsonArray)?.OfType<JsonObject>().Where(p => Str(p["entryPointType"]) == "video").Select(p => Str(p["uri"])).FirstOrDefault()
            ?? MeetingInvites.JoinLink(notes) ?? MeetingInvites.JoinLink(Str(e["location"]));
        return new CalendarEvent
        {
            Id = LocalId(googleCalendarId, id),
            Title = Str(e["summary"]) ?? "(No title)",
            Date = date.Value,
            Start = start,
            End = start is null ? null : end,
            Location = Str(e["location"]),
            Notes = notes,
            JoinLink = link,
            Calendar = diaryKey,
            Attendees = [.. (e["attendees"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(a => a["self"]?.GetValue<bool>() != true && a["resource"]?.GetValue<bool>() != true)
                .Select(a => Str(a["displayName"]) ?? Str(a["email"])).OfType<string>()],
            GoogleId = id,
            GoogleCalendarId = googleCalendarId,
            InviteId = Str(e["iCalUID"]),
            InviteSequence = e["sequence"] is JsonValue version && version.TryGetValue<int>(out var sequence) ? sequence : null,
            TaskId = Str(e["extendedProperties"]?["private"]?[TaskProperty]),
            Private = Str(e["visibility"]) is "private" or "confidential",
            // Shown as free there, or one of the entries Google makes that take no time: a birthday, where someone works.
            Free = Str(e["transparency"]) == "transparent" || Str(e["eventType"]) is "birthday" or "workingLocation",
        };
    }

    /// <summary>
    /// One event from Google's list as the diary keeps it between two days: itself, or for one over several days a part for
    /// each day it covers, so a week of leave shows on every day of it. Moving a part moves the whole (<see cref="EventSpan"/>).
    /// </summary>
    public static IReadOnlyList<CalendarEvent> ReadDays(JsonNode? item, string diaryKey, string googleCalendarId, TimeZoneInfo zone, DateOnly from, DateOnly to)
    {
        if (Read(item, diaryKey, googleCalendarId, zone) is not { } first)
            return [];
        var (endDay, endTime) = When(item!["end"], zone);
        if (endDay is not { } ends)
            return [first];
        // Google's end is the first moment after: for all day, the day after the last.
        var end = first.Start is null ? ends.AddDays(-1).ToDateTime(TimeOnly.MinValue) : ends.ToDateTime(endTime ?? TimeOnly.MinValue);
        return EventDays.Of(first, end, day => LocalId(googleCalendarId, $"{first.GoogleId}/{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"), from, to);
    }

    /// <summary>An entry as it goes to Google: it keeps no link of ours, so the link to join goes in the notes, where it is read back from.</summary>
    public static CalendarEvent WithLink(CalendarEvent entry) =>
        entry.JoinLink is { } link && MeetingInvites.JoinLink(entry.Notes) is null && MeetingInvites.JoinLink(entry.Location) is null
            ? entry with { Notes = string.Join("\n\n", new[] { entry.Notes, link }.OfType<string>()) } : entry;

    /// <summary>Where a task block keeps its task's id in Google, out of sight of everyone else.</summary>
    public const string TaskProperty = "webigniteTask";

    /// <summary>
    /// A new event to add in Google, the person clicked: its times in the diaries' zone, the people invited by address
    /// (names with no address can't be invited there), private when it is, and a task block's task kept out of sight.
    /// </summary>
    /// <summary>
    /// Whether Google takes this as an event's id when one is made: 5 to 1024 of the digits and the letters a to v, as its
    /// rules say. The ids Ignis makes on the phone are such.
    /// </summary>
    public static bool CanBeId(string? id) => id is { Length: >= 5 and <= 1024 } && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'v');

    public static JsonObject New(CalendarEvent made, string zoneId, IReadOnlyList<string> inviteAddresses)
    {
        var body = Patch(made, zoneId);
        if (inviteAddresses.Count > 0)
            body["attendees"] = new JsonArray([.. inviteAddresses.Select(a => (JsonNode)new JsonObject { ["email"] = a })]);
        if (made.Private)
            body["visibility"] = "private";
        if (made.Free)
            body["transparency"] = "transparent";
        if (made.TaskId is { Length: > 0 } task)
            body["extendedProperties"] = new JsonObject { ["private"] = new JsonObject { [TaskProperty] = task } };
        return body;
    }

    /// <summary>
    /// A meeting from an invite to put in Google as a copy of the person's own (its import): known by the invite's id, so
    /// the same invite is never there twice, and with nobody on it, so Google tells nobody. One that repeats goes in once
    /// with its rule, in the zone the invite was written in, so it keeps its hour when that country's clocks change.
    /// </summary>
    public static JsonObject Import(CalendarEvent made, string zoneId, string inviteId, string? repeats, IReadOnlyList<DateOnly> leftOut)
    {
        var (entry, zone) = (made, zoneId);
        if (repeats is not null && made is { Span: null, Start: { } start, TimeZone: { } theirs } && TimeZones.Find(theirs) is { } to && TimeZones.Find(zoneId) is { } from)
        {
            var begins = TimeZones.Shift(made.Date.ToDateTime(start), from, to);
            var ends = TimeZones.Shift(made.Date.ToDateTime(made.End ?? CalendarEvents.EndOf(start)), from, to);
            if (ends.Date == begins.Date)
                (entry, zone) = (made with { Date = DateOnly.FromDateTime(begins), Start = TimeOnly.FromDateTime(begins), End = TimeOnly.FromDateTime(ends) }, TimeZones.Iana(theirs));
        }
        var body = New(entry, zone, []);
        body["iCalUID"] = inviteId;
        if (made.InviteSequence is { } version)
            body["sequence"] = version;
        if (repeats is null)
            return body;
        var by = entry.Date.DayNumber - made.Date.DayNumber;
        var rules = new JsonArray("RRULE:" + repeats.Trim());
        if (leftOut.Count > 0)
            rules.Add(entry.Start is { } at
                ? $"EXDATE;TZID={zone}:" + string.Join(",", leftOut.Select(d => d.AddDays(by).ToDateTime(at).ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture)))
                : "EXDATE;VALUE=DATE:" + string.Join(",", leftOut.Select(d => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture))));
        body["recurrence"] = rules;
        return body;
    }

    /// <summary>
    /// The change that gives the person's answer on a meeting Google already has: everyone on it as they are, with theirs
    /// changed. Null when they aren't on it, or have said so already.
    /// </summary>
    public static JsonObject? Answered(JsonNode? item, InviteAnswer answer)
    {
        var said = answer switch { InviteAnswer.Accepted => "accepted", InviteAnswer.Maybe => "tentative", _ => "declined" };
        if (item is not JsonObject e || Me(e) is not { } me || Str(me["responseStatus"]) == said)
            return null;
        var everyone = (JsonArray)e["attendees"]!.DeepClone();
        foreach (var self in everyone.OfType<JsonObject>().Where(IsMe))
            self["responseStatus"] = said;
        return new JsonObject { ["attendees"] = everyone };
    }

    /// <summary>Whether the person is on this meeting as one invited, so an answer goes on it; not on a copy of their own.</summary>
    public static bool IsGuest(JsonNode? item) => item is JsonObject e && Me(e) is not null;

    /// <summary>
    /// The change that ends a repeating event before this day, so the dates that were stay in the diary. Null for one that
    /// doesn't repeat or hasn't started, which is taken out whole.
    /// </summary>
    public static JsonObject? StopRepeating(JsonNode? item, DateOnly before, TimeZoneInfo zone)
    {
        if (item is not JsonObject e || e["recurrence"] is not JsonArray rules || When(e["start"], zone) is not ({ } first, var time) || first >= before)
            return null;
        var until = time is null ? before.AddDays(-1).ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            : TimeZoneInfo.ConvertTimeToUtc(before.ToDateTime(TimeOnly.MinValue), zone).AddSeconds(-1).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        return new JsonObject
        {
            ["recurrence"] = new JsonArray([.. rules.Select(Str).OfType<string>().Select(r => (JsonNode?)JsonValue.Create(!r.StartsWith("RRULE", StringComparison.OrdinalIgnoreCase) ? r
                : string.Join(";", r.Split(';').Where(p => !p.StartsWith("UNTIL=", StringComparison.OrdinalIgnoreCase) && !p.StartsWith("COUNT=", StringComparison.OrdinalIgnoreCase))) + ";UNTIL=" + until))]),
        };
    }

    private static JsonObject? Me(JsonObject e) => (e["attendees"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(IsMe);

    private static bool IsMe(JsonObject attendee) => attendee["self"] is JsonValue v && v.TryGetValue<bool>(out var self) && self;

    // A timed start in the diaries' zone, or an all-day date.
    private static (DateOnly? Date, TimeOnly? Time) When(JsonNode? node, TimeZoneInfo zone)
    {
        if (Str(node?["dateTime"]) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
        {
            var there = TimeZoneInfo.ConvertTime(at, zone);
            return (DateOnly.FromDateTime(there.DateTime), TimeOnly.FromDateTime(there.DateTime));
        }
        if (Str(node?["date"]) is { } day && DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return (date, null);
        return (null, null);
    }

    // Its guests are a list, which two records only call the same when it is the very same one.
    private static bool Same(CalendarEvent a, CalendarEvent b) => a.Attendees.SequenceEqual(b.Attendees) && a == b with { Attendees = a.Attendees };

    /// <summary>
    /// What to save and what to take away after reading a diary's Google calendar over some days: every event read
    /// is saved, and one read before from that calendar in those days that Google no longer has is taken away.
    /// Events kept on this PC only are never touched.
    /// </summary>
    public static (IReadOnlyList<CalendarEvent> Save, IReadOnlyList<string> Remove) Merge(
        IReadOnlyList<CalendarEvent> stored, IReadOnlyList<CalendarEvent> read, string googleCalendarId, DateOnly from, DateOnly to)
    {
        var readIds = read.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var gone = stored.Where(e => e.GoogleCalendarId == googleCalendarId && e.Date >= from && e.Date <= to && !readIds.Contains(e.Id)).Select(e => e.Id).ToList();
        var byId = stored.ToDictionary(e => e.Id, StringComparer.Ordinal);
        // An event read again keeps what only Webignite knows about it: the mail it came from, its zone and the customer.
        var save = read.Select(e => byId.TryGetValue(e.Id, out var was) ? e with { MailId = was.MailId, Customer = was.Customer, TaskId = e.TaskId ?? was.TaskId, InviteId = e.InviteId ?? was.InviteId, TimeZone = was.TimeZone,
                InviteStamp = was.InviteStamp, InviteSequence = e.InviteSequence is { } now && was.InviteSequence is { } had ? Math.Max(now, had) : e.InviteSequence ?? was.InviteSequence } : e)
            .Where(e => !byId.TryGetValue(e.Id, out var was) || !Same(was, e)).ToList();
        return (save, gone);
    }

    /// <summary>
    /// Only what changed about an entry, to write back to Google: a title, place or notes changed there since the last read stay as
    /// they are there. Null when nothing Google keeps has changed.
    /// </summary>
    public static JsonObject? Patch(CalendarEvent was, CalendarEvent changed, string zoneId)
    {
        var body = Patch(changed, zoneId);
        if (was.Title == changed.Title)
            body.Remove("summary");
        if ((was.Location ?? "") == (changed.Location ?? ""))
            body.Remove("location");
        if ((was.Notes ?? "") == (changed.Notes ?? ""))
            body.Remove("description");
        if (was.Date == changed.Date && was.Start == changed.Start && was.End == changed.End && was.Span == changed.Span)
        {
            body.Remove("start");
            body.Remove("end");
        }
        return body.Count == 0 ? null : body;
    }

    /// <summary>The fields of an entry as Google takes them, its times in the diaries' zone.</summary>
    public static JsonObject Patch(CalendarEvent changed, string zoneId)
    {
        JsonObject Time(DateOnly date, TimeOnly time) => new()
        {
            ["dateTime"] = date.ToDateTime(time).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            ["timeZone"] = zoneId,
        };
        var body = new JsonObject
        {
            ["summary"] = changed.Title,
            ["location"] = changed.Location ?? "",
            ["description"] = changed.Notes ?? "",
        };
        if (changed.Span is { } span)
        {
            var (from, to) = span.Moved(changed);
            JsonObject Day(DateTime day) => new() { ["date"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            body["start"] = span.AllDay ? Day(from) : Time(DateOnly.FromDateTime(from), TimeOnly.FromDateTime(from));
            body["end"] = span.AllDay ? Day(to.AddDays(1)) : Time(DateOnly.FromDateTime(to), TimeOnly.FromDateTime(to));
        }
        else if (changed.Start is { } start)
        {
            body["start"] = Time(changed.Date, start);
            body["end"] = Time(changed.Date, changed.End is { } end && end > start ? end : CalendarEvents.EndOf(start));
        }
        else
        {
            body["start"] = new JsonObject { ["date"] = changed.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            body["end"] = new JsonObject { ["date"] = changed.Date.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        }
        return body;
    }

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;
}

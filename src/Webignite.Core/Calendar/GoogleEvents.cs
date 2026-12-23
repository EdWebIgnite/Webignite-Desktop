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
        if (item is not JsonObject e || Str(e["id"]) is not { Length: > 0 } id || Str(e["status"]) == "cancelled")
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
        var allDay = first.Start is null;
        // Google's end is the first moment after: the day after the last for all day, and midnight belongs to the day before.
        var last = allDay || endTime == TimeOnly.MinValue ? ends.AddDays(-1) : ends;
        if (last <= first.Date)
            return [first.Start is not null && ends > first.Date ? first with { End = new TimeOnly(23, 59) } : first];
        var start = first.Date.ToDateTime(first.Start ?? TimeOnly.MinValue);
        var end = allDay ? last.ToDateTime(TimeOnly.MinValue) : ends.ToDateTime(endTime ?? TimeOnly.MinValue);
        var parts = new List<CalendarEvent>();
        for (var day = first.Date < from ? from : first.Date; day <= last && day <= to; day = day.AddDays(1))
        {
            // Of a timed one the first day runs from its start, the last to its end, and the days between are whole days.
            var begins = allDay || day != first.Date ? (day == last && !allDay ? TimeOnly.MinValue : (TimeOnly?)null) : first.Start;
            TimeOnly? stops = begins is null ? null : day == last && endTime is { } t && t > TimeOnly.MinValue ? t : new TimeOnly(23, 59);
            parts.Add(first with
            {
                Id = day == first.Date ? first.Id : LocalId(googleCalendarId, $"{first.GoogleId}/{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"),
                Date = day, Start = begins, End = stops,
                Span = new EventSpan(start, end, allDay, day, begins),
            });
        }
        return parts;
    }

    /// <summary>Where a task block keeps its task's id in Google, out of sight of everyone else.</summary>
    public const string TaskProperty = "webigniteTask";

    /// <summary>
    /// A new event to add in Google, the person clicked: its times in the diaries' zone, the people invited by address
    /// (names with no address can't be invited there), private when it is, and a task block's task kept out of sight.
    /// </summary>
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
        // An event read again keeps what only Webignite knows about it: the mail it came from and the customer.
        var save = read.Select(e => byId.TryGetValue(e.Id, out var was) ? e with { MailId = was.MailId, Customer = was.Customer, TaskId = e.TaskId ?? was.TaskId } : e)
            .Where(e => !byId.TryGetValue(e.Id, out var was) || was != e).ToList();
        return (save, gone);
    }

    /// <summary>The fields of a change to write back to Google, its times in the diaries' zone.</summary>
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

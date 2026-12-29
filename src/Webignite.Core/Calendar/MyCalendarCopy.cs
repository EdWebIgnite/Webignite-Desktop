using System.Globalization;
using System.Text.Json;
using Webignite.Core.Phone;

namespace Webignite.Core.Calendar;

/// <summary>One entry of my calendar as the phone shows it: when, what, where, and how to join.</summary>
public sealed record MyCalendarEntry
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required DateOnly Date { get; init; }

    /// <summary>Empty for an all-day entry.</summary>
    public TimeOnly? Start { get; init; }

    public TimeOnly? End { get; init; }
    public string? Location { get; init; }
    public string? JoinLink { get; init; }
    public string Notes { get; init; } = "";
    public IReadOnlyList<string> Attendees { get; init; } = [];

    /// <summary>
    /// A later day of an entry that runs over several, or over midnight: it starts nothing, so no reminder is due for
    /// it (<see cref="EventSpan.Continues"/>). Left out when it isn't, so a copy from before this reads the same.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Continues { get; init; }
}

/// <summary>
/// My calendar for my phone: from a month back to two months ahead, as one record for each person. It is locked twice,
/// with the workspace key like every record and inside that with the personal key only my PC and my phone hold
/// (<see cref="PersonalLock"/>), so my partner's PC can't read it at all. The PC sends it once a phone was signed in
/// from it, with the tasks (<see cref="Projects.MyWorkCopy"/>).
/// </summary>
public sealed record MyCalendarCopy(string Of, string Locked);

public static class MyCalendarCopies
{
    /// <summary>Days back the phone gets, so its calendar can look back over the last month.</summary>
    public const int DaysBack = 31;
    public const int DaysAhead = 60;

    /// <summary>Entries kept at most, today and after first, then the past back from yesterday, so the record stays well under what the server takes.</summary>
    public const int MostEntries = 600;

    public const int NotesKept = 280;

    /// <summary>People listed on an entry at most.</summary>
    public const int MostAttendees = 20;

    private static readonly JsonSerializerOptions Json = new();

    /// <summary>The copy for this person, in a steady order so the same calendar makes the same record.</summary>
    public static MyCalendarCopy Make(string meId, IEnumerable<CalendarEvent> events, DateOnly today, byte[] personalKey)
    {
        var entries = events.Where(e => e.Date >= today.AddDays(-DaysBack) && e.Date <= today.AddDays(DaysAhead))
            .OrderBy(e => e.Date < today).ThenBy(e => Math.Abs(e.Date.DayNumber - today.DayNumber))
            .Take(MostEntries)
            .OrderBy(e => e.Date).ThenBy(e => e.Start ?? TimeOnly.MinValue).ThenBy(e => e.Id, StringComparer.Ordinal)
            .Select(e => new MyCalendarEntry
            {
                Id = e.Id,
                Title = e.Title,
                Date = e.Date,
                Start = e.Start,
                End = e.Start is null ? null : e.End,
                Location = Blank(e.Location),
                JoinLink = Blank(e.JoinLink),
                Notes = Cut(e.Notes),
                Attendees = [.. e.Attendees.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).Take(MostAttendees)],
                Continues = e.Span is { Continues: true },
            }).ToList();
        return new MyCalendarCopy(meId, PersonalLock.Seal(JsonSerializer.Serialize(entries, Json), personalKey));
    }

    /// <summary>The entries again with the phone's personal key; null when it can't open them (a key from another PC).</summary>
    public static IReadOnlyList<MyCalendarEntry>? Open(MyCalendarCopy copy, byte[]? personalKey)
    {
        ArgumentNullException.ThrowIfNull(copy);
        if (PersonalLock.Open(copy.Locked, personalKey) is not { } text)
            return null;
        try
        {
            return JsonSerializer.Deserialize<List<MyCalendarEntry>>(text, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Cut(string? notes)
    {
        var text = (notes ?? "").Trim();
        return text.Length <= NotesKept ? text : Writing.PlainText.Cut(text, NotesKept).TrimEnd() + "…";
    }

    /// <summary>From today on, a day at a time, all-day entries first and then by time; days with nothing are left out.</summary>
    public static IReadOnlyList<(DateOnly Day, IReadOnlyList<MyCalendarEntry> Entries)> ByDay(IEnumerable<MyCalendarEntry> entries, DateOnly today) =>
        [.. entries.Where(e => e.Date >= today)
            .GroupBy(e => e.Date).OrderBy(g => g.Key)
            .Select(g => (g.Key, (IReadOnlyList<MyCalendarEntry>)[.. g.OrderBy(e => e.Start ?? TimeOnly.MinValue).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)]))];

    /// <summary>"Today", "Tomorrow", then "Monday 14 December", in the phone's own language and order.</summary>
    public static string DayName(DateOnly day, DateOnly today, CultureInfo culture) => (day.DayNumber - today.DayNumber) switch
    {
        0 => "Today",
        1 => "Tomorrow",
        _ => day.ToString(day.Year == today.Year ? "dddd d MMMM" : "dddd d MMMM yyyy", culture),
    };

    /// <summary>"09:00 to 10:30", "09:00", or "All day".</summary>
    public static string Times(MyCalendarEntry entry, CultureInfo culture) => entry switch
    {
        { Start: { } start, End: { } end } when end > start => start.ToString("t", culture) + " to " + end.ToString("t", culture),
        { Start: { } start } => start.ToString("t", culture),
        _ => "All day",
    };

    /// <summary>The line under My day's heading: "3 meetings today, the next at 14:00", or null with nothing left today.</summary>
    public static string? TodayLine(IEnumerable<MyCalendarEntry> entries, DateOnly today, TimeOnly now, CultureInfo culture)
    {
        var day = entries.Where(e => e.Date == today).ToList();
        if (day.Count == 0)
            return null;
        var next = day.Where(e => e.Start is { } s && s >= now).OrderBy(e => e.Start).FirstOrDefault();
        var count = day.Count == 1 ? "1 thing in your calendar today" : $"{day.Count} things in your calendar today";
        return next is null ? count + "." : $"{count}, the next at {next.Start!.Value.ToString("t", culture)}.";
    }
}

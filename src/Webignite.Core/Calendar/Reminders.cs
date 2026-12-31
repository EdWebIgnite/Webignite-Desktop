using System.Globalization;
using Webignite.Core.Projects;

namespace Webignite.Core.Calendar;

/// <summary>What a reminder is about, so a click on it can open the right thing: a project task, a to-do in My tasks, or an event.</summary>
public enum ReminderKind { Task, Event, ToDo }

/// <summary>
/// Something with a time that is coming up: a task due at a time, or a calendar event that starts at one.
/// <paramref name="Key"/> is its own for that thing at that time, so it is said once, and said again if the
/// time is changed. <paramref name="At"/> is the time itself; <paramref name="From"/> when to start saying so.
/// </summary>
public sealed record Reminder(string Key, ReminderKind Kind, string TargetId, string Title, DateTime At, DateTime From, string Detail)
{
    /// <summary>A task or a to-do, which can be ticked off from the reminder; not an event.</summary>
    public bool IsTask => Kind != ReminderKind.Event;
}

/// <summary>A reminder put off with Snooze: said again at <paramref name="Until"/>. <paramref name="Key"/> is the first reminder's.</summary>
public sealed record SnoozedReminder(string Key, ReminderKind Kind, string TargetId, string Title, string Detail, DateTime At, DateTime Until);

/// <summary>How the person wants to be reminded.</summary>
public sealed record ReminderSettings
{
    /// <summary>Whether tasks and events with a time are announced at all.</summary>
    public bool On { get; init; } = true;

    /// <summary>How long before the time the reminder shows, unless a task says otherwise.</summary>
    public int MinutesBefore { get; init; } = 10;

    /// <summary>Whether reminders, and the other notes that matter while away (new mail, a chat message, a site down, a payment), also show as a Windows notification when Webignite is behind other windows.</summary>
    public bool Windows { get; init; } = true;

    /// <summary>The reminders already shown, by key, with the time each was for; so none is shown twice, even after a restart.</summary>
    public IReadOnlyDictionary<string, DateTime> Shown { get; init; } = new Dictionary<string, DateTime>();

    /// <summary>Reminders put off with Snooze, to be said again; kept over a restart.</summary>
    public IReadOnlyList<SnoozedReminder> Snoozed { get; init; } = [];
}

/// <summary>
/// Reminders for what has a time: a task or to-do due at a time and a calendar event that starts at one are each
/// announced a little before, once, or again after Snooze. Things with only a day have no reminder; they are in Today
/// and the diary. A task can pick its own lead (<see cref="TaskLeads"/>); otherwise the one in Settings is used.
/// </summary>
public static class Reminders
{
    /// <summary>A task's <c>RemindBefore</c> for no reminder.</summary>
    public const int None = -1;

    /// <summary>The choices offered in Settings for how long before.</summary>
    public static IReadOnlyList<int> Leads { get; } = [0, 5, 10, 15, 30, 60];

    /// <summary>A task's own choices: the usual (null), none, or how long before.</summary>
    public static IReadOnlyList<int?> TaskLeads { get; } = [null, None, 0, 5, 10, 15, 30, 60, 1440];

    /// <summary>How long Snooze puts a reminder off, in minutes.</summary>
    public static IReadOnlyList<int> Snoozes { get; } = [5, 10, 60];

    /// <summary>A reminder still counts for this long after its time, so one missed while the PC slept is shown on waking; older ones are let go.</summary>
    public static readonly TimeSpan StillWorthSaying = TimeSpan.FromHours(1);

    /// <summary>"At the time", "5 minutes before", "1 hour before", "1 day before".</summary>
    public static string LeadLabel(int minutes) => minutes switch
    {
        <= 0 => "At the time",
        60 => "1 hour before",
        1440 => "1 day before",
        _ => $"{minutes} minutes before",
    };

    /// <summary>A task's choice as offered: "Usual (10 minutes before)", "No reminder", "At the time", "1 day before".</summary>
    public static string TaskLeadLabel(int? lead, int usual) => lead switch
    {
        null => $"Usual ({LeadLabel(usual).ToLowerInvariant()})",
        None => "No reminder",
        { } minutes => LeadLabel(minutes),
    };

    /// <summary>"In 5 minutes", "In 1 hour".</summary>
    public static string SnoozeLabel(int minutes) => minutes == 60 ? "In 1 hour" : $"In {minutes} minutes";

    /// <summary>How long before a task's time it is said: its own choice, or the usual. Null for no reminder.</summary>
    public static TimeSpan? LeadFor(int? taskLead, int usual) => taskLead switch
    {
        None => null,
        { } minutes => TimeSpan.FromMinutes(Math.Max(0, minutes)),
        null => TimeSpan.FromMinutes(Math.Max(0, usual)),
    };

    /// <summary>
    /// The project tasks this person is reminded of: given to them, or given to nobody and made by them (or by no one
    /// known, or an assistant), so a task for Jaco reminds Jaco and not everyone else as well.
    /// </summary>
    /// <param name="people">The ids of the people who share the work; anything else a task was made by is an assistant.</param>
    public static IEnumerable<ProjectTask> ForMe(IEnumerable<ProjectTask> mine, string meId, IReadOnlyCollection<string> people) =>
        mine.Where(t => t.AssignedTo == meId || (t.AssignedTo is null && (t.Created.By is null or "" || t.Created.By == meId || !people.Contains(t.Created.By))));

    /// <summary>
    /// Everything with a time whose reminder falls from an hour ago to <paramref name="ahead"/> from now: open tasks
    /// and to-dos due at a time (each with its own lead, or <paramref name="minutesBefore"/>), events that start at
    /// one, and reminders put off with Snooze. Soonest first.
    /// </summary>
    public static IReadOnlyList<Reminder> Upcoming(IEnumerable<ProjectTask> mine, IReadOnlyDictionary<string, string> projectNames,
        IEnumerable<CalendarEvent> events, DateTime now, int minutesBefore, TimeSpan ahead,
        IEnumerable<Tasks.TaskItem>? todos = null, IEnumerable<SnoozedReminder>? snoozed = null)
    {
        var lead = TimeSpan.FromMinutes(Math.Max(0, minutesBefore));
        var (earliest, latest) = (now - StillWorthSaying, now + ahead);
        var found = new List<Reminder>();
        var open = new HashSet<string>(StringComparer.Ordinal);
        void Add(ReminderKind kind, string id, string title, DateOnly day, TimeOnly time, int? own, string detail)
        {
            open.Add(id);
            if (LeadFor(own, minutesBefore) is not { } before)
                return;
            var at = day.ToDateTime(time);
            if (at < earliest || at - before > latest)
                return;
            var key = $"{(kind == ReminderKind.ToDo ? "todo" : "task")}:{id}:{at.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}"
                + (own is null ? "" : ":" + ((int)before.TotalMinutes).ToString(CultureInfo.InvariantCulture));
            found.Add(new Reminder(key, kind, id, title, at, at - before, detail));
        }
        foreach (var task in mine.Where(t => t.Deleted is null && !t.Done))
        {
            if (task.Due is { } day && task.DueTime is { } time)
                Add(ReminderKind.Task, task.Id, task.Title, day, time, task.RemindBefore, projectNames.GetValueOrDefault(task.ProjectId) ?? "");
            else
                open.Add(task.Id);
        }
        foreach (var todo in (todos ?? []).Where(t => !t.Done))
        {
            if (todo.Due is { } day && todo.DueTime is { } time)
                Add(ReminderKind.ToDo, todo.Id, todo.Title, day, time, todo.RemindBefore, "My tasks");
            else
                open.Add(todo.Id);
        }
        var starts = new HashSet<(string, DateTime)>();
        foreach (var happening in events)
        {
            if (happening.Start is not { } time || happening.Span is { Continues: true })
                continue;
            var at = happening.Date.ToDateTime(time);
            starts.Add((happening.Id, at));
            if (at < earliest || at - lead > latest)
                continue;
            found.Add(new Reminder(string.Create(CultureInfo.InvariantCulture, $"event:{happening.Id}:{at:yyyyMMddHHmm}"), ReminderKind.Event, happening.Id, happening.Title, at, at - lead,
                happening.Location ?? ""));
        }
        // Put off with Snooze: said again then, unless the task has been ticked off or deleted since, or the meeting taken out or
        // moved (at its new time it is said as any other).
        foreach (var put in snoozed ?? [])
        {
            if (put.Until < earliest || put.Until > latest || (put.Kind == ReminderKind.Event ? !starts.Contains((put.TargetId, put.At)) : !open.Contains(put.TargetId)))
                continue;
            found.Add(new Reminder(SnoozeKey(put), put.Kind, put.TargetId, put.Title, put.At, put.Until, put.Detail));
        }
        return [.. found.OrderBy(r => r.From).ThenBy(r => r.Title, StringComparer.Ordinal)];
    }

    /// <summary>Whether a task or to-do still has the time a reminder on screen was for: open, and not moved to another.</summary>
    public static bool StillFor(Reminder reminder, bool done, DateOnly? due, TimeOnly? time) =>
        !done && due is { } day && time is { } at && day.ToDateTime(at) == reminder.At;

    /// <summary>The same for a meeting, its time read by this PC's clock (<see cref="InPcTime"/>).</summary>
    public static bool StillFor(Reminder reminder, CalendarEvent? happening) =>
        happening is { Start: { } start } && happening.Date.ToDateTime(start) == reminder.At;

    /// <summary>
    /// Events as this PC's clock reads them: diaries are kept in their own zone (<see cref="DiarySettings.TheirZone"/>),
    /// reminders run on the PC's, so one at 10:00 UK is said at 12:00 on a PC in South Africa. Unchanged when the
    /// zones are the same or either isn't known.
    /// </summary>
    public static IEnumerable<CalendarEvent> InPcTime(IEnumerable<CalendarEvent> events, string diaryZone, string pcZone) =>
        TimeZones.Iana(diaryZone) == TimeZones.Iana(pcZone) ? events : events.Select(e =>
            e.Start is { } start && TimeZones.Convert(e.Date, start, diaryZone, pcZone) is var (time, shift)
                ? e with { Date = e.Date.AddDays(shift), Start = time }
                : e);

    private static string SnoozeKey(SnoozedReminder put) =>
        $"{put.Key}:snoozed:{put.Until.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}";

    // A snoozed reminder's key is the first one's with ":snoozed:..." after it.
    private static string FirstKey(string key) => key.IndexOf(":snoozed:", StringComparison.Ordinal) is var at and >= 0 ? key[..at] : key;

    /// <summary>Puts a reminder off until <paramref name="until"/>: said again then, once. A second snooze replaces the first.</summary>
    public static ReminderSettings Snooze(ReminderSettings settings, Reminder reminder, DateTime until)
    {
        var key = FirstKey(reminder.Key);
        var put = new SnoozedReminder(key, reminder.Kind, reminder.TargetId, reminder.Title, reminder.Detail, reminder.At, until);
        return settings with { Snoozed = [.. settings.Snoozed.Where(s => s.Key != key), put] };
    }

    /// <summary>The reminders to show now: their time to be said has come, they aren't over an hour past, and they haven't been shown.</summary>
    public static IReadOnlyList<Reminder> Due(IEnumerable<Reminder> upcoming, DateTime now, IReadOnlyDictionary<string, DateTime> shown) =>
        [.. upcoming.Where(r => r.From <= now && now < (r.At > r.From ? r.At : r.From) + StillWorthSaying && !shown.ContainsKey(r.Key))];

    /// <summary>Snoozes said already, or long past, are let go.</summary>
    public static IReadOnlyList<SnoozedReminder> StillSnoozed(IEnumerable<SnoozedReminder> snoozed, IReadOnlyDictionary<string, DateTime> shown, DateTime now) =>
        [.. snoozed.Where(s => !shown.ContainsKey(SnoozeKey(s)) && s.Until > now - StillWorthSaying)];

    /// <summary>The record of what was shown with these added, and anything for a time more than two days back dropped.</summary>
    public static IReadOnlyDictionary<string, DateTime> Remembered(IReadOnlyDictionary<string, DateTime> shown, IEnumerable<Reminder> justShown, DateTime now)
    {
        var kept = shown.Where(s => s.Value > now.AddDays(-2)).ToDictionary(s => s.Key, s => s.Value);
        foreach (var reminder in justShown)
            kept[reminder.Key] = reminder.At;
        return kept;
    }

    /// <summary>
    /// The reminder's second line: "Due at 14:00, in 10 minutes · Bosveld Builders new website", "Starts now · Teams",
    /// or "Was due at 09:00" for one that is past.
    /// </summary>
    public static string Text(Reminder reminder, DateTime now, IFormatProvider culture)
    {
        var time = reminder.At.ToString("t", culture);
        var minutes = (int)Math.Round((reminder.At - now).TotalMinutes);
        var (soon, past) = reminder.IsTask ? ("Due", "Was due") : ("Starts", "Started");
        var when = minutes switch
        {
            < -1 => $"{past} at {time}",
            <= 1 => $"{soon} now",
            < 60 => $"{soon} at {time}, in {minutes} minutes",
            60 => $"{soon} at {time}, in an hour",
            _ when reminder.At.Date != now.Date => $"{soon} {Wording.Day(DateOnly.FromDateTime(reminder.At), DateOnly.FromDateTime(now))} at {time}",
            _ => $"{soon} at {time}",
        };
        return reminder.Detail.Length > 0 ? $"{when} · {reminder.Detail}" : when;
    }
}

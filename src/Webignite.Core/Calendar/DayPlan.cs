using System.Globalization;
using Webignite.Core.Projects;

namespace Webignite.Core.Calendar;

/// <summary>What Plan my day works from: the day, the working window, what is in the diaries and the tasks.</summary>
public sealed record PlanFacts
{
    public required DateOnly Day { get; init; }

    /// <summary>The time now in the diaries' zone when planning today, so nothing is put in the past; null for another day.</summary>
    public TimeOnly? Now { get; init; }

    /// <summary>The working window, in the diaries' time (<see cref="DiarySettings.WorkStart"/>).</summary>
    public TimeOnly WorkStart { get; init; } = new(9, 0);
    public TimeOnly WorkEnd { get; init; } = new(17, 0);

    /// <summary>The meetings that take the day's time: every diary looked after but the family's, and the assistant's own blocks.</summary>
    public IReadOnlyList<CalendarEvent> Events { get; init; } = [];

    public IReadOnlyList<ProjectTask> Tasks { get; init; } = [];

    /// <summary>The least time between two in-person meetings in different places (<see cref="DiarySettings.TravelMinutes"/>).</summary>
    public int TravelMinutes { get; init; } = 30;

    /// <summary>The gap kept either side of any meeting.</summary>
    public int GapMinutes { get; init; } = 5;
}

/// <summary>A task given a time: when, and how it reads in the preview.</summary>
public sealed record PlannedSlot(string TaskId, string Title, DateOnly Day, TimeOnly Start, TimeOnly End)
{
    public int Minutes => (int)(End - Start).TotalMinutes;
}

/// <summary>The suggested times, and the tasks there was no room for.</summary>
public sealed record PlanResult(IReadOnlyList<PlannedSlot> Slots, IReadOnlyList<ProjectTask> NoRoom);

/// <summary>
/// Plan my day: the tasks due soon given times in the day's free time. Tasks come in matrix order (late ones
/// first, then Do now, Plan it, Quick or hand over, Later), then high priority, then the soonest due; each takes the
/// first free stretch long enough for its estimate (<see cref="ProjectTask.Minutes"/>, 30 when there is none), and
/// one due at a time that day must end by then. Meetings count with a short gap either side, and in-person ones with
/// the travel time. Nothing goes in a diary until the person clicks; a block is a private entry linked to its task.
/// </summary>
public static class DayPlan
{
    /// <summary>The estimate used for a task with none.</summary>
    public const int UsualMinutes = 30;

    /// <summary>How far ahead a task's due date can be for it to count as due soon.</summary>
    public const int SoonDays = 3;

    /// <summary>The most tasks planned into one day.</summary>
    public const int Most = 8;

    public static int MinutesOf(ProjectTask task) => task.Minutes is int m and > 0 ? m : UsualMinutes;

    /// <summary>The tasks worth a time on a day: open, not waiting on anyone, due within three days of it or late, and not already given a block.</summary>
    public static IReadOnlyList<ProjectTask> Candidates(IEnumerable<ProjectTask> tasks, DateOnly day, IReadOnlyCollection<string> blocked) =>
        [.. tasks.Where(t => !t.Done && t.Deleted is null && !Waiting.IsWaiting(t) && t.Due is { } due && due.DayNumber - day.DayNumber <= SoonDays && !blocked.Contains(t.Id))
            .OrderBy(t => t.Due < day ? 0 : 1)
            .ThenBy(t => Matrix.Boxes.ToList().IndexOf(Matrix.BoxOf(t, day)))
            .ThenBy(t => t.Priority switch { TaskPriority.High => 0, TaskPriority.Normal => 1, _ => 2 })
            .ThenBy(t => t.Due)
            .ThenBy(t => t.DueTime ?? TimeOnly.MaxValue)
            .ThenBy(t => t.Order)];

    /// <summary>
    /// Whether today still has working time to plan: at least half an hour before the day ends. Counted without
    /// going round the clock, so 23:45 isn't taken for a quarter past midnight.
    /// </summary>
    public static bool TimeLeftToday(TimeOnly now, TimeOnly workEnd) =>
        now.ToTimeSpan() + TimeSpan.FromMinutes(30) < workEnd.ToTimeSpan();

    /// <summary>The ids of tasks that already have a block on the day.</summary>
    public static IReadOnlySet<string> Blocked(IEnumerable<CalendarEvent> events, DateOnly day) =>
        events.Where(e => e.Date == day && e.TaskId is { Length: > 0 }).Select(e => e.TaskId!).ToHashSet(StringComparer.Ordinal);

    /// <summary>Times for the tasks due soon in the day's free time, soonest first.</summary>
    public static PlanResult Suggest(PlanFacts facts)
    {
        var window = DaySpan.Of(facts.WorkStart, facts.WorkEnd);
        if (facts.Now is { } now)
            window = window with { From = Math.Max(window.From, FreeTime.UpToQuarter(DaySpan.Of(now, now).From)) };
        var busy = FreeTime.Busy(facts.Events, facts.Day, facts.GapMinutes, facts.TravelMinutes).ToList();
        var slots = new List<PlannedSlot>();
        var noRoom = new List<ProjectTask>();
        foreach (var task in Candidates(facts.Tasks, facts.Day, Blocked(facts.Events, facts.Day)))
        {
            if (slots.Count >= Most)
            {
                noRoom.Add(task);
                continue;
            }
            var minutes = MinutesOf(task);
            var latest = task.Due == facts.Day && task.DueTime is { } by ? Math.Min(window.To, DaySpan.Of(by, by).From) : window.To;
            var place = window.To > window.From
                ? FreeTime.Free(window with { To = latest }, busy).FirstOrDefault(f => f.Minutes >= minutes)
                : default;
            if (place.Minutes < minutes)
            {
                noRoom.Add(task);
                continue;
            }
            var span = new DaySpan(place.From, place.From + minutes);
            busy.Add(span);
            slots.Add(new PlannedSlot(task.Id, task.Title, facts.Day, span.Start, span.End));
        }
        return new PlanResult([.. slots.OrderBy(s => s.Start)], noRoom);
    }

    /// <summary>"09:30–10:00 Chase Ashby invoice".</summary>
    public static string Line(PlannedSlot slot) =>
        $"{slot.Start.ToString("HH:mm", CultureInfo.InvariantCulture)}–{slot.End.ToString("HH:mm", CultureInfo.InvariantCulture)} {slot.Title}";

    /// <summary>The diary entry for a slot: private, kept on this PC, marked as a task block and linked to its task.</summary>
    public static CalendarEvent Block(PlannedSlot slot, string? calendar = null) => new()
    {
        Id = CalendarEvent.NewId(),
        Title = slot.Title,
        Date = slot.Day,
        Start = slot.Start,
        End = slot.End,
        Calendar = calendar,
        TaskId = slot.TaskId,
        Private = true,
        Notes = "Time set aside for this task by Plan my day.",
    };

    /// <summary>Whether a diary entry is a task block (made here for a task).</summary>
    public static bool IsBlock(CalendarEvent e) => e.TaskId is { Length: > 0 };
}

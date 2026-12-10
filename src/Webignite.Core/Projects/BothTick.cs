using Webignite.Core.Calendar;

namespace Webignite.Core.Projects;

/// <summary>Where a both-tick to-do stands.</summary>
public enum BothTickStage { Open, ToCheck, Finished }

/// <summary>
/// A to-do that keeps you both focused: it shows in both your lists (in the shared Everyday project, given to
/// nobody), its maker ticks it, and the other person then confirms it's really done or sends it back with a reason.
/// Until it's finished whoever it waits on is reminded at the interval picked when it was made, on weekdays within
/// their working hours: its maker until they tick it, then the checker until they confirm.
/// </summary>
public static class BothTick
{
    /// <summary>How often a reminder comes, as offered when making one.</summary>
    public static readonly IReadOnlyList<(int Minutes, string Label)> Every =
        [(15, "Every 15 minutes"), (30, "Every 30 minutes"), (60, "Every hour"), (24 * 60, "Once a day")];

    public static bool Is(ProjectTask task) => task.CheckBy is not null && Everyday.Is(task.ProjectId);

    /// <summary>
    /// The to-do as a both-tick task: in Everyday, given to nobody so it's in both lists, checked by
    /// <paramref name="checkerId"/>, reminding every <paramref name="nagMinutes"/>.
    /// </summary>
    public static ProjectTask Make(Tasks.TaskItem todo, string checkerId, int nagMinutes, string? clientId, string newId) =>
        MyWork.ToTask(todo, Everyday.Id, checkerId, clientId, newId) with { AssignedTo = null, CheckBy = checkerId, NagMinutes = Math.Max(5, nagMinutes), Followers = [checkerId] };

    public static BothTickStage Stage(ProjectTask task) =>
        !task.Done ? BothTickStage.Open : task.Checked ? BothTickStage.Finished : BothTickStage.ToCheck;

    /// <summary>Who it waits on now: its maker while it's open, the checker once ticked, nobody once finished.</summary>
    public static string? WaitsOn(ProjectTask task) => Stage(task) switch
    {
        BothTickStage.Open => task.Created.By,
        BothTickStage.ToCheck => task.CheckBy,
        _ => null,
    };

    /// <summary>The checker confirmed it: finished for both.</summary>
    public static ProjectTask Confirm(ProjectTask task) => task with { Done = true, Checked = true };

    /// <summary>The checker says it isn't done: open again for its maker, with why.</summary>
    public static ProjectTask SendBack(ProjectTask task, string? why) =>
        task with { Done = false, Checked = false, SentBack = string.IsNullOrWhiteSpace(why) ? "Not done yet." : why.Trim() };

    /// <summary>Both-tick to-dos waiting on <paramref name="meId"/> to check, oldest first.</summary>
    public static IReadOnlyList<ProjectTask> ToCheck(IEnumerable<ProjectTask> tasks, string meId) =>
        [.. tasks.Where(t => t.Deleted is null && Is(t) && Stage(t) == BothTickStage.ToCheck && t.CheckBy == meId).OrderBy(t => t.Created.At)];

    /// <summary>Both-tick to-dos I made and ticked, waiting on the other person to check.</summary>
    public static IReadOnlyList<ProjectTask> WaitingOnCheck(IEnumerable<ProjectTask> tasks, string meId) =>
        [.. tasks.Where(t => t.Deleted is null && Is(t) && Stage(t) == BothTickStage.ToCheck && t.Created.By == meId && t.CheckBy != meId).OrderBy(t => t.Created.At)];

    /// <summary>On a weekday, within the working hours in Settings, Diaries and hours (in the diaries' time zone).</summary>
    public static bool InWorkingHours(DiarySettings hours, DateTimeOffset now)
    {
        var there = Alerts.Sweeps.TheirTime(hours, now);
        if (there.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            return false;
        var time = TimeOnly.FromDateTime(there.DateTime);
        return hours.WorkStart <= hours.WorkEnd
            ? time >= hours.WorkStart && time < hours.WorkEnd
            : time >= hours.WorkStart || time < hours.WorkEnd;
    }

    /// <summary>
    /// The both-tick to-dos to remind <paramref name="meId"/> of now: waiting on them, within their working hours, and
    /// not reminded within the to-do's interval (<paramref name="lastReminded"/>, by task id, kept on this PC).
    /// </summary>
    public static IReadOnlyList<ProjectTask> Due(IEnumerable<ProjectTask> tasks, string meId, DateTimeOffset now, bool inWorkingHours,
        IReadOnlyDictionary<string, DateTimeOffset> lastReminded)
    {
        if (!inWorkingHours)
            return [];
        return [.. tasks.Where(t => t.Deleted is null && Is(t) && WaitsOn(t) == meId
            && (!lastReminded.TryGetValue(t.Id, out var last) || now - last >= TimeSpan.FromMinutes(t.NagMinutes ?? 60)))];
    }

    /// <summary>The reminder's title and words, for whoever it waits on.</summary>
    public static (string Title, string Text) Reminder(ProjectTask task, Func<string?, string> nameOf) =>
        Stage(task) == BothTickStage.ToCheck
            ? ($"{nameOf(task.Created.By)} says it's done: {task.Title}", "Check it, then confirm it or send it back.")
            : ($"Still to do: {task.Title}", task.SentBack is { Length: > 0 } why
                ? $"{nameOf(task.CheckBy)} sent it back: {why}"
                : $"Tick it when it's done, then {nameOf(task.CheckBy)} checks it.");

    /// <summary>The line under it in My tasks: who checks it and how often it reminds, or why it was sent back.</summary>
    public static string Line(ProjectTask task, string meId, Func<string?, string> nameOf)
    {
        var every = Every.FirstOrDefault(e => e.Minutes == task.NagMinutes).Label?.ToLowerInvariant() ?? $"every {task.NagMinutes} minutes";
        return Stage(task) switch
        {
            BothTickStage.Open when task.SentBack is { Length: > 0 } why => $"Sent back by {nameOf(task.CheckBy)}: {why}",
            BothTickStage.Open => task.Created.By == meId
                ? $"Both tick: {nameOf(task.CheckBy)} checks it, reminders {every}"
                : $"Both tick: {nameOf(task.Created.By)} ticks it, then you check it",
            BothTickStage.ToCheck => task.CheckBy == meId ? $"{nameOf(task.Created.By)} says it's done" : $"Waiting for {nameOf(task.CheckBy)} to check",
            _ => "Finished and checked",
        };
    }
}

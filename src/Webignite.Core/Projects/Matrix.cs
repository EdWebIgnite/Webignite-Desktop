namespace Webignite.Core.Projects;

/// <summary>The four boxes of the priority matrix, by urgent and important.</summary>
public enum MatrixBox { DoNow, Plan, QuickOrHandOver, Later }

/// <summary>
/// The priority matrix: important is high priority; urgent is marked so, or due within <see cref="UrgentDays"/>
/// days (or late). Dragging a task to another box changes what makes it so: its priority, and whether it is marked
/// urgent. A task due soon that is dragged to a box that isn't urgent is moved to next week, so it stays where it
/// was put; the note that offers Undo says so.
/// </summary>
public static class Matrix
{
    public const int UrgentDays = 2;

    public static readonly IReadOnlyList<MatrixBox> Boxes = [MatrixBox.DoNow, MatrixBox.Plan, MatrixBox.QuickOrHandOver, MatrixBox.Later];

    public static string Title(MatrixBox box) => box switch
    {
        MatrixBox.DoNow => "Do now",
        MatrixBox.Plan => "Plan it",
        MatrixBox.QuickOrHandOver => "Quick, or hand over",
        _ => "Later, or drop",
    };

    public static string Hint(MatrixBox box) => box switch
    {
        MatrixBox.DoNow => "Urgent and important",
        MatrixBox.Plan => "Important, not urgent: give it a day",
        MatrixBox.QuickOrHandOver => "Urgent, not important",
        _ => "Neither",
    };

    public static bool IsImportant(ProjectTask task) => task.Priority == TaskPriority.High;

    public static bool IsUrgent(ProjectTask task, DateOnly today) =>
        task.Urgent || task.Due is { } due && due.DayNumber - today.DayNumber <= UrgentDays;

    public static MatrixBox BoxOf(ProjectTask task, DateOnly today) => (IsUrgent(task, today), IsImportant(task)) switch
    {
        (true, true) => MatrixBox.DoNow,
        (false, true) => MatrixBox.Plan,
        (true, false) => MatrixBox.QuickOrHandOver,
        _ => MatrixBox.Later,
    };

    /// <summary>The task changed to sit in a box: its priority, its urgent mark, and its date when that kept it urgent.</summary>
    public static ProjectTask MoveTo(ProjectTask task, MatrixBox box, DateOnly today)
    {
        var important = box is MatrixBox.DoNow or MatrixBox.Plan;
        var urgent = box is MatrixBox.DoNow or MatrixBox.QuickOrHandOver;
        var priority = important ? TaskPriority.High : task.Priority == TaskPriority.High ? TaskPriority.Normal : task.Priority;
        var moved = task with { Priority = priority, Urgent = urgent && !(task.Due is { } d && d.DayNumber - today.DayNumber <= UrgentDays) };
        if (!urgent && task.Due is { } due && due.DayNumber - today.DayNumber <= UrgentDays)
            moved = moved with { Due = today.AddDays(7) };
        return moved;
    }
}

/// <summary>
/// Waiting on someone outside: who, since when, and whether it is time to nudge them, with a short chase to send.
/// </summary>
public static class Waiting
{
    /// <summary>Days to wait before a nudge.</summary>
    public const int NudgeAfterDays = 3;

    public static bool IsWaiting(ProjectTask task) => !task.Done && !string.IsNullOrWhiteSpace(task.WaitingFor);

    public static int DaysWaiting(ProjectTask task, DateOnly today) =>
        task.WaitingSince is { } since ? Math.Max(0, today.DayNumber - since.DayNumber) : 0;

    public static bool DueANudge(ProjectTask task, DateOnly today) => IsWaiting(task) && (DaysWaiting(task, today) >= NudgeAfterDays || ClientNeeds.IsLate(task, today));

    /// <summary>What was waited for came: something needed from the client is done, any other task stops waiting and stays open.</summary>
    public static ProjectTask Came(ProjectTask task) => task.ClientNeed ? task with { Done = true } : task with { WaitingFor = null, WaitingSince = null };

    /// <summary>"Waiting on Hannah for 4 days", or "since today".</summary>
    public static string Line(ProjectTask task, DateOnly today) => DaysWaiting(task, today) switch
    {
        0 => $"Waiting on {task.WaitingFor!.Trim()} since today",
        1 => $"Waiting on {task.WaitingFor!.Trim()} for 1 day",
        var n => $"Waiting on {task.WaitingFor!.Trim()} for {n} days",
    };

    /// <summary>A short, polite chase: the subject and the words, signed with the assistant's name.</summary>
    public static (string Subject, string Body) Chase(ProjectTask task, string myName, DateOnly today, IFormatProvider culture)
    {
        var who = task.WaitingFor!.Trim();
        var first = who.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? who;
        var asked = task.WaitingSince is { } since ? since.ToString("dddd d MMMM", culture) : "the other day";
        var body = $"Hi {first},\n\nJust following up on {task.Title}, which I asked about on {asked}. "
            + $"Could you let me know where it stands when you have a moment?\n\nThank you,\n{myName}";
        return ($"Following up: {task.Title}", body);
    }
}

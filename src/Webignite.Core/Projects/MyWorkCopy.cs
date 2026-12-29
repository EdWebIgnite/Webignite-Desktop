using System.Text;
using System.Text.Json;
using Webignite.Core.Phone;
using Webignite.Core.Tasks;

namespace Webignite.Core.Projects;

/// <summary>
/// One line of <see cref="MyWorkCopy"/>: a task given to me in a project, or one of my to-dos, with only what a
/// phone shows. <see cref="Where"/> is the project's name, or "From Hannah" for something your partner gave you.
/// </summary>
public sealed record MyWorkLine
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? Where { get; init; }
    public DateOnly? Due { get; init; }
    public TimeOnly? DueTime { get; init; }
    public TaskPriority Priority { get; init; }
    public string Notes { get; init; } = "";
    public string? WaitingFor { get; init; }
    public DateOnly? WaitingSince { get; init; }

    /// <summary>One of my own to-dos, which belong to no project.</summary>
    public bool Todo { get; init; }

    public string? ClientId { get; init; }
    public string? DocumentId { get; init; }

    /// <summary>The customer's name a to-do keeps, when it isn't tied to a client.</summary>
    public string? Customer { get; init; }

    /// <summary>
    /// How many minutes before <see cref="DueTime"/> to be reminded, as set on the task: null for the usual,
    /// <see cref="Calendar.Reminders.None"/> for no reminder. Left out when it's the usual, so a copy from before this
    /// reads the same.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? RemindBefore { get; init; }
}

/// <summary>
/// My tasks as the PC has them, for my phone: what is still to do, from projects of my own and shared ones, and
/// my to-dos. It goes to the sync server locked with the workspace key like everything else, as one record for each
/// person, and only that person's phone shows it; a PC never takes it in, so your partner's Ignis doesn't show
/// your own projects. The PC sends it once a phone was signed in from it. With the personal key the lines go in
/// <see cref="Locked"/>, as the calendar does, so your partner's PC and the server can't read them; <see cref="Lines"/>
/// then only holds a line asking for the phone app's update, which is all a phone from before this shows.
/// </summary>
public sealed record MyWorkCopy(string Of, IReadOnlyList<MyWorkLine> Lines, string? Locked = null);

public static class MyWorkCopies
{
    /// <summary>Lines kept at most, the soonest due first, so the record stays well under what the server takes.</summary>
    public const int MostLines = 800;

    /// <summary>Letters the locked lines may come to: locked twice they grow by three quarters, and the server takes 512 KB.</summary>
    private const int MostLocked = 270_000;

    /// <summary>The copy with its lines locked with the personal key; the same lines lock to the same text, so they aren't sent again.</summary>
    public static MyWorkCopy Lock(MyWorkCopy copy, byte[] personalKey)
    {
        ArgumentNullException.ThrowIfNull(copy);
        var lines = copy.Lines;
        var text = JsonSerializer.Serialize(lines, Sync.RecordLock.Json);
        while (lines.Count > 1 && Encoding.UTF8.GetByteCount(text) > MostLocked)
        {
            // The soonest due stay, as in Make.
            lines = [.. lines.OrderBy(l => l.Due ?? DateOnly.MaxValue).Take(lines.Count * 3 / 4).OrderBy(l => l.Id, StringComparer.Ordinal)];
            text = JsonSerializer.Serialize(lines, Sync.RecordLock.Json);
        }
        return new MyWorkCopy(copy.Of, [new MyWorkLine { Id = "update", Title = "Update Ignis on this phone to see your tasks" }], PersonalLock.Seal(text, personalKey));
    }

    /// <summary>The copy with its lines readable again; null when this phone hasn't the key they were locked with.</summary>
    public static MyWorkCopy? Open(MyWorkCopy copy, byte[]? personalKey)
    {
        ArgumentNullException.ThrowIfNull(copy);
        if (copy.Locked is null)
            return copy; // from a PC that doesn't lock them yet
        if (PersonalLock.Open(copy.Locked, personalKey) is not { } text)
            return null;
        try
        {
            return JsonSerializer.Deserialize<List<MyWorkLine>>(text, Sync.RecordLock.Json) is { } lines ? new MyWorkCopy(copy.Of, lines) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Words kept of each line's notes; the phone shows a glance, the PC has the rest.</summary>
    public const int NotesKept = 280;

    /// <summary>
    /// The copy for this person: the tasks <see cref="ProjectRules.Mine"/> gives and the to-dos not yet done, in id
    /// order so the same work makes the same record and isn't sent again.
    /// </summary>
    public static MyWorkCopy Make(string meId, IEnumerable<ProjectTask> tasks, IEnumerable<Project> projects, IEnumerable<TaskItem> todos,
        Func<string?, string> nameOf)
    {
        var all = projects.ToList();
        var names = all.ToDictionary(p => p.Id, p => p.Name, StringComparer.Ordinal);
        var lines = ProjectRules.Mine(tasks, all, meId).Select(t => new MyWorkLine
        {
            Id = t.Id,
            Title = t.Title,
            Where = BothTick.Is(t) ? BothTick.Line(t, meId, nameOf)
                : Everyday.Is(t.ProjectId) ? $"From {nameOf(t.Created.By)}"
                : names.GetValueOrDefault(t.ProjectId),
            Due = t.Due,
            DueTime = t.Due is null ? null : t.DueTime,
            Priority = t.Priority,
            Notes = Cut(t.Notes),
            WaitingFor = string.IsNullOrWhiteSpace(t.WaitingFor) ? null : t.WaitingFor.Trim(),
            WaitingSince = t.WaitingSince,
            ClientId = t.ClientId ?? all.FirstOrDefault(p => p.Id == t.ProjectId)?.ClientId,
            DocumentId = t.DocumentId,
            RemindBefore = t.Due is null || t.DueTime is null ? null : t.RemindBefore,
        }).Concat(todos.Where(t => !t.Done).Select(t => new MyWorkLine
        {
            Id = t.Id,
            Title = WithoutAmount(t.Title, t.AutoKey),
            Due = t.Due,
            DueTime = t.Due is null ? null : t.DueTime,
            Notes = Cut(t.Notes),
            Todo = true,
            DocumentId = t.DocumentId,
            Customer = string.IsNullOrWhiteSpace(t.Customer) ? null : t.Customer.Trim(),
            RemindBefore = t.Due is null || t.DueTime is null ? null : t.RemindBefore,
        }));
        // The PC's reminder to chase an overdue invoice ends in what is owed. My day, the home screen and the morning's
        // reminder on the phone open without the fingerprint, so there it goes without: the amount is on the invoice, a tap
        // away and behind the lock.
        static string WithoutAmount(string title, string? autoKey) =>
            autoKey?.StartsWith(Webignite.Core.Tasks.AutomaticTasks.ReminderKey, StringComparison.Ordinal) == true
            && title.LastIndexOf(", ", StringComparison.Ordinal) is > 0 and var at ? title[..at] : title;
        var kept = lines.OrderBy(l => l.Due ?? DateOnly.MaxValue).Take(MostLines).OrderBy(l => l.Id, StringComparer.Ordinal).ToList();
        return new MyWorkCopy(meId, kept);
    }

    private static string Cut(string? notes)
    {
        var text = (notes ?? "").Trim();
        return text.Length <= NotesKept ? text : Writing.PlainText.Cut(text, NotesKept).TrimEnd() + "…";
    }

    /// <summary>
    /// Overdue, Today, This week, Later and No due date, as My tasks on the PC: soonest first, then high priority,
    /// then by name. The week starts on <paramref name="firstDay"/>; the phone passes its own.
    /// </summary>
    public static IReadOnlyList<(string Title, IReadOnlyList<MyWorkLine> Lines)> ByWhen(IEnumerable<MyWorkLine> lines, DateOnly today,
        DayOfWeek firstDay = DayOfWeek.Monday)
    {
        var weekEnd = Dates.WeekStart(today, firstDay).AddDays(6);
        static int Rank(TaskPriority p) => p switch { TaskPriority.High => 0, TaskPriority.Normal => 1, _ => 2 };
        var sorted = lines.OrderBy(l => l.Due ?? DateOnly.MaxValue).ThenBy(l => l.DueTime ?? TimeOnly.MaxValue).ThenBy(l => Rank(l.Priority))
            .ThenBy(l => l.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        (string, IReadOnlyList<MyWorkLine>)[] groups =
        [
            ("Overdue", sorted.Where(l => l.Due < today).ToList()),
            ("Today", sorted.Where(l => l.Due == today).ToList()),
            ("This week", sorted.Where(l => l.Due > today && l.Due <= weekEnd).ToList()),
            ("Later", sorted.Where(l => l.Due > weekEnd).ToList()),
            ("No due date", sorted.Where(l => l.Due is null).ToList()),
        ];
        return [.. groups.Where(g => g.Item2.Count > 0)];
    }

    /// <summary>The line under My day's heading on the phone: "2 overdue, 3 today" or "Nothing due today".</summary>
    public static string Headline(IEnumerable<MyWorkLine> lines, DateOnly today)
    {
        var all = lines.ToList();
        var overdue = all.Count(l => l.Due < today);
        var due = all.Count(l => l.Due == today);
        if (all.Count == 0)
            return "Nothing on your plate right now.";
        if (overdue == 0 && due == 0)
            return $"Nothing due today. {Count(all.Count)} still to do.";
        return overdue == 0 ? $"{due} due today." : due == 0 ? $"{overdue} overdue." : $"{overdue} overdue, {due} due today.";
    }

    private static string Count(int n) => n == 1 ? "1 task" : $"{n} tasks";

    /// <summary>"Waiting on Hannah for 4 days", as on the PC; null when it waits on no one.</summary>
    public static string? WaitingLine(MyWorkLine line, DateOnly today)
    {
        if (line.WaitingFor is not { } who)
            return null;
        var days = line.WaitingSince is { } since ? Math.Max(0, today.DayNumber - since.DayNumber) : 0;
        return days switch
        {
            0 => $"Waiting on {who} since today",
            1 => $"Waiting on {who} for 1 day",
            _ => $"Waiting on {who} for {days} days",
        };
    }
}

using System.Text.Json;
using Webignite.Core.Calendar;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Core.Phone;

/// <summary>What was done on the phone. Stored as numbers, so new ones only ever go at the end.</summary>
public enum PhoneChangeKind
{
    TaskDone,
    TaskAdd,
    TaskEdit,
    TaskDelete,
    EntryAdd,
    EntryEdit,
    EntryDelete,

    /// <summary>A draft quote or invoice, to be put in Xero as a draft.</summary>
    ToXero,

    /// <summary>A quote or invoice in Xero to be emailed, an invoice approved first, as asked for on the phone.</summary>
    EmailFromXero,
}

/// <summary>Which parts a change sets; the rest of the task or entry stays as the PC has it.</summary>
[Flags]
public enum PhoneFields
{
    None = 0,
    Title = 1,
    When = 2,
    High = 4,
    Note = 8,
    Place = 16,
}

/// <summary>
/// One thing done on the phone to my tasks or calendar, for my PC to do on the real ones. It says only what was changed,
/// so whatever changed on the PC meanwhile stays.
/// </summary>
public sealed record PhoneChange
{
    public required string Id { get; init; }
    public required DateTimeOffset At { get; init; }
    public required PhoneChangeKind Kind { get; init; }

    /// <summary>The task's or entry's id; for a new one, the id the phone gave it, which the PC keeps where it can.</summary>
    public required string Target { get; init; }

    /// <summary>What it was called, for telling the person about it.</summary>
    public required string Name { get; init; }

    public PhoneFields Sets { get; init; }
    public string? Title { get; init; }
    public DateOnly? Day { get; init; }

    /// <summary>The time a task is due by, or an entry's start; none for any time that day, or all day.</summary>
    public TimeOnly? Time { get; init; }

    public TimeOnly? End { get; init; }
    public bool High { get; init; }

    /// <summary>Words added under the notes: the phone only has the start of long ones, so it never replaces them.</summary>
    public string? Note { get; init; }

    public string? Place { get; init; }

    /// <summary>The client a new task is for.</summary>
    public string? Customer { get; init; }

    /// <summary>Who a quote or invoice goes to, as typed.</summary>
    public string? To { get; init; }

    public string? Cc { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>
/// What one phone has changed that its PC hasn't answered yet, as it travels: locked with the workspace key like every
/// record and inside that with the personal key (<see cref="PersonalLock"/>), so only the PC the phone was signed in
/// from can read it and do it.
/// </summary>
public sealed record PhoneChangesCopy(string Phone, string Locked);

/// <summary>The PC's answer to one change: done, or why not.</summary>
public sealed record PhoneAnswer
{
    public required string Id { get; init; }

    /// <summary>Why it couldn't be done; null when it was.</summary>
    public string? Problem { get; init; }

    /// <summary>What the change was called, with <see cref="Problem"/>.</summary>
    public string? Name { get; init; }

    /// <summary>For something added: the id the phone gave it, and the one it got instead (an entry Google keeps).</summary>
    public string? From { get; init; }

    public string? Became { get; init; }
}

/// <summary>The PC's answers for my phones, locked as the changes are. The phone stops showing a change as waiting once it's answered.</summary>
public sealed record PhoneAnswersCopy(string Of, string Locked);

public static class PhoneChanges
{
    /// <summary>How long a change stays on the phone before it goes, so Undo only has to forget it.</summary>
    public static readonly TimeSpan UndoFor = TimeSpan.FromSeconds(6);

    /// <summary>A change the PC hasn't answered goes to the server again this often, for a PC that skipped it (an Ignis from before phones sent anything).</summary>
    public static readonly TimeSpan SendsAgain = TimeSpan.FromHours(1);

    /// <summary>Answers a PC keeps at most: far more than a phone ever has waiting.</summary>
    public const int AnswersKept = 500;

    public static PhoneChangesCopy Lock(string phone, IReadOnlyList<PhoneChange> changes, byte[] personalKey) =>
        new(phone, PersonalLock.Seal(JsonSerializer.Serialize(changes, Sync.RecordLock.Json), personalKey));

    public static PhoneAnswersCopy Lock(string of, IReadOnlyList<PhoneAnswer> answers, byte[] personalKey) =>
        new(of, PersonalLock.Seal(JsonSerializer.Serialize(answers, Sync.RecordLock.Json), personalKey));

    /// <summary>The changes again; null when they were locked with another key, such as my partner's phone's.</summary>
    public static IReadOnlyList<PhoneChange>? Open(PhoneChangesCopy copy, byte[]? personalKey) => Open<PhoneChange>(copy?.Locked, personalKey);

    public static IReadOnlyList<PhoneAnswer>? Open(PhoneAnswersCopy copy, byte[]? personalKey) => Open<PhoneAnswer>(copy?.Locked, personalKey);

    private static List<T>? Open<T>(string? locked, byte[]? personalKey)
    {
        if (PersonalLock.Open(locked, personalKey) is not { } text)
            return null;
        try
        {
            return JsonSerializer.Deserialize<List<T>>(text, Sync.RecordLock.Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // On the PC: a change done to the real task or entry.

    public static TaskItem NewTodo(PhoneChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return new TaskItem
        {
            Id = change.Target, Title = Titled(change), Due = change.Day, DueTime = change.Day is null ? null : change.Time,
            Notes = Blank(change.Note), Customer = Blank(change.Customer), Created = change.At,
        };
    }

    public static TaskItem On(TaskItem todo, PhoneChange change)
    {
        ArgumentNullException.ThrowIfNull(todo);
        ArgumentNullException.ThrowIfNull(change);
        if (change.Kind == PhoneChangeKind.TaskDone)
            return todo with { Done = true, DoneAt = change.At };
        if (Sets(change, PhoneFields.Title))
            todo = todo with { Title = Titled(change) };
        if (Sets(change, PhoneFields.When))
            todo = todo with { Due = change.Day, DueTime = change.Day is null ? null : change.Time };
        return Sets(change, PhoneFields.Note) ? todo with { Notes = Under(todo.Notes, change.Note) } : todo;
    }

    public static ProjectTask On(ProjectTask task, PhoneChange change)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(change);
        if (change.Kind == PhoneChangeKind.TaskDone)
            return task with { Done = true };
        if (Sets(change, PhoneFields.Title))
            task = task with { Title = Titled(change) };
        if (Sets(change, PhoneFields.When))
            task = task with { Due = change.Day, DueTime = change.Day is null ? null : change.Time };
        if (Sets(change, PhoneFields.High))
            task = task with { Priority = Priority(task.Priority, change.High) };
        return Sets(change, PhoneFields.Note) ? task with { Notes = Under(task.Notes, change.Note) ?? "" } : task;
    }

    /// <param name="diary">The diary new entries go in; null when there's only the one on the PC.</param>
    public static CalendarEvent NewEntry(PhoneChange change, string? diary)
    {
        ArgumentNullException.ThrowIfNull(change);
        return new CalendarEvent
        {
            Id = change.Target, Title = Titled(change), Date = change.Day ?? DateOnly.FromDateTime(change.At.DateTime), Start = change.Time, End = Ends(change),
            Location = Blank(change.Place), JoinLink = Linked(change.Place), Notes = Blank(change.Note), Calendar = diary,
        };
    }

    public static CalendarEvent On(CalendarEvent entry, PhoneChange change)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(change);
        if (Sets(change, PhoneFields.Title))
            entry = entry with { Title = Titled(change) };
        if (Sets(change, PhoneFields.When) && change.Day is { } day)
            entry = entry with { Date = day, Start = change.Time, End = Ends(change) };
        if (Sets(change, PhoneFields.Place))
            entry = entry with { Location = Blank(change.Place) };
        return Sets(change, PhoneFields.Note) ? entry with { Notes = Under(entry.Notes, change.Note) } : entry;
    }

    // On the phone: what the PC last sent, with what's still waiting for it done to it already.

    /// <summary>My tasks as they'll be once the PC has done what's waiting, so the phone shows a change as soon as it's made.</summary>
    public static IReadOnlyList<MyWorkLine> Over(IReadOnlyList<MyWorkLine> lines, IReadOnlyList<PhoneChange> waiting)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        if (waiting.Count == 0)
            return lines;
        var all = lines.ToList();
        foreach (var change in waiting)
        {
            var at = all.FindIndex(l => l.Id == change.Target);
            switch (change.Kind)
            {
                case PhoneChangeKind.TaskAdd when at < 0:
                    all.Add(new MyWorkLine
                    {
                        Id = change.Target, Title = Titled(change), Due = change.Day, DueTime = change.Day is null ? null : change.Time,
                        Notes = Blank(change.Note) ?? "", Customer = Blank(change.Customer), Todo = true,
                    });
                    break;
                case PhoneChangeKind.TaskDone or PhoneChangeKind.TaskDelete when at >= 0:
                    all.RemoveAt(at);
                    break;
                case PhoneChangeKind.TaskEdit when at >= 0:
                    var line = all[at];
                    if (Sets(change, PhoneFields.Title))
                        line = line with { Title = Titled(change) };
                    if (Sets(change, PhoneFields.When))
                        line = line with { Due = change.Day, DueTime = change.Day is null ? null : change.Time };
                    if (Sets(change, PhoneFields.High))
                        line = line with { Priority = Priority(line.Priority, change.High) };
                    if (Sets(change, PhoneFields.Note))
                        line = line with { Notes = Under(line.Notes, change.Note) ?? "" };
                    all[at] = line;
                    break;
            }
        }
        return all;
    }

    /// <summary>My calendar as it'll be once the PC has done what's waiting.</summary>
    public static IReadOnlyList<MyCalendarEntry> Over(IReadOnlyList<MyCalendarEntry> entries, IReadOnlyList<PhoneChange> waiting)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        if (waiting.Count == 0)
            return entries;
        var all = entries.ToList();
        foreach (var change in waiting)
        {
            var at = all.FindIndex(e => e.Id == change.Target);
            switch (change.Kind)
            {
                case PhoneChangeKind.EntryAdd when at < 0 && change.Day is { } day:
                    all.Add(new MyCalendarEntry
                    {
                        Id = change.Target, Title = Titled(change), Date = day, Start = change.Time, End = Ends(change),
                        Location = Blank(change.Place), JoinLink = Linked(change.Place), Notes = Blank(change.Note) ?? "",
                    });
                    break;
                case PhoneChangeKind.EntryDelete when at >= 0:
                    all.RemoveAt(at);
                    break;
                case PhoneChangeKind.EntryEdit when at >= 0:
                    var entry = all[at];
                    if (Sets(change, PhoneFields.Title))
                        entry = entry with { Title = Titled(change) };
                    if (Sets(change, PhoneFields.When) && change.Day is { } to)
                        entry = entry with { Date = to, Start = change.Time, End = Ends(change) };
                    if (Sets(change, PhoneFields.Place))
                        entry = entry with { Location = Blank(change.Place) };
                    if (Sets(change, PhoneFields.Note))
                        entry = entry with { Notes = Under(entry.Notes, change.Note) ?? "" };
                    all[at] = entry;
                    break;
            }
        }
        return all;
    }

    private static bool Sets(PhoneChange change, PhoneFields field) => change.Sets.HasFlag(field);

    private static string Titled(PhoneChange change) => Blank(change.Title) ?? Blank(change.Name) ?? "Task";

    // Ticked is high; unticked puts a high one back to normal and leaves a low one low.
    private static TaskPriority Priority(TaskPriority was, bool high) => high ? TaskPriority.High : was == TaskPriority.High ? TaskPriority.Normal : was;

    private static TimeOnly? Ends(PhoneChange change) =>
        change.Time is not { } start ? null : change.End is { } end && end > start ? end : CalendarEvents.EndOf(start);

    // A link pasted as the place is what to join by.
    private static string? Linked(string? place) =>
        Blank(place) is { } text && Uri.TryCreate(text, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps ? text : null;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // Once only: the same change done again (sent twice, or over a copy that already has it) adds nothing.
    private static string? Under(string? notes, string? added) =>
        Blank(added) is not { } words ? notes
        : Blank(notes) is not { } there ? words
        : there == words || there.EndsWith("\n" + words, StringComparison.Ordinal) ? there
        : there + "\n" + words;
}

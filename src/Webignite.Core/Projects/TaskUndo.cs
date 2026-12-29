using System.Globalization;

namespace Webignite.Core.Projects;

/// <summary>
/// Undo for a change to a task: which changes are worth offering it for, what the offer says, and putting back only
/// what that change did. Words typed in a box are left out, as the box has its own Ctrl+Z, and a field changed
/// again since is left as it is now, so undoing never throws away something done after.
/// </summary>
public static class TaskUndo
{
    /// <summary>Whether a change is one to offer Undo for: ticked, dated, given, moved, prioritised, tagged, repeated.</summary>
    public static bool Worth(ProjectTask before, ProjectTask after) => Fields.Any(f => !f.Same(before, after));

    /// <summary>What the offer says: "Ticked off Book the train", "Book the train is due Friday", "Changed Book the train".</summary>
    public static string Describe(ProjectTask before, ProjectTask after, DateOnly today, Func<string?, string?>? personName = null)
    {
        var title = after.Title.Length > 0 ? after.Title : "the task";
        var changed = Fields.Where(f => !f.Same(before, after)).Select(f => f.Name).ToList();
        if (changed.Contains("Done") && after is { Done: false, SentBack: not null } && before.SentBack != after.SentBack)
            return $"Sent back {title}";
        if (changed.Contains("Done") && after.Done)
            return $"Ticked off {title}";
        if (changed.Contains("Done"))
            return $"{title} is back on the list";
        if (changed is ["Due"] or ["Due", "DueTime"] or ["DueTime"])
            return after.Due is { } due
                ? $"{title} is due {Wording.DayPut(due, today)}" + (after.DueTime is { } time ? " at " + time.ToString("HH:mm", CultureInfo.InvariantCulture) : "")
                : $"{title} has no due date";
        if (changed is ["RemindBefore"])
            return after.RemindBefore == Calendar.Reminders.None ? $"No reminder for {title}" : $"Changed the reminder for {title}";
        if (changed is ["AssignedTo"])
            return after.AssignedTo is null ? $"{title} is given to nobody" : $"{title} is given to {personName?.Invoke(after.AssignedTo) ?? "someone"}";
        if (changed is ["For"])
            return after.For is null ? $"{title} is for nobody in particular" : $"{title} is for {personName?.Invoke(after.For) ?? "someone"}";
        if (changed is ["CompanyId"])
            return $"Changed {title}'s company";
        if (changed is ["Priority"])
            return $"{title} is {after.Priority.ToString().ToLowerInvariant()} priority";
        if (changed is ["Waiting"])
            return string.IsNullOrWhiteSpace(after.WaitingFor) ? $"Got it: {title} isn't waiting any more" : $"{title} is waiting on {after.WaitingFor.Trim()}";
        if (changed is ["HeadingId"])
            return $"Moved {title}";
        return $"Changed {title}";
    }

    /// <summary>
    /// The task as it is now with what the change did put back: each field the change altered goes back to how it
    /// was, unless it has been changed again since.
    /// </summary>
    public static ProjectTask PutBack(ProjectTask now, ProjectTask before, ProjectTask after)
    {
        var task = now;
        foreach (var field in Fields.Where(f => !f.Same(before, after) && f.Same(now, after)))
            task = field.Copy(task, before);
        return task;
    }

    private sealed record Field(string Name, Func<ProjectTask, ProjectTask, bool> Same, Func<ProjectTask, ProjectTask, ProjectTask> Copy);

    private static readonly Field[] Fields =
    [
        // With whether it was checked, and why it was sent back: both go with the tick.
        new("Done", (a, b) => a.Done == b.Done, (t, from) => t with { Done = from.Done, Checked = from.Checked, SentBack = from.SentBack }),
        new("BackOn", (a, b) => a.BackOn == b.BackOn, (t, from) => t with { BackOn = from.BackOn }),
        new("Due", (a, b) => a.Due == b.Due, (t, from) => t with { Due = from.Due }),
        new("DueTime", (a, b) => a.DueTime == b.DueTime, (t, from) => t with { DueTime = from.DueTime }),
        new("RemindBefore", (a, b) => a.RemindBefore == b.RemindBefore, (t, from) => t with { RemindBefore = from.RemindBefore }),
        new("Start", (a, b) => a.Start == b.Start, (t, from) => t with { Start = from.Start }),
        new("AssignedTo", (a, b) => a.AssignedTo == b.AssignedTo, (t, from) => t with { AssignedTo = from.AssignedTo }),
        new("For", (a, b) => a.For == b.For, (t, from) => t with { For = from.For }),
        new("CompanyId", (a, b) => a.CompanyId == b.CompanyId, (t, from) => t with { CompanyId = from.CompanyId }),
        new("Urgent", (a, b) => a.Urgent == b.Urgent, (t, from) => t with { Urgent = from.Urgent }),
        new("Waiting", (a, b) => a.WaitingFor == b.WaitingFor && a.WaitingSince == b.WaitingSince,
            (t, from) => t with { WaitingFor = from.WaitingFor, WaitingSince = from.WaitingSince }),
        new("HeadingId", (a, b) => a.HeadingId == b.HeadingId, (t, from) => t with { HeadingId = from.HeadingId, Order = from.Order }),
        new("Priority", (a, b) => a.Priority == b.Priority, (t, from) => t with { Priority = from.Priority }),
        new("Tags", (a, b) => a.Tags.SequenceEqual(b.Tags), (t, from) => t with { Tags = from.Tags }),
        new("Repeat", (a, b) => a.Repeat == b.Repeat && a.RepeatEvery == b.RepeatEvery && a.RepeatOn == b.RepeatOn,
            (t, from) => t with { Repeat = from.Repeat, RepeatEvery = from.RepeatEvery, RepeatOn = from.RepeatOn }),
        new("Milestone", (a, b) => a.Milestone == b.Milestone, (t, from) => t with { Milestone = from.Milestone }),
    ];
}

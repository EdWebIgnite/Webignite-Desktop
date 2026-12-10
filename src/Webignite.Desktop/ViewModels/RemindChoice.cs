using Webignite.Core.Calendar;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// A task's reminder as offered beside its time: the usual from Settings (null), none, or how long before. The same
/// choices in the Planner task, the tasks drawer and the New task panel.
/// </summary>
public sealed record RemindChoice(int? Minutes, string Label)
{
    public override string ToString() => Label;

    /// <summary>The choices, the usual one named with what Settings says now.</summary>
    public static IReadOnlyList<RemindChoice> All(AppServices services) =>
        [.. Reminders.TaskLeads.Select(m => new RemindChoice(m, Reminders.TaskLeadLabel(m, services.Settings.Reminders.MinutesBefore)))];

    /// <summary>The choice for a task's saved reminder; one not in the list (set elsewhere) is added as it is.</summary>
    public static RemindChoice For(IReadOnlyList<RemindChoice> choices, int? minutes) =>
        choices.FirstOrDefault(c => c.Minutes == minutes) ?? new RemindChoice(minutes, Reminders.TaskLeadLabel(minutes, 10));
}

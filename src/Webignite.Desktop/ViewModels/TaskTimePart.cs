using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// A task's time and reminder as typed in the tasks drawer's details and the New task panel: "14:00", or nothing for
/// any time that day, and when to be reminded before it (<see cref="RemindChoice"/>). Nothing is saved here; the panel
/// holding it reads <see cref="Time"/> and <see cref="RemindBefore"/> when it saves.
/// </summary>
public sealed partial class TaskTimePart : ObservableObject
{
    public TaskTimePart(AppServices services, TimeOnly? time, int? remindBefore)
    {
        RemindChoices = RemindChoice.All(services);
        Time = time;
        Text = time is { } t ? t.ToString("t", CultureInfo.CurrentCulture) : "";
        Remind = RemindChoice.For(RemindChoices, remindBefore);
    }

    /// <summary>The time as typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem), nameof(HasTime))]
    public partial string Text { get; set; } = "";

    /// <summary>The time read from <see cref="Text"/>; null for any time that day. Kept as it was while what's typed isn't a time yet.</summary>
    public TimeOnly? Time { get; private set; }

    public bool HasTime => Time is not null && !HasProblem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = "";

    public bool HasProblem => Problem.Length > 0;

    public IReadOnlyList<RemindChoice> RemindChoices { get; }

    [ObservableProperty] public partial RemindChoice? Remind { get; set; }

    /// <summary>The reminder picked: null for the usual.</summary>
    public int? RemindBefore => Remind?.Minutes;

    partial void OnTextChanged(string value)
    {
        var time = ProjectRules.DueTimeTyped(value, CultureInfo.CurrentCulture, out var ok);
        Problem = ok ? "" : "A time like 14:00.";
        if (ok)
            Time = time;
        OnPropertyChanged(nameof(HasTime));
    }
}

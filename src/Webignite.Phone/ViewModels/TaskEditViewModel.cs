using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Phone;
using Webignite.Core.Projects;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// A new to-do, or one of my tasks changed: its name, when it's due, whether it's high, and words to add to its notes.
/// A new one can say when in its name ("Phone the bank Friday 10:00"), as on the PC. My PC then does it.
/// </summary>
public sealed partial class TaskEditViewModel : TypedPage
{
    private readonly MyWorkLine? line;
    private readonly string? customer;
    private readonly bool readsName;

    /// <param name="line">The task to change; null for a new to-do.</param>
    /// <param name="customer">The client a new one is for.</param>
    /// <param name="readsName">
    /// Whether a new one's name says when ("Phone the bank Friday 10:00"). Not for a name that wasn't typed here, such
    /// as a page shared from another app: "Top things to do today" is its title, not when it's due.
    /// </param>
    public TaskEditViewModel(PhoneShell shell, MyWorkLine? line = null, string? customer = null, DateOnly? day = null, bool readsName = true) : base(shell)
    {
        this.line = line;
        this.customer = customer;
        this.readsName = readsName && line is null;
        Name = line?.Title ?? "";
        Day = AsPicked(line is null ? day : line.Due);
        HasTime = line?.DueTime is not null;
        Time = line?.DueTime?.ToTimeSpan() ?? TimeSpan.FromHours(9);
        High = line?.Priority == TaskPriority.High;
        Opened();
    }

    protected override object Typed => (Name.Trim(), Day, HasDay && HasTime ? Time : null, High, Note.Trim());

    protected override string Called => line is null ? "Your new task" : "Your change to the task";

    public override string Title => line is null ? "New task" : "Change the task";

    // An empty new one twice over is a double tap; one with words in it (typed, or shared from another app) is its own.
    public override object? Shows => line?.Id ?? (Name.Length == 0 && Note.Length == 0 ? "new" : null);

    public override string? Subtitle => customer is null ? null : "For " + customer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Understood), nameof(HasUnderstood))]
    public partial string Name { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDay), nameof(Understood), nameof(HasUnderstood))]
    public partial DateTimeOffset? Day { get; set; }

    [ObservableProperty] public partial bool HasTime { get; set; }
    [ObservableProperty] public partial TimeSpan? Time { get; set; }
    [ObservableProperty] public partial bool High { get; set; }
    [ObservableProperty] public partial string Note { get; set; } = "";

    public bool HasDay => Day is not null;

    /// <summary>To-dos have no priority; tasks in a project do.</summary>
    public bool CanBeHigh => line is { Todo: false };

    /// <summary>"Due Friday at 10:00", read from a new task's name while no day is picked.</summary>
    public string Understood => readsName && Day is null && Read() is { Due: { } due } typed
        ? "Due " + Lower(ProjectRules.DueLabel(due, Today)) + (typed.DueTime is { } at ? " at " + at.ToString("t", CultureInfo.CurrentCulture) : "")
        : "";

    public bool HasUnderstood => Understood.Length > 0;

    private DateOnly Today => DateOnly.FromDateTime(Services.Now.DateTime);

    // Only the day and the time: the phone knows no projects or people, so an @name or a #word stays in the name.
    private TypedTask Read() => TaskTyping.ReadWhen(Name, Today, TimeOnly.FromDateTime(Services.Now.DateTime));

    private static DateTimeOffset? AsPicked(DateOnly? day) => day is { } d ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue)) : null;

    [RelayCommand]
    private void PickDay(string which) => Day = which switch
    {
        "today" => AsPicked(Today),
        "tomorrow" => AsPicked(Today.AddDays(1)),
        // The coming Monday, as "next week" typed in the name and on the PC, wherever the phone's week starts.
        "week" => AsPicked(TaskTyping.NextWeekday(Today, DayOfWeek.Monday)),
        _ => null,
    };

    [RelayCommand]
    private void Save()
    {
        var title = Name.Trim();
        var day = Day is { } picked ? DateOnly.FromDateTime(picked.Date) : (DateOnly?)null;
        var time = day is not null && HasTime && Time is { } at ? TimeOnly.FromTimeSpan(at) : (TimeOnly?)null;
        if (readsName && day is null && Read() is { Due: not null } typed)
            (title, day, time) = (typed.Title.Trim(), typed.Due, typed.DueTime);
        if (title.Length == 0)
        {
            Say("Say what the task is first.", problem: true);
            return;
        }
        var note = Note.Trim().Length > 0 ? Note.Trim() : null;
        PhoneChange change;
        if (line is null)
            change = new PhoneChange
            {
                Id = PhoneChange.NewId(), At = Services.Clock.GetUtcNow(), Kind = PhoneChangeKind.TaskAdd, Target = PhoneChange.NewId(), Name = title,
                Title = title, Day = day, Time = time, Note = note, Customer = customer,
            };
        else
        {
            var sets = (title != line.Title ? PhoneFields.Title : 0) | (day != line.Due || time != line.DueTime ? PhoneFields.When : 0)
                | (CanBeHigh && High != (line.Priority == TaskPriority.High) ? PhoneFields.High : 0) | (note is not null ? PhoneFields.Note : 0);
            if (sets == PhoneFields.None)
            {
                Finish();
                return;
            }
            change = new PhoneChange
            {
                Id = PhoneChange.NewId(), At = Services.Clock.GetUtcNow(), Kind = PhoneChangeKind.TaskEdit, Target = line.Id, Name = line.Title,
                Sets = sets, Title = title, Day = day, Time = time, High = High, Note = note,
            };
        }
        Finish();
        Shell.Change(change, line is null ? day is { } due ? $"Added, due {Lower(ProjectRules.DueLabel(due, Today))}." : "Added." : "Changed.");
    }

    // "Today" reads "due today"; a day's name or a date stays as it is.
    internal static string Lower(string label) => label is "Today" or "Tomorrow" or "Yesterday" ? label.ToLowerInvariant() : label;
}

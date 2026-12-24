using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Projects;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// My day as my PC has it: what's in my calendar today, then my tasks, overdue, due today, this week, later and with
/// no date, the tasks given to me in projects (mine and shared ones) and my to-dos together. Tap one to read it.
/// Ticking off stays on the PC.
/// </summary>
public sealed partial class MyDayViewModel(PhoneShell shell) : BusinessPage(shell)
{
    /// <summary>Rows a group shows before Show all, so a long list stays quick on the phone.</summary>
    public const int GroupFirst = 25;

    public override string Title => "My day";

    public ObservableCollection<MyWorkGroup> Groups { get; } = [];

    public string Headline { get; private set; } = "";

    /// <summary>Whether a PC has sent this person's tasks yet; the first time, a PC has to show the phone code once.</summary>
    public bool HasCopy { get; private set; }

    public bool IsEmpty => Groups.Count == 0;

    /// <summary>Today's calendar, all day first and then by time, above the tasks.</summary>
    public IReadOnlyList<CalendarRow> Today { get; private set; } = [];

    public bool HasToday => Today.Count > 0;

    /// <summary>"3 things in your calendar today, the next at 14:00."</summary>
    public string TodayLine { get; private set; } = "";

    /// <summary>Nothing at all: the empty screen. With only meetings, they show and the tasks part says it's clear.</summary>
    public bool ShowsEmpty => IsEmpty && !HasToday;

    public bool ShowsClear => IsEmpty && HasToday && HasCopy;

    public string EmptyText => HasCopy
        ? "Nothing on your plate right now."
        : Services.WorkLocked
        ? "Your tasks came over, but this phone can't open them. In Settings, sign out on this phone, then sign in from the PC again."
        : "Your tasks haven't come over yet. On your PC, open Settings, Account and sync, and choose Put Ignis on a phone once; "
          + "your tasks then come with each sync. You don't need to scan the code again.";

    protected override void Reload()
    {
        var copy = Services.MyWork();
        HasCopy = copy is not null;
        var lines = copy?.Lines ?? [];
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        var shown = Groups.Where(g => g.ShowsAll).Select(g => g.Title).ToHashSet(StringComparer.Ordinal);
        Groups.Clear();
        foreach (var (title, items) in MyWorkCopies.ByWhen(lines, today, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek))
            Groups.Add(new MyWorkGroup(title, [.. items.Select(l => new MyWorkRow(l, today))], shown.Contains(title)));
        Headline = HasCopy ? MyWorkCopies.Headline(lines, today) : "";
        var calendar = Services.MyCalendar() ?? [];
        Today = [.. calendar.Where(e => e.Date == today).OrderBy(e => e.Start ?? TimeOnly.MinValue).Select(e => new CalendarRow(e))];
        TodayLine = MyCalendarCopies.TodayLine(calendar, today, TimeOnly.FromDateTime(Services.Now.DateTime), CultureInfo.CurrentCulture) ?? "";
        OnPropertyChanged(nameof(Today));
        OnPropertyChanged(nameof(HasToday));
        OnPropertyChanged(nameof(TodayLine));
        OnPropertyChanged(nameof(ShowsEmpty));
        OnPropertyChanged(nameof(ShowsClear));
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(HasCopy));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }

    [RelayCommand]
    private void Open(MyWorkRow row) => Shell.Go(new TaskViewModel(Shell, row.Line.Id));

    [RelayCommand]
    private void OpenEntry(CalendarRow row) => Shell.Go(new EventViewModel(Shell, row.Entry.Id));
}

/// <summary>Overdue, Today and so on: its first rows, and Show all for the rest.</summary>
public sealed partial class MyWorkGroup(string title, IReadOnlyList<MyWorkRow> all, bool showsAll) : ObservableObject
{
    public string Title { get; } = title;

    public string Count { get; } = all.Count.ToString(CultureInfo.CurrentCulture);

    public bool IsOverdue => Title == "Overdue";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Rows), nameof(HasMore), nameof(MoreText))]
    public partial bool ShowsAll { get; set; } = showsAll;

    public IReadOnlyList<MyWorkRow> Rows => ShowsAll ? all : [.. all.Take(MyDayViewModel.GroupFirst)];

    public bool HasMore => !ShowsAll && all.Count > MyDayViewModel.GroupFirst;

    public string MoreText => $"Show all {all.Count}";

    [RelayCommand]
    private void ShowAll() => ShowsAll = true;
}

/// <summary>One task in the list: its name, where it's from and when it's due (red once overdue).</summary>
public sealed record MyWorkRow(MyWorkLine Line, DateOnly Today)
{
    public string Title => Line.Title;

    /// <summary>The project, "From Hannah", or "To-do"; then who it waits on, if anyone.</summary>
    public string Detail => string.Join(" · ", new[] { Line.Todo ? "To-do" : Line.Where, MyWorkCopies.WaitingLine(Line, Today) }
        .Where(s => !string.IsNullOrWhiteSpace(s)));

    public bool HasDetail => Detail.Length > 0;

    /// <summary>"Today 14:00", "Friday", "12 Nov".</summary>
    public string When => Line.Due is { } due
        ? ProjectRules.DueLabel(due, Today) + (Line.DueTime is { } time ? " " + time.ToString("t", CultureInfo.CurrentCulture) : "")
        : "";

    public bool IsOverdue => Line.Due < Today;

    public bool IsHigh => Line.Priority == TaskPriority.High;
}

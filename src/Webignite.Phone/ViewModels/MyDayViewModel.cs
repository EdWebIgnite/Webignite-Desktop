using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Projects;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// My day as my PC has it: what's in my calendar today, then my tasks, overdue, due today, this week, later and with
/// no date, the tasks given to me in projects (mine and shared ones) and my to-dos together. Tap one to read or change
/// it, or its circle to tick it off; my PC does it too.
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
    public bool ShowsEmpty => read && IsEmpty && !HasToday;

    public bool ShowsClear => IsEmpty && HasToday && HasCopy;

    public string EmptyText => HasCopy
        ? "Nothing on your plate right now."
        : isLocked
        ? "Your tasks came over, but this phone can't open them. In Settings, sign out on this phone, then sign in from the PC again."
        : "Your tasks haven't come over yet. On your PC, open Settings, Account and sync, and choose Put Ignis on a phone once; "
          + "your tasks then come with each sync. You don't need to scan the code again.";

    /// <summary>
    /// Everything on the screen as one list, so only the rows in view are drawn: today's calendar, the headings, the
    /// tasks and the Show all lines.
    /// </summary>
    public Rows<object> Lines { get; } = new(Looks, (_, _) => { });

    /// <summary>Whether a tick or a new task here can reach my PC.</summary>
    public bool CanChange { get; private set; }

    public bool CanAdd => CanChange && HasCopy;

    private bool read;

    protected override Action Read()
    {
        var copy = Services.MyWork();
        var locked = copy is null && Services.WorkLocked;
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        var can = Services.CanChange;
        var waiting = Services.Queue.Waiting().Count;
        var lines = copy?.Lines ?? [];
        List<(string Title, IReadOnlyList<MyWorkRow> Rows)> groups =
            [.. MyWorkCopies.ByWhen(lines, today, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek)
                .Select(g => (g.Title, (IReadOnlyList<MyWorkRow>)[.. g.Lines.Select(l => new MyWorkRow(l, today, can))]))];
        var headline = copy is null ? "" : MyWorkCopies.Headline(lines, today);
        var calendar = Services.MyCalendar() ?? [];
        IReadOnlyList<CalendarRow> on = [.. calendar.Where(e => e.Date == today).OrderBy(e => e.Start ?? TimeOnly.MinValue).Select(e => new CalendarRow(e))];
        var todayLine = MyCalendarCopies.TodayLine(calendar, today, TimeOnly.FromDateTime(Services.Now.DateTime), CultureInfo.CurrentCulture) ?? "";
        return () =>
        {
            read = true;
            HasCopy = copy is not null;
            isLocked = locked;
            CanChange = can;
            waits = waiting;
            var open = Groups.Where(g => g.ShowsAll).Select(g => g.Title).ToHashSet(StringComparer.Ordinal);
            Groups.Clear();
            foreach (var (title, rows) in groups)
                Groups.Add(new MyWorkGroup(title, rows, open.Contains(title), ShowLines));
            Headline = headline;
            Today = on;
            TodayLine = todayLine;
            ShowLines();
            foreach (var name in (string[])[nameof(Today), nameof(HasToday), nameof(TodayLine), nameof(ShowsEmpty), nameof(ShowsClear),
                         nameof(Headline), nameof(HasCopy), nameof(IsEmpty), nameof(EmptyText), nameof(CanChange), nameof(CanAdd)])
                OnPropertyChanged(name);
        };
    }

    private bool isLocked;
    private int waits;

    private void ShowLines()
    {
        var lines = new List<object>();
        if (HasToday)
        {
            lines.Add(new MyDayHeading("In your calendar today", Detail: TodayLine));
            lines.AddRange(Today);
            lines.Add(new MyDayHeading("Tasks", Detail: ShowsClear ? "Nothing on your plate right now." : Headline));
        }
        else if (Headline.Length > 0 && !IsEmpty)
            lines.Add(new MyDayNote(Headline));
        foreach (var group in Groups)
        {
            lines.Add(new MyDayHeading(group.Title, group.Count, group.IsOverdue));
            lines.AddRange(group.Rows);
            if (group.HasMore)
                lines.Add(group);
        }
        if (waits > 0)
            lines.Add(new MyDayNote(waits == 1 ? "1 change goes to your PC once Ignis is open there." : $"{waits} changes go to your PC once Ignis is open there."));
        else if (!IsEmpty && !CanChange)
            lines.Add(new MyDayNote("To tick tasks off here, sign out in Settings, then sign in from the PC again."));
        Lines.Show(lines);
    }

    // What a line shows. A group's Show all line does its own work, so a new one always counts as different.
    private static object Looks(object line) => line switch
    {
        MyWorkRow row => (row.Line.Id, row.Title, row.Detail, row.When, row.IsOverdue, row.IsHigh, row.CanTick),
        CalendarRow row => (row.Entry.Id, row.Title, row.Times, row.Where),
        _ => line,
    };

    [RelayCommand]
    private void Open(MyWorkRow row) => Shell.Go(new TaskViewModel(Shell, row.Line.Id));

    [RelayCommand]
    private void Tick(MyWorkRow row) => Shell.Change(TaskViewModel.Done(row.Line, Services.Clock.GetUtcNow()), $"Ticked off {row.Title}");

    [RelayCommand]
    private void Add() => Shell.Go(new TaskEditViewModel(Shell));

    [RelayCommand]
    private void OpenEntry(CalendarRow row) => Shell.Go(new EventViewModel(Shell, row.Entry.Id));
}

/// <summary>A heading in My day: the group, how many are in it, and a quiet line under it.</summary>
public sealed record MyDayHeading(string Title, string Count = "", bool IsOverdue = false, string Detail = "")
{
    public bool HasDetail => Detail.Length > 0;
}

/// <summary>A quiet line of words in My day.</summary>
public sealed record MyDayNote(string Text);

/// <summary>Overdue, Today and so on: its first rows, and Show all for the rest.</summary>
public sealed partial class MyWorkGroup(string title, IReadOnlyList<MyWorkRow> all, bool showsAll, Action? changed = null) : ObservableObject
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
    private void ShowAll()
    {
        ShowsAll = true;
        changed?.Invoke();
    }
}

/// <summary>One task in the list: its name, where it's from and when it's due (red once overdue).</summary>
public sealed record MyWorkRow(MyWorkLine Line, DateOnly Today, bool CanTick = false)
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

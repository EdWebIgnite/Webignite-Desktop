using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Tasks;
using Webignite.Core;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// A week at a glance, from today: each day's hours with its meetings placed by time, so two at once sit side by
/// side and are marked, what has no time above them, a line to add a task on that day, and the undated tasks
/// waiting for a slot.
/// </summary>
public partial class PlannerViewModel : ViewModelBase, IRefreshable, IHoldsWork
{
    private readonly AppServices services;
    private DateOnly weekStart;

    // What is typed on a day's add line and not added yet, by day, so reading the week again or turning to another doesn't lose it.
    private readonly Dictionary<DateOnly, string> halfTyped = [];

    public PlannerViewModel(AppServices services)
    {
        this.services = services;
        weekStart = Today;
        Refresh();
    }

    /// <summary>How tall an hour is in the week's hours.</summary>
    public const double HourHeight = 44;

    [ObservableProperty] public partial int FirstHour { get; private set; } = 8;
    [ObservableProperty] public partial int LastHour { get; private set; } = 18;

    /// <summary>The hours down the left, "08:00" and so on.</summary>
    public ObservableCollection<string> HourLabels { get; } = [];

    /// <summary>
    /// Something dragged to another day, or to a time in a day's hours: a meeting moves there keeping its length, a
    /// task gets that day and that time. Quote and invoice dates aren't moved from here.
    /// Each move can be undone.
    /// </summary>
    public void Move(AgendaItem item, DateOnly day, TimeOnly? at)
    {
        Message = AgendaMoves.Move(services, item, day, at, Refresh) ?? "";
        Refresh();
    }

    /// <summary>A double-click on an item: opens what it is about, or the diary at its day (<see cref="AgendaLinks"/>).</summary>
    public void Open(AgendaItem item) => AgendaLinks.Open(services, item);

    /// <summary>Adds what was typed on a day as a task due that day, unless the line names another.</summary>
    internal void AddOn(PlannerDayViewModel day)
    {
        var (added, problem) = TypedTasks.Add(services, day.NewTask, day.Date, Refresh);
        Message = problem ?? "";
        if (!added)
            return;
        day.NewTask = "";
        day.IsAdding = false;
        Refresh();
    }

    /// <summary>A task is half typed on a day, on the week shown or another.</summary>
    public bool HoldsWork => Days.Any(d => d.NewTask.Trim().Length > 0) || halfTyped.Any(t => t.Value.Trim().Length > 0 && Days.All(d => d.Date != t.Key));

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public ObservableCollection<PlannerDayViewModel> Days { get; } = [];
    public ObservableCollection<UnplannedTaskViewModel> Unplanned { get; } = [];

    [ObservableProperty]
    public partial string WeekTitle { get; set; } = "";

    /// <summary>Why the last day picked for a task didn't take; empty when it did.</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = "";

    public bool HasUnplanned => Unplanned.Count > 0;

    [RelayCommand]
    private void PreviousWeek()
    {
        weekStart = weekStart.AddDays(-7);
        Refresh();
    }

    [RelayCommand]
    private void NextWeek()
    {
        weekStart = weekStart.AddDays(7);
        Refresh();
    }

    [RelayCommand]
    private void ThisWeek()
    {
        weekStart = Today;
        Refresh();
    }



    public void Plan(TaskItem task, DateOnly day)
    {
        void Put(DateOnly? due)
        {
            services.Store.ChangeTask(task.Id, t => t with { Due = due });
            Refresh();
            TaskMoving.TodosChanged(services);
        }
        Put(day);
        services.OfferUndo($"{task.Title} is due {Wording.DayPut(day, Today)}", () => Put(task.Due));
    }

    /// <summary>The chips' colours for this showing of the week.</summary>
    internal ChipPainter? Painter { get; private set; }

    public void Refresh()
    {
        var end = weekStart.AddDays(6);
        services.GoogleDiaries.LookAt(weekStart, end);
        var tasks = services.Store.ListTasks();
        var items = Agenda.Build(weekStart, end, services.Store.ListEvents(weekStart, end), tasks, services.Documents.List(),
            services.Projects.Agenda(weekStart, end, services.Me().Id)).ToLookup(i => i.Date);

        WeekTitle = weekStart == Today
            ? $"Today to {end:ddd d MMM}"
            : weekStart.Month == end.Month
                ? $"{weekStart.Day} to {end:d MMMM yyyy}"
                : $"{weekStart:d MMM} to {end:d MMM yyyy}";
        var timed = items.SelectMany(g => g).Where(i => i.Time is not null).ToList();
        (FirstHour, LastHour) = DayHours.Shown(timed.Select(i => (i.Time!.Value, DayHours.EndOf(i.Time.Value, i.End))));
        HourLabels.Clear();
        for (var hour = FirstHour; hour < LastHour; hour++)
            HourLabels.Add($"{hour:00}:00");
        foreach (var day in Days)
        {
            if (day.IsAdding)
                halfTyped[day.Date] = day.NewTask;
            else
                halfTyped.Remove(day.Date);
        }
        Days.Clear();
        Painter = new ChipPainter(services);
        for (var day = weekStart; day <= end; day = day.AddDays(1))
        {
            var shown = new PlannerDayViewModel(day, day == Today, [.. items[day]], this);
            if (halfTyped.TryGetValue(day, out var typed))
                (shown.NewTask, shown.IsAdding) = (typed, true);
            Days.Add(shown);
        }

        var dayChoices = Days.Where(d => d.Date >= Today).Select(d => new DueChoice(d.Name, _ => d.Date)).ToList();
        Unplanned.Clear();
        foreach (var task in TaskGroups.Sort(tasks.Where(t => !t.Done && t.Due is null)))
            Unplanned.Add(new UnplannedTaskViewModel(task.Title, "No project", dayChoices, day => Plan(task, day)));
        // Tasks given to me in projects with no due date, as My tasks has them.
        var names = services.Projects.Projects().ToDictionary(p => p.Id, p => p.Name);
        foreach (var task in services.Projects.Mine(services.Me().Id).Where(t => t.Due is null).OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase))
            Unplanned.Add(new UnplannedTaskViewModel(task.Title, names.GetValueOrDefault(task.ProjectId) ?? "", dayChoices, day =>
            {
                var (saved, problems) = services.Projects.ChangeTask(task.Id, t => t with { Due = day });
                Refresh();
                // Such as a day before the task's start: say so, rather than the pick quietly not taking.
                Message = saved is null ? $"{task.Title}: {string.Join(" ", problems)}" : "";
            }));
        OnPropertyChanged(nameof(HasUnplanned));
    }
}

/// <summary>One day in the week: what has no time, what does (placed in its hours), and a line to add a task on it.</summary>
public sealed partial class PlannerDayViewModel : ObservableObject
{
    private readonly PlannerViewModel week;

    public PlannerDayViewModel(DateOnly date, bool isToday, IReadOnlyList<AgendaItem> items, PlannerViewModel week)
    {
        this.week = week;
        Date = date;
        IsToday = isToday;
        Items = [.. items.Select(i => new AgendaItemViewModel(i) { Look = week.Painter?.Look(i) })];
        var allDay = Items.Where(i => !i.HasTime).ToList();
        // A long list costs a row each, so a day shows its first few with how many more; the month and the day have them all.
        AllDay = [.. allDay.Take(AllDayShown)];
        AllDayMore = allDay.Count > AllDayShown ? $"+{allDay.Count - AllDayShown} more" : "";
        var timed = items.Where(i => i.Time is not null).ToList();
        var places = DayHours.Place([.. timed.Select(i => (i.Time!.Value, i.End))]);
        Timed = [.. timed.Select((item, n) => new TimedItem(new AgendaItemViewModel(item) { Look = week.Painter?.Look(item) }, places[n]))];
    }

    public DateOnly Date { get; }
    public string Name => Date.ToString("ddd d");
    /// <summary>The weekday over the day's column, in capitals, whole and short.</summary>
    public string WeekdayFull => CalendarLabels.Weekday(Date, System.Globalization.CultureInfo.CurrentCulture, full: true);
    public string WeekdayShort => CalendarLabels.Weekday(Date, System.Globalization.CultureInfo.CurrentCulture, full: false);
    /// <summary>The number at the top right of the day; the 1st names its month too.</summary>
    public string DayLabel => CalendarLabels.Day(Date, System.Globalization.CultureInfo.CurrentCulture);
    public bool IsToday { get; }
    public IReadOnlyList<AgendaItemViewModel> Items { get; }
    public IReadOnlyList<AgendaItemViewModel> AllDay { get; }

    /// <summary>How many things without a time a day shows before "+3 more".</summary>
    public const int AllDayShown = 6;

    public string AllDayMore { get; }
    public bool HasAllDayMore => AllDayMore.Length > 0;
    public IReadOnlyList<TimedItem> Timed { get; }
    public bool IsFree => Items.Count == 0;
    public int FirstHour => week.FirstHour;
    public int LastHour => week.LastHour;
    public double HourHeight => PlannerViewModel.HourHeight;

    /// <summary>The add line on the day, open once its + is clicked.</summary>
    [ObservableProperty] public partial bool IsAdding { get; set; }
    [ObservableProperty] public partial string NewTask { get; set; } = "";

    public string AddHint => $"Add on {Date:ddd d}, e.g. Call Sam at 3pm";

    [RelayCommand]
    private void StartAdding() => IsAdding = true;

    [RelayCommand]
    private void Add() => week.AddOn(this);
}

/// <summary>A timed item in a day's hours, with where it goes and whether it clashes.</summary>
public sealed class TimedItem(AgendaItemViewModel item, HourPlace place)
{
    public AgendaItemViewModel Item { get; } = item;
    public double StartMinutes => place.Start.ToTimeSpan().TotalMinutes;
    public double EndMinutes => place.End.ToTimeSpan().TotalMinutes;
    public int Lane => place.Lane;
    public int Lanes => place.Lanes;
    public bool Overlaps => place.Overlaps;
    public string Tip => Overlaps ? $"{Item.Time} {Item.Title}. Overlaps something else." : $"{Item.Time} {Item.Title}";
}

/// <summary>A to-do, or a task given to me in a project, with no day yet: pick one to plan it.</summary>
public sealed class UnplannedTaskViewModel(string title, string about, IReadOnlyList<DueChoice> days, Action<DateOnly> plan) : ViewModelBase
{
    public string Title => title;
    public string About => about;
    public IReadOnlyList<DueChoice> Days { get; } = days;
    public bool CanPlan => Days.Count > 0;

    public DueChoice? PlanFor
    {
        get => null;
        set
        {
            if (value?.Pick(default) is { } day)
                plan(day);
        }
    }
}

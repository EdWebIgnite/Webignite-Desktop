using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core;

namespace Webignite.Desktop.ViewModels;

public partial class CalendarViewModel : ViewModelBase, IHasSpot, IRefreshable, IHoldsWork
{
    private readonly AppServices services;
    private DateOnly month;
    private ILookup<DateOnly, AgendaItem> byDay = Array.Empty<AgendaItem>().ToLookup(i => i.Date);
    private (DateOnly First, DateOnly Last) shown;
    private int perDay = 3;

    public CalendarViewModel(AppServices services)
    {
        this.services = services;
        var today = Today;
        month = Dates.MonthStart(today);
        SelectedDate = today;
        IsWeek = services.Settings.CalendarSizes.Week;
        IsDiary = services.Settings.CalendarSizes.Diary && !IsWeek;
        Refresh();
    }

    /// <summary>Showing one week, a column a day, with the tasks that have no day yet beneath; otherwise the month.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonth), nameof(Title), nameof(Week), nameof(TodayLabel), nameof(ShowsOwnHeader), nameof(ViewName), nameof(ShowsStepper), nameof(BigTitle))]
    public partial bool IsWeek { get; set; }

    /// <summary>Showing the diary: two days as a book, with their hours, tasks and notes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonth), nameof(Title), nameof(Diary), nameof(ShowsOwnHeader), nameof(ViewName), nameof(ShowsStepper), nameof(BigTitle))]
    public partial bool IsDiary { get; set; }

    public bool IsMonth => !IsWeek && !IsDiary && !IsFortnight;

    public string Spot => IsWeek ? "week" : IsDiary ? "diary" : IsFortnight ? "fortnight" : "month";

    public bool ShowSpot(string spot)
    {
        switch (spot)
        {
            case "week": IsWeek = true; break;
            case "diary": IsDiary = true; break;
            case "fortnight": IsFortnight = true; break;
            default: ShowMonth(); break;
        }
        return Spot == spot;
    }

    /// <summary>Showing the two weeks ahead: a line a day with meetings, tasks due, clashes and how full it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonth), nameof(Title), nameof(ViewName), nameof(ShowsStepper), nameof(BigTitle))]
    public partial bool IsFortnight { get; set; }

    public System.Collections.ObjectModel.ObservableCollection<FortnightRow> FortnightDays { get; } = [];

    [ObservableProperty] public partial string FortnightPeaks { get; private set; } = "";

    partial void OnIsFortnightChanged(bool value)
    {
        if (value)
        {
            IsWeek = false;
            IsDiary = false;
            ListFortnight();
        }
    }

    [RelayCommand]
    private void ShowFortnight() => IsFortnight = true;

    [RelayCommand]
    private void FindTime() => services.Go.FindTime(new FindTimeStart());

    [RelayCommand]
    private void OpenBriefs() => services.Go.To(Page.Briefs);

    /// <summary>The two weeks ahead from today (Fortnight in Core).</summary>
    public void ListFortnight()
    {
        var today = Today;
        var end = today.AddDays(Webignite.Core.Calendar.Fortnight.Days - 1);
        var items = Agenda.Build(today, end, services.Store.ListEvents(today, end), services.Store.ListTasks(), [],
            services.Projects.Agenda(today, end, services.Me().Id));
        var days = Webignite.Core.Calendar.Fortnight.Build(today, items, services.Settings.Diaries);
        FortnightDays.Clear();
        foreach (var day in days)
            FortnightDays.Add(new FortnightRow(day, today));
        var peaks = Webignite.Core.Calendar.Fortnight.Peaks(days);
        string Day(DateOnly d) => d.ToString("ddd d MMM", System.Globalization.CultureInfo.CurrentCulture);
        FortnightPeaks = peaks.Count == 0 ? "No busy days in the next two weeks."
            : "Busy: " + string.Join(", ", peaks.Select(p => p.From == p.To ? Day(p.From) : $"{Day(p.From)} to {Day(p.To)}")) + ".";
    }

    /// <summary>The month and the week use the calendar's title and arrows; the diary has its own above its pages.</summary>
    public bool ShowsOwnHeader => !IsDiary;

    /// <summary>The month and the week step back and forward; the two weeks always start today.</summary>
    public bool ShowsStepper => IsMonth || IsWeek;

    /// <summary>The view on show, as the picker at the top left of the calendar names it.</summary>
    public string ViewName => IsWeek ? "Week" : IsFortnight ? "Two weeks" : IsDiary ? "Diary" : "Month";

    /// <summary>The big title at the top right of the calendar: the month, or the month or months the week is in.</summary>
    public string BigTitle => IsWeek && Week is { Days: [{ } first, .., { } last] }
        ? CalendarLabels.Months(first.Date, last.Date, CultureInfo.CurrentCulture)
        : IsFortnight ? "The next two weeks" : MonthTitle;

    /// <summary>The weekday names across the top of the month, whole and short; the view shows the short ones when the days are narrow.</summary>
    public IReadOnlyList<WeekdayHead> WeekdayHeads { get; } = WeekdayHead.All(CultureInfo.CurrentCulture);

    private DiaryViewModel? diary;

    /// <summary>The diary, built the first time it is asked for.</summary>
    public DiaryViewModel? Diary
    {
        get
        {
            if (IsDiary && diary is null)
                diary = new DiaryViewModel(services);
            return IsDiary ? diary : null;
        }
    }

    /// <summary>Opens the diary view at a day.</summary>
    public void ShowDiary(DateOnly day)
    {
        IsDiary = true;
        Diary?.Show(day);
    }

    /// <summary>Something is half typed in the diary or on a day in the week, so the page is kept until it is written in or dropped.</summary>
    public bool HoldsWork => diary?.HoldsWork == true || week?.HoldsWork == true;

    /// <summary>Saves what is typed in the diary, before the app closes.</summary>
    public void Keep() => diary?.Keep();

    partial void OnIsDiaryChanged(bool value)
    {
        if (value && IsWeek)
            IsWeek = false;
        if (value)
            IsFortnight = false;
        if (services.Settings.CalendarSizes.Diary != value)
            services.Settings.CalendarSizes = services.Settings.CalendarSizes with { Diary = value };
        if (value)
            diary?.Refresh();
    }

    private PlannerViewModel? week;

    /// <summary>The week, built the first time it is asked for.</summary>
    public PlannerViewModel? Week
    {
        get
        {
            if (IsWeek && week is null)
            {
                week = new PlannerViewModel(services);
                week.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(PlannerViewModel.WeekTitle))
                    {
                        OnPropertyChanged(nameof(Title));
                        OnPropertyChanged(nameof(BigTitle));
                    }
                };
            }
            return IsWeek ? week : null;
        }
    }

    public string Title => IsWeek ? Week?.WeekTitle ?? "" : IsFortnight ? "The next two weeks" : MonthTitle;
    public string TodayLabel => "Today";

    /// <summary>With sync on, says that this calendar's own entries don't go to the other PCs.</summary>
    public bool StaysHere => services.MaySync;

    partial void OnIsWeekChanged(bool value)
    {
        if (value && IsDiary)
            IsDiary = false;
        if (value)
            IsFortnight = false;
        if (services.Settings.CalendarSizes.Week != value)
            services.Settings.CalendarSizes = services.Settings.CalendarSizes with { Week = value };
        if (value)
            week?.Refresh();
    }

    partial void OnMonthTitleChanged(string value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(BigTitle));
    }

    [RelayCommand]
    private void ShowMonth()
    {
        IsWeek = false;
        IsDiary = false;
        IsFortnight = false;
    }

    [RelayCommand]
    private void ShowWeek() => IsWeek = true;

    [RelayCommand]
    private void ShowDiaryView() => IsDiary = true;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public static IReadOnlyList<string> WeekdayNames { get; } = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    /// <summary>The month's height as dragged, or null to fill the window.</summary>
    public double? MonthHeight => services.Settings.CalendarSizes.MonthHeight;

    /// <summary>The day panel's width as dragged, or null for the usual width.</summary>
    public double? SideWidth => services.Settings.CalendarSizes.SideWidth;

    public void KeepMonthHeight(double? height) =>
        services.Settings.CalendarSizes = services.Settings.CalendarSizes with { MonthHeight = height };

    public void KeepSideWidth(double width) =>
        services.Settings.CalendarSizes = services.Settings.CalendarSizes with { SideWidth = width };

    public ObservableCollection<DayCellViewModel> Days { get; } = [];
    /// <summary>The picked day's things beside the month: the first few until asked for all, so a full day isn't drawn row by row.</summary>
    public ObservableCollection<AgendaItemViewModel> SelectedItems { get; } = [];

    private const int SelectedFirstShown = 12;
    private FirstFewList<AgendaItemViewModel>? selectedRows;

    /// <summary>Show more and Show fewer under the picked day.</summary>
    public FirstFewList<AgendaItemViewModel> SelectedRows => selectedRows ??= new(SelectedItems, SelectedFirstShown);

    [ObservableProperty]
    public partial string MonthTitle { get; set; } = "";

    [ObservableProperty]
    public partial DateOnly SelectedDate { get; set; }

    [ObservableProperty]
    public partial string SelectedTitle { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddEventCommand))]
    public partial string NewTitle { get; set; } = "";

    [ObservableProperty]
    public partial string NewTime { get; set; } = "";

    [ObservableProperty]
    public partial string NewLocation { get; set; } = "";

    /// <summary>The link to join, when the event being added is an online meeting.</summary>
    [ObservableProperty]
    public partial string NewLink { get; set; } = "";

    [ObservableProperty]
    public partial string FormMessage { get; set; } = "";

    public bool SelectedIsEmpty => SelectedItems.Count == 0;

    [RelayCommand]
    private void PreviousMonth()
    {
        if (IsWeek)
            Week?.PreviousWeekCommand.Execute(null);
        else
            Show(month.AddMonths(-1));
    }

    [RelayCommand]
    private void NextMonth()
    {
        if (IsWeek)
            Week?.NextWeekCommand.Execute(null);
        else
            Show(month.AddMonths(1));
    }

    [RelayCommand]
    private void GoToToday()
    {
        if (IsWeek)
        {
            Week?.ThisWeekCommand.Execute(null);
            return;
        }
        SelectedDate = Today;
        Show(Dates.MonthStart(Today));
    }

    [RelayCommand]
    private void SelectDay(DayCellViewModel day)
    {
        SelectedDate = day.Date;
        if (day.Date.Month != month.Month)
            Show(Dates.MonthStart(day.Date));
        else
            Refresh();
    }

    private bool CanAdd() => !string.IsNullOrWhiteSpace(NewTitle);

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void AddEvent()
    {
        TimeOnly? start = null;
        if (!string.IsNullOrWhiteSpace(NewTime))
        {
            if (!CalendarEvents.TryParseTime(NewTime, out var parsed))
            {
                FormMessage = "Type the time like 9:30 or 14:00, or leave it empty for all day.";
                return;
            }
            start = parsed;
        }
        string? link = null;
        if (!string.IsNullOrWhiteSpace(NewLink) && (link = MeetingInvites.TypedLink(NewLink)) is null)
        {
            FormMessage = "That meeting link isn't a web address. Paste the whole link, or leave it empty.";
            return;
        }
        services.Store.SaveEvent(new CalendarEvent
        {
            Id = CalendarEvent.NewId(),
            Title = NewTitle.Trim(),
            JoinLink = link,
            Date = SelectedDate,
            Start = start,
            End = start is { } from ? CalendarEvents.EndOf(from) : null,
            Location = string.IsNullOrWhiteSpace(NewLocation) ? null : NewLocation.Trim(),
        });
        NewTitle = NewTime = NewLocation = NewLink = FormMessage = "";
        Refresh();
    }

    private void DeleteEvent(AgendaItemViewModel item)
    {
        if (services.Store.GetEvent(item.Item.SourceId) is null)
            Refresh();
        else
            AgendaMoves.Delete(services, item.Item.SourceId, $"Deleted {item.Title}", Refresh);
    }

    private void Show(DateOnly firstOfMonth)
    {
        month = firstOfMonth;
        Refresh();
    }

    /// <summary>Something dragged to another day in the month (<see cref="AgendaMoves"/>), with Undo; a reason when it can't move.</summary>
    public void MoveTo(AgendaItem item, DateOnly day)
    {
        if (AgendaMoves.Move(services, item, day, null, Refresh) is { } why)
            services.ShowNote?.Invoke("Not moved", why, null);
        Refresh();
    }

    /// <summary>A double-click on an item: opens what it is about, or the diary at its day (<see cref="AgendaLinks"/>).</summary>
    public void Open(AgendaItem item) => AgendaLinks.Open(services, item);

    private ChipPainter? painter;

    public void Refresh()
    {
        if (IsFortnight)
            ListFortnight();
        if (IsWeek)
            week?.Refresh();
        if (IsDiary)
            diary?.Refresh();
        var (first, last) = Agenda.MonthGrid(month.Year, month.Month);
        if (IsMonth)
            services.GoogleDiaries.LookAt(first, last);
        var items = Agenda.Build(first, last, services.Store.ListEvents(first, last), services.Store.ListTasks(), services.Documents.List(),
            services.Projects.Agenda(first, last, services.Me().Id));
        byDay = items.ToLookup(i => i.Date);
        shown = (first, last);
        var paint = painter = new ChipPainter(services);

        MonthTitle = month.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        FillDays();

        SelectedTitle = SelectedDate == Today ? $"Today, {SelectedDate:d MMMM}" : SelectedDate.ToString("dddd, d MMMM");
        var selected = SelectedDate >= first && SelectedDate <= last
            ? byDay[SelectedDate]
            : Agenda.Build(SelectedDate, SelectedDate, services.Store.ListEvents(SelectedDate, SelectedDate), services.Store.ListTasks(), services.Documents.List(),
                services.Projects.Agenda(SelectedDate, SelectedDate, services.Me().Id));
        var zones = AttendeeZones.Of(services);
        SelectedRows.Set(selected.Select(item =>
        {
            var e = item.Kind == AgendaKind.Event ? services.Store.GetEvent(item.SourceId) : null;
            return new AgendaItemViewModel(item, DeleteEvent, e?.JoinLink,
                abroad: e is null ? null : Webignite.Core.Calendar.TimeZones.Others(e, services.Settings.Diaries.TheirZone, zones)) { Look = paint.Look(item) };
        }));
        OnPropertyChanged(nameof(SelectedIsEmpty));
    }

    /// <summary>
    /// How many items each day can show, from the room the screen gives a day. A big screen shows a busy day
    /// whole; a small one shows a few and "+2 more".
    /// </summary>
    /// <summary>How many weeks the month grid shows: five or six.</summary>
    public int Weeks => (shown.Last.DayNumber - shown.First.DayNumber + 1) / 7;

    public void FitPerDay(int count)
    {
        count = Math.Clamp(count, 1, 12);
        if (count == perDay)
            return;
        perDay = count;
        FillDays();
    }

    private void FillDays()
    {
        Days.Clear();
        for (var day = shown.First; day <= shown.Last; day = day.AddDays(1))
            Days.Add(new DayCellViewModel(day, month.Month, Today, SelectedDate, byDay[day].Select(i => new AgendaItemViewModel(i) { Look = painter?.Look(i) }).ToList(), perDay));
    }
}

public sealed class DayCellViewModel(DateOnly date, int month, DateOnly today, DateOnly selected, IReadOnlyList<AgendaItemViewModel> items, int shown = 3)
{

    public DateOnly Date { get; } = date;
    public string DayNumber => Date.Day.ToString(CultureInfo.CurrentCulture);
    /// <summary>The number at the top right of the day; the 1st names its month too ("December 1").</summary>
    public string DayLabel => CalendarLabels.Day(Date, CultureInfo.CurrentCulture);
    public bool IsToday => Date == today;
    public bool IsSelected => Date == selected;
    public bool IsOtherMonth => Date.Month != month;
    // When not everything fits, the last line says how many more there are.
    public IReadOnlyList<AgendaItemViewModel> Items { get; } = items.Take(items.Count > shown ? Math.Max(shown - 1, 1) : shown).ToList();
    public string More => HasMore ? $"+{items.Count - Items.Count} more" : "";
    public bool HasMore => items.Count > Items.Count;
}

/// <summary>One day in the two weeks ahead: its name, what is on, how full, and what clashes.</summary>
public sealed class FortnightRow(Webignite.Core.Calendar.FortnightDay day, DateOnly today)
{
    public string Name => Wording.Capital(Wording.Day(day.Date, today));
    public string Date => day.Date.ToString("ddd d MMM", System.Globalization.CultureInfo.CurrentCulture);
    public string Summary => Webignite.Core.Calendar.Fortnight.Summary(day);
    public double Booked => day.Booked * 100;
    public bool IsBusy => day.Load == Webignite.Core.Calendar.DayLoad.Busy;
    public bool IsOverloaded => day.Load == Webignite.Core.Calendar.DayLoad.Overloaded;
    public string LoadText => day.Load switch { Webignite.Core.Calendar.DayLoad.Overloaded => "Overloaded", Webignite.Core.Calendar.DayLoad.Busy => "Busy", _ => "" };
    public bool HasLoad => day.Load != Webignite.Core.Calendar.DayLoad.Light;
    public string Clashes => string.Join(" · ", day.Clashes);
    public bool HasClashes => day.Clashes.Count > 0;
    public bool IsWeekend => day.Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
    public bool IsToday => day.Date == today;
}

/// <summary>A weekday's name over its column, whole ("MONDAY") and short ("MON").</summary>
public sealed record WeekdayHead(string Full, string Short)
{
    public static IReadOnlyList<WeekdayHead> All(CultureInfo culture) =>
        [.. CalendarLabels.Weekdays(culture, full: true).Zip(CalendarLabels.Weekdays(culture, full: false), (full, brief) => new WeekdayHead(full, brief))];
}

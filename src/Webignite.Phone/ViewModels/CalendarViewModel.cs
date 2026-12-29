using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// My calendar as my PC has it, from a month back to two months ahead, as a month of days, a week across the top or
/// one day's hours (<see cref="MyCalendarViews"/>), switched at the top and kept for next time. In the month and the
/// week, the picked day's entries are listed underneath. Tap one for the details, the map and the link to join.
/// Add puts a new one on the picked day.
/// </summary>
public sealed partial class CalendarViewModel(PhoneShell shell) : BusinessPage(shell)
{
    /// <summary>Where the look last picked is kept on the phone.</summary>
    public const string LookName = "phone-calendar-look";

    /// <summary>Height of an hour in the day's hours.</summary>
    public const double HourHeight = 56;

    public override string Title => "Calendar";

    private IReadOnlyList<MyCalendarEntry> entries = [];

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    private static DayOfWeek FirstDay => Culture.DateTimeFormat.FirstDayOfWeek;

    private DateOnly Today => DateOnly.FromDateTime(Services.Now.DateTime);

    public CalendarLook Look { get; private set; } = CalendarLook.Month;

    public bool IsMonth => Look == CalendarLook.Month;
    public bool IsWeek => Look == CalendarLook.Week;
    public bool IsDay => Look == CalendarLook.Day;

    /// <summary>The month and the week list the picked day's entries underneath; the day shows them in its hours.</summary>
    public bool ShowsList => !IsDay;

    /// <summary>The day picked: today at first; tapping a day in the month or the week picks it.</summary>
    public DateOnly Picked { get; private set; }

    private bool started;

    /// <summary>"December 2026", "14 to 20 December 2026" or "Today".</summary>
    public string Heading { get; private set; } = "";

    public IReadOnlyList<string> WeekdayNames { get; private set; } = [];

    public System.Collections.ObjectModel.ObservableCollection<CalendarCell> MonthCells { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<CalendarCell> WeekCells { get; } = [];

    /// <summary>Under the month or week: "Wednesday 16 December" (or Today, Tomorrow) and what's on.</summary>
    public string PickedTitle { get; private set; } = "";

    public IReadOnlyList<CalendarRow> PickedEntries { get; private set; } = [];

    public bool PickedIsEmpty => PickedEntries.Count == 0;

    public string PickedEmptyText { get; private set; } = "";

    /// <summary>The day's all-day entries, above its hours.</summary>
    public IReadOnlyList<CalendarRow> AllDay { get; private set; } = [];

    public bool HasAllDay => AllDay.Count > 0;

    public IReadOnlyList<HourLine> HourLines { get; private set; } = [];

    public IReadOnlyList<DayBlock> Blocks { get; private set; } = [];

    public double DayHeight { get; private set; }

    public bool CanGoBack => MyCalendarViews.Step(Look, Picked, -1, Today, FirstDay) is not null;

    public bool CanGoOn => MyCalendarViews.Step(Look, Picked, 1, Today, FirstDay) is not null;

    /// <summary>A calendar came but this phone can't open it: it has to be signed in from the PC again.</summary>
    public bool IsLocked { get; private set; }

    /// <summary>Nothing to show yet (no calendar came, or it can't be opened): the note instead of the calendar.</summary>
    public bool IsEmpty { get; private set; }

    public string EmptyText { get; private set; } = "";

    /// <summary>The day it was when the calendar was last read, to move on with it when the app stays open overnight.</summary>
    private DateOnly readOn;

    protected override Action Read()
    {
        var kept = Services.Store.GetSetting<string>(LookName);
        var copy = Services.MyCalendar();
        var locked = copy is null && Services.CalendarLocked;
        return () =>
        {
            if (!started && Enum.TryParse<CalendarLook>(kept, out var look))
                Look = look;
            if (!started || Picked == readOn)
                Picked = Today;
            started = true;
            readOn = Today;
            IsLocked = locked;
            entries = copy ?? [];
            IsEmpty = copy is null;
            EmptyText = IsLocked
                ? "Your calendar came over, but this phone can't open it: it was signed in before Ignis sent calendars. In Settings, sign out on this phone, then sign in from the PC again."
                : "Your calendar hasn't come over yet. On your PC, open Settings, Account and sync, and choose Put Ignis on a phone once more; your calendar then comes with each sync.";
            OnPropertyChanged(nameof(IsLocked));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(CanAdd));
            OnPropertyChanged(nameof(EmptyText));
            Show();
        };
    }

    private void Show()
    {
        var today = Today;
        var busy = entries.Select(e => e.Date).ToHashSet();
        var (from, to) = MyCalendarViews.Covered(today);
        var weekdays = MyCalendarViews.WeekdayNames(FirstDay, Culture);
        CalendarCell Cell(DateOnly d) => new(d, d.Day.ToString(Culture), weekdays[((int)d.DayOfWeek - (int)FirstDay + 7) % 7],
            d.Month == Picked.Month, d == today, d == Picked, busy.Contains(d), d >= from && d <= to);
        Heading = MyCalendarViews.Heading(Look, Picked, today, FirstDay, Culture);
        WeekdayNames = Kept(WeekdayNames, weekdays);
        Put(MonthCells, IsMonth ? [.. MyCalendarViews.MonthDays(Picked, FirstDay).Select(Cell)] : []);
        Put(WeekCells, IsWeek ? [.. MyCalendarViews.WeekDays(Picked, FirstDay).Select(Cell)] : []);

        var day = MyCalendarViews.OnDay(entries, Picked);
        PickedTitle = MyCalendarViews.Heading(CalendarLook.Day, Picked, today, FirstDay, Culture);
        PickedEntries = Kept(PickedEntries, [.. day.Select(e => new CalendarRow(e))]);
        PickedEmptyText = Picked < from || Picked > to
            ? "Only " + from.ToString("d MMMM", Culture) + " to " + to.ToString("d MMMM", Culture) + " comes over to the phone."
            : "Nothing in your calendar this day.";

        var (first, last, blocks) = MyCalendarViews.Hours(day);
        AllDay = Kept(AllDay, [.. day.Where(e => e.Start is null).Select(e => new CalendarRow(e))]);
        HourLines = Kept(HourLines, [.. Enumerable.Range(first, last - first).Select(h => new HourLine(new TimeOnly(h, 0).ToString("t", Culture)))]);
        Blocks = Kept(Blocks, [.. blocks.Select(b => new DayBlock(new CalendarRow(b.Entry), b.Place.Lane, b.Place.Lanes,
            (b.Place.Start.ToTimeSpan().TotalMinutes - first * 60) / 60 * HourHeight,
            Math.Max(26, (b.Place.End - b.Place.Start).TotalMinutes / 60 * HourHeight - 2)))]);
        DayHeight = (last - first) * HourHeight;

        foreach (var name in (string[])[nameof(IsMonth), nameof(IsWeek), nameof(IsDay), nameof(ShowsList), nameof(Heading), nameof(WeekdayNames), nameof(MonthCells),
                     nameof(WeekCells), nameof(PickedTitle), nameof(PickedEntries), nameof(PickedIsEmpty), nameof(PickedEmptyText), nameof(AllDay),
                     nameof(HasAllDay), nameof(HourLines), nameof(Blocks), nameof(DayHeight), nameof(CanGoBack), nameof(CanGoOn)])
            OnPropertyChanged(name);
    }

    // A tap on a day changes two cells of the month: only those are put in again, and the other forty stay as built.
    private static void Put(System.Collections.ObjectModel.ObservableCollection<CalendarCell> shown, IReadOnlyList<CalendarCell> now)
    {
        if (shown.Count != now.Count)
        {
            shown.Clear();
            foreach (var cell in now)
                shown.Add(cell);
            return;
        }
        for (var i = 0; i < now.Count; i++)
            if (shown[i] != now[i])
                shown[i] = now[i];
    }

    // A list that reads the same is left as it is, so what shows it isn't built again.
    private static IReadOnlyList<T> Kept<T>(IReadOnlyList<T> was, IReadOnlyList<T> now) => was.SequenceEqual(now) ? was : now;

    private void Use(CalendarLook look)
    {
        Look = look;
        Services.Store.SetSetting(LookName, look.ToString());
        Show();
    }

    [RelayCommand]
    private void ShowMonth() => Use(CalendarLook.Month);

    [RelayCommand]
    private void ShowWeek() => Use(CalendarLook.Week);

    [RelayCommand]
    private void ShowDay() => Use(CalendarLook.Day);

    /// <summary>A tap on a day in the month or the week picks it; a day in the next or last month turns to that month.</summary>
    [RelayCommand]
    private void Pick(CalendarCell cell)
    {
        Picked = cell.Date;
        Show();
    }

    /// <summary>A month, week or day back (the arrow, or a swipe to the right).</summary>
    [RelayCommand]
    public void GoBack() => Step(-1);

    /// <summary>A month, week or day on (the arrow, or a swipe to the left).</summary>
    [RelayCommand]
    public void GoOn() => Step(1);

    private void Step(int by)
    {
        if (MyCalendarViews.Step(Look, Picked, by, Today, FirstDay) is not { } next)
            return;
        Picked = next;
        Show();
    }

    [RelayCommand]
    private void GoToday()
    {
        Picked = Today;
        Show();
    }

    [RelayCommand]
    private void Open(CalendarRow row) => Shell.Go(new EventViewModel(Shell, row.Entry.Id));

    /// <summary>A new entry on the day picked.</summary>
    [RelayCommand]
    private void Add() => Shell.Go(new EntryEditViewModel(Shell, Picked));

    public bool CanAdd => !IsEmpty && Services.CanChange;

    [RelayCommand]
    private void OpenSettings() => Shell.Go(new SettingsViewModel(Shell));
}

/// <summary>A day in the month or the week: its number and weekday, whether it's today, picked, in the month shown, has something on, and came to the phone.</summary>
public sealed record CalendarCell(DateOnly Date, string Number, string Weekday, bool InMonth, bool IsToday, bool IsPicked, bool HasEntries, bool Covered)
{
    public bool IsPlainToday => IsToday && !IsPicked;
}

/// <summary>An hour down the side of the day: "09:00".</summary>
public sealed record HourLine(string Label);

/// <summary>A timed entry in the day's hours: which lane of how many, and how far down and how tall.</summary>
public sealed record DayBlock(CalendarRow Row, int Lane, int Lanes, double Top, double Height)
{
    public bool IsShort => Height < 44;
}

/// <summary>One entry: its times, what it is, and where (or that it's online).</summary>
public sealed record CalendarRow(MyCalendarEntry Entry)
{
    public string Title => Entry.Title;

    public string Times => MyCalendarCopies.Times(Entry, CultureInfo.CurrentCulture);

    public string Where => Entry.Location ?? (Entry.JoinLink is null ? "" : "Online");

    public bool HasWhere => Where.Length > 0;
}

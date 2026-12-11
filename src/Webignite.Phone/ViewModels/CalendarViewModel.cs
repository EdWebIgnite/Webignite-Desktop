using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// My calendar as my PC has it, from today on, a day at a time: what's on, when and where. Tap one for the
/// details, the map and the link to join. Adding and changing stay on the PC.
/// </summary>
public sealed partial class CalendarViewModel(PhoneShell shell) : BusinessPage(shell)
{
    /// <summary>Days shown before Show more, so the list stays quick.</summary>
    public const int DaysFirst = 14;

    public override string Title => "Calendar";

    public IReadOnlyList<CalendarDay> Days { get; private set; } = [];

    private IReadOnlyList<CalendarDay> all = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMore))]
    public partial bool ShowsAll { get; set; }

    partial void OnShowsAllChanged(bool value) => Show();

    public bool HasMore => !ShowsAll && all.Count > DaysFirst;

    [RelayCommand]
    private void ShowMore() => ShowsAll = true;

    /// <summary>A calendar came but this phone can't open it: it has to be signed in from the PC again.</summary>
    public bool IsLocked { get; private set; }

    public bool IsEmpty => Days.Count == 0;

    public string EmptyText { get; private set; } = "";

    protected override void Reload()
    {
        var entries = Services.MyCalendar();
        IsLocked = entries is null && Services.CalendarLocked;
        var today = DateOnly.FromDateTime(Services.Now.DateTime);
        all = [.. MyCalendarCopies.ByDay(entries ?? [], today)
            .Select(d => new CalendarDay(MyCalendarCopies.DayName(d.Day, today, CultureInfo.CurrentCulture), d.Day == today,
                [.. d.Entries.Select(e => new CalendarRow(e))]))];
        EmptyText = IsLocked
            ? "Your calendar came over, but this phone can't open it: it was signed in before Ignis sent calendars. In Settings, sign out on this phone, then sign in from the PC again."
            : entries is null
                ? "Your calendar hasn't come over yet. On your PC, open Settings, Account and sync, and choose Put Ignis on a phone once more; your calendar then comes with each sync."
                : "Nothing in your calendar for the next two months.";
        Show();
        OnPropertyChanged(nameof(IsLocked));
        OnPropertyChanged(nameof(EmptyText));
    }

    private void Show()
    {
        Days = ShowsAll ? all : [.. all.Take(DaysFirst)];
        OnPropertyChanged(nameof(Days));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasMore));
    }

    [RelayCommand]
    private void Open(CalendarRow row) => Shell.Go(new EventViewModel(Shell, row.Entry.Id));

    [RelayCommand]
    private void OpenSettings() => Shell.Go(new SettingsViewModel(Shell));
}

/// <summary>A day in the calendar: "Today", "Tomorrow" or "Monday 14 December", and what's on.</summary>
public sealed record CalendarDay(string Title, bool IsToday, IReadOnlyList<CalendarRow> Entries);

/// <summary>One entry: its times, what it is, and where (or that it's online).</summary>
public sealed record CalendarRow(MyCalendarEntry Entry)
{
    public string Title => Entry.Title;

    public string Times => MyCalendarCopies.Times(Entry, CultureInfo.CurrentCulture);

    public string Where => Entry.Location ?? (Entry.JoinLink is null ? "" : "Online");

    public bool HasWhere => Where.Length > 0;
}

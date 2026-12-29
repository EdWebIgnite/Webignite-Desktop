using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Phone;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// One entry of my calendar: when, where (a tap opens the map), the link to join, who's on it and the notes. It
/// can be changed or deleted; my PC does it too, in Google when it's kept there.
/// </summary>
public sealed partial class EventViewModel(PhoneShell shell, string entryId) : PhonePage(shell)
{
    public MyCalendarEntry? Entry { get; private set; }

    public override object? Shows => entryId;

    public override string Title => "Calendar";

    public override string? Subtitle => Entry is { } e
        ? MyCalendarCopies.DayName(e.Date, DateOnly.FromDateTime(Services.Now.DateTime), CultureInfo.CurrentCulture)
        : null;

    public string Name => Entry?.Title ?? "";

    /// <summary>"Monday 14 December, 09:00 to 10:30", or "…, all day".</summary>
    public string When { get; private set; } = "";

    public string Location => Entry?.Location ?? "";
    public bool HasLocation => Location.Length > 0;

    public bool CanJoin => Entry?.JoinLink is not null;

    public string People => Entry is { Attendees.Count: > 0 } e ? string.Join(", ", e.Attendees) : "";
    public bool HasPeople => People.Length > 0;

    public string Notes => Entry?.Notes ?? "";
    public bool HasNotes => Notes.Length > 0;

    public bool CanChange => Entry is not null && Services.CanChange;

    /// <summary>Delete was tapped: it asks first.</summary>
    [ObservableProperty] public partial bool AskingToDelete { get; private set; }

    public string DeleteQuestion => HasPeople
        ? "Delete this from your calendar? If it's in Google Calendar, everyone on it is told it's cancelled."
        : "Delete this from your calendar?";

    [RelayCommand]
    private void Edit()
    {
        if (Entry is { } entry)
            Shell.Go(new EntryEditViewModel(Shell, entry.Date, entry));
    }

    [RelayCommand]
    private void Delete() => AskingToDelete = true;

    [RelayCommand]
    private void KeepIt() => AskingToDelete = false;

    [RelayCommand]
    private void ConfirmDelete()
    {
        if (Entry is not { } entry)
            return;
        Shell.Back();
        Shell.Change(new PhoneChange
        {
            Id = PhoneChange.NewId(), At = Services.Clock.GetUtcNow(), Kind = PhoneChangeKind.EntryDelete, Target = entry.Id, Name = entry.Title,
        }, $"Deleted {entry.Title}");
    }

    /// <summary>The last reading; the tests wait for it.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    private int reading;

    public override Task ShownAsync() => Reading = ReadAsync();

    // The calendar is unlocked away from the thread that draws the screen.
    private async Task ReadAsync()
    {
        var mine = ++reading;
        var found = await Task.Run(() =>
        {
            var calendar = Services.MyCalendar();
            // Added on this phone and since given another id on the PC (Google keeps it): the same entry, under that one.
            return calendar?.FirstOrDefault(e => e.Id == entryId)
                ?? (Services.EntryNow(entryId) is var now && now != entryId ? calendar?.FirstOrDefault(e => e.Id == now) : null);
        });
        // A newer reading is on its way.
        if (mine != reading)
            return;
        Entry = found;
        if (Entry is not { } entry)
        {
            Say("This is no longer in your calendar on the PC.", problem: true);
            OnPropertyChanged(string.Empty);
            return;
        }
        var culture = CultureInfo.CurrentCulture;
        var times = MyCalendarCopies.Times(entry, culture);
        When = entry.Date.ToString("dddd d MMMM", culture) + ", " + (entry.Start is null ? "all day" : times);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The place in the phone's maps app.</summary>
    [RelayCommand]
    private void OpenMap()
    {
        if (HasLocation && Uri.TryCreate("geo:0,0?q=" + Uri.EscapeDataString(Location), UriKind.Absolute, out var map))
            Shell.OpenLink(map);
    }

    /// <summary>Teams, Zoom or Meet, in its own app or the browser.</summary>
    [RelayCommand]
    private void Join()
    {
        if (Entry?.JoinLink is { } link && Uri.TryCreate(link, UriKind.Absolute, out var join) && join.Scheme is "https" or "http")
            Shell.OpenLink(join);
    }
}

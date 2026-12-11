using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;

namespace Webignite.Phone.ViewModels;

/// <summary>
/// One entry of my calendar: when, where (a tap opens the map), the link to join, who's on it and the notes. Only to
/// read: changing it stays on the PC.
/// </summary>
public sealed partial class EventViewModel(PhoneShell shell, string entryId) : PhonePage(shell)
{
    public MyCalendarEntry? Entry { get; private set; }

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

    public override Task ShownAsync()
    {
        Entry = Services.MyCalendar()?.FirstOrDefault(e => e.Id == entryId);
        if (Entry is not { } entry)
        {
            Say("This is no longer in your calendar on the PC.", problem: true);
            OnPropertyChanged(string.Empty);
            return Task.CompletedTask;
        }
        var culture = CultureInfo.CurrentCulture;
        var times = MyCalendarCopies.Times(entry, culture);
        When = entry.Date.ToString("dddd d MMMM", culture) + ", " + (entry.Start is null ? "all day" : times);
        OnPropertyChanged(string.Empty);
        return Task.CompletedTask;
    }

    /// <summary>The place in the phone's maps app.</summary>
    [RelayCommand]
    private void OpenMap()
    {
        if (HasLocation && Uri.TryCreate("geo:0,0?q=" + Uri.EscapeDataString(Location), UriKind.Absolute, out var map))
            Services.Phone.OpenLink(map);
    }

    /// <summary>Teams, Zoom or Meet, in its own app or the browser.</summary>
    [RelayCommand]
    private void Join()
    {
        if (Entry?.JoinLink is { } link && Uri.TryCreate(link, UriKind.Absolute, out var join) && join.Scheme is "https" or "http")
            Services.Phone.OpenLink(join);
    }
}

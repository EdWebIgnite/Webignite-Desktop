using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Phone;

namespace Webignite.Phone.ViewModels;

/// <summary>A new calendar entry, or one changed: what, which day, from when to when or all day, where, and words to add to its notes. My PC then does it, in Google too when it's kept there.</summary>
public sealed partial class EntryEditViewModel : TypedPage
{
    private readonly MyCalendarEntry? entry;

    /// <param name="entry">The entry to change; null for a new one on <paramref name="day"/>.</param>
    public EntryEditViewModel(PhoneShell shell, DateOnly day, MyCalendarEntry? entry = null) : base(shell)
    {
        this.entry = entry;
        Name = entry?.Title ?? "";
        Day = new DateTimeOffset((entry?.Date ?? day).ToDateTime(TimeOnly.MinValue));
        AllDay = entry is not null && entry.Start is null;
        // A new one starts at the next whole hour today, and at nine on any other day.
        var now = shell.Services.Now;
        var start = entry?.Start ?? (day == DateOnly.FromDateTime(now.DateTime) && now.Hour < 23 ? new TimeOnly(now.Hour + 1, 0) : new TimeOnly(9, 0));
        Start = start.ToTimeSpan();
        End = (entry?.End ?? CalendarEvents.EndOf(start)).ToTimeSpan();
        Place = entry?.Location ?? "";
        ready = true;
        Opened();
    }

    protected override object Typed => (Name.Trim(), Day, AllDay, AllDay ? null : Start, AllDay ? null : End, Place.Trim(), Note.Trim());

    protected override string Called => entry is null ? "Your new calendar entry" : "Your change to the entry";

    private readonly bool ready;

    public override string Title => entry is null ? "New in your calendar" : "Change the entry";

    // An empty new one twice over is a double tap; one with words in it (typed, or shared from another app) is its own.
    public override object? Shows => entry?.Id ?? (Name.Length == 0 && Note.Length == 0 ? "new" : null);

    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial DateTimeOffset? Day { get; set; }
    [ObservableProperty] public partial bool AllDay { get; set; }
    [ObservableProperty] public partial TimeSpan? Start { get; set; }
    [ObservableProperty] public partial TimeSpan? End { get; set; }
    [ObservableProperty] public partial string Place { get; set; }
    [ObservableProperty] public partial string Note { get; set; } = "";

    public bool HasGuests => entry is { Attendees.Count: > 0 };

    // The end goes along with the start, so moving a meeting keeps its length.
    partial void OnStartChanged(TimeSpan? oldValue, TimeSpan? newValue)
    {
        if (!ready || oldValue is not { } was || newValue is not { } now || End is not { } end || end <= was)
            return;
        var moved = now + (end - was);
        End = moved < TimeSpan.FromDays(1) ? moved : new TimeSpan(23, 59, 0);
    }

    // A day the phone doesn't hold: the entry is on the PC but never shows here, so it says so rather than seeming lost.
    private string Elsewhere(DateOnly day) =>
        MyCalendarViews.Outside(day, DateOnly.FromDateTime(Services.Now.DateTime), System.Globalization.CultureInfo.CurrentCulture) is { } only
            ? " It's on your PC, not here: " + char.ToLowerInvariant(only[0]) + only[1..] : "";

    [RelayCommand]
    private void Save()
    {
        var title = Name.Trim();
        if (title.Length == 0)
        {
            Say("Say what it is first.", problem: true);
            return;
        }
        if (Day is not { } picked)
        {
            Say("Pick the day.", problem: true);
            return;
        }
        var day = DateOnly.FromDateTime(picked.Date);
        TimeOnly? start = AllDay || Start is not { } from ? null : TimeOnly.FromTimeSpan(from);
        TimeOnly? end = start is null || End is not { } to ? null : TimeOnly.FromTimeSpan(to);
        if (start is not null && end is not null && end <= start)
        {
            Say("It ends before it starts. Pick a later end.", problem: true);
            return;
        }
        // One with no end shows the hour it usually takes: left at that, it isn't given an end by changing its name.
        if (entry is { End: null, Start: { } was } && start == was && end == CalendarEvents.EndOf(was))
            end = null;
        var place = Place.Trim();
        var note = Note.Trim().Length > 0 ? Note.Trim() : null;
        var sets = entry is null ? PhoneFields.None
            : (title != entry.Title ? PhoneFields.Title : 0) | (day != entry.Date || start != entry.Start || end != entry.End ? PhoneFields.When : 0)
                | (place != (entry.Location ?? "") ? PhoneFields.Place : 0) | (note is not null ? PhoneFields.Note : 0);
        Finish();
        if (entry is not null && sets == PhoneFields.None)
            return;
        Shell.Change(new PhoneChange
        {
            Id = PhoneChange.NewId(), At = Services.Clock.GetUtcNow(), Kind = entry is null ? PhoneChangeKind.EntryAdd : PhoneChangeKind.EntryEdit,
            Target = entry?.Id ?? PhoneChange.NewId(), Name = entry?.Title ?? title, Sets = sets, Title = title, Day = day, Time = start, End = end,
            Place = place.Length > 0 ? place : null, Note = note,
        }, (entry is null ? "Added to your calendar." : "Changed.") + Elsewhere(day));
    }
}

using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Phone;

namespace Webignite.Tests;

/// <summary>My calendar as the PC sends it for the phone, locked with the personal key (<see cref="MyCalendarCopies"/>, <see cref="PersonalLock"/>).</summary>
public class MyCalendarCopyTests
{
    private static readonly DateOnly Today = new(2026, 12, 11); // a Friday
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    private static CalendarEvent Event(string id, int day, int? hour = null, int? endHour = null) => new()
    {
        Id = id, Title = id, Date = Today.AddDays(day),
        Start = hour is { } h ? new TimeOnly(h, 0) : null, End = endHour is { } e ? new TimeOnly(e, 0) : null,
    };

    [Fact]
    public void The_personal_lock_opens_only_with_its_key_and_the_same_words_lock_the_same()
    {
        var key = PersonalLock.NewKey();
        var locked = PersonalLock.Seal("Dentist at 10", key);
        Assert.Equal("Dentist at 10", PersonalLock.Open(locked, key));
        Assert.Equal(locked, PersonalLock.Seal("Dentist at 10", key));
        Assert.NotEqual(locked, PersonalLock.Seal("Dentist at 11", key));
        Assert.Null(PersonalLock.Open(locked, PersonalLock.NewKey()));
        Assert.Null(PersonalLock.Open(locked, null));
        Assert.Null(PersonalLock.Open("not base64!", key));
        Assert.DoesNotContain("Dentist", locked, StringComparison.Ordinal);
    }

    [Fact]
    public void The_copy_holds_a_month_back_to_two_months_ahead_locked_so_only_the_key_opens_it()
    {
        var key = PersonalLock.NewKey();
        CalendarEvent[] events =
        [
            Event("Too old", -MyCalendarCopies.DaysBack - 1), Event("A month ago", -MyCalendarCopies.DaysBack), Event("Yesterday", -1), Event("Stand-up", 0, 9, 10) with { JoinLink = "https://meet.example/abc", Attendees = ["Hannah", " ", "Thandi "] },
            Event("Far ahead", MyCalendarCopies.DaysAhead + 1), Event("Long notes", 3) with { Notes = new string('n', MyCalendarCopies.NotesKept + 10), Location = "  " },
        ];
        var copy = MyCalendarCopies.Make("me", events, Today, key);
        Assert.Equal("me", copy.Of);
        Assert.DoesNotContain("Stand-up", copy.Locked, StringComparison.Ordinal);
        Assert.Null(MyCalendarCopies.Open(copy, PersonalLock.NewKey()));

        var entries = MyCalendarCopies.Open(copy, key)!;
        Assert.Equal(["A month ago", "Yesterday", "Stand-up", "Long notes"], entries.Select(e => e.Title));
        var standUp = entries[2];
        Assert.Equal(["Hannah", "Thandi"], standUp.Attendees);
        Assert.Equal("https://meet.example/abc", standUp.JoinLink);
        Assert.EndsWith("…", entries[3].Notes);
        Assert.Null(entries[3].Location);
        Assert.Equal(copy, MyCalendarCopies.Make("me", events.Reverse(), Today, key));
    }

    [Fact]
    public void The_phone_shows_it_a_day_at_a_time_from_today()
    {
        var key = PersonalLock.NewKey();
        var entries = MyCalendarCopies.Open(MyCalendarCopies.Make("me",
            [Event("Yesterday", -1), Event("Lunch", 0, 13, 14), Event("Leave", 0), Event("Early", 0, 8), Event("Monday", 3, 9)], Today, key), key)!;
        var days = MyCalendarCopies.ByDay(entries, Today);
        Assert.Equal([Today, Today.AddDays(3)], days.Select(d => d.Day));
        Assert.Equal(["Leave", "Early", "Lunch"], days[0].Entries.Select(e => e.Title));
        Assert.Equal("Today", MyCalendarCopies.DayName(Today, Today, Culture));
        Assert.Equal("Tomorrow", MyCalendarCopies.DayName(Today.AddDays(1), Today, Culture));
        Assert.Equal("Monday 14 December", MyCalendarCopies.DayName(Today.AddDays(3), Today, Culture));
        Assert.Equal("Monday 4 January 2027", MyCalendarCopies.DayName(new DateOnly(2027, 1, 4), Today, Culture));
        Assert.Equal("13:00 to 14:00", MyCalendarCopies.Times(days[0].Entries[2], Culture));
        Assert.Equal("08:00", MyCalendarCopies.Times(days[0].Entries[1], Culture));
        Assert.Equal("All day", MyCalendarCopies.Times(days[0].Entries[0], Culture));
        Assert.Equal("3 things in your calendar today, the next at 13:00.", MyCalendarCopies.TodayLine(entries, Today, new TimeOnly(12, 0), Culture));
        Assert.Equal("3 things in your calendar today.", MyCalendarCopies.TodayLine(entries, Today, new TimeOnly(15, 0), Culture));
        Assert.Null(MyCalendarCopies.TodayLine(entries, Today.AddDays(1), new TimeOnly(9, 0), Culture));
    }
}

using Webignite.Core.Calendar;

namespace Webignite.Tests;

public sealed class DiariesTests
{
    private static readonly DateOnly Day = new(2027, 1, 12); // UK winter: UK is two hours behind SAST
    private static readonly DateOnly SummerDay = new(2027, 7, 13); // UK summer time: one hour behind

    private static readonly DiarySettings Settings = new()
    {
        Calendars = [new("sam", "Sam", "blue"), new("alex", "Alex", "green"), new("family", "Family", "pink", Family: true)],
        TheirZone = "Europe/London",
        MyZone = "Africa/Johannesburg",
        WorkStart = new(11, 0),
        WorkEnd = new(15, 0),
    };

    private static CalendarEvent Event(string id, int h, int m, int minutes, string calendar = "sam", string? where = null, string? link = null,
        string[]? attendees = null, string? notes = "Agenda: the usual.", DateOnly? on = null) => new()
    {
        Id = id, Title = id, Date = on ?? Day, Start = new TimeOnly(h, m), End = new TimeOnly(h, m).AddMinutes(minutes),
        Calendar = calendar, Location = where, JoinLink = link, Attendees = attendees ?? ["someone@example.example"], Notes = notes,
    };

    [Fact]
    public void Overlapping_meetings_in_one_diary_clash_and_in_two_diaries_dont()
    {
        var flags = Diaries.Check([Event("call", 9, 30, 60, link: "https://zoom.us/j/1"), Event("visit", 10, 0, 60, where: "Studio"), Event("alex", 10, 0, 60, "alex", link: "https://zoom.us/j/2")],
            Settings, Day, Day);

        var clash = Assert.Single(flags, f => f.Kind == DiaryFlagKind.Clash);
        Assert.Equal(["call", "visit"], clash.Events.Select(e => e.Id));
        Assert.Equal("call and visit overlap", clash.Text);
    }

    [Fact]
    public void An_online_meeting_with_no_link_is_flagged_and_one_with_a_link_isnt()
    {
        var flags = Diaries.Check([Event("officer", 11, 0, 30, where: "Online"), Event("zoom", 14, 0, 30, where: "Zoom", link: "https://zoom.us/j/1")], Settings, Day, Day);

        Assert.Equal(["officer"], flags.Where(f => f.Kind == DiaryFlagKind.NoJoinLink).Select(f => f.Events[0].Id));
        Assert.Equal("officer is online but has no link to join", flags.Single(f => f.Kind == DiaryFlagKind.NoJoinLink).Text);
    }

    [Fact]
    public void A_meeting_with_nobody_invited_is_flagged_but_never_in_the_family_diary()
    {
        var flags = Diaries.Check([Event("alone", 9, 0, 30, where: "Office", attendees: []), Event("swim", 16, 30, 45, "family", where: "Pool", attendees: [])], Settings, Day, Day);

        Assert.Equal(["alone"], flags.Where(f => f.Kind == DiaryFlagKind.NoOneInvited).Select(f => f.Events[0].Id));
    }

    [Fact]
    public void Back_to_back_visits_in_different_places_have_no_time_to_travel()
    {
        var flags = Diaries.Check([Event("leeds", 9, 0, 60, where: "Leeds"), Event("harrogate", 10, 0, 45, where: "Harrogate"), Event("same", 11, 0, 30, where: "Harrogate"),
            Event("later", 13, 0, 30, where: "York")], Settings, Day, Day);

        var travel = flags.Where(f => f.Kind == DiaryFlagKind.NoTravelTime).ToList();
        // The second Harrogate meeting is in the same place, and York is an hour and a half later: neither is flagged.
        Assert.Equal(["No time to get from Leeds to Harrogate"], travel.Select(f => f.Text));
    }

    [Fact]
    public void A_meeting_with_people_and_no_notes_has_no_agenda_and_that_is_not_serious()
    {
        var flag = Assert.Single(Diaries.Check([Event("sync", 9, 0, 30, link: "https://zoom.us/j/1", notes: null)], Settings, Day, Day));

        Assert.Equal(DiaryFlagKind.NoAgenda, flag.Kind);
        Assert.False(flag.Serious);
    }

    [Fact]
    public void Only_the_days_asked_for_are_checked_soonest_first()
    {
        var flags = Diaries.Check([Event("later", 11, 0, 30, where: "Online", on: Day.AddDays(3)), Event("sooner", 11, 0, 30, where: "Online", on: Day.AddDays(1)),
            Event("past", 11, 0, 30, where: "Online", on: Day.AddDays(-1))], Settings, Day, Day.AddDays(14));

        Assert.Equal(["sooner", "later"], flags.Where(f => f.Kind == DiaryFlagKind.NoJoinLink).Select(f => f.Events[0].Id));
    }

    [Fact]
    public void Times_show_in_the_diaries_zone_first_then_the_assistants()
    {
        Assert.Equal("11:00 UK · 13:00 SAST", Diaries.Both(Day, new TimeOnly(11, 0), Settings));
        Assert.Equal("11:00 UK · 12:00 SAST", Diaries.Both(SummerDay, new TimeOnly(11, 0), Settings));
        Assert.Equal("11:00 UK", Diaries.Both(Day, new TimeOnly(11, 0), Settings with { MyZone = "Europe/London" }));
    }

    [Fact]
    public void The_working_window_is_one_to_five_SAST_in_winter_and_moves_with_UK_summer_time()
    {
        Assert.Equal("Your hours today: 11:00 to 15:00 UK (13:00 to 17:00 SAST)", Diaries.WorkingHours(Day, Settings));
        Assert.Equal("Your hours today: 11:00 to 15:00 UK (12:00 to 16:00 SAST)", Diaries.WorkingHours(SummerDay, Settings));
    }

    [Fact]
    public void A_zone_has_a_short_name()
    {
        Assert.Equal("UK", Diaries.Label("Europe/London"));
        Assert.Equal("SAST", Diaries.Label("Africa/Johannesburg"));
        Assert.Equal("Los Angeles", Diaries.Label("America/Los_Angeles"));
    }
    [Fact]
    public void A_new_install_keeps_the_diaries_and_the_day_in_this_pcs_zone()
    {
        var settings = new DiarySettings();

        Assert.Equal(TimeZones.Pc, settings.TheirZone);
        Assert.Equal(TimeZones.Pc, settings.MyZone);
        Assert.Equal((new TimeOnly(8, 0), new TimeOnly(17, 0)), (settings.WorkStart, settings.WorkEnd));
        Assert.Contains(ZoneChoices.Zones, z => z.Id == TimeZones.Pc);
        Assert.Equal(TimeZones.Pc, new DiaryAnswers().Zone);
    }

    [Fact]
    public void An_event_reminder_runs_on_the_pcs_clock_not_the_diaries()
    {
        var meeting = new CalendarEvent { Id = "m", Title = "Board", Date = new DateOnly(2026, 12, 14), Start = new TimeOnly(23, 0) };

        var moved = Assert.Single(Reminders.InPcTime([meeting], "Europe/London", "Africa/Johannesburg"));
        var same = Assert.Single(Reminders.InPcTime([meeting], "Africa/Johannesburg", "Africa/Johannesburg"));

        Assert.Equal((new DateOnly(2026, 12, 15), new TimeOnly(1, 0)), (moved.Date, moved.Start));
        Assert.Same(meeting, same);
    }
}

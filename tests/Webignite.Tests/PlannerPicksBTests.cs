using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Family;
using Webignite.Core.Layout;
using Webignite.Core.Renewals;
using Webignite.Core.Travel;

namespace Webignite.Tests;

/// <summary>The Planner picks: renewals, travel profiles, time zones, school calendars and kit lists.</summary>
public sealed class PlannerPicksBTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);

    private static Renewal Insurance(int inDays, IReadOnlyList<int>? days = null) => new()
    {
        Id = "r1", Name = "Car insurance", Kind = RenewalKind.CarInsurance, RenewsOn = Today.AddDays(inDays), For = "sam", Cost = 612.40m, Provider = "Direct Line",
        RemindDays = days,
    };

    // Renewals

    [Fact]
    public void Household_renewals_are_reminded_30_and_7_days_before_and_a_passport_six_months_before()
    {
        Assert.Equal([30, 7], RenewalRules.ReminderDays(Insurance(40)));
        Assert.Equal([RenewalRules.PassportDays, 30], RenewalRules.ReminderDays(Insurance(40) with { Kind = RenewalKind.Passport }));
        Assert.Equal([60, 14], RenewalRules.ReminderDays(Insurance(40, [14, 60])));
        // The website kinds keep their one reminder.
        Assert.Equal([30], RenewalRules.ReminderDays(Insurance(40) with { Kind = RenewalKind.Domain }));
    }

    [Theory]
    [InlineData(40, null)]
    [InlineData(30, "renewal:r1:2026-12-30:30")]
    [InlineData(8, "renewal:r1:2026-12-08:30")]
    [InlineData(7, "renewal:r1:2026-12-07:7")]
    [InlineData(0, "renewal:r1:2026-11-30:7")]
    [InlineData(-2, "renewal:r1:2026-11-28:late")]
    public void Each_reminder_has_its_own_key_so_it_is_told_once(int inDays, string? key)
    {
        var due = RenewalRules.RemindersDue([Insurance(inDays)], Today);
        if (key is null)
            Assert.Empty(due);
        else
            Assert.Equal(key, Assert.Single(due).Key);
    }

    [Fact]
    public void A_passport_is_reminded_six_months_ahead_and_website_kinds_are_left_alone()
    {
        var passport = Insurance(150) with { Kind = RenewalKind.Passport, Name = "Sam's passport" };
        Assert.Equal(RenewalRules.PassportDays, Assert.Single(RenewalRules.RemindersDue([passport, Insurance(150) with { Id = "d", Kind = RenewalKind.Domain, RemindDaysBefore = 365 }], Today)).Step);
    }

    [Fact]
    public void Renewed_moves_on_a_period_from_the_date_it_was_due_and_a_one_off_stays()
    {
        Assert.Equal(new DateOnly(2027, 11, 28), RenewalRules.Next(Insurance(-2) with { PeriodMonths = 12 }).RenewsOn);
        Assert.Equal(new DateOnly(2036, 12, 2), RenewalRules.Next(Insurance(2) with { PeriodMonths = 120 }).RenewsOn);
        var once = Insurance(2) with { PeriodMonths = 0 };
        Assert.Equal(once, RenewalRules.Next(once));
    }

    [Fact]
    public void Renewals_are_worded_for_whose_they_are_and_whether_they_expire()
    {
        Assert.Equal("Sam's car insurance", RenewalRules.Title(Insurance(5), "Sam"));
        Assert.Equal("Sam's MOT", RenewalRules.Title(Insurance(5) with { Name = "MOT" }, "Sam"));
        Assert.Equal("Car insurance", RenewalRules.Title(Insurance(5), null));
        Assert.Equal("Renews in 5 days", RenewalRules.DueWords(Insurance(5), Today));
        Assert.Equal("Expires tomorrow", RenewalRules.DueWords(Insurance(1) with { Kind = RenewalKind.Passport }, Today));
        Assert.Equal("Was due yesterday", RenewalRules.DueWords(Insurance(-1), Today));
        Assert.Equal("Every 10 years", RenewalRules.Repeats(120));
        Assert.Equal("Once", RenewalRules.Repeats(0));
    }

    [Fact]
    public void A_renewal_makes_a_task_a_week_before_and_an_all_day_diary_entry()
    {
        var task = RenewalRules.MakeTask(Insurance(20), "Sam", Today, DateTimeOffset.UnixEpoch);
        Assert.Equal("Sort the renewal of Sam's car insurance", task.Title);
        Assert.Equal(Today.AddDays(13), task.Due);
        Assert.Equal("sam", task.For);
        Assert.Equal(Today, RenewalRules.MakeTask(Insurance(3), "Sam", Today, DateTimeOffset.UnixEpoch).Due);
        var entry = RenewalRules.ToEvent(Insurance(20), "Sam", "sam");
        Assert.Equal("Renews: Sam's car insurance", entry.Title);
        Assert.Null(entry.Start);
        Assert.Equal(Today.AddDays(20), entry.Date);
    }

    [Fact]
    public void Planner_renewals_are_checked_and_days_read()
    {
        Assert.Empty(RenewalRules.CheckPlanner(Insurance(3) with { PeriodMonths = 0 }));
        Assert.NotEmpty(RenewalRules.CheckPlanner(Insurance(3) with { Name = " " }));
        Assert.Equal([30, 7], RenewalRules.ReadDays("7, 30"));
        Assert.Null(RenewalRules.ReadDays("a week"));
    }

    [Fact]
    public void The_sweep_tells_of_renewals_due_and_names_whose()
    {
        var facts = new SweepFacts { Renewals = [Insurance(6)], People = [new("sam", "Sam", "blue")] };
        var alert = Assert.Single(Sweeps.Check(facts, new DateTimeOffset(Today.ToDateTime(new TimeOnly(9, 0)))), a => a.Kind == AlertKind.Renewal);
        Assert.Equal("Sam's car insurance: renews in 6 days", alert.Title);
        Assert.Equal("r1", Sweeps.Link(alert).Id);
    }

    // Travel profiles

    private static Trip Trip(int startsIn, int days) => new() { Id = "t1", Name = "York", For = "sam", Starts = Today.AddDays(startsIn), Ends = Today.AddDays(startsIn + days) };

    private static TravelProfile Sam(int? expiresIn) => new()
    {
        Id = "p-sam", Name = "Sam", PrincipalId = "sam", For = "sam", PassportExpires = expiresIn is { } d ? Today.AddDays(d) : null, Seat = SeatChoice.Window,
    };

    [Fact]
    public void A_passport_must_run_six_months_past_the_trip_home()
    {
        var trip = Trip(10, 3); // home on 13 December 2026
        Assert.Null(TravelProfiles.Check(Sam(400), trip));
        Assert.Null(TravelProfiles.Check(Sam(null), trip));
        var close = TravelProfiles.Check(Sam(150), trip)!;
        Assert.False(close.BeforeReturn);
        Assert.Contains("within six months", close.Text, StringComparison.Ordinal);
        Assert.True(TravelProfiles.Check(Sam(12), trip)!.BeforeReturn);
        // The edge: six months to the day after coming home is fine; a day short is not.
        Assert.Null(TravelProfiles.Check(Sam(0) with { PassportExpires = new DateOnly(2027, 6, 13) }, trip));
        Assert.NotNull(TravelProfiles.Check(Sam(0) with { PassportExpires = new DateOnly(2027, 6, 12) }, trip));
    }

    [Fact]
    public void A_trip_has_its_person_and_the_travellers_added_and_the_sweep_warns()
    {
        var ella = new TravelProfile { Id = "p-ella", Name = "Ella", PassportExpires = Today.AddDays(12) };
        var trip = Trip(10, 3) with { Travellers = ["p-ella", "p-gone"] };
        Assert.Equal(["Sam", "Ella"], TravelProfiles.OnTrip(trip, [ella, Sam(400)]).Select(p => p.Name));
        var alerts = Sweeps.Check(new SweepFacts { Trips = [trip], Profiles = [ella, Sam(400)] }, new DateTimeOffset(Today.ToDateTime(new TimeOnly(9, 0))));
        var passport = Assert.Single(alerts, a => a.Kind == AlertKind.Passport);
        Assert.Equal("t1", Sweeps.Link(passport).Id);
        Assert.Contains("before York is over", passport.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Numbers_are_shown_masked_and_the_summary_reads_well()
    {
        Assert.Equal("•••••• 345", TravelProfiles.Masked("548812345"));
        Assert.Equal("•••", TravelProfiles.Masked("123"));
        Assert.Equal("", TravelProfiles.Masked(null));
        Assert.Equal("Window seat · passport to Apr 2027", TravelProfiles.Summary(Sam(150)));
        Assert.Equal("Travel/p-sam/passport", TravelProfiles.PassportSecret(Sam(1)));
    }

    [Fact]
    public void A_passport_keeps_a_renewal_in_step()
    {
        var added = Assert.Single(TravelProfiles.WithPassport([], Sam(150), DateTimeOffset.UnixEpoch));
        Assert.Equal((RenewalKind.Passport, Today.AddDays(150), "passport:p-sam", "Sam's passport", "sam"), (added.Kind, added.RenewsOn, added.Source, added.Name, added.For));
        var moved = Assert.Single(TravelProfiles.WithPassport([added], Sam(3000), DateTimeOffset.UnixEpoch));
        Assert.Equal((added.Id, Today.AddDays(3000)), (moved.Id, moved.RenewsOn));
        Assert.Empty(TravelProfiles.WithPassport([moved], Sam(null), DateTimeOffset.UnixEpoch));
        var other = Insurance(5);
        Assert.Same(other, Assert.Single(TravelProfiles.WithPassport([other], Sam(null), DateTimeOffset.UnixEpoch)));
    }

    // Time zones

    private static readonly IReadOnlyDictionary<string, string> Zones =
        TimeZones.ByAttendee([("Jordan Blake", ["jordan@hudson.example"], "America/New_York"), ("Mia Chen", [], "Australia/Sydney"), ("Pat", [], "Not/AZone")]);

    private static CalendarEvent Meeting(DateOnly day, int hour, params string[] who) => new()
    {
        Id = "e1", Title = "Call", Date = day, Start = new TimeOnly(hour, 0), End = new TimeOnly(hour, 30), Attendees = who,
    };

    [Fact]
    public void Zones_are_found_by_iana_name_and_by_windows_id()
    {
        Assert.NotNull(TimeZones.Find("America/New_York"));
        Assert.NotNull(TimeZones.Find("Eastern Standard Time"));
        Assert.NotNull(TimeZones.Find("GMT Standard Time"));
        Assert.Null(TimeZones.Find("Not/AZone"));
        Assert.Null(TimeZones.Find(""));
        Assert.Equal("New York", TimeZones.Label("Eastern Standard Time"));
        Assert.Equal("UK", TimeZones.Label("Europe/London"));
        // A Windows id converts the same as its IANA name.
        Assert.Equal(TimeZones.Convert(Today, new TimeOnly(15, 0), "Europe/London", "America/New_York"),
            TimeZones.Convert(Today, new TimeOnly(15, 0), "GMT Standard Time", "Eastern Standard Time"));
    }

    [Fact]
    public void Times_convert_across_the_clocks_changing_in_one_country_only()
    {
        // Winter: five hours between London and New York.
        Assert.Equal((new TimeOnly(10, 0), 0), TimeZones.Convert(new DateOnly(2026, 12, 1), new TimeOnly(15, 0), "Europe/London", "America/New_York"));
        // America changes on 8 March 2026, the UK on 29 March: four hours between them that fortnight.
        Assert.Equal((new TimeOnly(11, 0), 0), TimeZones.Convert(new DateOnly(2026, 3, 20), new TimeOnly(15, 0), "Europe/London", "America/New_York"));
        // Summer: five again.
        Assert.Equal((new TimeOnly(10, 0), 0), TimeZones.Convert(new DateOnly(2026, 7, 1), new TimeOnly(15, 0), "Europe/London", "America/New_York"));
        // Sydney in December is eleven hours ahead: 16:00 in London is 03:00 there the next day.
        Assert.Equal((new TimeOnly(3, 0), 1), TimeZones.Convert(new DateOnly(2026, 12, 1), new TimeOnly(16, 0), "Europe/London", "Australia/Sydney"));
        // An hour skipped when the clocks go forward is read as the hour after.
        Assert.Equal((new TimeOnly(2, 30), 0), TimeZones.Convert(new DateOnly(2026, 3, 29), new TimeOnly(1, 30), "Europe/London", "Europe/London"));
    }

    [Fact]
    public void A_meeting_shows_both_times_for_someone_abroad()
    {
        var day = new DateOnly(2026, 12, 1);
        Assert.Equal("15:00 UK · 10:00 New York", TimeZones.Both(Meeting(day, 15, "Jordan Blake <jordan@hudson.example>"), "Europe/London", Zones));
        Assert.Equal("15:00 UK · 10:00 New York", TimeZones.Both(Meeting(day, 15, "jordan@hudson.example"), "Europe/London", Zones));
        Assert.Equal("15:00 UK", TimeZones.Both(Meeting(day, 15, "Tom Reid", "Pat"), "Europe/London", Zones));
        Assert.Equal("16:00 UK · 03:00 Sydney (next day)", TimeZones.Both(Meeting(day, 16, "Mia Chen"), "Europe/London", Zones));
        // The zone the invite was sent in counts too.
        Assert.Equal("10:00 New York", TimeZones.Others(Meeting(day, 15) with { TimeZone = "Eastern Standard Time" }, "Europe/London", Zones));
        // One reading the same as the assistant's own zone, already shown, is left out.
        var jo = TimeZones.ByAttendee([("Lerato", [], "Africa/Johannesburg")]);
        Assert.Equal("", TimeZones.Others(Meeting(day, 15, "Lerato"), "Europe/London", jo, "Africa/Johannesburg"));
        Assert.Equal("17:00 SAST", TimeZones.Others(Meeting(day, 15, "Lerato"), "Europe/London", jo));
    }

    [Fact]
    public void A_meeting_outside_eight_to_eight_for_someone_abroad_is_flagged()
    {
        var day = new DateOnly(2026, 12, 1);
        var diaries = new DiarySettings();
        var late = Meeting(day, 16, "Mia Chen") with { Notes = "Agenda", JoinLink = "https://zoom.us/j/1", Location = "Zoom" };
        var flag = Assert.Single(Diaries.Check([late], diaries, day, day, Zones), f => f.Kind == DiaryFlagKind.OutsideTheirHours);
        Assert.Equal("Call is at 03:00 for Mia Chen in Sydney the next day", flag.Text);
        Assert.True(flag.Serious);
        // 10:00 in New York is fine; with no zones known nothing is flagged.
        Assert.DoesNotContain(Diaries.Check([late with { Attendees = ["Jordan Blake"], Start = new TimeOnly(15, 0) }], diaries, day, day, Zones), f => f.Kind == DiaryFlagKind.OutsideTheirHours);
        Assert.DoesNotContain(Diaries.Check([late], diaries, day, day), f => f.Kind == DiaryFlagKind.OutsideTheirHours);
        // In the fortnight the clocks differ, 11:30 in London is 07:30 in New York, flagged; 13:00 in December is 08:00 there, fine.
        var spring = new DateOnly(2026, 3, 20);
        Assert.Contains(Diaries.Check([late with { Date = spring, Start = new TimeOnly(11, 30), End = new TimeOnly(12, 0), Attendees = ["Jordan Blake"] }], diaries, spring, spring, Zones),
            f => f.Kind == DiaryFlagKind.OutsideTheirHours);
        Assert.DoesNotContain(Diaries.Check([late with { Date = day, Start = new TimeOnly(13, 0), End = new TimeOnly(13, 30), Attendees = ["Jordan Blake"] }], diaries, day, day, Zones),
            f => f.Kind == DiaryFlagKind.OutsideTheirHours);
    }

    [Fact]
    public void Outside_their_day_looks_at_the_start_and_the_end()
    {
        Assert.True(TimeZones.OutsideTheirDay(new AbroadTime("Jo", "America/New_York", new TimeOnly(7, 30), new TimeOnly(8, 30), 0)));
        Assert.True(TimeZones.OutsideTheirDay(new AbroadTime("Jo", "America/New_York", new TimeOnly(19, 30), new TimeOnly(20, 30), 0)));
        Assert.False(TimeZones.OutsideTheirDay(new AbroadTime("Jo", "America/New_York", new TimeOnly(8, 0), new TimeOnly(20, 0), 0)));
    }

    // School calendars

    private const string School = """
        BEGIN:VCALENDAR
        VERSION:2.0
        BEGIN:VEVENT
        UID:half-term-1@school.example
        SUMMARY:February half term
        DTSTART;VALUE=DATE:20270215
        DTEND;VALUE=DATE:20270220
        END:VEVENT
        BEGIN:VEVENT
        UID:inset-1@school.example
        SUMMARY:INSET day (school closed to pupils)
        DTSTART;VALUE=DATE:20270104
        DTEND;VALUE=DATE:20270105
        END:VEVENT
        BEGIN:VEVENT
        UID:spring-start@school.example
        SUMMARY:Spring term starts
        DTSTART;VALUE=DATE:20270105
        END:VEVENT
        BEGIN:VEVENT
        UID:summer-start@school.example
        SUMMARY:Summer term begins
        DTSTART:20270419T083000
        END:VEVENT
        BEGIN:VEVENT
        UID:sports@school.example
        SUMMARY:Sports day
        DTSTART;VALUE=DATE:20270610
        END:VEVENT
        BEGIN:VEVENT
        UID:old@school.example
        SUMMARY:October half term
        DTSTART;VALUE=DATE:20261026
        DTEND;VALUE=DATE:20261031
        BEGIN:VALARM
        SUMMARY:Reminder
        END:VALARM
        END:VEVENT
        END:VCALENDAR
        """;

    [Fact]
    public void A_school_calendar_is_read_with_all_day_ends_the_day_before()
    {
        var events = SchoolCalendar.Read(School, TimeZoneInfo.Utc);
        Assert.Equal(6, events.Count);
        var halfTerm = events[0];
        Assert.Equal((new DateOnly(2027, 2, 15), (DateOnly?)new DateOnly(2027, 2, 19)), (halfTerm.Starts, halfTerm.Until));
        Assert.Null(events[1].Until); // one day
        Assert.Equal(new TimeOnly(8, 30), events[3].Time);
        Assert.Equal("October half term", events[5].Title); // the alarm's summary doesn't take its place
    }

    [Theory]
    [InlineData("February half term", FamilyKind.Holiday)]
    [InlineData("INSET day", FamilyKind.Holiday)]
    [InlineData("Staff training day", FamilyKind.Holiday)]
    [InlineData("Christmas holidays", FamilyKind.Holiday)]
    [InlineData("Spring term starts", FamilyKind.Term)]
    [InlineData("Summer term begins", FamilyKind.Term)]
    [InlineData("Last day of autumn term", FamilyKind.Term)]
    [InlineData("Sports day", null)]
    public void School_events_are_sorted_into_holidays_and_terms(string title, FamilyKind? kind) => Assert.Equal(kind, SchoolCalendar.KindOf(title));

    [Fact]
    public void Importing_again_updates_and_never_adds_twice()
    {
        var events = SchoolCalendar.Read(School, TimeZoneInfo.Utc);
        var handWritten = new FamilyDate { Id = "h", Kind = FamilyKind.Term, Title = "Spring term starts", Date = new DateOnly(2027, 1, 5) };
        var first = SchoolCalendar.Merge([handWritten], events, "Ella", Today);
        Assert.Equal((3, 0, 1, 1), (first.Added, first.Updated, first.Same, first.Skipped)); // the October half term is over; the term start was there
        Assert.Equal("Added 3 term dates, 1 already there. 1 other school event left out.", first.Summary);
        Assert.All(first.Dates.Where(d => d.Source is not null), d => Assert.Equal("Ella", d.Who));

        var again = SchoolCalendar.Merge(first.Dates, events, "Ella", Today);
        Assert.Equal((0, 0, 4), (again.Added, again.Updated, again.Same));
        Assert.Equal(first.Dates.Count, again.Dates.Count);

        // The school moves half term: it is updated, not added.
        var moved = SchoolCalendar.Read(School.Replace("20270215", "20270222", StringComparison.Ordinal).Replace("20270220", "20270227", StringComparison.Ordinal), TimeZoneInfo.Utc);
        var third = SchoolCalendar.Merge(again.Dates, moved, "Ella", Today);
        Assert.Equal((0, 1), (third.Added, third.Updated));
        Assert.Contains(third.Dates, d => d.Title == "February half term" && d.Date == new DateOnly(2027, 2, 22) && d.Until == new DateOnly(2027, 2, 26));
    }

    [Fact]
    public void A_calendar_link_may_be_webcal()
    {
        Assert.Equal("https://school.example/terms.ics", SchoolCalendar.Link("webcal://school.example/terms.ics")!.AbsoluteUri);
        Assert.Null(SchoolCalendar.Link("not a link"));
    }

    // Kit lists

    private static readonly FamilyDate Swimming = new() { Id = "swim", Kind = FamilyKind.Club, Title = "Swimming", Who = "Ella", Date = new DateOnly(2026, 11, 4) }; // Wednesdays

    private static KitList SwimKit => new() { Id = "k1", Name = "Swimming kit", Who = "Ella", For = KitFor.Club, ClubId = "swim", Items = ["Costume", "Towel", "Goggles"] };

    [Fact]
    public void A_club_kit_list_shows_on_its_day_with_what_is_left()
    {
        var wednesday = new DateOnly(2026, 12, 2);
        Assert.Empty(KitLists.Today([SwimKit], [Swimming], [], Today)); // Monday
        var due = Assert.Single(KitLists.Today([SwimKit], [Swimming], [], wednesday));
        Assert.Equal("Ella: swimming kit", due.Title);
        var ticked = KitLists.Tick(SwimKit, "Towel", true, [Swimming], wednesday);
        Assert.Equal(["Costume", "Goggles"], Assert.Single(KitLists.Today([ticked], [Swimming], [], wednesday)).Left);
    }

    [Fact]
    public void Ticks_start_again_each_week_and_count_from_the_night_before()
    {
        var tuesday = new DateOnly(2026, 12, 1);
        var ticked = KitLists.Tick(SwimKit, "Towel", true, [Swimming], tuesday);
        Assert.Equal(["Towel"], KitLists.TickedNow(ticked, [Swimming], new DateOnly(2026, 12, 2)));
        Assert.Empty(KitLists.TickedNow(ticked, [Swimming], new DateOnly(2026, 12, 3)));
        Assert.Empty(KitLists.TickedNow(ticked, [Swimming], new DateOnly(2026, 12, 9)));
    }

    [Fact]
    public void Weekday_and_trip_lists_show_on_their_days()
    {
        var pe = new KitList { Id = "k2", Name = "PE kit", Who = "Noah", For = KitFor.Weekday, Day = DayOfWeek.Monday, Items = ["Trainers"] };
        Assert.Equal("Noah: PE kit", Assert.Single(KitLists.Today([pe], [], [], Today)).Title);
        Assert.Empty(KitLists.Today([pe], [], [], Today.AddDays(1)));
        var trip = Trip(2, 2);
        var packing = new KitList { Id = "k3", Name = "Packing for York", For = KitFor.Trip, TripId = "t1", Items = ["Boots"] };
        Assert.Empty(KitLists.Today([packing], [], [trip], Today));
        Assert.Single(KitLists.Today([packing], [], [trip], Today.AddDays(1)));
        Assert.Single(KitLists.Today([packing], [], [trip], Today.AddDays(2)));
        // A trip's ticks last for the trip.
        var ticked = KitLists.Tick(packing, "Boots", true, [], Today);
        Assert.Equal(["Boots"], KitLists.TickedNow(ticked, [], Today.AddDays(30)));
        Assert.Equal(["Costume", "Towel"], KitLists.ReadItems("Costume, Towel\ncostume"));
    }

    // The timer tucked away

    [Fact]
    public void The_timer_is_not_offered_for_a_new_widget()
    {
        Assert.True(MyPages.IsTucked(WidgetKind.Timer));
        Assert.DoesNotContain(BarWidget.Timer, DockBar.Available(new BarLayout([], [])));
    }
}

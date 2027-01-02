using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Layout;
using Webignite.Core.Renewals;

namespace Webignite.Tests;

/// <summary>The Planner picks: renewals, time zones and the timer.</summary>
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
        var diaries = new DiarySettings { TheirZone = "Europe/London", MyZone = "Europe/London" };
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

    // The timer tucked away

    [Fact]
    public void The_timer_is_not_offered_for_a_new_widget()
    {
        Assert.True(MyPages.IsTucked(WidgetKind.Timer));
        Assert.DoesNotContain(BarWidget.Timer, DockBar.Available(new BarLayout([], [])));
    }
}

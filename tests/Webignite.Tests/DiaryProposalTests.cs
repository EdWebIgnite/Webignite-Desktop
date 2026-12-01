using System.Text.Json.Nodes;
using Webignite.Core.Calendar;

namespace Webignite.Tests;

/// <summary>Step 10: changes proposed for diary problems, and Google Calendar's events read, merged and written back.</summary>
public sealed class DiaryProposalTests
{
    private static readonly DateOnly Day = new(2026, 12, 2);
    private static readonly DiarySettings Settings = new() { TravelMinutes = 30 };

    private static CalendarEvent Event(string id, int h, int m, int minutes, string? where = null, string calendar = "sam") => new()
    {
        Id = id, Title = id, Date = Day, Start = new TimeOnly(h, m), End = new TimeOnly(h, m).AddMinutes(minutes), Calendar = calendar,
        Location = where, JoinLink = where is null ? "https://zoom.us/j/1" : null, Attendees = ["someone@example.example"], Notes = "Agenda",
    };

    private static IReadOnlyList<DiaryProposal> Proposals(params CalendarEvent[] events) =>
        DiaryProposals.For(Diaries.Check(events, Settings, Day, Day), events, Settings);

    [Fact]
    public void A_clash_moves_the_later_meeting_to_the_first_free_time_the_same_length()
    {
        var p = Assert.Single(Proposals(Event("Board", 10, 0, 60), Event("Supplier", 10, 30, 30), Event("Lunch", 11, 0, 60)));
        Assert.Equal(DiaryFlagKind.Clash, p.Kind);
        Assert.Equal("Supplier", p.Before.Id);
        Assert.Equal((new TimeOnly(12, 0), new TimeOnly(12, 30)), (p.After.Start!.Value, p.After.End!.Value));
        Assert.Equal("Move Supplier to 12:00 to 12:30, after Board", p.Text);
    }

    [Fact]
    public void No_time_to_travel_moves_the_later_visit_after_the_travel_time()
    {
        var p = Assert.Single(Proposals(Event("Site visit", 9, 0, 60, "Leeds"), Event("Viewing", 10, 10, 60, "York")));
        Assert.Equal(DiaryFlagKind.NoTravelTime, p.Kind);
        Assert.Equal(new TimeOnly(10, 30), p.After.Start);
        Assert.Equal(new TimeOnly(11, 30), p.After.End);
    }

    [Fact]
    public void Nothing_is_proposed_when_there_is_no_room_before_the_day_ends()
    {
        Assert.Empty(Proposals(Event("Late call", 17, 0, 60), Event("Later call", 17, 15, 60)));
    }

    [Fact]
    public void A_missing_link_has_no_proposal()
    {
        var online = Event("Call", 9, 0, 30) with { JoinLink = null, Notes = "Agenda. Join on Teams." };
        Assert.Empty(Proposals(online));
    }

    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    [Fact]
    public void A_google_event_is_read_in_the_diaries_time_with_its_meet_link_and_guests()
    {
        var item = JsonNode.Parse("""
        {"id":"abc","status":"confirmed","summary":"Board","location":"Leeds office","description":"Agenda: budget",
         "start":{"dateTime":"2026-12-02T10:00:00+00:00"},"end":{"dateTime":"2026-12-02T11:00:00+00:00"},
         "hangoutLink":"https://meet.google.com/xyz","attendees":[{"email":"sam@example.example","self":true},{"email":"priya@example.example","displayName":"Priya Shah"}]}
        """);
        var e = GoogleEvents.Read(item, "sam", "sam@example.example", London)!;
        Assert.Equal((Day, new TimeOnly(10, 0), new TimeOnly(11, 0)), (e.Date, e.Start!.Value, e.End!.Value));
        Assert.Equal("https://meet.google.com/xyz", e.JoinLink);
        Assert.Equal(["Priya Shah"], e.Attendees);
        Assert.Equal(("abc", "sam@example.example", "sam"), (e.GoogleId, e.GoogleCalendarId, e.Calendar));
        Assert.Equal(GoogleEvents.LocalId("sam@example.example", "abc"), e.Id);
    }

    [Fact]
    public void A_cancelled_event_is_left_out_and_an_all_day_one_has_no_time()
    {
        Assert.Null(GoogleEvents.Read(JsonNode.Parse("""{"id":"x","status":"cancelled","start":{"date":"2026-12-02"}}"""), "sam", "c", London));
        var allDay = GoogleEvents.Read(JsonNode.Parse("""{"id":"y","summary":"Holiday","start":{"date":"2026-12-02"},"end":{"date":"2026-12-03"}}"""), "sam", "c", London)!;
        Assert.Equal((Day, (TimeOnly?)null), (allDay.Date, allDay.Start));
    }

    [Fact]
    public void Merging_saves_what_was_read_takes_away_what_google_lost_and_leaves_local_events_alone()
    {
        var kept = Event("Local", 9, 0, 30);
        var old = Event("Old", 10, 0, 30) with { Id = "g-old", GoogleId = "old", GoogleCalendarId = "cal" };
        var same = Event("Same", 11, 0, 30) with { Id = "g-same", GoogleId = "same", GoogleCalendarId = "cal", MailId = "mail-1" };
        var readAgain = same with { MailId = null };
        var fresh = Event("New", 12, 0, 30) with { Id = "g-new", GoogleId = "new", GoogleCalendarId = "cal" };

        var (save, remove) = GoogleEvents.Merge([kept, old, same], [readAgain, fresh], "cal", Day, Day);

        Assert.Equal(["g-old"], remove);
        Assert.Equal(["g-new"], save.Select(e => e.Id));
    }

    [Fact]
    public void A_change_is_written_back_in_the_diaries_zone()
    {
        var body = GoogleEvents.Patch(Event("Board", 12, 0, 30), "Europe/London");
        Assert.Equal("2026-12-02T12:00:00", (string?)body["start"]!["dateTime"]);
        Assert.Equal("2026-12-02T12:30:00", (string?)body["end"]!["dateTime"]);
        Assert.Equal("Europe/London", (string?)body["start"]!["timeZone"]);
    }
}

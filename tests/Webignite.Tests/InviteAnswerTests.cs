using System.Text.Json.Nodes;
using MimeKit;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Tests;

/// <summary>Accepting and declining invites: the answer the organiser's calendar reads, and the meeting as Google keeps it.</summary>
public sealed class InviteAnswerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 8, 30, 0, TimeSpan.FromHours(2));
    private static readonly TimeZoneInfo Sast = TimeZones.Find("Africa/Johannesburg")!;

    private const string Invite = """
        BEGIN:VCALENDAR
        METHOD:REQUEST
        BEGIN:VTIMEZONE
        TZID:South Africa Standard Time
        BEGIN:STANDARD
        DTSTART:16010101T000000
        TZOFFSETFROM:+0200
        TZOFFSETTO:+0200
        END:STANDARD
        END:VTIMEZONE
        BEGIN:VEVENT
        ORGANIZER;CN="Naidoo, Thandi":mailto:thandi@karoo.example
        ATTENDEE;ROLE=REQ-PARTICIPANT;PARTSTAT=NEEDS-ACTION;RSVP=TRUE;CN=Sam:mailto:Sam@bosveld.example
        ATTENDEE;CN=Pieter:mailto:pieter@karoo.example
        DESCRIPTION:Private notes about the budget
        RRULE:FREQ=WEEKLY;COUNT=4
        UID:040000008200E00074C5B7101A82E00800000000B0C1D2E3F4A5B6C7D8E9F0A1B2C3D4E5F60718293A4B
        SUMMARY;LANGUAGE=en-ZA:Site handover\, Stellenbosch
        DTSTART;TZID=South Africa Standard Time:20261110T140000
        DTEND;TZID=South Africa Standard Time:20261110T150000
        SEQUENCE:2
        BEGIN:VALARM
        TRIGGER:-PT15M
        DESCRIPTION:Reminder
        END:VALARM
        END:VEVENT
        END:VCALENDAR
        """;

    private static string Unfold(string calendar) => calendar.Replace("\r\n ", "", StringComparison.Ordinal);

    [Theory]
    [InlineData(InviteAnswer.Accepted, "ACCEPTED", "Accepted: Site handover, Stellenbosch")]
    [InlineData(InviteAnswer.Maybe, "TENTATIVE", "Maybe: Site handover, Stellenbosch")]
    [InlineData(InviteAnswer.Declined, "DECLINED", "Declined: Site handover, Stellenbosch")]
    public void An_answer_names_the_meeting_and_who_answers_and_nothing_else(InviteAnswer answer, string state, string subject)
    {
        var reply = InviteAnswers.Reply(Invite, ["accounts@bosveld.example", "sam@bosveld.example"], "accounts@bosveld.example", "Sam \"the\" Botha", answer, Now)!;
        Assert.Equal(new MailPerson("Naidoo, Thandi", "thandi@karoo.example"), reply.To);
        Assert.Equal(subject, reply.Subject);
        var lines = Unfold(reply.Calendar).Split("\r\n");
        Assert.Contains("METHOD:REPLY", lines);
        Assert.Contains("UID:040000008200E00074C5B7101A82E00800000000B0C1D2E3F4A5B6C7D8E9F0A1B2C3D4E5F60718293A4B", lines);
        Assert.Contains("SEQUENCE:2", lines);
        Assert.Contains("DTSTART;TZID=South Africa Standard Time:20261110T140000", lines);
        Assert.Contains("DTSTAMP:20261102T063000Z", lines);
        // The address that was invited answers, not the mailbox the mail happened to land in.
        Assert.Contains($"ATTENDEE;CN=\"Sam the Botha\";PARTSTAT={state}:mailto:Sam@bosveld.example", lines);
        Assert.Contains("TZID:South Africa Standard Time", lines);
        Assert.DoesNotContain("budget", reply.Calendar, StringComparison.Ordinal);
        Assert.DoesNotContain("pieter", reply.Calendar, StringComparison.Ordinal);
        Assert.DoesNotContain("VALARM", reply.Calendar, StringComparison.Ordinal);
        Assert.All(reply.Calendar.Split("\r\n"), l => Assert.True(System.Text.Encoding.UTF8.GetByteCount(l) <= 75, l));
    }

    [Fact]
    public void Only_someone_elses_invite_can_be_answered()
    {
        InviteReply? Of(string invite) => InviteAnswers.Reply(invite, ["sam@bosveld.example"], "sam@bosveld.example", "Sam", InviteAnswer.Accepted, Now);
        Assert.NotNull(Of(Invite));
        Assert.Null(Of(Invite.Replace("METHOD:REQUEST", "METHOD:CANCEL", StringComparison.Ordinal)));
        Assert.Null(Of(Invite.Replace("METHOD:REQUEST", "METHOD:PUBLISH", StringComparison.Ordinal)));
        Assert.Null(Of(Invite.Replace("thandi@karoo.example", "sam@bosveld.example", StringComparison.Ordinal)));
        Assert.Null(Of(Invite.Replace("ORGANIZER;", "X-NOBODY;", StringComparison.Ordinal)));
        Assert.Null(Of(Invite.Replace("mailto:thandi@karoo.example", "mailto:thandi@karoo.example,all@karoo.example", StringComparison.Ordinal)));
        Assert.Null(Of("Not a calendar"));
        // Invited through a group: the mailbox it came to answers.
        Assert.Contains("mailto:sam@bosveld.example", Unfold(Of(Invite.Replace("Sam@bosveld.example", "team@bosveld.example", StringComparison.Ordinal))!.Calendar), StringComparison.Ordinal);
    }

    [Fact]
    public void An_answer_about_one_date_says_which()
    {
        var one = Invite.Replace("SEQUENCE:2", "RECURRENCE-ID;TZID=South Africa Standard Time:20261117T140000", StringComparison.Ordinal);
        var lines = Unfold(InviteAnswers.Reply(one, [], "sam@bosveld.example", null, InviteAnswer.Declined, Now)!.Calendar).Split("\r\n");
        Assert.Contains("RECURRENCE-ID;TZID=South Africa Standard Time:20261117T140000", lines);
        Assert.Contains("SEQUENCE:0", lines);
        Assert.Contains("ATTENDEE;PARTSTAT=DECLINED:mailto:sam@bosveld.example", lines);
    }

    [Fact]
    public void Someones_answer_is_not_an_invite_to_add()
    {
        var answer = InviteAnswers.Reply(Invite, ["sam@bosveld.example"], "sam@bosveld.example", "Sam", InviteAnswer.Accepted, Now)!;
        Assert.Null(MeetingInvites.InMail(answer.Subject, "Thank you", null, answer.Calendar, new(2026, 11, 2), Sast));
        Assert.Equal("Site handover, Stellenbosch", MeetingInvites.InMail("Invite", "", null, Invite, new(2026, 11, 2), Sast)!.Title);
    }

    [Fact]
    public void An_answer_given_is_remembered_until_a_newer_mail_about_the_meeting()
    {
        var meeting = MeetingInvites.FromCalendar(Invite, Sast)!;
        var answers = InviteAnswers.With([], new InviteAnswered(meeting.InviteId!, null, InviteAnswer.Maybe, Now));
        answers = InviteAnswers.With(answers, new InviteAnswered(meeting.InviteId!, null, InviteAnswer.Accepted, Now.AddHours(1)));
        Assert.Single(answers);
        Assert.Equal(InviteAnswer.Accepted, InviteAnswers.Said(answers, meeting, Now.AddDays(-1)));
        Assert.Null(InviteAnswers.Said(answers, meeting, Now.AddDays(1)));
        Assert.Null(InviteAnswers.Said(answers, meeting with { OneDate = new(2026, 11, 17) }, Now.AddDays(-1)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_mail_carries_the_answer_where_calendars_look_for_it_and_a_draft_keeps_it(bool withFile)
    {
        var account = new MailAccount { Id = "a", DisplayName = "Sam", Address = "sam@bosveld.example", ImapHost = "", SmtpHost = "" };
        var reply = InviteAnswers.Reply(Invite, [account.Address], account.Address, "Sam", InviteAnswer.Accepted, Now)!;
        var mail = new OutgoingMail { AccountId = "a", To = [reply.To], Subject = reply.Subject, Body = reply.Body, CalendarAnswer = reply.Calendar };
        var bytes = MailComposer.ToBytes(MailComposer.Build(mail, account, files: withFile ? [("plan.txt", [1, 2, 3])] : null));

        var message = MailReader.Parse(bytes);
        var forms = Assert.IsType<MultipartAlternative>(message.Body is Multipart { Count: 2 } mixed && withFile ? mixed[0] : message.Body);
        var part = Assert.IsType<TextPart>(forms[^1]);
        Assert.Equal("text/calendar", part.ContentType.MimeType);
        Assert.Equal("REPLY", part.ContentType.Parameters["method"]);
        Assert.Equal(withFile ? 1 : 0, MailReader.Attachments(message).Count);
        Assert.Contains("I'll be there", MailReader.Text(message), StringComparison.Ordinal);

        var again = MailComposer.FromDraft(bytes, account, 4);
        Assert.Contains("PARTSTAT=ACCEPTED", Unfold(again.CalendarAnswer!), StringComparison.Ordinal);
        Assert.Null(MailComposer.FromDraft(MailComposer.ToBytes(MailComposer.Build(mail with { CalendarAnswer = null }, account)), account, 4).CalendarAnswer);
    }

    // Google

    private static CalendarEvent Entry(string? zone = null) => new()
    {
        Id = "e", Title = "Weekly call", Date = new(2026, 11, 10), Start = new(16, 0), End = new(17, 0), TimeZone = zone,
    };

    [Fact]
    public void A_repeating_invite_goes_into_google_once_in_the_zone_it_was_written_in()
    {
        var body = GoogleEvents.Import(Entry("Eastern Standard Time"), "Africa/Johannesburg", "uid-1", "FREQ=WEEKLY;COUNT=4", [new(2026, 11, 17)]);
        Assert.Equal("uid-1", (string?)body["iCalUID"]);
        Assert.Equal("2026-11-10T09:00:00", (string?)body["start"]!["dateTime"]);
        Assert.Equal("America/New_York", (string?)body["start"]!["timeZone"]);
        Assert.Equal(["RRULE:FREQ=WEEKLY;COUNT=4", "EXDATE;TZID=America/New_York:20261117T090000"], body["recurrence"]!.AsArray().Select(r => (string?)r));
        Assert.Null(body["attendees"]);

        var once = GoogleEvents.Import(Entry("Eastern Standard Time"), "Africa/Johannesburg", "uid-1", null, []);
        Assert.Equal("2026-11-10T16:00:00", (string?)once["start"]!["dateTime"]);
        Assert.Null(once["recurrence"]);
    }

    private static JsonObject InGoogle(string status) => (JsonObject)JsonNode.Parse($$"""
        { "id": "g1", "iCalUID": "uid-1", "status": "confirmed", "summary": "Weekly call",
          "start": { "dateTime": "2026-11-10T14:00:00+02:00" }, "end": { "dateTime": "2026-11-10T15:00:00+02:00" },
          "attendees": [ { "email": "thandi@karoo.example", "organizer": true, "responseStatus": "accepted" },
                         { "email": "sam@bosveld.example", "self": true, "responseStatus": "{{status}}" } ] }
        """)!;

    [Fact]
    public void An_answer_changes_only_my_own_place_on_a_meeting_google_has()
    {
        var change = GoogleEvents.Answered(InGoogle("needsAction"), InviteAnswer.Accepted)!;
        Assert.Equal(["accepted", "accepted"], change["attendees"]!.AsArray().Select(a => (string?)a!["responseStatus"]));
        Assert.Equal("declined", (string?)GoogleEvents.Answered(InGoogle("accepted"), InviteAnswer.Declined)!["attendees"]![1]!["responseStatus"]);
        Assert.Null(GoogleEvents.Answered(InGoogle("tentative"), InviteAnswer.Maybe));
        var own = InGoogle("accepted");
        own.Remove("attendees");
        Assert.Null(GoogleEvents.Answered(own, InviteAnswer.Accepted));
        Assert.False(GoogleEvents.IsGuest(own));
    }

    [Fact]
    public void A_meeting_declined_in_google_takes_none_of_the_day_and_others_keep_the_invites_id()
    {
        Assert.Null(GoogleEvents.Read(InGoogle("declined"), "sam", "sam@bosveld.example", Sast));
        Assert.Equal("uid-1", GoogleEvents.Read(InGoogle("tentative"), "sam", "sam@bosveld.example", Sast)!.InviteId);
    }

    [Fact]
    public void A_cancelled_repeating_meeting_stops_and_keeps_the_dates_that_were()
    {
        var item = InGoogle("accepted");
        item["recurrence"] = new JsonArray("RRULE:FREQ=WEEKLY;COUNT=40;BYDAY=TU", "EXDATE;TZID=Africa/Johannesburg:20261117T140000");
        var stop = GoogleEvents.StopRepeating(item, new(2026, 12, 1), Sast)!;
        Assert.Equal(["RRULE:FREQ=WEEKLY;BYDAY=TU;UNTIL=20261130T215959Z", "EXDATE;TZID=Africa/Johannesburg:20261117T140000"], stop["recurrence"]!.AsArray().Select(r => (string?)r));
        Assert.Null(GoogleEvents.StopRepeating(item, new(2026, 11, 10), Sast));
        Assert.Null(GoogleEvents.StopRepeating(InGoogle("accepted"), new(2026, 12, 1), Sast));
    }
}

using System.Globalization;
using System.Text.Json.Nodes;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>
/// Accepting, declining and adding an invite from its mail: the answer opens in Mail and nothing happens before it has
/// gone; then the meeting is in the calendar, and in Google for a diary read from there.
/// </summary>
public sealed class InviteAnswerFlowTests : IDisposable
{
    private const string Uid = "handover@karoo.example";
    private static readonly DateOnly Day = DateOnly.FromDateTime(DateTime.Today).AddDays(7);

    private readonly FakeGoogle google = new();
    private OutgoingMail? written;
    private Func<IReadOnlyList<MailPerson>, Task>? gone;
    private Action? undo;

    public void Dispose() => google.Dispose();

    // An Undo in Google is done a moment after the click.
    private static async Task Until(Func<bool> done)
    {
        for (var tries = 0; tries < 200 && !done(); tries++)
            await Task.Delay(10);
        Assert.True(done());
    }

    private AppServices Services(TestApp app, bool withGoogle = true)
    {
        var services = withGoogle ? google.Services(app) : app.Services;
        services.Store.SaveMailAccount(new MailAccount { Id = "sam", DisplayName = "Sam Botha", Address = FakeGoogle.Calendar, ImapHost = "mail.invalid", SmtpHost = "smtp.invalid" });
        services.ShowNote = (_, _, act) => undo = act;
        services.Go.ComposeMailAction = (mail, note, afterSent, _) =>
        {
            Assert.True(note is null or { IsProblem: false });
            (written, gone) = (mail, afterSent);
            return true;
        };
        return services;
    }

    private static string Stamp(DateOnly day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static async Task<MailReaderViewModel> Open(AppServices services, string more = "", string method = "REQUEST", DateOnly? day = null, uint uid = 1)
    {
        var on = Stamp(day ?? Day);
        var calendar = $"BEGIN:VCALENDAR\r\nMETHOD:{method}\r\nBEGIN:VEVENT\r\nUID:{Uid}\r\nORGANIZER;CN=Thandi Naidoo:mailto:thandi@karoo.example\r\nATTENDEE:mailto:{FakeGoogle.Calendar}\r\n"
            + $"SUMMARY:Handover\r\nLOCATION:Stellenbosch\r\nDTSTART;TZID=Africa/Johannesburg:{on}T090000\r\nDTEND;TZID=Africa/Johannesburg:{on}T100000\r\n{more}END:VEVENT\r\nEND:VCALENDAR\r\n";
        var message = new MimeKit.MimeMessage
        {
            Subject = "Handover", MessageId = $"m{uid}@karoo.example", Date = DateTimeOffset.Now.AddHours(-1),
            Body = new MimeKit.MultipartAlternative { new MimeKit.TextPart("plain") { Text = "Join at https://meet.google.com/abc-defg-hij" }, new MimeKit.TextPart("calendar") { Text = calendar } },
        };
        message.From.Add(new MimeKit.MailboxAddress("Thandi Naidoo", "thandi@karoo.example"));
        services.Store.SaveMailBody("sam", "INBOX", uid, Webignite.Mail.MailComposer.ToBytes(message));
        var summary = new MailSummary { AccountId = "sam", Folder = "INBOX", Uid = uid, MessageId = message.MessageId, Date = message.Date, From = new MailPerson("Thandi Naidoo", "thandi@karoo.example"), Subject = "Handover", Seen = true };
        services.Store.SaveMailSummaries([summary]);
        var mail = new MailViewModel(services);
        var reader = new MailReaderViewModel(summary, services.Store.ListMailAccounts()[0], services, mail);
        await reader.Load();
        Assert.True(reader.HasMeeting);
        return reader;
    }

    private static List<CalendarEvent> Kept(AppServices services) => [.. services.Store.ListEvents(Day.AddDays(-30), Day.AddYears(1)).Where(e => e.InviteId == Uid)];

    private static JsonObject AlreadyThere(string status = "needsAction") => new()
    {
        ["id"] = "theirs", ["iCalUID"] = Uid, ["status"] = "confirmed", ["summary"] = "Handover",
        ["start"] = new JsonObject { ["dateTime"] = $"{Day:yyyy-MM-dd}T09:00:00" }, ["end"] = new JsonObject { ["dateTime"] = $"{Day:yyyy-MM-dd}T10:00:00" },
        ["attendees"] = new JsonArray(new JsonObject { ["email"] = "thandi@karoo.example", ["responseStatus"] = "accepted" }, new JsonObject { ["email"] = FakeGoogle.Calendar, ["self"] = true, ["responseStatus"] = status }),
    };

    private string? MyAnswer => (string?)google.Events[0]["attendees"]?[1]?["responseStatus"];

    [Fact]
    public Task Nothing_happens_until_the_answer_has_gone_then_the_meeting_is_in_the_calendar_and_google() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var services = Services(app);
        var reader = await Open(services);
        Assert.True(reader.CanAnswerMeeting);
        Assert.Equal("Answer Thandi Naidoo:", reader.MeetingAnswerText);
        // The invite's own mailbox is Sam's, so it goes in Sam's diary though Annelie's is first.
        Assert.Equal("sam", reader.MeetingDiary!.Key);

        reader.AcceptMeetingCommand.Execute(null);
        Assert.Equal("Accepted: Handover", written!.Subject);
        Assert.Equal("thandi@karoo.example", Assert.Single(written.To).Address);
        Assert.Equal("m1@karoo.example", written.InReplyTo);
        Assert.Contains("PARTSTAT=ACCEPTED", written.CalendarAnswer!.Replace("\r\n ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Empty(Kept(services));
        Assert.Empty(google.Calls);
        Assert.Empty(services.Settings.InvitesAnswered);

        await gone!(written.To);
        var kept = Assert.Single(Kept(services));
        Assert.Equal((Day, new TimeOnly(9, 0), "sam", "g1", "https://meet.google.com/abc-defg-hij"), (kept.Date, kept.Start!.Value, kept.Calendar, kept.GoogleId, kept.JoinLink));
        Assert.Equal("Stellenbosch", (string?)google.Events[0]["location"]);
        Assert.Equal(["GET", "POST import"], google.Calls);
        Assert.StartsWith("In your calendar for", reader.MeetingLead, StringComparison.Ordinal);
        Assert.StartsWith("You accepted this", reader.MeetingAnswerText, StringComparison.Ordinal);

        // Opened again it still knows; a newer mail that moves the meeting asks again.
        Assert.StartsWith("You accepted this", (await Open(services)).MeetingAnswerText, StringComparison.Ordinal);

        undo!();
        await Until(() => Kept(services).Count == 0);
        Assert.Equal("cancelled", (string?)google.Events[0]["status"]);
        Assert.False(reader.MeetingAdded);
        Assert.DoesNotContain(google.Calls, c => c.Contains("telling", StringComparison.Ordinal));
    });

    [Fact]
    public Task A_meeting_google_put_there_itself_is_answered_not_added_again() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var services = Services(app);
        google.Events.Add(AlreadyThere());
        var reader = await Open(services);
        reader.MaybeMeetingCommand.Execute(null);
        await gone!([]);
        Assert.Single(google.Events);
        Assert.Equal("tentative", MyAnswer);
        Assert.Equal("theirs", Assert.Single(Kept(services)).GoogleId);

        reader.DeclineMeetingCommand.Execute(null);
        await gone!([]);
        Assert.Equal("declined", MyAnswer);
        Assert.Empty(Kept(services));
        Assert.Equal("confirmed", (string?)google.Events[0]["status"]);
        Assert.StartsWith("You declined this", reader.MeetingAnswerText, StringComparison.Ordinal);

        undo!();
        await Until(() => Kept(services).Count == 1);
        Assert.Equal("tentative", MyAnswer);
    });

    [Fact]
    public Task Declining_a_meeting_never_added_still_answers_it_in_google() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var services = Services(app);
        google.Events.Add(AlreadyThere());
        var reader = await Open(services);
        reader.DeclineMeetingCommand.Execute(null);
        Assert.Equal("Declined: Handover", written!.Subject);
        await gone!([]);
        Assert.Equal("declined", MyAnswer);
        Assert.Empty(Kept(services));
    });

    [Fact]
    public Task A_repeating_meeting_is_one_entry_in_google_and_each_date_here_and_goes_when_cancelled() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var services = Services(app);
        var reader = await Open(services, "RRULE:FREQ=WEEKLY;COUNT=4\r\n");
        await reader.AddMeetingCommand.ExecuteAsync(null);
        Assert.Equal("RRULE:FREQ=WEEKLY;COUNT=4", (string?)Assert.Single(google.Events)["recurrence"]![0]);
        Assert.Equal([Day, Day.AddDays(7), Day.AddDays(14), Day.AddDays(21)], Kept(services).Select(e => e.Date).Order());

        // One date is called off, then the whole of it.
        var one = await Open(services, $"RECURRENCE-ID;TZID=Africa/Johannesburg:{Stamp(Day.AddDays(7))}T090000\r\n", "CANCEL", Day.AddDays(7), uid: 2);
        Assert.True(one.CanTakeOutMeeting);
        Assert.False(one.CanAnswerMeeting);
        google.Events.AddRange(Enumerable.Range(0, 4).Select(n => new JsonObject { ["id"] = $"g1_{n}", ["status"] = "confirmed" }));
        await one.TakeOutMeetingCommand.ExecuteAsync(null);
        Assert.Equal(3, Kept(services).Count);
        Assert.Contains("GET g1/instances", google.Calls);
        Assert.DoesNotContain("DELETE g1", google.Calls);

        var all = await Open(services, "", "CANCEL", uid: 3);
        await all.TakeOutMeetingCommand.ExecuteAsync(null);
        Assert.Empty(Kept(services));
        Assert.Contains("DELETE g1", google.Calls);
        undo!();
        await Until(() => Kept(services).Count == 3);
        Assert.Equal("confirmed", (string?)google.Events[0]["status"]);
    });

    [Fact]
    public Task With_google_out_of_reach_the_meeting_is_kept_here_and_that_is_said() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var services = Services(app);
        var reader = await Open(services);
        google.Down = true;
        await reader.AddMeetingCommand.ExecuteAsync(null);
        Assert.Null(Assert.Single(Kept(services)).GoogleId);
        Assert.Contains("on this PC only", reader.MeetingMessage, StringComparison.Ordinal);
    });

    [Fact]
    public Task A_moved_meeting_moves_in_google_unless_google_did_it_already() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var services = Services(app);
        await (await Open(services)).AddMeetingCommand.ExecuteAsync(null);
        var moved = await Open(services, day: Day.AddDays(1), uid: 2);
        Assert.True(moved.MeetingHasChanged);
        await moved.MoveMeetingCommand.ExecuteAsync(null);
        Assert.Equal(Day.AddDays(1), Assert.Single(Kept(services)).Date);
        Assert.StartsWith(Day.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), (string?)google.Events[0]["start"]!["dateTime"], StringComparison.Ordinal);

        google.Events[0]["start"]!["dateTime"] = $"{Day.AddDays(2):yyyy-MM-dd}T09:00:00";
        google.Events[0]["end"]!["dateTime"] = $"{Day.AddDays(2):yyyy-MM-dd}T10:00:00";
        google.Calls.Clear();
        var again = await Open(services, day: Day.AddDays(2), uid: 3);
        await again.MoveMeetingCommand.ExecuteAsync(null);
        Assert.Equal(Day.AddDays(2), Assert.Single(Kept(services)).Date);
        Assert.Equal(["GET"], google.Calls);
    });

    [Fact]
    public Task Without_google_an_answer_still_goes_and_the_meeting_is_kept_on_this_pc() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var services = Services(app, withGoogle: false);
        var reader = await Open(services);
        Assert.False(reader.CanPickDiary);
        reader.AcceptMeetingCommand.Execute(null);
        await gone!([]);
        Assert.Single(Kept(services));
        reader.DeclineMeetingCommand.Execute(null);
        await gone!([]);
        Assert.Empty(Kept(services));

        // A meeting that has been is not asked about.
        Assert.False((await Open(services, day: DateOnly.FromDateTime(DateTime.Today).AddDays(-3), uid: 4)).CanAnswerMeeting);
    });
}

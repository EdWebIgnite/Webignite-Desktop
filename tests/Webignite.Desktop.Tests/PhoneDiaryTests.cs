using System.Text.Json.Nodes;
using Webignite.Core.Calendar;
using Webignite.Services;

namespace Webignite.Desktop.Tests;

/// <summary>A meeting kept in Google, changed on the phone: only what was changed there goes to Google.</summary>
public sealed class PhoneDiaryTests : IDisposable
{
    private readonly TestApp app = new();
    private readonly FakeGoogle google = new();

    [Fact]
    public async Task A_meeting_renamed_on_the_phone_keeps_the_notes_written_in_google_since()
    {
        google.Events.Add(new JsonObject { ["id"] = "g1", ["summary"] = "Board", ["description"] = "Newer notes", ["location"] = "New room",
            ["start"] = new JsonObject { ["dateTime"] = "2026-09-21T09:00:00" }, ["end"] = new JsonObject { ["dateTime"] = "2026-09-21T10:00:00" } });
        var services = google.Services(app);
        // As it was read, before the notes and the room were changed in Google.
        var here = services.Store.SaveEvent(new CalendarEvent
        {
            Id = GoogleEvents.LocalId(FakeGoogle.Calendar, "g1"), GoogleId = "g1", GoogleCalendarId = FakeGoogle.Calendar, Calendar = "sam",
            Title = "Board", Notes = "Older notes", Location = "Old room", Date = new DateOnly(2026, 9, 21), Start = new TimeOnly(9, 0), End = new TimeOnly(10, 0),
        });

        Assert.Null(await ((IPhoneDiary)services.GoogleDiaries).ChangeAsync(here with { Title = "Board meeting" }));

        Assert.Equal("Board meeting", (string?)google.Events[0]["summary"]);
        Assert.Equal("Newer notes", (string?)google.Events[0]["description"]);
        Assert.Equal("New room", (string?)google.Events[0]["location"]);
        Assert.Equal("Board meeting", services.Store.GetEvent(here.Id)!.Title);
    }

    public void Dispose()
    {
        google.Dispose();
        app.Dispose();
    }
}

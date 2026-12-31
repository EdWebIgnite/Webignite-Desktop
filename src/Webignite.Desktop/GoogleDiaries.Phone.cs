using Webignite.Core.Calendar;
using Webignite.Services;
using Webignite.Services.Google;
using Webignite.Xero;

namespace Webignite.Desktop;

// Calendar changes made on my phone (PhoneChangesTaker): in Google first for an entry read from there, whose guests Google
// tells, then here. The person did it on the phone, with its own Undo, so nothing is offered here.
public sealed partial class GoogleDiaries : IPhoneDiary
{
    // My own diary: the first that isn't the family's, one kept in Google before one that's only on this PC.
    private DiaryCalendar? Mine => services.Settings.Diaries.Calendars.Where(c => !c.Family).OrderBy(c => c.GoogleId is { Length: > 0 } ? 0 : 1).FirstOrDefault();

    string? IPhoneDiary.Diary => Mine?.Key;

    async Task<(CalendarEvent? Added, string? Problem)> IPhoneDiary.AddAsync(CalendarEvent entry)
    {
        var saved = entry;
        if (IsOn && services.Settings.Diaries.Calendars.FirstOrDefault(c => c.Key == entry.Calendar)?.GoogleId is { Length: > 0 } calendar && services.Google is { } google)
        {
            var problem = await InGoogleAsync("Adding an entry from the phone in Google", async () =>
            {
                // Under the phone's own id where Google takes it: asked again after an answer that never came, it is still one entry.
                var fields = GoogleEvents.New(entry, services.Settings.Diaries.TheirZone, []);
                var reply = GoogleEvents.CanBeId(entry.Id)
                    ? await google.InsertEventOnceAsync(calendar, entry.Id, fields, CancellationToken.None)
                    : await google.InsertEventAsync(calendar, fields, CancellationToken.None);
                if ((string?)reply["id"] is { Length: > 0 } googleId)
                    saved = entry with { Id = GoogleEvents.LocalId(calendar, googleId), GoogleId = googleId, GoogleCalendarId = calendar };
            });
            if (problem is not null)
                return (null, problem);
        }
        return (services.Store.SaveEvent(saved), null);
    }

    async Task<string?> IPhoneDiary.ChangeAsync(CalendarEvent changed)
    {
        if (changed.GoogleId is { } googleId && changed.GoogleCalendarId is { } calendar)
        {
            if (services.Google is not { HasSavedSignIn: true } google)
                return "It's in Google Calendar, and Google isn't connected on the PC.";
            // Only what was changed goes, as on the PC: its title, place or notes may have been changed there since the last read.
            var zone = services.Settings.Diaries.TheirZone;
            var fields = services.Store.GetEvent(changed.Id) is { } was ? GoogleEvents.Patch(was, changed, zone) : GoogleEvents.Patch(changed, zone);
            if (fields is not null && await InGoogleAsync("Changing an entry from the phone in Google",
                    () => google.PatchEventAsync(calendar, googleId, fields, CancellationToken.None)) is { } problem)
                return problem;
        }
        services.Store.SaveEvent(changed);
        // Its other days moved with it in Google: read again so they show where they are now.
        if (changed.Span is not null)
            lastRead = DateTimeOffset.MinValue;
        return null;
    }

    async Task<string?> IPhoneDiary.DeleteAsync(CalendarEvent entry)
    {
        if (entry.GoogleId is { } googleId && entry.GoogleCalendarId is { } calendar)
        {
            if (services.Google is not { HasSavedSignIn: true } google)
                return "It's in Google Calendar, and Google isn't connected on the PC.";
            if (await InGoogleAsync("Deleting an entry from the phone in Google", () => google.DeleteEventAsync(calendar, googleId, CancellationToken.None)) is { } problem)
                return problem;
            if (entry.Span is not null)
                lastRead = DateTimeOffset.MinValue;
        }
        services.Store.DeleteEvent(entry.Id);
        return null;
    }

    /// <summary>The calendar changed here from the phone: the pages that show it read again.</summary>
    internal void ChangedFromPhone() => Changed?.Invoke();

    // Google saying no is an answer for the phone; not reaching it is for later, so that goes on out.
    private static async Task<string?> InGoogleAsync(string what, Func<Task> work)
    {
        try
        {
            await work();
            return null;
        }
        catch (Exception e) when (e is GoogleCalendarException or XeroException)
        {
            Webignite.Data.AppLog.Write(what, e);
            return e.Message;
        }
    }
}

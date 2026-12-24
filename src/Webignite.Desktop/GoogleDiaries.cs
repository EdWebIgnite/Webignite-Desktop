using Webignite.Core.Calendar;
using Webignite.Services.Google;

namespace Webignite.Desktop;

/// <summary>
/// The diaries read from Google Calendar: each diary given a Google calendar (Settings, Diaries and hours) is read
/// into the Calendar every 15 minutes, a week back and four weeks ahead, and a change the person clicks (a
/// proposal on Overview, <see cref="DiaryProposals"/>) is written back to Google with Undo, as are new entries the
/// person clicks for (Plan my day's task blocks, Find a time's Book this, <see cref="AddAsync"/>, and meetings from
/// invites, <see cref="PutInviteAsync"/>). Nothing else is ever written to Google. Off in the demo, whose diaries stay on this PC.
/// </summary>
public sealed partial class GoogleDiaries(AppServices services)
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);
    public const int DaysBack = 7, DaysAhead = 28;

    private DateTimeOffset lastRead = DateTimeOffset.MinValue;
    private Task? reading;

    /// <summary>When the diaries were last read, and what was wrong if that failed.</summary>
    public DateTimeOffset? LastRead { get; private set; }
    public string? Problem { get; private set; }

    /// <summary>The diaries changed: the Calendar, Overview and My day show them again.</summary>
    public event Action? Changed;

    /// <summary>Whether any diary is read from Google and the sign-in is there.</summary>
    public bool IsOn => !services.IsDemo && services.Google is { HasSavedSignIn: true } && services.Settings.Diaries.Calendars.Any(c => c.GoogleId is { Length: > 0 });

    /// <summary>The minute's look: reads every 15 minutes, one read at a time.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (!IsOn || now - lastRead < Every || reading is { IsCompleted: false })
            return;
        lastRead = now;
        reading = ReadAsync(CancellationToken.None);
        reading.Forget("Reading the diaries from Google");
    }

    /// <summary>Reads every diary given a Google calendar now. Returns a problem to show, or null.</summary>
    public async Task<string?> ReadAsync(CancellationToken cancel)
    {
        if (services.Google is not { } google)
            return "Connect Google first.";
        var settings = services.Settings.Diaries;
        var zone = Zone(settings.TheirZone);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (from, to) = (today.AddDays(-DaysBack), today.AddDays(DaysAhead));
        try
        {
            foreach (var diary in settings.Calendars.Where(c => c.GoogleId is { Length: > 0 }))
            {
                var items = await google.EventsAsync(diary.GoogleId!, new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue)), new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue)), cancel);
                var read = items.SelectMany(i => GoogleEvents.ReadDays(i, diary.Key, diary.GoogleId!, zone, from, to)).ToList();
                var (save, remove) = GoogleEvents.Merge(services.Store.ListEvents(from, to), read, diary.GoogleId!, from, to);
                foreach (var e in save)
                    services.Store.SaveEvent(e);
                foreach (var id in remove)
                    services.Store.DeleteEvent(id);
            }
            LastRead = DateTimeOffset.Now;
            Problem = null;
        }
        catch (Exception e) when (e is GoogleCalendarException or HttpRequestException or Webignite.Xero.XeroException)
        {
            Problem = e is HttpRequestException ? "Google couldn't be reached. It will try again in 15 minutes." : e.Message;
            Webignite.Data.AppLog.Write("Reading the diaries from Google", e);
        }
        Changed?.Invoke();
        return Problem;
    }

    /// <summary>
    /// Makes a proposed change: in Google first for an event read from there, then here, and offers Undo, which puts
    /// it back the same way. Returns a problem to show, or null when it is done.
    /// </summary>
    public async Task<string?> MakeAsync(DiaryProposal proposal)
    {
        if (await WriteAsync(proposal.After) is { } problem)
            return problem;
        var told = DiaryProposals.GuestsTold(proposal.Before) is null ? "" : ". Its guests were told; Undo tells them again";
        services.OfferUndo(proposal.Text.Replace("Move ", "Moved ", StringComparison.Ordinal) + told, () =>
            WriteAsync(proposal.Before).Forget("Putting the meeting back", tell: true));
        return null;
    }

    /// <summary>
    /// Adds new entries the person clicked for: in Google first for a diary read from there (inviting these addresses),
    /// then here, with one Undo that takes them all out again the same way. Returns what was made and a problem to
    /// show, or null; when one can't go to Google, those added before it stay and can be undone.
    /// </summary>
    public async Task<(IReadOnlyList<CalendarEvent> Made, string? Problem)> AddAsync(IReadOnlyList<CalendarEvent> entries, IReadOnlyList<string> invite, string undoText, Action? undone = null)
    {
        var made = new List<CalendarEvent>();
        string? problem = null;
        var settings = services.Settings.Diaries;
        foreach (var entry in entries)
        {
            var saved = entry;
            if (IsOn && settings.Calendars.FirstOrDefault(c => c.Key == entry.Calendar)?.GoogleId is { Length: > 0 } calendar && services.Google is { } google)
            {
                try
                {
                    var reply = await google.InsertEventAsync(calendar, GoogleEvents.New(entry, settings.TheirZone, invite), CancellationToken.None);
                    if ((string?)reply["id"] is { Length: > 0 } googleId)
                        saved = entry with { Id = GoogleEvents.LocalId(calendar, googleId), GoogleId = googleId, GoogleCalendarId = calendar };
                }
                catch (Exception e) when (e is GoogleCalendarException or HttpRequestException or Webignite.Xero.XeroException)
                {
                    Webignite.Data.AppLog.Write("Adding an entry in Google", e);
                    problem = e is HttpRequestException ? "Google couldn't be reached, so the rest weren't added." : e.Message;
                    break;
                }
            }
            services.Store.SaveEvent(saved);
            made.Add(saved);
        }
        if (made.Count > 0)
        {
            Changed?.Invoke();
            services.AreasChanged?.Invoke(["calendar"]);
            services.OfferUndo(undoText, () => RemoveAsync(made, undone).Forget("Taking entries out of the diary again", tell: true));
        }
        return (made, problem);
    }

    /// <summary>Takes entries just added out again (the Undo of <see cref="AddAsync"/>): from Google too for those put there.</summary>
    public async Task RemoveAsync(IReadOnlyList<CalendarEvent> entries, Action? undone = null)
    {
        foreach (var entry in entries)
        {
            if (entry.GoogleId is { } googleId && entry.GoogleCalendarId is { } calendar && services.Google is { HasSavedSignIn: true } google)
                await google.DeleteEventAsync(calendar, googleId, CancellationToken.None);
            services.Store.DeleteEvent(entry.Id);
        }
        undone?.Invoke();
        Changed?.Invoke();
        services.AreasChanged?.Invoke(["calendar"]);
    }

    private async Task<string?> WriteAsync(CalendarEvent changed)
    {
        if (changed.GoogleId is { } googleId && changed.GoogleCalendarId is { } calendar)
        {
            if (services.Google is not { HasSavedSignIn: true } google)
                return "This meeting is in Google Calendar. Connect Google in Settings, Diaries and hours to change it.";
            try
            {
                await google.PatchEventAsync(calendar, googleId, GoogleEvents.Patch(changed, services.Settings.Diaries.TheirZone), CancellationToken.None);
            }
            catch (Exception e) when (e is GoogleCalendarException or HttpRequestException or Webignite.Xero.XeroException)
            {
                Webignite.Data.AppLog.Write("Changing a meeting in Google", e);
                return e is HttpRequestException ? "Google couldn't be reached, so nothing was changed." : e.Message;
            }
        }
        services.Store.SaveEvent(changed);
        // Its other days moved with it in Google: read again so they show where they are now.
        if (changed.Span is not null)
            lastRead = DateTimeOffset.MinValue;
        Changed?.Invoke();
        return null;
    }

    private static TimeZoneInfo Zone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Local;
        }
    }
}

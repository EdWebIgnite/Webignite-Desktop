using Webignite.Core.Calendar;
using Webignite.Services.Google;

namespace Webignite.Desktop;

/// <summary>
/// The diaries read from Google Calendar: each diary given a Google calendar (Settings, Diaries and hours) is read
/// into the Calendar every 15 minutes, a week back and four weeks ahead, six months ahead every three hours, and any other days
/// when they are looked at (<see cref="LookAt"/>). A change the person clicks (a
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

    /// <summary>How often the months ahead are read, not only the weeks that change most.</summary>
    private static readonly TimeSpan FarEvery = TimeSpan.FromHours(3);
    private DateTimeOffset lastFar = DateTimeOffset.MinValue;

    // Days outside the usual read, looked at on a page: when each stretch was last read.
    private readonly Dictionary<(DateOnly, DateOnly), DateTimeOffset> lookedAt = [];

    /// <summary>The last day read this time Ignis is open; the four weeks until the first read is done.</summary>
    public DateOnly ReadTo { get; private set; } = DateOnly.FromDateTime(DateTime.Today).AddDays(DaysAhead);

    /// <summary>When the diaries were last read, and what was wrong if that failed.</summary>
    public DateTimeOffset? LastRead { get; private set; }
    public string? Problem { get; private set; }

    /// <summary>The diaries changed: the Calendar, Overview and My day show them again.</summary>
    public event Action? Changed;

    /// <summary>Whether any diary is read from Google and the sign-in is there.</summary>
    public bool IsOn => !services.IsDemo && services.Google is { HasSavedSignIn: true } && services.Settings.Diaries.Calendars.Any(c => c.GoogleId is { Length: > 0 });

    // A diary kept in Google while Google isn't connected on this PC: what is added there would never reach it.
    private bool IsCutOff(DiaryCalendar? diary) => !services.IsDemo && diary?.GoogleId is { Length: > 0 } && services.Google is not { HasSavedSignIn: true };

    /// <summary>The minute's look: reads every 15 minutes, one read at a time.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (!IsOn || now - lastRead < Every || reading is { IsCompleted: false })
            return;
        lastRead = now;
        reading = Tick(now - lastFar >= FarEvery, now);
        reading.Forget("Reading the diaries from Google");
    }

    private async Task Tick(bool far, DateTimeOffset now)
    {
        if (await ReadAsync(CancellationToken.None, far ? DateOnly.FromDateTime(DateTime.Today).AddMonths(InviteRepeats.MonthsAhead) : null) is null && far)
            lastFar = now;
    }

    /// <summary>
    /// Days a page is showing: read now when they lie outside what is read by itself, once every 15 minutes at most. The page
    /// shows them when <see cref="Changed"/> says so.
    /// </summary>
    public void LookAt(DateOnly from, DateOnly to)
    {
        if (!IsOn || (from >= DateOnly.FromDateTime(DateTime.Today).AddDays(-DaysBack) && to <= ReadTo)
            || (lookedAt.TryGetValue((from, to), out var last) && DateTimeOffset.Now - last < Every))
            return;
        lookedAt[(from, to)] = DateTimeOffset.Now;
        ReadBetweenAsync(from, to, CancellationToken.None).Forget("Reading other days of the diaries from Google");
    }

    /// <summary>Reads every diary given a Google calendar now, a week back to four weeks ahead or as far as is asked. Returns a problem to show, or null.</summary>
    public async Task<string?> ReadAsync(CancellationToken cancel, DateOnly? upTo = null)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var to = upTo is { } far && far > today.AddDays(DaysAhead) ? far : today.AddDays(DaysAhead);
        ForgetUnlinked();
        var problem = await ReadBetweenAsync(today.AddDays(-DaysBack), to, cancel);
        if (problem is null && to > ReadTo)
            ReadTo = to;
        return problem;
    }

    /// <summary>
    /// Meetings of a Google calendar no diary is read from any more go, from a week back on: they would stay as they were for
    /// good. Older ones stay, as a record.
    /// </summary>
    public void ForgetUnlinked()
    {
        var read = services.Settings.Diaries.Calendars.Select(c => c.GoogleId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var gone = services.Store.ListEvents(DateOnly.FromDateTime(DateTime.Today).AddDays(-DaysBack), DateOnly.MaxValue)
            .Where(e => e.GoogleCalendarId is { } calendar && !read.Contains(calendar)).ToList();
        foreach (var e in gone)
            services.Store.DeleteEvent(e.Id);
        if (gone.Count > 0)
            Changed?.Invoke();
    }

    private async Task<string?> ReadBetweenAsync(DateOnly from, DateOnly to, CancellationToken cancel)
    {
        if (services.Google is not { } google)
            return "Connect Google first.";
        var settings = services.Settings.Diaries;
        var zone = Zone(settings.TheirZone);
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
        catch (Exception e) when (IsGoogles(e) && !cancel.IsCancellationRequested)
        {
            Problem = Unreached(e) ? "Google couldn't be reached. It will try again in 15 minutes." : e.Message;
            Webignite.Data.AppLog.Write("Reading the diaries from Google", e);
        }
        Changed?.Invoke();
        return Problem;
    }

    // What goes wrong on the way to Google and back; an answer that never came ends as a cancelled wait.
    private static bool IsGoogles(Exception e) => e is GoogleCalendarException or HttpRequestException or Webignite.Xero.XeroException or TaskCanceledException;
    private static bool Unreached(Exception e) => e is HttpRequestException or TaskCanceledException;

    /// <summary>
    /// Makes a proposed change: in Google first for an event read from there, then here, and offers Undo, which puts
    /// it back the same way. Returns a problem to show, or null when it is done.
    /// </summary>
    public async Task<string?> MakeAsync(DiaryProposal proposal)
    {
        if (await WriteAsync(proposal.After) is { } problem)
            return problem;
        var told = DiaryProposals.GuestsTold(proposal.Before) is null ? "" : ". Its guests were told; Undo tells them again";
        services.OfferUndo((proposal.Text.StartsWith("Move ", StringComparison.Ordinal) ? "Moved " + proposal.Text[5..] : proposal.Text) + told, () =>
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
            var diary = settings.Calendars.FirstOrDefault(c => c.Key == entry.Calendar);
            if (IsCutOff(diary))
            {
                problem = $"{diary!.Name} is kept in Google Calendar, and Google isn't connected on this PC, so it wasn't added. Connect Google in Settings, Diaries and hours, then try again.";
                break;
            }
            if (IsOn && diary?.GoogleId is { Length: > 0 } calendar && services.Google is { } google)
            {
                try
                {
                    var reply = await google.InsertEventAsync(calendar, GoogleEvents.New(GoogleEvents.WithLink(entry), settings.TheirZone, invite), CancellationToken.None);
                    if ((string?)reply["id"] is { Length: > 0 } googleId)
                        saved = entry with { Id = GoogleEvents.LocalId(calendar, googleId), GoogleId = googleId, GoogleCalendarId = calendar };
                }
                catch (Exception e) when (IsGoogles(e))
                {
                    Webignite.Data.AppLog.Write("Adding an entry in Google", e);
                    problem = !Unreached(e) ? e.Message : made.Count > 0 ? "Google couldn't be reached, so the rest weren't added." : "Google couldn't be reached, so it wasn't added.";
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

    /// <summary>
    /// Takes entries just added out again (the Undo of <see cref="AddAsync"/>): from Google too for those put there. One
    /// that Google won't take out stays here as well; the rest still go, and then that is said.
    /// </summary>
    public async Task RemoveAsync(IReadOnlyList<CalendarEvent> entries, Action? undone = null)
    {
        Exception? stopped = null;
        foreach (var entry in entries)
        {
            try
            {
                if (entry.GoogleId is { } googleId && entry.GoogleCalendarId is { } calendar && services.Google is { HasSavedSignIn: true } google)
                    await google.DeleteEventAsync(calendar, googleId, CancellationToken.None);
                services.Store.DeleteEvent(entry.Id);
            }
            catch (Exception e) when (IsGoogles(e))
            {
                stopped = e;
            }
        }
        if (stopped is null)
            undone?.Invoke();
        Changed?.Invoke();
        services.AreasChanged?.Invoke(["calendar"]);
        if (stopped is not null)
            throw stopped;
    }

    private async Task<string?> WriteAsync(CalendarEvent changed)
    {
        var was = services.Store.GetEvent(changed.Id);
        if (changed.GoogleId is { } googleId && changed.GoogleCalendarId is { } calendar)
        {
            if (services.Google is not { HasSavedSignIn: true } google)
                return "This meeting is in Google Calendar. Connect Google in Settings, Diaries and hours to change it.";
            try
            {
                // Only what is changed here goes: its title, place or notes may have been changed there since the last read.
                var zone = services.Settings.Diaries.TheirZone;
                if ((was is null ? GoogleEvents.Patch(changed, zone) : GoogleEvents.Patch(was, changed, zone)) is { } fields)
                    await google.PatchEventAsync(calendar, googleId, fields, CancellationToken.None);
            }
            catch (Exception e) when (IsGoogles(e))
            {
                Webignite.Data.AppLog.Write("Changing a meeting in Google", e);
                return Unreached(e) ? "Google couldn't be reached, so nothing was changed." : e.Message;
            }
        }
        services.Store.SaveEvent(changed);
        // Its other days moved with it in Google: read again so they show where they are now.
        if (changed.Span is not null || was?.Span is not null)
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

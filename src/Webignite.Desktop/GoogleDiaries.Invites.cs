using System.Text.Json.Nodes;
using Webignite.Core.Calendar;
using Webignite.Services.Google;

namespace Webignite.Desktop;

/// <summary>
/// Meetings from invites in a diary read from Google. Google is asked first what it has of the invite, by the invite's
/// own id: a Gmail mailbox often has it already, and then it is that meeting which is shown and answered. Otherwise a
/// copy of the person's own goes in (a repeating one once, with its rule). Google mails nobody about any of it: the
/// organiser is answered by mail from here.
/// </summary>
public sealed partial class GoogleDiaries
{
    /// <summary>The diary read from this mailbox's own Google calendar, whose id is its address; null when there is none.</summary>
    public DiaryCalendar? OfMailbox(string address) =>
        services.Settings.Diaries.Calendars.FirstOrDefault(c => string.Equals(c.GoogleId, address.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The diary an invite to this mailbox goes in unless another is picked: its own, else the first read from Google, else the first.</summary>
    public DiaryCalendar? ForInvitesTo(string address)
    {
        var diaries = services.Settings.Diaries.Calendars.Where(c => !c.Family).ToList();
        return OfMailbox(address) ?? (IsOn ? diaries.FirstOrDefault(c => c.GoogleId is { Length: > 0 }) : null) ?? diaries.FirstOrDefault();
    }

    /// <summary>
    /// Puts a meeting from a mail in the calendar, in Google too for a diary read from there. When Google can't take it,
    /// it is kept on this PC and that is said. <paramref name="entries"/> is every date of it, the first one first.
    /// </summary>
    /// <param name="everyDate">Whether a repeating one goes in on all its dates; Google works them out from its rule, also one not understood here.</param>
    /// <param name="answer">What the person said to it, put on the meeting when Google has it already; null when they only added it.</param>
    public async Task<(IReadOnlyList<CalendarEvent> Made, string? Note)> PutInviteAsync(MeetingInvite invite, IReadOnlyList<CalendarEvent> entries, DiaryCalendar? diary, InviteAnswer? answer, Action? undone = null, bool everyDate = true)
    {
        var first = entries[0];
        string? note = null;
        if (IsOn && diary?.GoogleId is { Length: > 0 } calendar && services.Google is { } google)
        {
            var taken = false;
            var there = GoogleEvents.WithLink(first);
            try
            {
                var zoneId = services.Settings.Diaries.TheirZone;
                var had = invite.InviteId is { } id ? await StandingAsync(google, calendar, id) : [];
                var meetings = new List<JsonObject>();
                foreach (var one in had)
                    meetings.Add(answer is { } said && GoogleEvents.Answered(one, said) is { } change
                        ? await google.PatchEventAsync(calendar, (string)one["id"]!, change, CancellationToken.None, tell: false) : one);
                if (had.Count == 0)
                    meetings.Add(invite.InviteId is { } uid
                        ? await google.ImportEventAsync(calendar, GoogleEvents.Import(there, zoneId, uid, everyDate ? invite.Repeats : null, invite.LeftOut), CancellationToken.None)
                        : await google.InsertEventAsync(calendar, GoogleEvents.New(there, zoneId, []), CancellationToken.None));
                taken = true;
                var kept = await KeepAsync(google, diary, calendar, meetings, there, invite.OneDate);
                if (kept.Count > 0)
                {
                    if (had.Count == 0)
                        services.OfferUndo($"Added {first.Title} to {diary.Name}", () => UndoAsync(
                        [
                            () => google.DeleteEventAsync(calendar, (string)meetings[0]["id"]!, CancellationToken.None, tell: false),
                            () => Forgotten(kept, undone),
                        ]).Forget("Taking a meeting out of the diary again", tell: true));
                    Told();
                    return (kept, null);
                }
                Told();
                return ([], InGoogleNow);
            }
            catch (Exception e) when (e is GoogleCalendarException or HttpRequestException or Webignite.Xero.XeroException or TaskCanceledException)
            {
                Webignite.Data.AppLog.Write("Putting a meeting in Google", e);
                // Google has it: a copy kept here as well would show twice once Google's is read.
                if (taken)
                    return ([], InGoogleNow);
                note = (e is GoogleCalendarException ? e.Message : "Google couldn't be reached.") + " The meeting is in the calendar on this PC only.";
            }
        }
        else if (IsCutOff(diary))
            note = "Google isn't connected. The meeting is in the calendar on this PC only.";
        // One that has been going for years comes in from today on; Google was given its first date to count from.
        var today = DateOnly.FromDateTime(DateTime.Today);
        bool ToCome(CalendarEvent e) => (e.Span is { } span ? DateOnly.FromDateTime(span.To) : e.Date) >= today;
        var those = everyDate && invite.Repeats is not null && entries.Any(ToCome) ? entries.Where(ToCome) : entries;
        IReadOnlyList<CalendarEvent> made = [.. those.Select(services.Store.SaveEvent)];
        var dates = made.Where(e => e.Span is not { Continues: true }).Select(e => e.Date).Distinct().Count();
        services.OfferUndo(dates > 1 ? $"Added {first.Title} on {dates} dates" : $"Added {first.Title} to the calendar", () => Forgotten(made, undone).Forget("Taking a meeting out again", tell: true));
        Told();
        return (made, note);
    }

    private const string InGoogleNow = "The meeting is in Google Calendar. It shows here the next time your calendar is read.";

    /// <summary>
    /// Takes a meeting from an invite out again, with Undo: it was cancelled, or the person declined it. In Google the
    /// person's answer goes on it where they are on it; a copy of their own goes, a repeating one only from today on.
    /// Returns a problem to show, with nothing changed here, or null.
    /// </summary>
    public async Task<string?> TakeOutInviteAsync(string? inviteId, DateOnly? oneDate, DiaryCalendar? diary, IReadOnlyList<CalendarEvent> entries, bool declined, string undoText, Action? undone = null)
    {
        var back = new List<Func<Task>>();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var calendars = entries.Select(e => e.GoogleCalendarId).Append(declined && IsOn ? diary?.GoogleId : null).Where(c => c is { Length: > 0 }).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (calendars.Count > 0 && services.Google is { HasSavedSignIn: true } google && inviteId is { } uid)
        {
            try
            {
                var zone = Zone(services.Settings.Diaries.TheirZone);
                foreach (var calendar in calendars)
                    foreach (var one in await MeetingsAsync(google, calendar, await StandingAsync(google, calendar, uid), oneDate, zone))
                    {
                        var id = (string)one["id"]!;
                        Task<JsonObject> Change(JsonObject fields) => google.PatchEventAsync(calendar, id, fields, CancellationToken.None, tell: false);
                        if (GoogleEvents.IsGuest(one) && declined)
                        {
                            if (GoogleEvents.Answered(one, InviteAnswer.Declined) is not { } no)
                                continue;
                            await Change(no);
                            back.Add(() => Change(new JsonObject { ["attendees"] = one["attendees"]!.DeepClone() }));
                        }
                        else if (GoogleEvents.StopRepeating(one, today, zone) is { } stop)
                        {
                            await Change(stop);
                            back.Add(() => Change(new JsonObject { ["recurrence"] = one["recurrence"]!.DeepClone() }));
                        }
                        else
                        {
                            await google.DeleteEventAsync(calendar, id, CancellationToken.None, tell: false);
                            back.Add(() => Change(new JsonObject { ["status"] = "confirmed" }));
                        }
                    }
            }
            catch (Exception e) when (e is GoogleCalendarException or HttpRequestException or Webignite.Xero.XeroException or TaskCanceledException)
            {
                Webignite.Data.AppLog.Write("Taking a meeting out of Google", e);
                return (e is GoogleCalendarException ? e.Message : "Google couldn't be reached.") + " The meeting is still in the calendar.";
            }
        }
        await Forgotten(entries);
        if (entries.Count > 0)
            services.OfferUndo(undoText, () => UndoAsync([.. back, () =>
            {
                foreach (var entry in entries)
                    services.Store.SaveEvent(entry);
                undone?.Invoke();
                return Task.CompletedTask;
            }]).Forget("Putting a meeting back in the diary", tell: true));
        return null;
    }

    /// <summary>
    /// Moves a meeting as its new invite says: where Google moved it already, as it does for a Gmail mailbox, that is
    /// taken as it is. Returns a problem to show, or null.
    /// </summary>
    public async Task<string?> MoveInviteAsync(CalendarEvent was, CalendarEvent moved)
    {
        if (was is { GoogleCalendarId: { } calendar, GoogleId: { } id, InviteId: { } uid, Calendar: { } diary } && services.Google is { HasSavedSignIn: true } google)
        {
            try
            {
                var zone = Zone(services.Settings.Diaries.TheirZone);
                var there = (await StandingAsync(google, calendar, uid)).Where(m => (string?)m["id"] == id)
                    .SelectMany(m => GoogleEvents.ReadDays(m, diary, calendar, zone, DateOnly.MinValue, DateOnly.MaxValue)).ToList();
                if (there.Count > 0 && EventDays.Starts(there[0]) == EventDays.Starts(moved) && there[0].Span?.To == moved.Span?.To)
                {
                    foreach (var part in there)
                        services.Store.SaveEvent(part with { MailId = moved.MailId, Customer = moved.Customer, TimeZone = moved.TimeZone, InviteSequence = moved.InviteSequence, InviteStamp = moved.InviteStamp });
                    if (there.Count > 1 || was.Span is not null)
                        lastRead = DateTimeOffset.MinValue;
                    Told();
                    return null;
                }
            }
            catch (Exception e) when (e is GoogleCalendarException or HttpRequestException or Webignite.Xero.XeroException or TaskCanceledException)
            {
                Webignite.Data.AppLog.Write("Asking Google about a moved meeting", e);
                return e is GoogleCalendarException ? e.Message : "Google couldn't be reached, so nothing was changed.";
            }
        }
        var problem = await WriteAsync(moved);
        Told();
        return problem;
    }

    /// <summary>Puts a changed answer on the meeting Google has, for one already in the calendar. What goes wrong is only logged: the organiser has the answer.</summary>
    public async Task AnswerInviteAsync(MeetingInvite invite, DiaryCalendar? diary, InviteAnswer answer)
    {
        if (!IsOn || diary?.GoogleId is not { Length: > 0 } calendar || invite.InviteId is not { } uid || services.Google is not { } google)
            return;
        try
        {
            foreach (var one in await MeetingsAsync(google, calendar, await StandingAsync(google, calendar, uid), invite.OneDate, Zone(services.Settings.Diaries.TheirZone)))
                if (GoogleEvents.Answered(one, answer) is { } change)
                    await google.PatchEventAsync(calendar, (string)one["id"]!, change, CancellationToken.None, tell: false);
        }
        catch (Exception e) when (e is GoogleCalendarException or HttpRequestException or Webignite.Xero.XeroException or TaskCanceledException)
        {
            Webignite.Data.AppLog.Write("Putting an answer on a meeting in Google", e);
        }
    }

    // What Google has of an invite, but for what was cancelled or taken out there.
    private static async Task<IReadOnlyList<JsonObject>> StandingAsync(GoogleCalendarSession google, string calendar, string inviteId) =>
        [.. (await google.InviteAsync(calendar, inviteId, CancellationToken.None)).Where(m => (string?)m["status"] != "cancelled" && (string?)m["id"] is { Length: > 0 })];

    // The meetings an invite is about: the whole of it, or its one date.
    private static async Task<IReadOnlyList<JsonObject>> MeetingsAsync(GoogleCalendarSession google, string calendar, IReadOnlyList<JsonObject> standing, DateOnly? oneDate, TimeZoneInfo zone)
    {
        var whole = standing.Where(m => m["recurringEventId"] is null).ToList();
        if (oneDate is not { } day)
            return whole.Count > 0 ? whole : standing;
        var from = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), zone));
        var dates = new List<JsonObject>();
        foreach (var one in whole)
            dates.AddRange(one["recurrence"] is JsonArray ? await google.DatesAsync(calendar, (string)one["id"]!, from, from.AddDays(1), CancellationToken.None) : [one]);
        return whole.Count > 0 ? dates : standing;
    }

    // Keeps here what Google has of the meeting: each date of a repeating one as far ahead as an invite is added.
    private async Task<IReadOnlyList<CalendarEvent>> KeepAsync(GoogleCalendarSession google, DiaryCalendar diary, string calendar, IReadOnlyList<JsonObject> meetings, CalendarEvent first, DateOnly? oneDate)
    {
        var zone = Zone(services.Settings.Diaries.TheirZone);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (from, starts) = (today.AddDays(-DaysBack), first.Date > today ? first.Date : today);
        var kept = new List<CalendarEvent>();
        foreach (var one in await MeetingsAsync(google, calendar, meetings, oneDate, zone))
        {
            var to = starts.AddMonths(one["recurrence"] is JsonArray rules ? InviteRepeats.Ahead(rules) : InviteRepeats.MonthsAhead);
            IReadOnlyList<JsonObject> dates = one["recurrence"] is JsonArray
                ? await google.DatesAsync(calendar, (string)one["id"]!, new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue)), new DateTimeOffset(to.ToDateTime(TimeOnly.MinValue)), CancellationToken.None) : [one];
            foreach (var entry in dates.SelectMany(d => GoogleEvents.ReadDays(d, diary.Key, calendar, zone, DateOnly.MinValue, DateOnly.MaxValue)))
                kept.Add(services.Store.SaveEvent(entry with
                {
                    MailId = first.MailId, Customer = first.Customer, TimeZone = first.TimeZone, InviteId = first.InviteId ?? entry.InviteId, JoinLink = entry.JoinLink ?? first.JoinLink,
                    InviteSequence = first.InviteSequence ?? entry.InviteSequence, InviteStamp = first.InviteStamp,
                }));
        }
        return [.. kept.OrderBy(e => e.Date)];
    }

    private Task Forgotten(IReadOnlyList<CalendarEvent> entries, Action? undone = null)
    {
        foreach (var entry in entries)
            services.Store.DeleteEvent(entry.Id);
        undone?.Invoke();
        Told();
        return Task.CompletedTask;
    }

    private async Task UndoAsync(IReadOnlyList<Func<Task>> steps)
    {
        foreach (var step in steps)
            await step();
        Told();
    }

    private void Told()
    {
        Changed?.Invoke();
        services.AreasChanged?.Invoke(["calendar"]);
    }
}

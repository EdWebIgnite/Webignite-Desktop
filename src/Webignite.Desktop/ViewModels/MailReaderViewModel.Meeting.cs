using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

// A meeting in the open mail: a calendar invite, or a Teams, Zoom or Meet link. It is shown to check and is only
// written into the calendar when Add to calendar is clicked, or once an answer to the organiser that takes it has gone.
public partial class MailReaderViewModel
{
    private MeetingInvite? meeting;
    private CalendarEvent? addedMeeting;

    // Everything in the calendar from this meeting's invite: more than one when it repeats.
    private IReadOnlyList<CalendarEvent> addedAll = [];

    public bool HasMeeting => meeting is not null;

    /// <summary>Nothing in the mail looked like a meeting, so the bar is offered by a link instead of shown by itself.</summary>
    public bool CanOfferMeeting => meeting is null && IsNotDraft && CanWrite;
    public bool MeetingAdded => addedMeeting is not null;
    public bool MeetingCanBeAdded => HasMeeting && !MeetingAdded && !MeetingCancelled;

    /// <summary>The mail says the meeting is off; what of it is in the calendar can be taken out.</summary>
    public bool MeetingCancelled => meeting is { Cancelled: true };
    public bool CanTakeOutMeeting => MeetingCancelled && MeetingAdded;

    /// <summary>The invite is newer than what is in the calendar and says another day, time or place, or other dates for a repeating one.</summary>
    public bool MeetingHasChanged => Change != InviteChange.None || DatesChanged;

    private InviteChange Change => addedMeeting is { } had && meeting is { } now ? now.ChangeFrom(had, MeetingKey) : InviteChange.None;

    private bool DatesChanged => meeting is { Repeats: not null } now && now.RepeatsChanged(addedAll, MeetingDays, DateOnly.FromDateTime(DateTime.Today), MeetingKey);

    // The dates of a repeating meeting kept in Google are Google's to change; those kept here can be put right from here.
    private bool DatesInGoogle => DatesChanged && addedAll.Any(e => e.GoogleId is not null);

    /// <summary>Whether the button that puts the calendar right is offered.</summary>
    public bool CanMoveMeeting => MeetingHasChanged && !DatesInGoogle;

    // "This meeting changed to Friday, 9 October at 10:00. Your calendar still has ...", by what the newer invite changed.
    private string ChangedText => Change switch
    {
        InviteChange.When => $"This meeting changed to {When(meeting!.Date!.Value, meeting.Start)}. Your calendar still has {When(addedMeeting!.Date, addedMeeting.Start)}.",
        InviteChange.End => $"This meeting now ends {EndText(meeting!.Ends, meeting.End)}. Your calendar still has {EndText(addedMeeting!.Span?.To, addedMeeting.End)}.",
        InviteChange.Place => $"This meeting is now at {meeting!.Location}." + (addedMeeting!.Location is { Length: > 0 } place ? $" Your calendar still has {place}." : " Your calendar has no place for it."),
        _ => "The dates of this repeating meeting changed. Your calendar still has the old ones." + (DatesInGoogle ? " Change them in Google Calendar." : ""),
    };

    // "at 14:00", "on Wednesday, 9 December at 14:00", or "the same day" for a whole day.
    private static string EndText(DateTime? ends, TimeOnly? time) =>
        ends is { } to ? $"on {When(DateOnly.FromDateTime(to), to.TimeOfDay == TimeSpan.Zero ? null : TimeOnly.FromDateTime(to))}" : time is { } t ? $"at {Clock(t)}" : "the same day";

    private static string Clock(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The days a repeating invite would add, this one included; one when it doesn't repeat.</summary>
    private IReadOnlyList<DateOnly> MeetingDays => meeting is { Repeats: { } rule, Date: { } first }
        ? InviteRepeats.Days(rule, first, meeting.LeftOut, DateOnly.FromDateTime(DateTime.Today)) ?? [] : [];

    // Those it is added on: one that began long ago comes in from today on, not with every date it has had.
    private IReadOnlyList<DateOnly> DaysToAdd => MeetingDays.Where(d => d >= DateOnly.FromDateTime(DateTime.Today)).ToList() is { Count: > 0 } ahead ? ahead : MeetingDays;

    // Google works out the dates of any rule, also one not understood here.
    private bool GoogleKnowsDates => meeting?.Repeats is not null && MeetingDays.Count < 2 && services.GoogleDiaries.IsOn && MeetingDiary?.GoogleId is { Length: > 0 };

    public bool MeetingRepeats => MeetingCanBeAdded && (DaysToAdd.Count > 1 || GoogleKnowsDates);
    public string MeetingRepeatsText => GoogleKnowsDates ? "Every date, as Google Calendar works them out"
        : $"All {DaysToAdd.Count} dates, up to {InviteRepeats.Ahead(meeting?.Repeats ?? "")} months ahead";

    /// <summary>Add every date of a repeating invite, not only the first.</summary>
    [ObservableProperty] public partial bool MeetingEveryDate { get; set; } = true;

    /// <summary>The diaries it can go in, to pick from when there is more than one.</summary>
    public IReadOnlyList<DiaryCalendar> MeetingDiaries { get; private set; } = [];
    public bool CanPickDiary => MeetingDiaries.Count > 1;
    [ObservableProperty] public partial DiaryCalendar? MeetingDiary { get; set; }

    partial void OnMeetingDiaryChanged(DiaryCalendar? value)
    {
        foreach (var name in new[] { nameof(MeetingRepeats), nameof(MeetingRepeatsText), nameof(MeetingLead) })
            OnPropertyChanged(name);
    }

    // The answer to the organiser as it would be now, or null when this isn't an invite that can be answered.
    private InviteReply? ReplyWith(InviteAnswer answer) => meeting is { FromInvite: true, Cancelled: false }
        ? InviteAnswers.Reply(calendarText, [.. owner.Accounts.Select(a => a.Address)], account.Address, account.DisplayName, answer, DateTimeOffset.Now) : null;

    private string? calendarText;
    private InviteAnswer? answered;

    /// <summary>An invite from someone else to a meeting still to come: it can be accepted or declined.</summary>
    public bool CanAnswerMeeting { get; private set; }

    public string MeetingAnswerText => answered switch
    {
        InviteAnswer.Accepted => "You accepted this. Change your answer:",
        InviteAnswer.Maybe => "You said maybe. Change your answer:",
        InviteAnswer.Declined => "You declined this. Change your answer:",
        _ => $"Answer {meeting?.Organiser?.Display}:",
    };

    public string? MeetingLink => addedMeeting?.JoinLink ?? meeting?.JoinLink;
    public bool CanJoinMeeting => MeetingLink is not null;

    public string MeetingLead => MeetingCancelled
            ? addedMeeting is { } off ? $"This meeting was cancelled. It is still in your calendar {(AddedDates > 1 ? $"on {AddedDates} dates, next" : "for")} {WhenAll(off)}." : "This meeting was cancelled. It isn't in your calendar."
        : MeetingHasChanged ? ChangedText
        : addedMeeting is { } added
        ? AddedDates > 1 ? $"In your calendar on {AddedDates} dates, next {WhenAll(added)}." : $"In your calendar for {WhenAll(added)}."
        : meeting is { Repeats: not null } && MeetingDays.Count < 2 && !GoogleKnowsDates ? "This mail is an invite to a meeting that repeats. Ignis can only add this one date."
        : meeting is { FromInvite: true, Ends: { } to } ? $"This mail is a meeting invite. It runs to {When(DateOnly.FromDateTime(to), meeting.Start is null ? null : TimeOnly.FromDateTime(to))}."
        : meeting is { FromInvite: true } ? "This mail is a meeting invite."
        : meeting is { JoinLink: null } ? "Add this mail to your calendar. Give it a day, a time and, for an online meeting, its link."
        : "This mail has a link to an online meeting. The day and time were read from its words, so check them.";

    [ObservableProperty] public partial string MeetingTitle { get; set; } = "";
    [ObservableProperty] public partial DateTime? MeetingDay { get; set; }
    [ObservableProperty] public partial string MeetingTime { get; set; } = "";
    [ObservableProperty] public partial string MeetingMessage { get; set; } = "";

    /// <summary>The link to join the meeting, as found in the mail; it can be corrected or pasted in before adding.</summary>
    [ObservableProperty] public partial string MeetingLinkTyped { get; set; } = "";

    // One over several days is one date, though the calendar keeps a part of it on each.
    private int AddedDates => addedAll.Where(e => e.Span is not { Continues: true }).Select(e => e.Date).Distinct().Count();

    private string bodyText = "";
    private bool lookedForMeeting;

    /// <summary>The open mail's words as plain text, for reading a booking or a date out of it.</summary>
    internal string BodyText => bodyText;

    private static string When(DateOnly day, TimeOnly? time) =>
        day.ToString("dddd, d MMMM", CultureInfo.CurrentCulture) + (time is { } t ? " at " + t.ToString("HH:mm", CultureInfo.InvariantCulture) : "");

    // The day and time, or for one over several days its first and last.
    private static string WhenAll(CalendarEvent entry) => entry.Span is { } span
        ? $"{span.From.ToString("dddd, d MMMM", CultureInfo.CurrentCulture)} to {span.To.ToString("dddd, d MMMM", CultureInfo.CurrentCulture)}" : When(entry.Date, entry.Start);

    // The key an event added from this mail is kept under, so opening the mail again shows it is in the calendar.
    private string MeetingKey => Summary.MessageId is { Length: > 0 } id ? id : $"{Summary.AccountId}/{Summary.Folder}/{Summary.Uid}";

    private void FindMeeting(Webignite.Core.Mail.MailBody body)
    {
        // Shown again with its pictures: the bar stays as the person has it.
        if (lookedForMeeting)
            return;
        lookedForMeeting = true;
        var received = DateOnly.FromDateTime(Summary.Date.LocalDateTime);
        bodyText = body.Text;
        calendarText = body.Calendar;
        meeting = IsDraft ? null : MeetingInvites.InMail(Summary.Subject, body.Text, body.Html, body.Calendar, received,
            // Kept in the diaries' time, as every other event is.
            TimeZones.Find(services.Settings.Diaries.TheirZone) ?? TimeZoneInfo.Local);
        addedMeeting = null;
        addedAll = [];
        if (meeting is not null)
        {
            // Looked for around the day it is for, or for a year on from the mail when the day isn't known.
            var from = meeting.Date ?? received.AddDays(-1);
            var to = meeting.Date ?? received.AddDays(366);
            // An invite is known by its own id, so a later mail that moves or cancels the meeting finds it too.
            var today = DateOnly.FromDateTime(DateTime.Today);
            addedAll = [.. (meeting.InviteId is { } invite
                    ? Ours(services.Store.ListEvents(today.AddYears(-1), today.AddYears(4)).Where(e => e.InviteId == invite || e.MailId == MeetingKey))
                    : services.Store.ListEvents(from.AddDays(-31), to.AddDays(31)).Where(e => e.MailId == MeetingKey))
                .Where(e => meeting.OneDate is not { } one || EventDays.Starts(e).Day == one || EventDays.Starts(e).Day == meeting.Date).OrderBy(e => e.Date)];
            addedMeeting = addedAll.FirstOrDefault(e => e.Date >= today) ?? addedAll.LastOrDefault();
            MeetingTitle = meeting.Title;
            MeetingDay = meeting.Date?.ToDateTime(TimeOnly.MinValue);
            MeetingTime = meeting.Start?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
            MeetingLinkTyped = meeting.JoinLink ?? "";
            answered = InviteAnswers.Said(services.Settings.InvitesAnswered, meeting, Summary.Date);
        }
        ShowDiaries();
        CanAnswerMeeting = meeting is { Date: { } on } && (meeting.Repeats is not null || on >= DateOnly.FromDateTime(DateTime.Today)) && ReplyWith(InviteAnswer.Accepted) is not null;
        MeetingMessage = "";
        MeetingChanged();
    }

    // The same meeting can be in someone else's diary too, when both were invited: this mailbox's own counts first, then
    // what was added from a mail.
    private IEnumerable<CalendarEvent> Ours(IEnumerable<CalendarEvent> found)
    {
        var all = found.ToList();
        if (services.GoogleDiaries.OfMailbox(account.Address) is not { } own)
            return all;
        return all.Any(e => e.Calendar == own.Key) ? all.Where(e => e.Calendar == own.Key) : all.Where(e => e.MailId is not null);
    }

    private void ShowDiaries()
    {
        MeetingDiaries = meeting is null ? [] : services.Settings.Diaries.Calendars;
        MeetingDiary = meeting is null ? null : services.GoogleDiaries.ForInvitesTo(account.Address) is { } diary ? MeetingDiaries.FirstOrDefault(d => d.Key == diary.Key) : null;
    }

    private void MeetingChanged()
    {
        foreach (var name in new[] { nameof(HasMeeting), nameof(CanOfferMeeting), nameof(MeetingAdded), nameof(MeetingCanBeAdded), nameof(MeetingLink), nameof(CanJoinMeeting), nameof(MeetingLead),
            nameof(MeetingDiaries), nameof(CanPickDiary), nameof(CanAnswerMeeting), nameof(MeetingAnswerText),
            nameof(MeetingCancelled), nameof(CanTakeOutMeeting), nameof(MeetingHasChanged), nameof(CanMoveMeeting), nameof(MeetingRepeats), nameof(MeetingRepeatsText) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private async Task AddMeeting()
    {
        if (MeetingTyped() is { } entries)
            await PutAsync(entries, null);
    }

    // In the calendar, and in Google for a diary read from there; the mail may have been left by the time that is done.
    private async Task PutAsync(IReadOnlyList<CalendarEvent> entries, InviteAnswer? answer)
    {
        var (made, note) = await services.GoogleDiaries.PutInviteAsync(meeting!, entries, MeetingDiary, answer, ShowMeetingAgain, EveryDate(entries[0]));
        addedAll = made;
        addedMeeting = made.Count > 0 ? made[0] : null;
        MeetingChanged();
        MeetingMessage = note ?? "";
    }

    // The meeting as typed in the bar, on each date it goes in, or null with what is wrong said.
    private IReadOnlyList<CalendarEvent>? MeetingTyped()
    {
        if (meeting is null)
            return null;
        if (string.IsNullOrWhiteSpace(MeetingTitle))
        {
            MeetingMessage = "Give the meeting a name.";
            return null;
        }
        if (MeetingDay is not { } day)
        {
            MeetingMessage = "Pick the day of the meeting.";
            return null;
        }
        TimeOnly? start = null;
        if (!string.IsNullOrWhiteSpace(MeetingTime))
        {
            if (!CalendarEvents.TryParseTime(MeetingTime, out var typed))
            {
                MeetingMessage = "Type the time like 9:30 or 14:00, or leave it empty for all day.";
                return null;
            }
            start = typed;
        }
        string? link = null;
        if (!string.IsNullOrWhiteSpace(MeetingLinkTyped) && (link = MeetingInvites.TypedLink(MeetingLinkTyped)) is null)
        {
            MeetingMessage = "That meeting link isn't a web address. Paste the whole link, or leave it empty.";
            return null;
        }
        // The invite's own end when its start was kept; otherwise an hour.
        var end = start is null ? (TimeOnly?)null : start == meeting.Start && meeting.End is { } said ? said : CalendarEvents.EndOf(start.Value);
        var first = new CalendarEvent
        {
            Id = CalendarEvent.NewId(),
            Title = MeetingTitle.Trim(),
            Date = DateOnly.FromDateTime(day),
            Start = start,
            End = end,
            Location = meeting.Location,
            JoinLink = link,
            TimeZone = meeting.TimeZone,
            MailId = MeetingKey,
            InviteId = meeting.InviteId,
            InviteSequence = meeting.FromInvite ? meeting.Sequence : null,
            InviteStamp = meeting.Stamp,
            Calendar = MeetingDiary?.Key,
            Attendees = meeting.Organiser is { } organiser ? [organiser.Display] : [],
            Customer = ClientMail.For(services.Clients.List(), Summary.From?.Address)?.Name,
        };
        var others = EveryDate(first) ? DaysToAdd.Where(d => d != first.Date) : [];
        return [.. OnItsDays(first, meeting), .. others.SelectMany(d => OnItsDays(first with { Id = CalendarEvent.NewId(), Date = d }, meeting))];
    }

    // Its other dates only while the first is as the invite says: moved by hand, the rest would be guesses.
    private bool EveryDate(CalendarEvent first) => MeetingEveryDate && EventDays.Starts(first).Day == meeting?.Date;

    // One that runs over several days, from the day and time it has here: a part for each day.
    private static IReadOnlyList<CalendarEvent> OnItsDays(CalendarEvent first, MeetingInvite invite)
    {
        if (invite is not { Ends: { } ends, Date: { } day } || (invite.Start is null && first.Start is not null))
            return [first];
        var end = first.Start is { } start ? first.Date.ToDateTime(start) + (ends - day.ToDateTime(invite.Start!.Value))
            : first.Date.ToDateTime(TimeOnly.MinValue).AddDays(DateOnly.FromDateTime(ends).DayNumber - day.DayNumber);
        return EventDays.Of(first with { End = null }, end, d => EventDays.PartId(first.Id, d));
    }

    // An entry as a newer invite has it, on one day it starts.
    private static CalendarEvent Taking(CalendarEvent was, MeetingInvite now, DateOnly day) => was with
    {
        Date = day, Start = now.Start, End = now.Start is { } start ? now.End ?? CalendarEvents.EndOf(start) : null, Span = null,
        Location = now.Location ?? was.Location, JoinLink = now.JoinLink ?? was.JoinLink, InviteSequence = now.Sequence, InviteStamp = now.Stamp,
    };

    [RelayCommand]
    private void AcceptMeeting() => Answer(InviteAnswer.Accepted);

    [RelayCommand]
    private void MaybeMeeting() => Answer(InviteAnswer.Maybe);

    [RelayCommand]
    private void DeclineMeeting() => Answer(InviteAnswer.Declined);

    /// <summary>
    /// Opens the answer to the organiser in Mail, to add a word to and send. Once it has gone, and not before, the
    /// meeting goes in the calendar, or comes out of it when it was declined.
    /// </summary>
    private void Answer(InviteAnswer answer)
    {
        MeetingMessage = "";
        if (meeting is not { } invite || ReplyWith(answer) is not { } reply)
            return;
        IReadOnlyList<CalendarEvent>? entries = null;
        if (answer != InviteAnswer.Declined && !MeetingAdded && (entries = MeetingTyped()) is null)
            return;
        var opened = services.Drafts.Open(new MailDraft(account, reply.To.ToString(), reply.Subject, reply.Body)
        {
            InReplyTo = Summary.MessageId,
            CalendarAnswer = reply.Calendar,
            Note = entries is not null ? "Once this has gone, the meeting goes in your calendar."
                : answer == InviteAnswer.Declined && MeetingAdded ? "Once this has gone, the meeting comes out of your calendar." : null,
            AfterSent = _ => AnswerGoneAsync(invite, answer, entries),
        });
        if (!opened)
            MeetingMessage = MailDrafts.AnotherOpen;
    }

    private async Task AnswerGoneAsync(MeetingInvite invite, InviteAnswer answer, IReadOnlyList<CalendarEvent>? entries)
    {
        if (invite.InviteId is { } id)
            services.Settings.InvitesAnswered = InviteAnswers.With(services.Settings.InvitesAnswered, new InviteAnswered(id, invite.OneDate, answer, DateTimeOffset.Now));
        answered = answer;
        if (entries is not null)
            await PutAsync(entries, answer);
        else if (answer == InviteAnswer.Declined)
            await TakeOutAsync(declined: true, $"Took {invite.Title} out of the calendar");
        else
            await services.GoogleDiaries.AnswerInviteAsync(invite, MeetingDiary, answer);
        // The reader may have been left for another mail by now, so what went wrong is said in a note too.
        if (MeetingMessage.Length > 0)
            services.ShowNote?.Invoke(invite.Title, MeetingMessage, null);
        MeetingChanged();
    }

    // What of the meeting is in the calendar now, after an Undo or a change made here.
    private void ShowMeetingAgain()
    {
        addedAll = [.. addedAll.Select(e => services.Store.GetEvent(e.Id)).OfType<CalendarEvent>()];
        addedMeeting = addedAll.Count == 0 ? null : addedAll.FirstOrDefault(e => e.Id == addedMeeting?.Id) ?? addedAll[0];
        MeetingMessage = "";
        MeetingChanged();
        services.AreasChanged?.Invoke(["calendar"]);
    }

    /// <summary>The meeting was cancelled: what is still to come of it leaves the calendar, with Undo.</summary>
    [RelayCommand]
    private Task TakeOutMeeting() => TakeOutAsync(declined: false, $"Took {addedMeeting?.Title} out of the calendar");

    private async Task TakeOutAsync(bool declined, string undoText)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        IReadOnlyList<CalendarEvent> going = addedAll.Any(e => e.Date >= today) ? [.. addedAll.Where(e => e.Date >= today)] : addedAll;
        if (going.Count == 0 && !declined)
            return;
        var before = addedAll;
        var problem = await services.GoogleDiaries.TakeOutInviteAsync(meeting?.InviteId, meeting?.OneDate, MeetingDiary, going, declined, undoText, () =>
        {
            addedAll = before;
            ShowMeetingAgain();
        });
        ShowMeetingAgain();
        MeetingMessage = problem ?? "";
    }

    /// <summary>The invite moved the meeting: the entry takes its new day, time and place, with Undo.</summary>
    [RelayCommand]
    private async Task MoveMeeting()
    {
        if (!CanMoveMeeting || addedMeeting is not { } was || meeting is not { Date: { } day } now)
            return;
        if (DatesChanged)
        {
            ChangeDates(was, now);
            return;
        }
        // Over several days before or now, kept on this PC: its days are put down afresh.
        if (was.GoogleId is null && (was.Span is not null || now.Ends is not null))
        {
            var parts = AgendaMoves.Parts(services, was);
            Swap(parts, OnItsDays(Taking(was, now, day) with { Id = CalendarEvent.NewId() }, now), $"Changed {was.Title}");
            return;
        }
        var problem = await services.GoogleDiaries.MoveInviteAsync(was, OnItsDays(Taking(was, now, day), now)[0]);
        ShowMeetingAgain();
        MeetingMessage = problem ?? "";
        if (problem is null)
            services.OfferUndo($"Moved {was.Title}", () => PutBackAsync(was).Forget("Putting the meeting back", tell: true));
    }

    // A repeating meeting kept on this PC takes its new dates: those from today on go, and the invite's come in their place.
    private void ChangeDates(CalendarEvent was, MeetingInvite now)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        Swap([.. addedAll.Where(e => EventDays.Starts(e).Day >= today)],
            [.. MeetingDays.Where(d => d >= today).SelectMany(d => OnItsDays(Taking(was, now, d) with { Id = CalendarEvent.NewId() }, now))], $"Changed the dates of {was.Title}");
    }

    private void Swap(IReadOnlyList<CalendarEvent> going, IReadOnlyList<CalendarEvent> coming, string undoText)
    {
        var before = addedAll;
        void Put(IEnumerable<CalendarEvent> gone, IEnumerable<CalendarEvent> come, IReadOnlyList<CalendarEvent> all)
        {
            foreach (var entry in gone)
                services.Store.DeleteEvent(entry.Id);
            foreach (var entry in come)
                services.Store.SaveEvent(entry);
            addedAll = all;
            ShowMeetingAgain();
        }
        Put(going, coming, [.. before.Where(e => going.All(g => g.Id != e.Id)), .. coming]);
        services.OfferUndo(undoText, () => Put(coming, going, before));
    }

    private async Task PutBackAsync(CalendarEvent was)
    {
        var problem = await services.GoogleDiaries.MoveInviteAsync(addedMeeting ?? was, was);
        ShowMeetingAgain();
        MeetingMessage = problem ?? "";
    }

    /// <summary>
    /// Any mail can go into the calendar, not only one that looked like a meeting: the bar opens with the mail's
    /// subject, and whatever day and time its words give, to fill in.
    /// </summary>
    [RelayCommand]
    private void OfferMeeting()
    {
        if (meeting is not null)
            return;
        var received = DateOnly.FromDateTime(Summary.Date.LocalDateTime);
        meeting = new MeetingInvite { Title = string.IsNullOrWhiteSpace(Summary.Subject) ? "Meeting" : Summary.Subject.Trim(), Date = MeetingInvites.DateIn(bodyText, received) };
        MeetingTitle = meeting.Title;
        MeetingDay = meeting.Date?.ToDateTime(TimeOnly.MinValue);
        MeetingTime = MeetingLinkTyped = MeetingMessage = "";
        ShowDiaries();
        MeetingChanged();
    }

    [RelayCommand]
    private void ShowMeetingInDiary()
    {
        if (addedMeeting is { } added)
            services.Go.Diary(added.Date);
    }

    [RelayCommand]
    private void JoinMeeting()
    {
        if (MeetingLink is { } link && Uri.TryCreate(link, UriKind.Absolute, out var url))
            AppServices.OpenInBrowser(url).Forget("Opening a meeting's link", tell: true);
    }
}

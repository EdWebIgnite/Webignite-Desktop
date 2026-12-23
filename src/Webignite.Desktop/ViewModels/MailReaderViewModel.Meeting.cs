using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

// A meeting in the open mail: a calendar invite, or a Teams, Zoom or Meet link. It is shown to check and is only
// written into the calendar when Add to calendar is clicked.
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

    /// <summary>The invite now says another day, time or place than what is in the calendar.</summary>
    public bool MeetingHasChanged => MeetingAdded && meeting is { FromInvite: true, Cancelled: false, Repeats: null, Date: not null } now
        && addedMeeting!.InviteId is not null && (addedMeeting.Date != now.Date || addedMeeting.Start != now.Start);

    /// <summary>The days a repeating invite would add, this one included; one when it doesn't repeat.</summary>
    private IReadOnlyList<DateOnly> MeetingDays => meeting is { Repeats: { } rule, Date: { } first }
        ? InviteRepeats.Days(rule, first, meeting.LeftOut, DateOnly.FromDateTime(DateTime.Today)) ?? [] : [];

    public bool MeetingRepeats => MeetingCanBeAdded && MeetingDays.Count > 1;
    public string MeetingRepeatsText => $"All {MeetingDays.Count} dates, up to {InviteRepeats.MonthsAhead} months ahead";

    /// <summary>Add every date of a repeating invite, not only the first.</summary>
    [ObservableProperty] public partial bool MeetingEveryDate { get; set; } = true;
    public string? MeetingLink => addedMeeting?.JoinLink ?? meeting?.JoinLink;
    public bool CanJoinMeeting => MeetingLink is not null;

    public string MeetingLead => MeetingCancelled
            ? addedMeeting is { } off ? $"This meeting was cancelled. It is still in your calendar {(addedAll.Count > 1 ? $"on {addedAll.Count} dates, next" : "for")} {When(off.Date, off.Start)}." : "This meeting was cancelled. It isn't in your calendar."
        : MeetingHasChanged ? $"This meeting changed to {When(meeting!.Date!.Value, meeting.Start)}. Your calendar still has {When(addedMeeting!.Date, addedMeeting.Start)}."
        : addedMeeting is { } added
        ? addedAll.Count > 1 ? $"In your calendar on {addedAll.Count} dates, next {When(added.Date, added.Start)}." : $"In your calendar for {When(added.Date, added.Start)}."
        : meeting is { Repeats: not null } && MeetingDays.Count < 2 ? "This mail is an invite to a meeting that repeats. Ignis can only add this one date."
        : meeting is { FromInvite: true } ? "This mail is a meeting invite."
        : meeting is { JoinLink: null } ? "Add this mail to your calendar. Give it a day, a time and, for an online meeting, its link."
        : "This mail has a link to an online meeting. The day and time were read from its words, so check them.";

    [ObservableProperty] public partial string MeetingTitle { get; set; } = "";
    [ObservableProperty] public partial DateTime? MeetingDay { get; set; }
    [ObservableProperty] public partial string MeetingTime { get; set; } = "";
    [ObservableProperty] public partial string MeetingMessage { get; set; } = "";

    /// <summary>The link to join the meeting, as found in the mail; it can be corrected or pasted in before adding.</summary>
    [ObservableProperty] public partial string MeetingLinkTyped { get; set; } = "";

    private string bodyText = "";

    /// <summary>The open mail's words as plain text, for reading a booking or a date out of it.</summary>
    internal string BodyText => bodyText;

    private static string When(DateOnly day, TimeOnly? time) =>
        day.ToString("dddd, d MMMM", CultureInfo.CurrentCulture) + (time is { } t ? " at " + t.ToString("HH:mm", CultureInfo.InvariantCulture) : "");

    // The key an event added from this mail is kept under, so opening the mail again shows it is in the calendar.
    private string MeetingKey => Summary.MessageId is { Length: > 0 } id ? id : $"{Summary.AccountId}/{Summary.Folder}/{Summary.Uid}";

    private void FindMeeting(Webignite.Core.Mail.MailBody body)
    {
        var received = DateOnly.FromDateTime(Summary.Date.LocalDateTime);
        bodyText = body.Text;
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
                    ? services.Store.ListEvents(today.AddYears(-1), today.AddYears(2)).Where(e => e.InviteId == invite || e.MailId == MeetingKey)
                    : services.Store.ListEvents(from.AddDays(-31), to.AddDays(31)).Where(e => e.MailId == MeetingKey))
                .Where(e => meeting.OneDate is not { } one || e.Date == one || e.Date == meeting.Date).OrderBy(e => e.Date)];
            addedMeeting = addedAll.FirstOrDefault(e => e.Date >= today) ?? addedAll.LastOrDefault();
            MeetingTitle = meeting.Title;
            MeetingDay = meeting.Date?.ToDateTime(TimeOnly.MinValue);
            MeetingTime = meeting.Start?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
            MeetingLinkTyped = meeting.JoinLink ?? "";
        }
        MeetingMessage = "";
        MeetingChanged();
    }

    private void MeetingChanged()
    {
        foreach (var name in new[] { nameof(HasMeeting), nameof(CanOfferMeeting), nameof(MeetingAdded), nameof(MeetingCanBeAdded), nameof(MeetingLink), nameof(CanJoinMeeting), nameof(MeetingLead),
            nameof(MeetingCancelled), nameof(CanTakeOutMeeting), nameof(MeetingHasChanged), nameof(MeetingRepeats), nameof(MeetingRepeatsText) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void AddMeeting()
    {
        if (meeting is null)
            return;
        if (string.IsNullOrWhiteSpace(MeetingTitle))
        {
            MeetingMessage = "Give the meeting a name.";
            return;
        }
        if (MeetingDay is not { } day)
        {
            MeetingMessage = "Pick the day of the meeting.";
            return;
        }
        TimeOnly? start = null;
        if (!string.IsNullOrWhiteSpace(MeetingTime))
        {
            if (!CalendarEvents.TryParseTime(MeetingTime, out var typed))
            {
                MeetingMessage = "Type the time like 9:30 or 14:00, or leave it empty for all day.";
                return;
            }
            start = typed;
        }
        string? link = null;
        if (!string.IsNullOrWhiteSpace(MeetingLinkTyped) && (link = MeetingInvites.TypedLink(MeetingLinkTyped)) is null)
        {
            MeetingMessage = "That meeting link isn't a web address. Paste the whole link, or leave it empty.";
            return;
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
            Customer = ClientMail.For(services.Clients.List(), Summary.From?.Address)?.Name,
        };
        // Its other dates only while the first is as the invite says: moved by hand, the rest would be guesses.
        var others = MeetingEveryDate && first.Date == meeting.Date ? MeetingDays.Where(d => d != first.Date) : [];
        addedAll = [.. new[] { first }.Concat(others.Select(d => first with { Id = CalendarEvent.NewId(), Date = d })).Select(services.Store.SaveEvent)];
        addedMeeting = addedAll[0];
        if (addedAll.Count > 1)
        {
            var made = addedAll;
            services.OfferUndo($"Added {first.Title} on {made.Count} dates", () => TakeOut(made));
        }
        MeetingChanged();
        // The calendar, week and diary pages that are open show it straight away.
        services.AreasChanged?.Invoke(["calendar"]);
    }

    private void TakeOut(IReadOnlyList<CalendarEvent> entries)
    {
        foreach (var entry in entries)
            services.Store.DeleteEvent(entry.Id);
        ShowMeetingAgain();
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
    private void TakeOutMeeting()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        IReadOnlyList<CalendarEvent> going = addedAll.Any(e => e.Date >= today) ? [.. addedAll.Where(e => e.Date >= today)] : addedAll;
        if (going.Count == 0)
            return;
        var before = addedAll;
        TakeOut(going);
        services.OfferUndo($"Took {going[0].Title} out of the calendar", () =>
        {
            foreach (var entry in going)
                services.Store.SaveEvent(entry);
            addedAll = before;
            ShowMeetingAgain();
        });
    }

    /// <summary>The invite moved the meeting: the entry takes its new day, time and place, with Undo.</summary>
    [RelayCommand]
    private void MoveMeeting()
    {
        if (!MeetingHasChanged || addedMeeting is not { } was || meeting is not { Date: { } day } now)
            return;
        services.Store.SaveEvent(was with
        {
            Date = day, Start = now.Start, End = now.Start is { } start ? now.End ?? CalendarEvents.EndOf(start) : null,
            Location = now.Location ?? was.Location, JoinLink = now.JoinLink ?? was.JoinLink,
        });
        ShowMeetingAgain();
        services.OfferUndo($"Moved {was.Title}", () =>
        {
            services.Store.SaveEvent(was);
            ShowMeetingAgain();
        });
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

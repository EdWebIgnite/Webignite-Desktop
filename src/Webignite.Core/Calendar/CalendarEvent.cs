namespace Webignite.Core.Calendar;

/// <summary>A meeting or appointment, kept on this PC, or read from one of the Google calendars looked after.</summary>
public sealed record CalendarEvent
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required DateOnly Date { get; init; }

    /// <summary>Empty for an all-day event.</summary>
    public TimeOnly? Start { get; init; }

    public TimeOnly? End { get; init; }
    public string? Location { get; init; }
    public string? Notes { get; init; }
    public string? Customer { get; init; }

    /// <summary>Where to join a meeting held online (Teams, Zoom, Meet), when it has one.</summary>
    public string? JoinLink { get; init; }

    /// <summary>Which diary it is in (<see cref="DiaryCalendar.Key"/>): one of the people's, or the family's. Null for one added before diaries had calendars.</summary>
    public string? Calendar { get; init; }

    /// <summary>Who is invited, by name or address. An online or in-person meeting with nobody on it is flagged.</summary>
    public IReadOnlyList<string> Attendees { get; init; } = [];

    /// <summary>The mail it was added from, so the event can open it again.</summary>
    public string? MailId { get; init; }

    /// <summary>For an event read from Google Calendar: its id there, so a change made here can be written back.</summary>
    public string? GoogleId { get; init; }

    /// <summary>The time zone the invite was sent in (IANA or Windows id), when it said one; its times are still kept in the diaries' zone.</summary>
    public string? TimeZone { get; init; }

    /// <summary>The Google calendar it was read from.</summary>
    public string? GoogleCalendarId { get; init; }

    /// <summary>A task block (Plan my day): the task it is time for, by id; null for any other entry.</summary>
    public string? TaskId { get; init; }

    /// <summary>Private: only the diary's owner sees what it is (Google shows others "busy").</summary>
    public bool Private { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

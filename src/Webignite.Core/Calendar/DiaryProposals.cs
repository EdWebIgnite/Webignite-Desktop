using System.Globalization;

namespace Webignite.Core.Calendar;

/// <summary>
/// A change to a diary that would fix a flag: the event as it is, and as it would be. Nothing changes until the
/// person clicks Make this change; then the diary (Google too, for an event read from there) is changed, with Undo.
/// </summary>
public sealed record DiaryProposal(string Id, DiaryFlagKind Kind, string Text, CalendarEvent Before, CalendarEvent After);

/// <summary>
/// Proposals for the flags that can be fixed by moving a meeting: a clash (the later one moves to the first free
/// time that day, the same length) and no time to travel (the later one starts after the travel time). A missing
/// link, guest or agenda needs someone to say what it is, so those have no proposal.
/// </summary>
public static class DiaryProposals
{
    /// <summary>
    /// What moving a meeting does beyond the diary: Google mails its guests, for one kept there with guests on it. Null
    /// when nobody hears of it. Said wherever a meeting can be moved, before the click.
    /// </summary>
    public static string? GuestsTold(CalendarEvent meeting) => meeting.GoogleId is null || meeting.Attendees.Count == 0 ? null
        : meeting.Attendees.Count == 1 ? $"Google mails {meeting.Attendees[0]} the new time." : $"Google mails its {meeting.Attendees.Count} guests the new time.";

    /// <summary>The latest a meeting is moved to end.</summary>
    public static readonly TimeOnly DayEnds = new(18, 0);

    public static IReadOnlyList<DiaryProposal> For(IReadOnlyList<DiaryFlag> flags, IReadOnlyList<CalendarEvent> events, DiarySettings settings)
    {
        var proposals = new List<DiaryProposal>();
        foreach (var flag in flags)
        {
            if (flag.Events.Count < 2 || flag.Events.Any(e => e.Start is null || e.Span is not null))
                continue;
            var (first, second) = (flag.Events[0], flag.Events[1]);
            var moving = second.Start >= first.Start ? second : first;
            var staying = ReferenceEquals(moving, second) ? first : second;
            var length = Length(moving);
            var others = events.Where(e => e.Id != moving.Id && e.Date == moving.Date && (e.Calendar == moving.Calendar || e.Calendar is null || moving.Calendar is null) && e.Start is not null).ToList();
            TimeOnly? start = flag.Kind switch
            {
                DiaryFlagKind.Clash => FirstFree(End(staying), length, others),
                DiaryFlagKind.NoTravelTime => FirstFree(End(staying) + TimeSpan.FromMinutes(settings.TravelMinutes), length, others),
                _ => null,
            };
            if (start is not { } at)
                continue;
            var after = moving with { Start = at, End = at.Add(length) };
            var text = flag.Kind == DiaryFlagKind.Clash
                ? $"Move {moving.Title} to {Clock(at)} to {Clock(after.End!.Value)}, after {staying.Title}"
                : $"Move {moving.Title} to {Clock(at)}, leaving {settings.TravelMinutes} minutes to get there";
            var id = string.Create(CultureInfo.InvariantCulture, $"{flag.Kind}:{moving.Id}:{at:HHmm}");
            if (proposals.All(p => p.Before.Id != moving.Id))
                proposals.Add(new DiaryProposal(id, flag.Kind, text, moving, after));
        }
        return proposals;
    }

    private static TimeSpan Length(CalendarEvent e) => e.End is { } end && end > e.Start ? end - e.Start!.Value : TimeSpan.FromHours(1);

    // Counted from midnight, so what runs late doesn't come round to the morning.
    private static TimeSpan End(CalendarEvent e) => e.Start!.Value.ToTimeSpan() + Length(e);

    // The first start from `from` on where a meeting this long fits before the day ends, clear of the others.
    private static TimeOnly? FirstFree(TimeSpan from, TimeSpan length, IReadOnlyList<CalendarEvent> others)
    {
        var start = from;
        foreach (var other in others.OrderBy(o => o.Start))
        {
            var (otherStart, otherEnd) = (other.Start!.Value.ToTimeSpan(), End(other));
            if (otherEnd <= start)
                continue;
            if (start + length <= otherStart)
                break;
            start = otherEnd;
        }
        return start + length <= DayEnds.ToTimeSpan() ? TimeOnly.FromTimeSpan(start) : null;
    }

    private static string Clock(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);
}

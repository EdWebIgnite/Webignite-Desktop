using Webignite.Core.Calendar;

namespace Webignite.Desktop;

/// <summary>
/// The time zones written on contacts, by each address and name a meeting's attendee may be written as
/// (<see cref="TimeZones.ByAttendee"/>), so the diaries show someone abroad their own time and the sweep tells of a
/// meeting at 3am for them. Read when asked; nothing is kept.
/// </summary>
public static class AttendeeZones
{
    public static IReadOnlyDictionary<string, string> Of(AppServices services) =>
        TimeZones.ByAttendee(services.Store.ListContacts().Where(p => p.TimeZone is { Length: > 0 })
            .Select(p => (p.Name, p.Emails.Select(e => e.Value), p.TimeZone)));
}

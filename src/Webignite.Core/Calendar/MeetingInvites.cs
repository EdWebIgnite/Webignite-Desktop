using System.Globalization;
using System.Text.RegularExpressions;

namespace Webignite.Core.Calendar;

/// <summary>A meeting read out of a mail: what a calendar invite says, or what could be made out from a link and the words around it.</summary>
public sealed record MeetingInvite
{
    public string Title { get; init; } = "";
    public DateOnly? Date { get; init; }
    public TimeOnly? Start { get; init; }
    public TimeOnly? End { get; init; }

    /// <summary>When all of it ends, for one that runs over midnight or over days: for all day its last day, else the moment. Null for one inside a day.</summary>
    public DateTime? Ends { get; init; }

    public string? Location { get; init; }
    public string? JoinLink { get; init; }

    /// <summary>The zone the invite was written in (its TZID), when it named one.</summary>
    public string? TimeZone { get; init; }

    /// <summary>The invite's own id (its UID), the same on every mail about the meeting.</summary>
    public string? InviteId { get; init; }

    /// <summary>Who organised it, when the invite says.</summary>
    public Mail.MailPerson? Organiser { get; init; }

    /// <summary>Someone's answer to a meeting (Outlook's "Accepted: ..."), which is no invite to add.</summary>
    public bool IsAnswer { get; init; }

    /// <summary>The mail says the meeting is off.</summary>
    public bool Cancelled { get; init; }

    /// <summary>This is about one date of a repeating meeting (it has a RECURRENCE-ID), the date it had before.</summary>
    public DateOnly? OneDate { get; init; }

    /// <summary>How it repeats, as the invite says it (its RRULE), and the days it leaves out.</summary>
    public string? Repeats { get; init; }
    public IReadOnlyList<DateOnly> LeftOut { get; init; } = [];

    /// <summary>The invite itself gave the day and time, so they can be trusted; otherwise they were guessed from the mail's words.</summary>
    public bool FromInvite { get; init; }

    /// <summary>The invite's version: its SEQUENCE, which goes up as the meeting changes, and when this one was written (its DTSTAMP).</summary>
    public int? Sequence { get; init; }
    public DateTimeOffset? Stamp { get; init; }

    /// <summary>
    /// Whether this invite is a later word on the meeting than what the calendar has it as. One added before versions were
    /// kept is only known not to be behind the very mail it was added from.
    /// </summary>
    public bool IsNewerThan(CalendarEvent entry, string mailKey)
    {
        if (entry.InviteSequence is null && entry.InviteStamp is null)
            return entry.MailId != mailKey;
        var had = entry.InviteSequence ?? 0;
        var says = Sequence ?? 0;
        return says != had ? says > had : entry.InviteStamp is { } then && Stamp is { } now && now > then;
    }

    /// <summary>What a newer invite says otherwise than the calendar: another day or start, else another end or place. A repeating one is <see cref="RepeatsChanged"/>'s.</summary>
    public InviteChange ChangeFrom(CalendarEvent entry, string mailKey)
    {
        if (!FromInvite || Cancelled || Repeats is not null || Date is not { } day || entry.InviteId is null || !IsNewerThan(entry, mailKey))
            return InviteChange.None;
        if (EventDays.Starts(entry) != (day, Start))
            return InviteChange.When;
        // Without a version there is no telling whether the end or the place was changed by the person.
        if (entry.InviteSequence is null && entry.InviteStamp is null)
            return InviteChange.None;
        if (Ends != entry.Span?.To)
            return InviteChange.End;
        return End is { } end && entry.End is { } ends && end != ends ? InviteChange.End
            : Location is { Length: > 0 } place && !string.Equals(place.Trim(), entry.Location?.Trim(), StringComparison.OrdinalIgnoreCase) ? InviteChange.Place
            : InviteChange.None;
    }

    /// <summary>Whether a newer repeating invite falls on other days or times, from today on, than the calendar has.</summary>
    public bool RepeatsChanged(IReadOnlyList<CalendarEvent> entries, IReadOnlyList<DateOnly> days, DateOnly today, string mailKey) =>
        FromInvite && !Cancelled && Repeats is not null && days.Count > 0 && entries.Count > 0
        && entries.All(e => (e.InviteSequence is not null || e.InviteStamp is not null) && IsNewerThan(e, mailKey))
        && !days.Where(d => d >= today).Select(d => (d, Start)).ToHashSet().SetEquals(entries.Where(e => e.Span is not { Continues: true } && e.Date >= today).Select(e => (e.Date, e.Start)));
}

/// <summary>What a newer invite changed about a meeting in the calendar.</summary>
public enum InviteChange { None, When, End, Place }

/// <summary>
/// Finds the meeting in a mail, so it can be added to the calendar with one click: from the calendar invite Outlook,
/// Teams, Google and Zoom attach (an .ics), or failing that from a Teams, Zoom, Meet or Webex link in the text.
/// Nothing is added by itself; the person checks what was read before it is saved.
/// </summary>
public static partial class MeetingInvites
{
    [GeneratedRegex(@"https://(?:teams\.microsoft\.com/(?:l/meetup-join|meet)/|teams\.live\.com/meet/|[\w.-]*zoom\.us/(?:j|my|w|s)/|meet\.google\.com/|[\w.-]*\.webex\.com/|(?:[\w-]+\.)?whereby\.com/|meet\.jit\.si/|meet\.goto\.com/|(?:global\.)?gotomeeting\.com/join/|gotomeet\.me/|meet\.zoho\.[a-z.]+/|[\w.-]*bluejeans\.com/|chime\.aws/|calendly\.com/events/)[^\s""'<>)\]]+", RegexOptions.IgnoreCase)]
    private static partial Regex Links();

    [GeneratedRegex(@"\b(?<h>[01]?[0-9]|2[0-3])\s?[:h]\s?(?<m>[0-5][0-9])\s*(?<ap>am|pm)?\b|\b(?<h>1[0-2]|0?[1-9])\s?(?<ap>am|pm)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Times();

    [GeneratedRegex(@"\b(?<d>[0-3]?[0-9])(?:st|nd|rd|th)?\s+(?:of\s+)?(?<mon>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?,?(?:\s+(?<y>20[0-9][0-9]))?|\b(?<mon>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?\s+(?<d>[0-3]?[0-9])(?:st|nd|rd|th)?(?:,?\s+(?<y>20[0-9][0-9]))?|\b(?<y>20[0-9][0-9])-(?<mn>[01][0-9])-(?<d>[0-3][0-9])\b", RegexOptions.IgnoreCase)]
    private static partial Regex DatesIn();

    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    /// <summary>A link typed or pasted by the person for a meeting, tidied: any web address will do, since they chose it. Null when it isn't one.</summary>
    public static string? TypedLink(string? typed)
    {
        var text = (typed ?? "").Trim();
        if (text.Length == 0)
            return null;
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "https" or "http" && url.Host.Contains('.') ? url.AbsoluteUri : null;
    }

    /// <summary>The first link to an online meeting in some text or HTML, or null.</summary>
    public static string? JoinLink(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        var found = Links().Match(text.Replace("&amp;", "&", StringComparison.Ordinal));
        return found.Success ? found.Value.TrimEnd('.', ',', ';') : null;
    }

    /// <summary>
    /// The meeting in a mail. A calendar invite wins, as it states the day and time; without one, a meeting link in
    /// the text gives a meeting whose day and time are a best guess from the words, to be checked. Null when the
    /// mail has neither.
    /// </summary>
    public static MeetingInvite? InMail(string subject, string text, string? html, string? calendar, DateOnly received, TimeZoneInfo zone)
    {
        var link = JoinLink(html) ?? JoinLink(text);
        if (FromCalendar(calendar, zone) is { } invite)
            return invite.IsAnswer ? null : invite with
            {
                Title = invite.Title.Length > 0 ? invite.Title : CleanSubject(subject),
                JoinLink = invite.JoinLink ?? link,
            };
        if (link is null)
            return null;
        var date = DateIn(text, received);
        var times = Times().Matches(text).Select(TimeOf).OfType<TimeOnly>().Take(2).ToList();
        return new MeetingInvite
        {
            Title = CleanSubject(subject),
            Date = date,
            Start = times.Count > 0 ? times[0] : null,
            End = times.Count > 1 && times[1] > times[0] ? times[1] : null,
            JoinLink = link,
        };
    }

    private static string CleanSubject(string subject)
    {
        var s = subject.Trim();
        foreach (var prefix in new[] { "Re:", "Fw:", "Fwd:", "Invitation:", "Updated invitation:", "Accepted:" })
            while (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                s = s[prefix.Length..].TrimStart();
        return s.Length == 0 ? "Meeting" : s;
    }

    private static TimeOnly? TimeOf(Match m)
    {
        var hour = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture);
        var minute = m.Groups["m"].Success ? int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
        if (m.Groups["ap"].Success)
        {
            var pm = m.Groups["ap"].Value.Equals("pm", StringComparison.OrdinalIgnoreCase);
            if (hour > 12)
                return null;
            hour = hour % 12 + (pm ? 12 : 0);
        }
        return hour < 24 ? new TimeOnly(hour, minute) : null;
    }

    /// <summary>The first day named in the text, on or after the day the mail came: "14 November", "Nov 14, 2026", "2026-11-14", "tomorrow".</summary>
    public static DateOnly? DateIn(string text, DateOnly received)
    {
        var m = DatesIn().Match(text);
        if (m.Success)
        {
            var day = int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
            var month = m.Groups["mn"].Success
                ? int.Parse(m.Groups["mn"].Value, CultureInfo.InvariantCulture)
                : Array.IndexOf(Months, m.Groups["mon"].Value.ToLowerInvariant()) + 1;
            var year = m.Groups["y"].Success ? int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture) : received.Year;
            if (month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month))
            {
                var date = new DateOnly(year, month, day);
                // With no year said, a day already gone means next year's.
                if (!m.Groups["y"].Success && date < received && day <= DateTime.DaysInMonth(year + 1, month))
                    date = new DateOnly(year + 1, month, day);
                return date;
            }
        }
        if (Regex.IsMatch(text, @"\btomorrow\b", RegexOptions.IgnoreCase))
            return received.AddDays(1);
        if (Regex.IsMatch(text, @"\btoday\b", RegexOptions.IgnoreCase))
            return received;
        return null;
    }

    /// <summary>The first event in a calendar file (.ics), with its times in the PC's own time zone. Null when there is none.</summary>
    public static MeetingInvite? FromCalendar(string? calendar, TimeZoneInfo zone)
    {
        if (InviteText.Read(calendar) is not { } invite)
            return null;
        var fields = new Dictionary<string, (string Params, string Value)>(StringComparer.Ordinal);
        var leftOut = new List<DateOnly>();
        foreach (var line in invite.Lines)
        {
            fields.TryAdd(line.Name, (line.Parameters, line.Value));
            if (line.Name == "EXDATE")
                leftOut.AddRange(line.Value.Split(',').Select(d => When(line.Parameters, d, zone)).OfType<(DateTime At, bool)>().Select(d => DateOnly.FromDateTime(d.At)));
        }
        if (!fields.TryGetValue("DTSTART", out var starts) || When(starts.Params, starts.Value, zone) is not { } start)
            return null;
        // Its end, or how long it takes when it says that instead.
        DateTime? end = fields.TryGetValue("DTEND", out var ends) ? When(ends.Params, ends.Value, zone)?.At
            : fields.TryGetValue("DURATION", out var takes) && Length(takes.Value) is { } length ? start.At + length : null;
        // The end is the first moment after: for all day the day after the last, and midnight belongs to the day before.
        if (start.AllDay)
            end = end?.Date.AddDays(-1);
        var startDay = DateOnly.FromDateTime(start.At);
        var overDays = end is { } stops && DateOnly.FromDateTime(stops.TimeOfDay == TimeSpan.Zero && !start.AllDay ? stops.AddDays(-1) : stops) > startDay;
        string? Text(string name) => fields.TryGetValue(name, out var f) && InviteText.Unescape(f.Value) is { Length: > 0 } t ? t : null;
        var location = Text("LOCATION");
        var link = JoinLink(Text("X-MICROSOFT-SKYPETEAMSMEETINGURL")) ?? JoinLink(Text("URL")) ?? JoinLink(location)
            ?? JoinLink(Text("DESCRIPTION")) ?? JoinLink(Text("X-ALT-DESC")) ?? JoinLink(Text("X-GOOGLE-CONFERENCE"));
        return new MeetingInvite
        {
            Title = Text("SUMMARY") ?? "",
            Date = DateOnly.FromDateTime(start.At),
            Start = start.AllDay ? null : TimeOnly.FromDateTime(start.At),
            End = overDays || start.AllDay || end is not { } e || e <= start.At ? null : e.Date > start.At.Date ? new TimeOnly(23, 59) : TimeOnly.FromDateTime(e),
            Ends = overDays ? end : null,
            // A location that is only the meeting's link says nothing the Join button doesn't.
            Location = location is not null && JoinLink(location) is { } l && l.Length >= location.Trim().Length - 2 ? null : location,
            JoinLink = link,
            FromInvite = true,
            InviteId = Text("UID"),
            Sequence = int.TryParse(Text("SEQUENCE"), NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : null,
            Stamp = fields.TryGetValue("DTSTAMP", out var stamp)
                && DateTime.TryParseExact(stamp.Value.Trim().TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var written)
                ? new DateTimeOffset(DateTime.SpecifyKind(written, DateTimeKind.Unspecified), TimeSpan.Zero) : null,
            IsAnswer = invite.Method is "REPLY" or "COUNTER" or "REFRESH" or "DECLINECOUNTER",
            Organiser = InviteAnswers.Organiser(invite),
            Cancelled = invite.Method == "CANCEL" || Text("STATUS")?.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) == true,
            Repeats = Text("RRULE"),
            LeftOut = leftOut,
            OneDate = fields.TryGetValue("RECURRENCE-ID", out var one) && When(one.Params, one.Value, zone) is { } was ? DateOnly.FromDateTime(was.At) : null,
            TimeZone = starts.Params.Split(';').FirstOrDefault(p => p.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase))?[5..].Trim('"') is { Length: > 0 } tz
                && TimeZones.Find(tz) is not null ? tz : null,
        };
    }

    // "PT1H30M", "P2D", "P1W".
    private static TimeSpan? Length(string value)
    {
        if (Regex.Match(value.Trim(), @"^\+?P(?:(?<w>\d{1,3})W)?(?:(?<d>\d{1,3})D)?(?:T(?:(?<h>\d{1,4})H)?(?:(?<m>\d{1,5})M)?(?:\d{1,6}S)?)?$", RegexOptions.IgnoreCase) is not { Success: true } m)
            return null;
        int Part(string name) => m.Groups[name].Success ? int.Parse(m.Groups[name].Value, CultureInfo.InvariantCulture) : 0;
        var length = new TimeSpan(7 * Part("w") + Part("d"), Part("h"), Part("m"), 0);
        return length > TimeSpan.Zero ? length : null;
    }

    // A calendar file's date: all day (20261114), UTC (…T090000Z), in a named zone (TZID=…) or as it stands.
    private static (DateTime At, bool AllDay)? When(string parameters, string value, TimeZoneInfo zone)
    {
        value = value.Trim();
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return (day, true);
        var utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return null;
        if (utc)
            return (TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), zone), false);
        var named = parameters.Split(';').FirstOrDefault(p => p.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase))?[5..].Trim('"');
        if (named is not null)
        {
            try
            {
                var from = TimeZones.Find(named) ?? throw new TimeZoneNotFoundException(named);
                return (TimeZones.Shift(at, from, zone), false);
            }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
            {
                // A zone this PC doesn't know: Outlook's names carry the offset, "(UTC+02:00) Harare, Pretoria"; with
                // none, the time is shown as written, which is right when sender and reader share a zone.
                if (Regex.Match(named, @"^\(UTC([+-])(\d{2}):(\d{2})\)") is { Success: true } m)
                {
                    var offset = new TimeSpan(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), 0);
                    var utcAt = DateTime.SpecifyKind(m.Groups[1].Value == "-" ? at + offset : at - offset, DateTimeKind.Utc);
                    return (TimeZoneInfo.ConvertTimeFromUtc(utcAt, zone), false);
                }
            }
        }
        return (at, false);
    }
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Webignite.Core.Calendar;

/// <summary>What Find a time looks through: whose diaries, how long, which days and the working day.</summary>
public sealed record FindTimeAsk
{
    /// <summary>The diaries that must all be free (<see cref="DiaryCalendar.Key"/>), e.g. Sam's and Alex's.</summary>
    public IReadOnlyList<string> Diaries { get; init; } = [];

    public int Minutes { get; init; } = 30;
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }

    /// <summary>The working day the time must sit in, in the diaries' time.</summary>
    public TimeOnly DayStarts { get; init; } = new(9, 0);
    public TimeOnly DayEnds { get; init; } = new(17, 30);

    /// <summary>Now in the diaries' time, so nothing earlier today is offered; null when today isn't in the range.</summary>
    public DateTime? Now { get; init; }

    /// <summary>The zone the diaries are kept in, whose public holidays aren't offered; null to offer them.</summary>
    public string? HolidaysOf { get; init; }

    /// <summary>The gap kept either side of any meeting, and the travel time either side of one somewhere real.</summary>
    public int GapMinutes { get; init; } = 15;
    public int TravelMinutes { get; init; } = 30;

    /// <summary>How many times to offer: 3 to 5.</summary>
    public int Count { get; init; } = 4;
}

/// <summary>A time offered: the day and when it starts and ends, in the diaries' time.</summary>
public sealed record TimeOption(DateOnly Day, TimeOnly Start, TimeOnly End);

/// <summary>A weekday not offered at all, and why: a public holiday, or an all-day entry in one of the diaries.</summary>
public sealed record SkippedDay(DateOnly Day, string Why);

/// <summary>
/// Times offered by mail, kept on this PC (setting <c>find-time-offers</c>) so the answer can be read and the time
/// picked booked with one click: what it is for, who it went to, whose diaries, the times and what was booked.
/// </summary>
public sealed record FindTimeOffer
{
    public required string Id { get; init; }
    public string Title { get; init; } = "";
    public string Subject { get; init; } = "";
    public string? ToName { get; init; }
    public string? ToAddress { get; init; }
    public IReadOnlyList<string> Diaries { get; init; } = [];

    /// <summary>Everyone to invite when it is booked, by name or address.</summary>
    public IReadOnlyList<string> Attendees { get; init; } = [];
    public IReadOnlyList<TimeOption> Options { get; init; } = [];
    public DateTimeOffset Made { get; init; }

    /// <summary>The time booked, once Book this was clicked; null until then.</summary>
    public TimeOption? Booked { get; init; }
    public string? BookedEventId { get; init; }

    /// <summary>The most offers kept: older ones drop off.</summary>
    public const int Kept = 20;

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>
/// Find a time: times free in every diary picked, inside the working day, clear of meetings (with a gap either side
/// and the travel time around in-person ones), on weekdays, and not on a public holiday or a day any of those diaries has
/// an all-day entry that takes it (a day off, a trip; not a birthday or anything else kept as free). Entries typed on the
/// Calendar page are in nobody's diary, so they count for everyone. Offers are spread out: at most two a day, the second at least two hours after
/// the first, so the other person has a real choice. Writing the offer and reading the answer are here too; nothing
/// is booked until the person clicks Book this.
/// </summary>
public static partial class FindTime
{
    /// <summary>A reply to an offer, and the time it picks when that can be told.</summary>
    public sealed record MailSummaryMatch(Mail.MailSummary Mail, int? Picked);

    public const int Fewest = 3, Most = 5;

    public static IReadOnlyList<TimeOption> Find(FindTimeAsk ask, IReadOnlyList<CalendarEvent> events)
    {
        var count = Math.Clamp(ask.Count, Fewest, Most);
        var wanted = new HashSet<string>(ask.Diaries, StringComparer.Ordinal);
        var found = new List<TimeOption>();
        var window = DaySpan.Of(ask.DayStarts, ask.DayEnds);
        for (var day = ask.From; day <= ask.To && found.Count < count; day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                continue;
            var theirs = On(day, wanted, events);
            if (WhySkipped(day, ask, theirs) is not null)
                continue;
            var open = window;
            if (ask.Now is { } now && DateOnly.FromDateTime(now) == day)
                open = open with { From = Math.Max(open.From, FreeTime.UpToQuarter(now.Hour * 60 + now.Minute)) };
            else if (ask.Now is { } then && DateOnly.FromDateTime(then) > day)
                continue;
            var free = FreeTime.Free(open, FreeTime.Busy(theirs, day, ask.GapMinutes, ask.TravelMinutes));
            var onDay = 0;
            var after = 0;
            foreach (var stretch in free)
            {
                for (var at = FreeTime.UpToQuarter(Math.Max(stretch.From, after)); at + ask.Minutes <= stretch.To && onDay < 2 && found.Count < count; at = FreeTime.UpToQuarter(Math.Max(at + 1, after)))
                {
                    found.Add(new TimeOption(day, DaySpan.Clock(at), DaySpan.Clock(at + ask.Minutes)));
                    onDay++;
                    after = at + 120;
                }
            }
        }
        return found;
    }

    /// <summary>The weekdays between the two dates not offered at all, with why, to say under the times found.</summary>
    public static IReadOnlyList<SkippedDay> Skipped(FindTimeAsk ask, IReadOnlyList<CalendarEvent> events)
    {
        var wanted = new HashSet<string>(ask.Diaries, StringComparer.Ordinal);
        var skipped = new List<SkippedDay>();
        for (var day = ask.From; day <= ask.To; day = day.AddDays(1))
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && WhySkipped(day, ask, On(day, wanted, events)) is { } why)
                skipped.Add(new SkippedDay(day, why));
        return skipped;
    }

    private static List<CalendarEvent> On(DateOnly day, HashSet<string> wanted, IReadOnlyList<CalendarEvent> events) =>
        [.. events.Where(e => e.Date == day && !e.Free && !Renewals.RenewalRules.IsFromRenewal(e) && (wanted.Count == 0 || e.Calendar is null || wanted.Contains(e.Calendar)))];

    private static string? WhySkipped(DateOnly day, FindTimeAsk ask, List<CalendarEvent> theirs) =>
        ask.HolidaysOf is { } zone && PublicHolidays.On(day, zone) is { } holiday ? holiday
        : theirs.FirstOrDefault(e => e.Start is null && !BirthdayTitle().IsMatch(e.Title)) is { } whole ? (whole.Private ? "a private all-day entry" : whole.Title) : null;

    // A birthday typed as an all-day entry takes no time either.
    [GeneratedRegex(@"\b(birthday|b-day|bday|verjaar(s)?dag|anniversary)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BirthdayTitle();

    /// <summary>
    /// The times as the clock reads in another zone (the person written to, or this PC's while their zone isn't kept),
    /// so the mail says them in words the reader doesn't have to work out.
    /// </summary>
    public static IReadOnlyList<TimeOption> InZone(IReadOnlyList<TimeOption> options, TimeZoneInfo from, TimeZoneInfo to)
    {
        TimeOption Shift(TimeOption o)
        {
            var start = TimeZones.Shift(o.Day.ToDateTime(o.Start), from, to);
            var end = TimeZones.Shift(o.Day.ToDateTime(o.End), from, to);
            return new TimeOption(DateOnly.FromDateTime(start), TimeOnly.FromDateTime(start), TimeOnly.FromDateTime(end));
        }
        return from.Id == to.Id ? options : [.. options.Select(Shift)];
    }

    /// <summary>The answer to an offer: the newest mail from who it went to, after it was made, whose subject is the offer's.</summary>
    /// <param name="asMailed">The offer's times as the mail gave them, when that was in another zone than the diaries': "Thursday at 10" is read against those.</param>
    public static MailSummaryMatch? Answer(FindTimeOffer offer, IEnumerable<Mail.MailSummary> inbox, IReadOnlyList<TimeOption>? asMailed = null)
    {
        static string Bare(string subject) => Regex.Replace(subject, @"^\s*((re|fwd?|aw)\s*:\s*)+", "", RegexOptions.IgnoreCase).Trim();
        if (offer.ToAddress is not { Length: > 0 } address)
            return null;
        var mail = inbox.Where(m => m.Date > offer.Made && string.Equals(m.From?.Address, address, StringComparison.OrdinalIgnoreCase)
                && Bare(m.Subject).Equals(Bare(offer.Subject), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(m => m.Date).FirstOrDefault();
        return mail is null ? null : new MailSummaryMatch(mail, Picked(mail.Preview, asMailed ?? offer.Options));
    }

    /// <summary>"Tuesday 8 December, 10:00 to 10:30".</summary>
    public static string Show(TimeOption option) =>
        $"{option.Day.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}, {T(option.Start)} to {T(option.End)}";

    /// <summary>
    /// A time's span in the diaries' zone and the assistant's: "09:00 to 10:00 UK · 11:00 to 12:00 SAST", or the one
    /// when the zones agree that day.
    /// </summary>
    public static string Both(TimeOption option, DiarySettings diaries)
    {
        var theirs = $"{T(option.Start)} to {T(option.End)} {Diaries.Label(diaries.TheirZone)}";
        if (diaries.TheirZone == diaries.MyZone)
            return theirs;
        var (start, end) = (Diaries.InMyTime(option.Day, option.Start, diaries), Diaries.InMyTime(option.Day, option.End, diaries));
        return start == option.Start ? theirs : $"{theirs} · {T(start)} to {T(end)} {Diaries.Label(diaries.MyZone)}";
    }

    private static string T(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// The mail offering the times: "Would any of these suit?", each time on a line of its own in the time zone
    /// given, with a line saying which zone that is. Signed by the assistant for the people they work for.
    /// </summary>
    public static (string Subject, string Body) Mail(IReadOnlyList<TimeOption> options, string? title, string? toFirstName, string forNames,
        string myName, string zoneLabel, string? zoneNote, string? replyTo = null)
    {
        var subject = replyTo is { Length: > 0 } re ? (re.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? re : "Re: " + re)
            : title is { Length: > 0 } t ? t : "Finding a time to meet";
        var text = new StringBuilder($"Hi {(toFirstName is { Length: > 0 } n ? n : "there")},\n\n");
        text.Append(CultureInfo.InvariantCulture, $"{forNames} would like to find a time{(title is { Length: > 0 } about ? " for " + Lower(about) : "")}. Would any of these suit?\n\n");
        for (var i = 0; i < options.Count; i++)
            text.Append(CultureInfo.InvariantCulture, $"{i + 1}. {Show(options[i])} ({zoneLabel})\n");
        text.Append('\n');
        if (zoneNote is { Length: > 0 })
            text.Append(zoneNote).Append("\n\n");
        text.Append("Just reply with the one that works best, and I'll send an invitation.\n\nKind regards,\n").Append(myName).Append("\nfor ").Append(forNames);
        return (subject, text.ToString());
    }

    private static string Lower(string about) => about.Length > 1 && char.IsUpper(about[0]) && !char.IsUpper(about[1]) ? char.ToLowerInvariant(about[0]) + about[1..] : about;

    /// <summary>"Sam and Alex", "Sam, Alex and Jo".</summary>
    public static string Names(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "They",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };

    [GeneratedRegex(@"\b(?:option|number|no\.?)\s*([1-5])\b|^\s*([1-5])\s*(?:[.)]|$|\s)|\bthe\s+(first|second|third|fourth|fifth)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Numbered();

    [GeneratedRegex(@"\b([0-9]{1,2})(?:[:.]([0-9]{2}))?\s*(am|pm)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Clock();

    /// <summary>
    /// Which offered time a reply picks, or null when it can't be told: a number ("option 2", "the second one"),
    /// or a weekday named in the reply with, when two offers share that day, the time it gives. Quoted lines (from
    /// the offer itself) are skipped.
    /// </summary>
    public static int? Picked(string reply, IReadOnlyList<TimeOption> options)
    {
        var text = string.Join("\n", reply.Split('\n').Where(l => !l.TrimStart().StartsWith('>')).TakeWhile(l => !l.TrimStart().StartsWith("On ", StringComparison.Ordinal) || !l.Contains("wrote", StringComparison.Ordinal)));
        if (Numbered().Match(text) is { Success: true } numbered)
        {
            var n = numbered.Groups[1].Success ? numbered.Groups[1].Value : numbered.Groups[2].Success ? numbered.Groups[2].Value : numbered.Groups[3].Value.ToLowerInvariant() switch
            {
                "first" => "1",
                "second" => "2",
                "third" => "3",
                "fourth" => "4",
                _ => "5",
            };
            var index = int.Parse(n, CultureInfo.InvariantCulture) - 1;
            return index < options.Count ? index : null;
        }
        var days = options.Select((o, i) => (o, i)).Where(x => Regex.IsMatch(text, $@"\b{x.o.Day.DayOfWeek}\b", RegexOptions.IgnoreCase)).ToList();
        if (days.Count == 1)
            return days[0].i;
        if (days.Count > 1)
        {
            foreach (Match m in Clock().Matches(text))
            {
                var hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                if (m.Groups[3].Value.Equals("pm", StringComparison.OrdinalIgnoreCase) && hour < 12)
                    hour += 12;
                var minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
                var match = days.Where(x => x.o.Start.Hour == hour && x.o.Start.Minute == minute).ToList();
                if (match.Count == 1)
                    return match[0].i;
            }
        }
        return null;
    }

    /// <summary>The meeting to put in the diary for the time picked, with everyone invited.</summary>
    public static CalendarEvent Booking(TimeOption option, string title, string diary, IReadOnlyList<string> attendees, string? location, string? joinLink) => new()
    {
        Id = CalendarEvent.NewId(),
        Title = title.Trim().Length > 0 ? title.Trim() : "Meeting",
        Date = option.Day,
        Start = option.Start,
        End = option.End,
        Calendar = diary,
        Attendees = attendees,
        Location = location,
        JoinLink = joinLink,
    };
}

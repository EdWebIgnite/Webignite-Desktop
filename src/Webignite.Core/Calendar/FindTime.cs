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

    /// <summary>What is in one of these diaries at a time that was offered; null while it is free.</summary>
    public static CalendarEvent? Taken(TimeOption option, IReadOnlyCollection<string> diaries, IEnumerable<CalendarEvent> events) =>
        On(option.Day, [.. diaries], [.. events]).FirstOrDefault(e => e.Start is { } start && start < option.End && DayHours.EndOf(start, e.End) > option.Start);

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

    // "Option 2", "2 works for me", "the second one"; not "3 pm on Tuesday", "2 December" or "the first of March".
    [GeneratedRegex(@"\b(?:option|number|no\.?)\s*([1-5])\b(?!\s*(?:[ap]\.?m\b|o'?clock|[:.h][0-9]))|^\s*([1-5])(?:[.)](?=\s|$)|(?=$|\s))(?!\s*(?:[ap]\.?m\b|o'?clock|(?:of\s+)?(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)))|\bthe\s+(first|second|third|fourth|fifth)\b(?!\s+(?:of|week|thing))", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Numbered();

    [GeneratedRegex(@"(?<at>\bat\s+)?\b(?<h>[0-9]{1,2})(?:[:.h](?<m>[0-9]{2}))?\s*(?<ap>am|pm)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Clock();

    // "2 December", "10th of Dec", "Dec 10", "the 10th".
    [GeneratedRegex(@"\b(?<d>[0-3]?[0-9])(?:st|nd|rd|th)?\s+(?:of\s+)?(?<mon>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\b|\b(?<mon>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?\s+(?<d>[0-3]?[0-9])(?:st|nd|rd|th)?\b(?![:.h][0-9])|\b(?<d>[0-3]?[0-9])(?:st|nd|rd|th)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Dated();

    [GeneratedRegex(@"\b(?:(mon|tues?|wed|thu(?:rs?)?|fri)|(monday|tuesday|wednesday|thursday|friday|saturday|sunday))\b", RegexOptions.IgnoreCase)]
    private static partial Regex Weekday();

    // Where one thing said ends and the next begins, kept when splitting.
    [GeneratedRegex(@"((?<!\bno)[.!?;,](?=\s|$)|\n|\bbut\b|\bhowever\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Clauses();

    // What says a time doesn't suit.
    [GeneratedRegex(@"n't\b|\b(?:not|cannot|cant|wont|doesnt|isnt|dont|unable|unfortunately|unavailable|busy|away|neither|except|no good)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Refused();

    // Where the mail answered begins, in a preview that lost its lines.
    [GeneratedRegex(@"\bOn\s[^\n]{4,200}?\swrote:|-{2,}\s*Original Message|^\s*From:\s", RegexOptions.Multiline)]
    private static partial Regex Answered();

    /// <summary>
    /// Which offered time a reply picks, or null when it can't be told: a number ("option 2", "the second one"),
    /// or the day named in the reply, by weekday or date, with the time it gives. A day or time that isn't one offered
    /// picks nothing, and neither does one the reply says doesn't suit. Quoted lines (from the offer itself) are skipped.
    /// </summary>
    public static int? Picked(string reply, IReadOnlyList<TimeOption> options)
    {
        var text = string.Join("\n", reply.Split('\n').Where(l => !l.TrimStart().StartsWith('>'))).Replace('\u2019', '\'');
        if (Answered().Match(text) is { Success: true } quoted)
            text = text[..quoted.Index];
        text = string.Concat(Clauses().Split(text).Select(part => Refused().IsMatch(part) ? "" : part));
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
        var left = options.Select((o, i) => (Option: o, Index: i)).ToList();
        var dates = Dated().Matches(text).ToList();
        var weekdays = Weekday().Matches(text).Select(m => m.Value[..3].ToLowerInvariant()).ToHashSet();
        if (dates.Count == 0 && weekdays.Count == 0)
            return null;
        if (dates.Count > 0)
            left = [.. left.Where(x => dates.Any(d => int.Parse(d.Groups["d"].Value, CultureInfo.InvariantCulture) == x.Option.Day.Day
                && (!d.Groups["mon"].Success || x.Option.Day.ToString("MMM", CultureInfo.InvariantCulture).Equals(d.Groups["mon"].Value, StringComparison.OrdinalIgnoreCase))))];
        if (weekdays.Count > 0)
            left = [.. left.Where(x => weekdays.Contains(x.Option.Day.DayOfWeek.ToString()[..3].ToLowerInvariant()))];
        // A time is one that says so: "10:00", "3 pm", "at 2"; a bare number counts only between two offers on the day named.
        var times = Clock().Matches(Dated().Replace(text, " ")).ToList();
        var said = times.Where(m => m.Groups["m"].Success || m.Groups["ap"].Success || m.Groups["at"].Success).ToList();
        if (said.Count > 0 || left.Count > 1)
            left = [.. left.Where(x => (said.Count > 0 ? said : times).Any(m => IsAt(m, x.Option.Start)))];
        return left.Count == 1 ? left[0].Index : null;
    }

    private static bool IsAt(Match said, TimeOnly start)
    {
        var hour = int.Parse(said.Groups["h"].Value, CultureInfo.InvariantCulture);
        var minute = said.Groups["m"].Success ? int.Parse(said.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
        if (minute != start.Minute)
            return false;
        // "At 2" in the working day is 14:00, unless it says am.
        return said.Groups["ap"].Value.ToLowerInvariant() switch
        {
            "am" => hour % 12 == start.Hour,
            "pm" => hour % 12 + 12 == start.Hour,
            _ => hour == start.Hour || (hour is > 0 and < 8 && hour + 12 == start.Hour),
        };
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

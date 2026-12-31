using System.Globalization;
using Webignite.Core.Tools;

namespace Webignite.Core.Projects;

/// <summary>What one line typed in the add box says: the task, and when, who and where, if it said so.</summary>
public sealed record TypedTask
{
    public required string Title { get; init; }
    public DateOnly? Due { get; init; }
    public TimeOnly? DueTime { get; init; }

    /// <summary>Who it is given to, by id, when an @name matched a teammate (you or your partner).</summary>
    public string? AssignedTo { get; init; }

    /// <summary>Who it is done for, when an @name matched one of the people you work for.</summary>
    public string? For { get; init; }

    /// <summary>The company, when a #name matched one and no project.</summary>
    public string? CompanyId { get; init; }

    /// <summary>The project, by id, when a #name matched one.</summary>
    public string? ProjectId { get; init; }

    public TaskPriority Priority { get; init; }

    /// <summary>#words and @names that matched no project or person, kept as tags so nothing typed is lost.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}

/// <summary>
/// The one add box: "Call the school Friday @Sam #Family" is a task called "Call the school", due Friday, for Sam,
/// in the Family project. Understood anywhere in the line: today, tomorrow, a weekday (the next one), "next week"
/// (Monday), "in 3 days", "4 Dec", what a mail's due words say ("by the 12th", "end of the month", EOD; <see cref="Tasks.DueFromText"/>), a time ("at 3pm", "15:00"), @someone, #project, and ! or !high, !low. Words are
/// matched in English whatever the PC's region, as they are typed in English.
/// </summary>
public static class TaskTyping
{
    private static readonly string[] Weekdays = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];
    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];
    private static readonly string[] FullMonths = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    // Short day names that are everyday words too ("sun cream", "sat nav").
    private static readonly string[] ShortDaysThatAreWords = ["sun", "sat", "wed"];

    // Words before a day that only say when, taken out of the title with it: "by Friday", "next Tuesday", "due on 4 Dec".
    private static readonly string[] DayCues = ["on", "by", "before", "this", "next", "until", "till", "due"];

    // One cue only ("Finish this by Friday" keeps "this"), and a "due" before it ("due on Friday").
    private static void DropCues(List<string> kept)
    {
        if (kept.Count == 0 || !DayCues.Contains(kept[^1].ToLowerInvariant()))
            return;
        kept.RemoveAt(kept.Count - 1);
        if (kept.Count > 0 && kept[^1].Equals("due", StringComparison.OrdinalIgnoreCase))
            kept.RemoveAt(kept.Count - 1);
    }

    /// <param name="now">The time now, so a time typed without a day that has passed is tomorrow's.</param>
    /// <param name="day">The day of the box it is typed in, for a line that names none.</param>
    public static TypedTask Read(string typed, DateOnly today, IReadOnlyList<(string Id, string Name)> people, IReadOnlyList<(string Id, string Name)> projects,
        IReadOnlyList<(string Id, string Name)>? principals = null, IReadOnlyList<(string Id, string Name)>? companies = null,
        TimeOnly? now = null, DateOnly? day = null) =>
        Read(typed, today, people, projects, principals, companies, now, day, whenOnly: false);

    /// <summary>
    /// The phone's add box, which knows no projects or people: only the day and the time are read and taken out of the
    /// words. An @name, a #word and a ! stay where they were typed, and "at 5" is a time only with a colon or am or pm
    /// ("at 5pm", "at 17:00"), as "Look at 5 options" is not.
    /// </summary>
    public static TypedTask ReadWhen(string typed, DateOnly today, TimeOnly? now = null) => Read(typed, today, [], [], null, null, now, null, whenOnly: true);

    private static TypedTask Read(string typed, DateOnly today, IReadOnlyList<(string Id, string Name)> people, IReadOnlyList<(string Id, string Name)> projects,
        IReadOnlyList<(string Id, string Name)>? principals, IReadOnlyList<(string Id, string Name)>? companies, TimeOnly? now, DateOnly? day, bool whenOnly)
    {
        principals ??= [];
        companies ??= [];
        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var kept = new List<string>();
        DateOnly? due = null;
        TimeOnly? time = null;
        string? person = null, project = null, forWhom = null, company = null;
        var priority = TaskPriority.Normal;
        var tags = new List<string>();

        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            var lower = word.ToLowerInvariant().TrimEnd(',', '.');
            var next = i + 1 < words.Count ? words[i + 1].ToLowerInvariant().TrimEnd(',', '.') : null;

            if (!whenOnly && word.Length > 1 && word[0] == '@')
            {
                var name = word[1..].TrimEnd(',', '.');
                // The people you work for first ("@Sam": for Sam); then a teammate ("@me": given to you).
                if (forWhom is null && Match(name, principals) is { } principal)
                    forWhom = principal;
                else if (person is null && Match(name, people) is { } id)
                    person = id;
                else
                    tags.Add(name);
                continue;
            }
            if (!whenOnly && word.Length > 1 && word[0] == '#')
            {
                var name = word[1..].TrimEnd(',', '.');
                // A project first; then a company ("#Northfield": for Northfield Homes).
                if (project is null && Match(name, projects) is { } id)
                    project = id;
                else if (company is null && Match(name, companies) is { } companyId)
                    company = companyId;
                else
                    tags.Add(name);
                continue;
            }
            if (!whenOnly && lower is "!" or "!!" or "!high" or "!urgent")
            {
                priority = TaskPriority.High;
                continue;
            }
            if (!whenOnly && lower == "!low")
            {
                priority = TaskPriority.Low;
                continue;
            }
            if (due is null && lower is "today" or "tonight")
            {
                due = today;
                continue;
            }
            if (due is null && lower is "tomorrow" or "tmrw")
            {
                due = today.AddDays(1);
                continue;
            }
            if (due is null && lower == "next" && next == "week")
            {
                due = NextWeekday(today, DayOfWeek.Monday);
                i++;
                continue;
            }
            if (due is null && Weekday(lower, kept.Count > 0 ? kept[^1].ToLowerInvariant() : null, last: next is null) is { } weekday)
            {
                // "on Friday", "by Friday", "next Friday": the word before goes too.
                DropCues(kept);
                due = NextWeekday(today, weekday);
                continue;
            }
            if (due is null && lower == "in" && next is not null && i + 2 < words.Count
                && int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count is > 0 and < 400)
            {
                var unit = words[i + 2].ToLowerInvariant().TrimEnd(',', '.');
                DateOnly? at = unit switch
                {
                    "day" or "days" => today.AddDays(count),
                    "week" or "weeks" => today.AddDays(7 * count),
                    "month" or "months" => today.AddMonths(count),
                    _ => null,
                };
                if (at is not null)
                {
                    due = at;
                    i += 2;
                    continue;
                }
            }
            if (due is null && DayAndMonth(lower, next, today, i + 2 < words.Count ? words[i + 2] : null) is { } dated)
            {
                DropCues(kept);
                due = dated.Date;
                i += dated.WithYear ? 2 : 1;
                continue;
            }
            if (time is null && lower == "at" && next is not null && QuickCapture.Time(next) is { } atTime && LooksLikeTime(next) && !IsAddress(words, i + 1)
                && (!whenOnly || SaysTime(next)))
            {
                time = atTime;
                i++;
                continue;
            }
            if (time is null && LooksLikeTime(lower) && SaysTime(lower) && QuickCapture.Time(lower) is { } plainTime)
            {
                time = plainTime;
                continue;
            }
            kept.Add(word);
        }

        // "Prepare the agenda for Friday": with the day taken out, nothing follows the "for".
        if (due is not null && kept.Count > 1 && kept[^1].Equals("for", StringComparison.OrdinalIgnoreCase) && !words[^1].Equals("for", StringComparison.OrdinalIgnoreCase))
            kept.RemoveAt(kept.Count - 1);

        // Phrases the words above don't cover ("by the 12th", "end of the month", "EOD", "within 2 days") are read as a
        // mail's are, and taken out of the title. Dates in figures are left alone, as the order isn't known here.
        var title = string.Join(' ', kept);
        if (due is null && Tasks.DueFromText.Find(title, today, dayFirst: null) is { } phrase)
        {
            due = phrase.Due;
            title = Tasks.DueFromText.Without(title, phrase);
        }
        // A line that names no day goes on the day of the box it was typed in. In any other, a time is today's, or
        // tomorrow's when it has been.
        due ??= day ?? (time is null ? null : now is { } clock && time <= clock ? today.AddDays(1) : today);
        return new TypedTask
        {
            Title = title,
            Due = due,
            DueTime = time,
            AssignedTo = person,
            For = forWhom,
            CompanyId = company,
            ProjectId = project,
            Priority = priority,
            Tags = tags,
        };
    }

    // "Sam" matches Sam Mercer; "Family" or "family" matches Family; "MercerStudio" matches Mercer Studio.
    private static string? Match(string typed, IReadOnlyList<(string Id, string Name)> choices)
    {
        if (typed.Length == 0)
            return null;
        string Flat(string s) => new([.. s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);
        var flat = Flat(typed);
        if (flat.Length == 0)
            return null;
        var whole = choices.Where(c => Flat(c.Name) == flat).ToList();
        if (whole.Count == 1)
            return whole[0].Id;
        var first = choices.Where(c => c.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is { } w && Flat(w) == flat).ToList();
        if (first.Count == 1)
            return first[0].Id;
        var starts = choices.Where(c => Flat(c.Name).StartsWith(flat, StringComparison.Ordinal)).ToList();
        return starts.Count == 1 && flat.Length >= 3 ? starts[0].Id : null;
    }

    // "friday", or "fri"/"thur" for short; "sun", "sat" and "wed" only last ("Book the train wed") or after a word
    // like "on" or "by", not in the middle of words ("Buy sun cream").
    private static DayOfWeek? Weekday(string word, string? before, bool last)
    {
        if (word.Length < 3)
            return null;
        if (ShortDaysThatAreWords.Contains(word) && !last && (before is null || !DayCues.Contains(before)))
            return null;
        for (var d = 0; d < 7; d++)
            if (Weekdays[d].StartsWith(word, StringComparison.Ordinal) && (word.Length == Weekdays[d].Length || word.Length <= 4 || word == "thurs"))
                return (DayOfWeek)d;
        return null;
    }

    /// <summary>The next such weekday after today: "Friday" on a Friday is next week's.</summary>
    public static DateOnly NextWeekday(DateOnly today, DayOfWeek day)
    {
        var ahead = ((int)day - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays(ahead == 0 ? 7 : ahead);
    }

    // "at 14 Main Road" is a place: a bare number, then a name or a word for a street, not a day.
    private static bool IsAddress(List<string> words, int at)
    {
        if (!words[at].All(char.IsDigit) || at + 1 >= words.Count)
            return false;
        var after = words[at + 1];
        var lower = after.ToLowerInvariant().TrimEnd(',', '.');
        if (Weekdays.Any(d => d.StartsWith(lower, StringComparison.Ordinal) && lower.Length >= 3) || lower is "thurs" or "today" or "tomorrow" or "tonight" or "next" or "on"
            || Months.Any(m => lower.StartsWith(m, StringComparison.Ordinal)))
            return false;
        return char.IsUpper(after[0]) || (at + 2 < words.Count && Streets.Contains(words[at + 2].ToLowerInvariant().TrimEnd(',', '.')));
    }

    private static readonly string[] Streets = ["road", "rd", "street", "st", "avenue", "ave", "drive", "dr", "lane", "close", "crescent", "way", "boulevard", "straat", "weg", "laan"];

    // "14h00", as times are written here.
    private static bool HourAndMinutes(string word) => word.Split('h') is [{ Length: 1 or 2 } h, { Length: 2 } m] && h.All(char.IsDigit) && m.All(char.IsDigit);

    // "4 dec" or "dec 4" (this year, or next once it has passed), or "4 dec 2027" when that day is still to come.
    private static (DateOnly Date, bool WithYear)? DayAndMonth(string word, string? next, DateOnly today, string? after)
    {
        if (next is null)
            return null;
        // A month's short or full name ("dec", "december", "sept"), not any word that starts like one ("marketing").
        int? Month(string s) => Array.IndexOf(Months, s) is var m and >= 0 ? m + 1
            : Array.IndexOf(FullMonths, s) is var f and >= 0 ? f + 1
            : s == "sept" ? 9 : null;
        int? Day(string s)
        {
            var digits = s.TrimEnd('s', 't', 'n', 'd', 'r', 'h');
            return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d is >= 1 and <= 31 ? d : null;
        }
        var (day, month) = (Day(word), Month(next)) is ({ } d1, { } m1) ? (d1, m1) : (Day(next), Month(word)) is ({ } d2, { } m2) ? (d2, m2) : (0, 0);
        if (day == 0)
            return null;
        if (after?.TrimEnd(',', '.') is { Length: 4 } typed && int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var named) && named is >= 2000 and < 2100)
            return day <= DateTime.DaysInMonth(named, month) && new DateOnly(named, month, day) is var exact && exact >= today ? (exact, true) : null;
        // The next time that day comes round: "29 feb" waits for a leap year rather than being no date this year, or
        // the 28th a year after it has passed. A day its month never has ("31 apr") is no date.
        for (var year = today.Year; year <= today.Year + 8; year++)
        {
            if (day <= DateTime.DaysInMonth(year, month) && new DateOnly(year, month, day) is var date && date >= today)
                return (date, false);
        }
        return null;
    }

    /// <summary>
    /// The title for a task in no project, which has a day and a time but no tags: the #words and @names that matched
    /// nothing stay in the words, so nothing typed is lost.
    /// </summary>
    public static string TitleWithoutProject(TypedTask task) =>
        task.Tags.Count == 0 ? task.Title : task.Title + " " + string.Join(' ', task.Tags.Select(t => "#" + t));

    /// <summary>
    /// What a to-do in no project couldn't keep of what was typed, to say after "Added ...": a priority, or your partner
    /// as who does it. Empty when it kept everything.
    /// </summary>
    public static string LeftOut(TypedTask task, TeamSettings team)
    {
        var lost = new List<string>();
        if (task.AssignedTo is { } to && to != team.Me?.Id)
            lost.Add($"isn't given to {team.NameOf(to)}");
        if (task.Priority != TaskPriority.Normal)
            lost.Add("has no priority");
        return lost.Count == 0 ? "" : $". A to-do of your own {string.Join(" and ", lost)}: name a project with # for that";
    }

    private static bool LooksLikeTime(string word) => word.Length > 0 && char.IsDigit(word[0]);

    // Written as a time, not only a number: "15:00", "14h00", "3pm".
    private static bool SaysTime(string word) =>
        word.Contains(':') || HourAndMinutes(word) || word.EndsWith("am", StringComparison.Ordinal) || word.EndsWith("pm", StringComparison.Ordinal);
}

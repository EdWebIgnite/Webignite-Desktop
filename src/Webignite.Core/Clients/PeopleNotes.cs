using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Mail;

namespace Webignite.Core.Clients;

/// <summary>Someone's own assistant: who to go through to reach them.</summary>
public sealed record PersonAssistant(string? Name, string? Email, string? Phone)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Email) && string.IsNullOrWhiteSpace(Phone);
}

/// <summary>A birthday: the day and month, and the year when it is known.</summary>
public sealed record Birthday(int Day, int Month, int? Year = null);

/// <summary>A birthday coming up: whose, the day, and how old they turn when the year is known.</summary>
public sealed record BirthdayAhead(Person Person, DateOnly On, int? Age);

/// <summary>Someone not been in touch with for longer than wanted, and when it last was (null for never).</summary>
public sealed record TouchDue(Person Person, DateOnly? Last);

/// <summary>
/// The PA's little black book: what to remember about people (coffee, allergies, when to call), their assistant,
/// birthdays, and keeping in touch. "Last in touch" is the latest mail from or to them, or diary meeting with them,
/// up to today; someone set to "every 3 months" not in touch for that long is due, unless snoozed. Birthdays are
/// shown two weeks ahead, as the family's are. Text is English with the invariant culture.
/// </summary>
public static class PeopleNotes
{
    /// <summary>How far ahead a birthday is shown: two weeks, like the family's (<see cref="Family.FamilyDates.GiftDaysBefore"/>).</summary>
    public const int BirthdayDaysAhead = 14;

    /// <summary>How long "Snooze 2 weeks" keeps someone off Haven't been in touch.</summary>
    public const int SnoozeDays = 14;

    /// <summary>The Keep in touch every… choices, in months, with their words.</summary>
    public static IReadOnlyList<(int Months, string Label)> KeepInTouchChoices { get; } =
        [(0, "No reminder"), (1, "Every month"), (3, "Every 3 months"), (6, "Every 6 months")];

    public static string KeepInTouchLabel(int months) =>
        KeepInTouchChoices.FirstOrDefault(c => c.Months == months).Label ?? $"Every {months} months";

    private static readonly string[] MonthNames = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames[..12];

    /// <summary>The months as the birthday picker shows them: January to December.</summary>
    public static IReadOnlyList<string> Months => MonthNames;

    /// <summary>Lines typed in a box, each trimmed, empty ones and repeats left out.</summary>
    public static IReadOnlyList<string> Lines(IEnumerable<string> typed) =>
        [.. typed.SelectMany(t => t.Split('\n')).Select(l => l.Trim().TrimStart('-', '•').Trim()).Where(l => l.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Whether the day exists in its month (the 29th of February counts, with no year or a leap one).</summary>
    public static bool IsReal(Birthday birthday)
    {
        if (birthday.Month is < 1 or > 12 || birthday.Day < 1)
            return false;
        if (birthday.Year is { } year && (year < 1900 || year > 2100))
            return false;
        var most = DateTime.DaysInMonth(birthday.Year ?? 2024, birthday.Month);
        return birthday.Day <= most;
    }

    /// <summary>
    /// A birthday from the picker: day and month picked, year typed or left empty. Nothing picked is no birthday;
    /// a day or year that can't be is a problem to show.
    /// </summary>
    public static (Birthday? Birthday, string? Problem) Make(int? day, int? month, string? yearTyped)
    {
        if (day is null && month is null && string.IsNullOrWhiteSpace(yearTyped))
            return (null, null);
        if (day is null || month is null)
            return (null, "Pick both the day and the month of the birthday.");
        int? year = null;
        if (!string.IsNullOrWhiteSpace(yearTyped))
        {
            if (!int.TryParse(yearTyped.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var y))
                return (null, "The birthday's year should be four figures, like 1980, or left empty.");
            year = y;
        }
        var birthday = new Birthday(day.Value, month.Value, year);
        return IsReal(birthday) ? (birthday, null) : (null, "That birthday isn't a real day.");
    }

    /// <summary>"14 March", or "14 March 1980" when the year is known.</summary>
    public static string Show(Birthday birthday) =>
        $"{birthday.Day} {MonthNames[birthday.Month - 1]}" + (birthday.Year is { } y ? $" {y}" : "");

    /// <summary>The next birthday on or after today. The 29th of February is kept on the 28th in other years.</summary>
    public static DateOnly Next(Birthday birthday, DateOnly today)
    {
        DateOnly In(int year) => new(year, birthday.Month, Math.Min(birthday.Day, DateTime.DaysInMonth(year, birthday.Month)));
        var on = In(today.Year);
        return on >= today ? on : In(today.Year + 1);
    }

    /// <summary>The birthdays in the next two weeks (today included), soonest first.</summary>
    public static IReadOnlyList<BirthdayAhead> BirthdaysAhead(IEnumerable<Person> people, DateOnly today, int days = BirthdayDaysAhead) =>
        [.. people.Where(p => p.Birthday is { } b && IsReal(b))
            .Select(p => (Person: p, On: Next(p.Birthday!, today)))
            .Where(x => x.On.DayNumber - today.DayNumber <= days)
            .Select(x => new BirthdayAhead(x.Person, x.On, x.Person.Birthday!.Year is { } y && y < x.On.Year ? x.On.Year - y : null))
            .OrderBy(b => b.On).ThenBy(b => b.Person.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>"Priya Shah's birthday is on 12 Dec (40)", for the sweep.</summary>
    public static string BirthdayTitle(BirthdayAhead ahead, DateOnly today)
    {
        var days = ahead.On.DayNumber - today.DayNumber;
        var when = (days >= 7 ? "on " : "") + Wording.Day(ahead.On, today);
        return $"{ahead.Person.Name}'s birthday is {when}" + (ahead.Age is { } age ? $" ({age})" : "");
    }

    /// <summary>Whether a meeting is with this person: one of its attendees is their name or one of their addresses.</summary>
    public static bool At(Person person, CalendarEvent meeting) =>
        meeting.Attendees.Any(a => string.Equals(a.Trim(), person.Name.Trim(), StringComparison.OrdinalIgnoreCase)
            || person.Emails.Any(e => string.Equals(a.Trim(), e.Value, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// When they were last in touch: the latest mail from or to them, or diary meeting with them, up to today.
    /// Null when there is neither.
    /// </summary>
    public static DateOnly? LastInTouch(Person person, IEnumerable<MailSummary> mail, IEnumerable<CalendarEvent> meetings, DateOnly today)
    {
        DateOnly? last = null;
        if (person.Emails.Count > 0)
            foreach (var m in mail)
            {
                var day = DateOnly.FromDateTime(m.Date.Date);
                if (day <= today && (last is null || day > last) && ContactRules.InvolvedIn(person, m))
                    last = day;
            }
        foreach (var meeting in meetings)
            if (meeting.Date <= today && (last is null || meeting.Date > last) && At(person, meeting))
                last = meeting.Date;
        return last;
    }

    /// <summary>Whether it is time to be in touch: they have a Keep in touch choice, aren't snoozed, and the last time is that long ago (or never).</summary>
    public static bool IsDue(Person person, DateOnly? last, DateOnly today) =>
        person.KeepInTouchMonths > 0
        && !(person.TouchSnoozedUntil is { } until && until > today)
        && (last is null || last.Value.AddMonths(person.KeepInTouchMonths) <= today);

    /// <summary>Everyone due to be in touch with, the longest ago first (never first of all).</summary>
    public static IReadOnlyList<TouchDue> Due(IEnumerable<Person> people, Func<Person, DateOnly?> lastOf, DateOnly today) =>
        [.. people.Where(p => p.KeepInTouchMonths > 0)
            .Select(p => new TouchDue(p, lastOf(p)))
            .Where(t => IsDue(t.Person, t.Last, today))
            .OrderBy(t => t.Last ?? DateOnly.MinValue).ThenBy(t => t.Person.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>"Last in touch 4 months ago", "Last in touch 3 weeks ago", or "No mail or meeting with them yet".</summary>
    public static string LastText(DateOnly? last, DateOnly today)
    {
        if (last is not { } day)
            return "No mail or meeting with them yet";
        var days = today.DayNumber - day.DayNumber;
        var ago = days switch
        {
            < 14 => Wording.Ago(days),
            < 60 => $"{days / 7} weeks ago",
            < 365 => $"{days / 30} months ago",
            _ => days / 365 == 1 ? "over a year ago" : $"over {days / 365} years ago",
        };
        return "Last in touch " + ago;
    }

    /// <summary>The short hint shown on a mail from them or a meeting with them: "Notes on Sam: Takes coffee black · Allergic to nuts". Null without notes.</summary>
    public static string? Hint(Person person)
    {
        if (person.Preferences.Count == 0)
            return null;
        var first = person.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? person.Name;
        return $"Notes on {first}: {string.Join(" · ", person.Preferences)}";
    }

    /// <summary>
    /// Everything kept on someone, as one line for a meeting brief: their preferences, the notes typed on them, and their
    /// assistant. "Allergic to nuts · Likes drawings printed. Their assistant is Chloe Hart (chloe@ashbycole.example)." Null with nothing kept.
    /// </summary>
    public static string? ForBrief(Person person)
    {
        var parts = new List<string>();
        if (person.Preferences.Count > 0)
            parts.Add(string.Join(" · ", person.Preferences));
        if (!string.IsNullOrWhiteSpace(person.Notes))
            parts.Add(person.Notes.Trim());
        if (person.Assistant is { IsEmpty: false } assistant)
        {
            var reach = string.Join(", ", new[] { assistant.Email, assistant.Phone }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
            var who = string.IsNullOrWhiteSpace(assistant.Name) ? reach : assistant.Name.Trim() + (reach.Length > 0 ? $" ({reach})" : "");
            parts.Add("their assistant is " + who);
        }
        if (parts.Count == 0)
            return null;
        return string.Join(" ", parts.Select(p => p.TrimEnd('.', ' ')).Select(p => char.ToUpperInvariant(p[0]) + p[1..] + "."));
    }

    /// <summary>The people at a meeting who have notes, for My day's hint.</summary>
    public static IReadOnlyList<Person> WithNotesAt(IEnumerable<Person> people, CalendarEvent meeting) =>
        [.. people.Where(p => p.Preferences.Count > 0 && At(p, meeting))];

    /// <summary>A short note to get back in touch, for Write a mail on Haven't been in touch: subject and body.</summary>
    public static (string Subject, string Body) TouchMail(Person person) =>
        ("Catching up", $"Hi {person.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? person.Name},\n\nIt's been a while, so I wanted to check in and see how things are with you.\n\n");
}

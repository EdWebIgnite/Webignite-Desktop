using System.Globalization;

namespace Webignite.Core.Family;

public enum FamilyKind { Term, Holiday, Club, Appointment, Birthday, Other }

/// <summary>
/// A family date: a school term or holiday (a span of days), a club (each week on its day), an appointment, a
/// birthday (each year) with a gift to sort, or anything else.
/// </summary>
public sealed record FamilyDate
{
    public required string Id { get; init; }
    public FamilyKind Kind { get; init; }
    public required string Title { get; init; }

    /// <summary>Who it is for: a child's name, "Sam", or the whole family when empty.</summary>
    public string? Who { get; init; }
    public required DateOnly Date { get; init; }

    /// <summary>The last day of a term or holiday; for a club, the last week it runs.</summary>
    public DateOnly? Until { get; init; }
    public TimeOnly? Time { get; init; }
    public string? Where { get; init; }

    /// <summary>For a birthday: what to get, and whether it is bought.</summary>
    public string? Gift { get; init; }
    public bool GiftBought { get; init; }

    /// <summary>How many days before to be reminded; birthdays default to two weeks, to leave time for the gift.</summary>
    public int? RemindDaysBefore { get; init; }
    public string? Notes { get; init; }

    /// <summary>Where it came from when imported: "ics:{the event's UID}" from a school's calendar, so importing again updates it rather than adding it twice.</summary>
    public string? Source { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>One time a family date happens: a club's Wednesday, a birthday this year.</summary>
public sealed record FamilyOccasion(FamilyDate Date, DateOnly On, DateOnly? Ends)
{
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{Date.Id}:{On:yyyy-MM-dd}");
}

/// <summary>A reminder that is due: what, and how soon.</summary>
public sealed record FamilyReminder(FamilyOccasion Occasion, string Title, string Text, bool Soon);

/// <summary>
/// The family's dates: what comes up in the next weeks (clubs each week, birthdays each year), the reminders due
/// (a birthday with no gift yet, a holiday coming, an appointment tomorrow), and diary entries made from them on a
/// click. Text people read uses the invariant culture.
/// </summary>
public static class FamilyDates
{
    public static int RemindBefore(FamilyDate date) => date.RemindDaysBefore ?? date.Kind switch
    {
        FamilyKind.Birthday => 14,
        FamilyKind.Holiday or FamilyKind.Term => 7,
        FamilyKind.Club => 0,
        _ => 1,
    };

    /// <summary>Every time each date happens between two days, soonest first.</summary>
    public static IReadOnlyList<FamilyOccasion> Between(IEnumerable<FamilyDate> dates, DateOnly from, DateOnly to)
    {
        var found = new List<FamilyOccasion>();
        foreach (var date in dates)
        {
            switch (date.Kind)
            {
                case FamilyKind.Club:
                    var last = date.Until is { } until && until < to ? until : to;
                    var first = date.Date >= from ? date.Date : date.Date.AddDays(((from.DayNumber - date.Date.DayNumber + 6) / 7) * 7);
                    for (var on = first; on <= last; on = on.AddDays(7))
                        found.Add(new FamilyOccasion(date, on, null));
                    break;
                case FamilyKind.Birthday:
                    for (var year = from.Year; year <= to.Year; year++)
                    {
                        var on = new DateOnly(year, date.Date.Month, Math.Min(date.Date.Day, DateTime.DaysInMonth(year, date.Date.Month)));
                        if (on >= from && on <= to)
                            found.Add(new FamilyOccasion(date, on, null));
                    }
                    break;
                default:
                    var ends = date.Until ?? date.Date;
                    if (date.Date <= to && ends >= from)
                        found.Add(new FamilyOccasion(date, date.Date, date.Until));
                    break;
            }
        }
        return [.. found.OrderBy(o => o.On).ThenBy(o => o.Date.Time ?? TimeOnly.MinValue)];
    }

    /// <summary>How old someone is on a birthday, when the year they were born is known (the date's own year, if before this one).</summary>
    public static int? Age(FamilyOccasion birthday) =>
        birthday.Date.Kind == FamilyKind.Birthday && birthday.Date.Date.Year < birthday.On.Year && birthday.Date.Date.Year > 1900
            ? birthday.On.Year - birthday.Date.Date.Year : null;

    /// <summary>The reminders due today: each date within its days before, a birthday until its gift is bought.</summary>
    public static IReadOnlyList<FamilyReminder> Due(IEnumerable<FamilyDate> dates, DateOnly today)
    {
        var reminders = new List<FamilyReminder>();
        foreach (var occasion in Between(dates, today, today.AddDays(31)))
        {
            var date = occasion.Date;
            var days = occasion.On.DayNumber - today.DayNumber;
            if (days > RemindBefore(date))
                continue;
            var when = (days >= 7 ? "on " : "") + Wording.Day(occasion.On, today);
            var who = date.Who is { Length: > 0 } w ? w + "'s " : "";
            switch (date.Kind)
            {
                case FamilyKind.Birthday when !date.GiftBought:
                    var age = Age(occasion) is { } a ? $" ({a})" : "";
                    reminders.Add(new FamilyReminder(occasion, $"{date.Title}{age} is {when}",
                        date.Gift is { Length: > 0 } gift ? $"Gift to get: {gift}." : "No gift sorted yet.", days <= 3));
                    break;
                case FamilyKind.Birthday:
                    break;
                case FamilyKind.Holiday or FamilyKind.Term:
                    reminders.Add(new FamilyReminder(occasion, $"{date.Title} starts {when}",
                        occasion.Ends is { } end ? $"Until {end.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}. Childcare and the diaries?" : "", days <= 2));
                    break;
                default:
                    reminders.Add(new FamilyReminder(occasion, $"{who}{date.Title} {when}" + (date.Time is { } t ? " at " + t.ToString("HH:mm", CultureInfo.InvariantCulture) : ""),
                        date.Where ?? "", days <= 1));
                    break;
            }
        }
        return reminders;
    }

    /// <summary>How many days before a birthday the to-do for its gift is due.</summary>
    public const int GiftDaysBefore = 14;

    /// <summary>
    /// A to-do to get the gift for a birthday: due two weeks before it (today, when that is already past), for the
    /// family, with the gift to get when one is written down.
    /// </summary>
    public static Tasks.TaskItem GiftTask(FamilyOccasion birthday, DateOnly today, string? familyId, DateTimeOffset now)
    {
        var due = birthday.On.AddDays(-GiftDaysBefore);
        return new Tasks.TaskItem
        {
            Id = Tasks.TaskItem.NewId(),
            Title = $"Get a gift for {birthday.Date.Title}",
            Notes = (birthday.Date.Gift is { Length: > 0 } gift ? $"Gift: {gift}. " : "") + $"The birthday is {birthday.On.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}.",
            Due = due < today ? today : due,
            For = familyId,
            AutoKey = "family-gift:" + birthday.Key,
            Created = now,
        };
    }

    /// <summary>A diary entry in the family diary for one occasion, made only on a click.</summary>
    public static Calendar.CalendarEvent ToEvent(FamilyOccasion occasion, string familyDiary) => new()
    {
        Id = "fam-" + occasion.Key.Replace(":", "-", StringComparison.Ordinal),
        Title = (occasion.Date.Who is { Length: > 0 } who && occasion.Date.Kind is not FamilyKind.Birthday ? who + ": " : "") + occasion.Date.Title,
        Date = occasion.On,
        Start = occasion.Date.Time,
        End = occasion.Date.Time?.AddHours(1),
        Location = occasion.Date.Where,
        Notes = occasion.Date.Notes,
        Calendar = familyDiary,
    };
}

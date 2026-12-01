using System.Globalization;

namespace Webignite.Core.Family;

public enum KitFor { Club, Weekday, Trip }

/// <summary>
/// A kit or packing list: for a club (swimming kit on swimming days), for a day of the week (PE kit on Tuesdays) or for
/// a trip. Ticks last for one go: a club's or weekday's for that day, so they start again each week; a trip's for that
/// trip.
/// </summary>
public sealed record KitList
{
    public required string Id { get; init; }

    /// <summary>What it is, e.g. "Swimming kit", "PE kit", "Packing for York".</summary>
    public required string Name { get; init; }

    /// <summary>Whose it is, e.g. Ella; empty for the whole family.</summary>
    public string? Who { get; init; }
    public KitFor For { get; init; }

    /// <summary>The club it goes with (<see cref="FamilyDate.Id"/>), for a club's list.</summary>
    public string? ClubId { get; init; }

    /// <summary>The day it is needed on, for a weekday's list.</summary>
    public DayOfWeek? Day { get; init; }

    /// <summary>The trip it is for (<see cref="Travel.Trip.Id"/>), for a packing list.</summary>
    public string? TripId { get; init; }

    public IReadOnlyList<string> Items { get; init; } = [];

    /// <summary>The items ticked, and the go they were ticked for (<see cref="KitLists.GoKey"/>); ticks for an earlier go don't count.</summary>
    public IReadOnlyList<string> Ticked { get; init; } = [];
    public string? TickedFor { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>A list due today: the list, and the line My day shows ("Ella: swimming kit").</summary>
public sealed record KitDue(KitList List, string Title, IReadOnlyList<string> Left);

/// <summary>
/// The rules for kit and packing lists: when one is needed, which go its ticks belong to (so a weekly list starts
/// again each week), and what My day shows on the morning it is needed.
/// </summary>
public static class KitLists
{
    /// <summary>
    /// The go the ticks belong to: for a club or weekday, the next day it is needed on or after today (so ticking
    /// the night before counts for the morning); for a trip, the trip.
    /// </summary>
    public static string GoKey(KitList list, IEnumerable<FamilyDate> family, DateOnly today) => list.For switch
    {
        KitFor.Trip => "trip:" + list.TripId,
        _ => NextDay(list, family, today) is { } day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "none",
    };

    /// <summary>The next day on or after today a club's or weekday's list is needed; null when its club has no more days.</summary>
    public static DateOnly? NextDay(KitList list, IEnumerable<FamilyDate> family, DateOnly today)
    {
        switch (list.For)
        {
            case KitFor.Weekday when list.Day is { } weekday:
                return today.AddDays(((int)weekday - (int)today.DayOfWeek + 7) % 7);
            case KitFor.Club when family.FirstOrDefault(d => d.Id == list.ClubId) is { } club:
                return FamilyDates.Between([club], today, today.AddDays(7)).FirstOrDefault()?.On;
            default:
                return null;
        }
    }

    /// <summary>The items ticked for this go; ticks from an earlier one are gone.</summary>
    public static IReadOnlyList<string> TickedNow(KitList list, IEnumerable<FamilyDate> family, DateOnly today) =>
        list.TickedFor == GoKey(list, family, today) ? [.. list.Ticked.Where(list.Items.Contains)] : [];

    /// <summary>Ticks an item for this go, or takes its tick off; ticks from an earlier go are let go of.</summary>
    public static KitList Tick(KitList list, string item, bool on, IEnumerable<FamilyDate> family, DateOnly today)
    {
        var dates = family.ToList();
        var now = TickedNow(list, dates, today).Where(i => i != item).ToList();
        if (on)
            now.Add(item);
        return list with { Ticked = now, TickedFor = GoKey(list, dates, today) };
    }

    /// <summary>The items as typed, one a line or with commas between, once each.</summary>
    public static IReadOnlyList<string> ReadItems(string typed) =>
        [.. typed.Split(['\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>"Ella: swimming kit", or "Swimming kit" for the family's.</summary>
    public static string Title(KitList list) =>
        list.Who is { Length: > 0 } who ? $"{who}: {(list.Name.Length > 1 && char.IsUpper(list.Name[1]) ? list.Name : char.ToLowerInvariant(list.Name[0]) + list.Name[1..])}" : list.Name;

    /// <summary>When it is needed, in words: "Swimming days", "Tuesdays", "For Lake District half term".</summary>
    public static string When(KitList list, IEnumerable<FamilyDate> family, IEnumerable<Travel.Trip> trips) => list.For switch
    {
        KitFor.Weekday when list.Day is { } d => CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(d) + "s",
        KitFor.Club => family.FirstOrDefault(f => f.Id == list.ClubId) is { } club ? $"{club.Title} days" : "Its club has gone",
        KitFor.Trip => trips.FirstOrDefault(t => t.Id == list.TripId) is { } trip ? "For " + trip.Name : "Its trip has gone",
        _ => "",
    };

    /// <summary>
    /// The lists needed today, for My day: a club's on its days, a weekday's on that day, a trip's the day before it
    /// starts and on its first day. Each with what is still to pack.
    /// </summary>
    public static IReadOnlyList<KitDue> Today(IEnumerable<KitList> lists, IEnumerable<FamilyDate> family, IEnumerable<Travel.Trip> trips, DateOnly today)
    {
        var dates = family.ToList();
        var allTrips = trips.ToList();
        var due = new List<KitDue>();
        foreach (var list in lists.Where(l => l.Items.Count > 0))
        {
            var needed = list.For switch
            {
                KitFor.Trip => allTrips.FirstOrDefault(t => t.Id == list.TripId) is { } trip && (trip.Starts == today || trip.Starts == today.AddDays(1)),
                _ => NextDay(list, dates, today) == today,
            };
            if (!needed)
                continue;
            var ticked = TickedNow(list, dates, today);
            due.Add(new KitDue(list, Title(list), [.. list.Items.Where(i => !ticked.Contains(i))]));
        }
        return due;
    }
}

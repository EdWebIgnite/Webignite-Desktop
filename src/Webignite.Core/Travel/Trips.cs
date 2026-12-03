using System.Globalization;
using System.Text.RegularExpressions;

namespace Webignite.Core.Travel;

public enum LegKind { Train, Flight, Hotel, Taxi, Car, EvCharging, Restaurant, Venue, Other }

/// <summary>One part of a trip: a train, a night in a hotel, a dinner, a charge for the car. Times are local to where it is.</summary>
public sealed record Leg
{
    public required string Id { get; init; }
    public LegKind Kind { get; init; }
    public string Title { get; init; } = "";
    public required DateOnly Date { get; init; }
    public TimeOnly? Starts { get; init; }

    /// <summary>When it ends: the arrival, or the checkout morning for a hotel (<see cref="EndDate"/>).</summary>
    public TimeOnly? Ends { get; init; }

    /// <summary>The last day, for a hotel stay of several nights or a car hired for days; the same day when empty.</summary>
    public DateOnly? EndDate { get; init; }

    /// <summary>Where it starts, and where it ends for something that moves (King's Cross to York).</summary>
    public string? From { get; init; }
    public string? To { get; init; }

    public string? Provider { get; init; }

    /// <summary>The booking reference, as on the confirmation.</summary>
    public string? Reference { get; init; }
    public string? Notes { get; init; }

    /// <summary>For a car: electric, so a long drive wants a charge on the way.</summary>
    public bool Electric { get; init; }

    /// <summary>Files kept with it: the e-ticket, the hotel's confirmation PDF.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>The booking mail it came from, so it opens again.</summary>
    public string? MailId { get; init; }

    public DateOnly LastDay => EndDate ?? Date;

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>A trip: who it is for, when, and its legs.</summary>
public sealed record Trip
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Who is travelling (<see cref="People.Principal"/> id).</summary>
    public string? For { get; init; }
    public string? CompanyId { get; init; }
    public required DateOnly Starts { get; init; }
    public required DateOnly Ends { get; init; }
    public IReadOnlyList<Leg> Legs { get; init; } = [];
    public string? Notes { get; init; }

    /// <summary>Who else is going, by travel profile id (<see cref="TravelProfile.Id"/>); the person it is for comes with their own profile.</summary>
    public IReadOnlyList<string> Travellers { get; init; } = [];

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>Something missing from a trip, on a day.</summary>
public sealed record TripGap(DateOnly Date, string Text);

/// <summary>
/// The travel planner's rules: legs in order, the gaps (a night with nowhere to stay, a place nothing gets you
/// from, a connection missed, a long electric drive with no charge), a booking mail read for its kind, reference and
/// date, and the travel document's lines. Text people read uses the invariant culture.
/// </summary>
public static partial class Trips
{
    /// <summary>A drive longer than this in an electric car wants a charge on the way.</summary>
    public static readonly TimeSpan LongDrive = TimeSpan.FromHours(2.5);

    public static IReadOnlyList<Leg> InOrder(Trip trip) =>
        [.. trip.Legs.OrderBy(l => l.Date).ThenBy(l => l.Starts ?? TimeOnly.MinValue).ThenBy(l => l.Kind == LegKind.Hotel ? 1 : 0)];

    public static bool Moves(LegKind kind) => kind is LegKind.Train or LegKind.Flight or LegKind.Taxi or LegKind.Car;

    /// <summary>What is missing, day by day.</summary>
    public static IReadOnlyList<TripGap> Gaps(Trip trip)
    {
        var gaps = new List<TripGap>();
        var legs = InOrder(trip);

        // Every night away needs somewhere to stay.
        for (var night = trip.Starts; night < trip.Ends; night = night.AddDays(1))
            if (!legs.Any(l => l.Kind == LegKind.Hotel && l.Date <= night && l.LastDay > night))
                gaps.Add(new TripGap(night, $"Nowhere to stay on the night of {Day(night)}"));

        // Where one journey ends, the next one starts, unless something gets you between them.
        var moving = legs.Where(l => Moves(l.Kind) && l.From is not null && l.To is not null).ToList();
        for (var i = 0; i + 1 < moving.Count; i++)
        {
            var (arrive, leave) = (moving[i], moving[i + 1]);
            if (leave.Date == arrive.Date && arrive.Ends is { } at && leave.Starts is { } go && go < at)
                gaps.Add(new TripGap(leave.Date, $"{leave.Title} leaves at {Clock(go)}, before {arrive.Title} arrives at {Clock(at)}"));
            else if (!Same(arrive.To, leave.From) && leave.Date == arrive.Date)
                gaps.Add(new TripGap(leave.Date, $"Nothing gets from {arrive.To} to {leave.From}"));
        }

        // A long electric drive with no charge that day.
        foreach (var drive in legs.Where(l => l.Kind == LegKind.Car && l.Electric && l.Starts is { } s && l.Ends is { } e && e - s > LongDrive))
            if (!legs.Any(l => l.Kind == LegKind.EvCharging && l.Date == drive.Date))
                gaps.Add(new TripGap(drive.Date, $"{drive.Title} is over {LongDrive.TotalHours:0.#} hours electric with no charge planned"));

        return [.. gaps.OrderBy(g => g.Date)];
    }

    private static bool Same(string? a, string? b) =>
        string.Equals(Squeeze(a), Squeeze(b), StringComparison.Ordinal) || Squeeze(a).Contains(Squeeze(b), StringComparison.Ordinal) || Squeeze(b).Contains(Squeeze(a), StringComparison.Ordinal);

    private static string Squeeze(string? text) => new([.. (text ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    [GeneratedRegex(@"(?:booking|confirmation|reservation|order)\s*(?:reference|ref|number|no\.?|code)?\s*[:#]?\s*(?<ref>[A-Z0-9]{5,12})\b", RegexOptions.IgnoreCase)]
    private static partial Regex ReferenceIn();

    [GeneratedRegex(@"\b(?<d>[0-9]{1,2})(?:st|nd|rd|th)?\s+(?<m>Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\.?(?:\s+(?<y>[0-9]{4}))?", RegexOptions.IgnoreCase)]
    private static partial Regex DateIn();

    [GeneratedRegex(@"\b(?<h>[01]?[0-9]|2[0-3])[:.](?<min>[0-5][0-9])\b")]
    private static partial Regex TimeIn();

    /// <summary>
    /// A booking confirmation read as a leg: its kind from the sender and words (LNER, Trainline; a hotel; an
    /// airline; Uber; OpenTable), its reference, and its first date and time. The person checks and changes it.
    /// </summary>
    public static Leg FromBooking(string subject, string text, string? from, DateOnly received)
    {
        var all = $"{from} {subject} {text}";
        LegKind kind = all switch
        {
            _ when Has(all, "lner", "trainline", "avanti", "gwr", "crosscountry", "northern", "eurostar", "train", "rail") => LegKind.Train,
            _ when Has(all, "flight", "airways", "easyjet", "ryanair", "jet2", "boarding", "airline") => LegKind.Flight,
            _ when Has(all, "hotel", "premier inn", "travelodge", "booking.com", "check-in", "check in", "your stay", "night") => LegKind.Hotel,
            _ when Has(all, "uber", "taxi", "cab", "bolt", "addison lee") => LegKind.Taxi,
            _ when Has(all, "opentable", "restaurant", "table for", "dinner", "lunch reservation") => LegKind.Restaurant,
            _ when Has(all, "charging", "chargepoint", "instavolt", "gridserve", "pod point", "ionity") => LegKind.EvCharging,
            _ when Has(all, "car hire", "rental car", "enterprise", "hertz", "europcar") => LegKind.Car,
            _ when Has(all, "ticket", "admission", "entry", "venue", "parking") => LegKind.Venue,
            _ => LegKind.Other,
        };
        var date = DateIn().Match(all) is { Success: true } d
            && DateOnly.TryParseExact($"{d.Groups["d"].Value} {d.Groups["m"].Value[..3]} {(d.Groups["y"].Success ? d.Groups["y"].Value : received.Year.ToString(CultureInfo.InvariantCulture))}",
                "d MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var found)
            ? (found < received.AddDays(-1) && !d.Groups["y"].Success ? found.AddYears(1) : found) : received;
        TimeOnly? time = TimeIn().Match(text) is { Success: true } t
            ? new TimeOnly(int.Parse(t.Groups["h"].Value, CultureInfo.InvariantCulture), int.Parse(t.Groups["min"].Value, CultureInfo.InvariantCulture)) : null;
        return new Leg
        {
            Id = Leg.NewId(),
            Kind = kind,
            Title = subject.Trim(),
            Date = date,
            Starts = time,
            Provider = from,
            Reference = ReferenceIn().Match(all) is { Success: true } r ? r.Groups["ref"].Value.ToUpperInvariant() : null,
        };
    }

    private static bool Has(string text, params string[] words) => words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    public static string Name(LegKind kind) => kind switch
    {
        LegKind.EvCharging => "EV charging",
        _ => kind.ToString(),
    };

    /// <summary>One line for a leg on the travel document: "09:00 to 11:12 Train, King's Cross to York, LNER, ref ABC123".</summary>
    public static string Line(Leg leg)
    {
        var when = leg.Starts is { } s ? Clock(s) + (leg.Ends is { } e ? " to " + Clock(e) : "") : "";
        var where = leg.From is not null && leg.To is not null ? $"{leg.From} to {leg.To}" : leg.To ?? leg.From;
        var nights = leg.Kind == LegKind.Hotel && leg.LastDay > leg.Date ? $"{leg.LastDay.DayNumber - leg.Date.DayNumber} nights" : null;
        return string.Join(", ", new[] { when, $"{Name(leg.Kind)}: {leg.Title}", where, nights, leg.Provider, leg.Reference is { } r ? "ref " + r : null }
            .Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    /// <summary>The travel document: the trip's days, each with its legs in order, and the gaps still to fill.</summary>
    public static IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)> Document(Trip trip)
    {
        var days = new List<(string, IReadOnlyList<string>)>();
        for (var day = trip.Starts; day <= trip.Ends; day = day.AddDays(1))
        {
            var lines = InOrder(trip).Where(l => l.Date == day).Select(Line).ToList();
            if (lines.Count > 0)
                days.Add((Day(day), lines));
        }
        var gaps = Gaps(trip);
        if (gaps.Count > 0)
            days.Add(("Still to sort", [.. gaps.Select(g => g.Text)]));
        return days;
    }

    /// <summary>The trips not over yet, soonest first: the ones a booking mail or a file is offered to.</summary>
    public static IReadOnlyList<Trip> Upcoming(IEnumerable<Trip> trips, DateOnly today) =>
        [.. trips.Where(t => t.Ends >= today).OrderBy(t => t.Starts).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>A trip with a leg added; the trip's days stretch to take it when it falls outside them.</summary>
    public static Trip WithLeg(Trip trip, Leg leg) => trip with
    {
        Legs = [.. trip.Legs.Where(l => l.Id != leg.Id), leg],
        Starts = leg.Date < trip.Starts ? leg.Date : trip.Starts,
        Ends = leg.LastDay > trip.Ends ? leg.LastDay : trip.Ends,
    };

    /// <summary>A new trip made from one leg, named after it, over the leg's days.</summary>
    public static Trip FromLeg(Leg leg, string? forWhom = null) => new()
    {
        Id = Trip.NewId(), Name = leg.Title.Length > 0 ? leg.Title : Name(leg.Kind), Starts = leg.Date, Ends = leg.LastDay, For = forWhom, Legs = [leg],
    };

    /// <summary>A trip with a file kept with one of its legs; the same file isn't kept twice.</summary>
    public static Trip WithFile(Trip trip, string legId, string path) => trip with
    {
        Legs = [.. trip.Legs.Select(l => l.Id == legId && !l.Files.Contains(path, StringComparer.OrdinalIgnoreCase) ? l with { Files = [.. l.Files, path] } : l)],
    };

    /// <summary>
    /// A diary entry for a leg: what it is and its title, on its day, from its start to its end when it ends the same
    /// day (an hour when only the start is known), where it goes from and to, and the booking reference.
    /// </summary>
    public static Calendar.CalendarEvent ToEvent(Leg leg, string? diary) => new()
    {
        Id = "leg-" + leg.Id,
        Title = $"{Name(leg.Kind)}: {leg.Title}",
        Date = leg.Date,
        Start = leg.Starts,
        End = leg.Starts is { } start ? (leg.Ends is { } end && end > start && leg.LastDay == leg.Date ? end : start.AddHours(1)) : null,
        Location = leg.From is not null && leg.To is not null ? $"{leg.From} to {leg.To}" : leg.To ?? leg.From,
        Notes = string.Join(", ", new[] { leg.Provider, leg.Reference is { } r ? "ref " + r : null }.Where(p => !string.IsNullOrWhiteSpace(p))) is { Length: > 0 } notes ? notes : null,
        Calendar = diary,
    };

    public static string Day(DateOnly day) => day.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
    private static string Clock(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);
}

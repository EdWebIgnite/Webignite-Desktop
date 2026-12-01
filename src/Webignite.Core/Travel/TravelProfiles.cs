using System.Globalization;
using Webignite.Core.Renewals;

namespace Webignite.Core.Travel;

public enum SeatChoice { None, Aisle, Window }

public enum CardKind { FrequentFlyer, Railcard, Hotel, Other }

/// <summary>
/// A loyalty or travel card: a frequent flyer scheme, a railcard, a hotel's. Its number is a secret, kept in Windows'
/// own password store by <see cref="TravelProfiles.SecretName"/>, never here.
/// </summary>
public sealed record TravelCard
{
    public required string Id { get; init; }
    public CardKind Kind { get; init; }

    /// <summary>The scheme, e.g. "BA Executive Club", "Two Together Railcard", "IHG One Rewards".</summary>
    public string Name { get; init; } = "";

    /// <summary>When it runs out, for a railcard.</summary>
    public DateOnly? Expires { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>
/// How one person likes to travel and what a booking needs: their passport (its number kept in the password store,
/// shown masked), cards, seat, food, airports and stations, and hotels. One for each person worked for and each
/// family member who travels.
/// </summary>
public sealed record TravelProfile
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>The person worked for it belongs to (<see cref="Projects.Principal"/> id), so a trip for them shows it; null for a family member.</summary>
    public string? PrincipalId { get; init; }

    /// <summary>Whose renewals it goes with: the principal's id, or the family's for a child.</summary>
    public string? For { get; init; }

    /// <summary>The name exactly as on the passport, which bookings must match.</summary>
    public string? PassportName { get; init; }
    public string? PassportCountry { get; init; }
    public DateOnly? PassportExpires { get; init; }

    public IReadOnlyList<TravelCard> Cards { get; init; } = [];
    public SeatChoice Seat { get; init; }
    public string? Dietary { get; init; }
    public string? Airports { get; init; }
    public string? Stations { get; init; }
    public string? Hotels { get; init; }
    public string? Notes { get; init; }

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>A passport problem for a trip: whose, and what is wrong.</summary>
public sealed record PassportWarning(TravelProfile Profile, Trip Trip, bool BeforeReturn, string Text);

/// <summary>
/// The rules for travel profiles: who is on a trip, the passport check (many countries want six months left after
/// the day you come home), the masked way a number is shown, the summary a trip shows, and the passport kept in step
/// with a renewal. Text people read uses the invariant culture.
/// </summary>
public static class TravelProfiles
{
    /// <summary>How many months a passport should still run after the trip home.</summary>
    public const int PassportMonths = 6;

    /// <summary>The name a profile's passport number is kept under in the password store.</summary>
    public static string PassportSecret(TravelProfile profile) => SecretName(profile.Id, "passport");

    /// <summary>The name a card's number is kept under in the password store.</summary>
    public static string CardSecret(TravelProfile profile, TravelCard card) => SecretName(profile.Id, card.Id);

    public static string SecretName(string profileId, string field) => $"Travel/{profileId}/{field}";

    /// <summary>A number shown masked: dots, then its last three characters ("•••••• 789"); short ones are all dots.</summary>
    public static string Masked(string? number)
    {
        var plain = (number ?? "").Trim();
        if (plain.Length == 0)
            return "";
        return plain.Length <= 4 ? new string('•', plain.Length) : "•••••• " + plain[^3..];
    }

    /// <summary>
    /// Who is on a trip: the profile of the person it is for, then the travellers added to it, once each, in the
    /// order they were added.
    /// </summary>
    public static IReadOnlyList<TravelProfile> OnTrip(Trip trip, IEnumerable<TravelProfile> profiles)
    {
        var all = profiles.ToList();
        var on = new List<TravelProfile>();
        if (trip.For is { } who && all.FirstOrDefault(p => p.PrincipalId == who) is { } main)
            on.Add(main);
        foreach (var id in trip.Travellers)
            if (all.FirstOrDefault(p => p.Id == id) is { } more && !on.Contains(more))
                on.Add(more);
        return on;
    }

    /// <summary>
    /// Whether a passport is fine for a trip: it should run at least six months past the day home. Expiring before
    /// the trip ends is worse than expiring within the six months, and is said so. Null when it is fine or no expiry
    /// is written down.
    /// </summary>
    public static PassportWarning? Check(TravelProfile profile, Trip trip)
    {
        if (profile.PassportExpires is not { } expires)
            return null;
        var when = expires.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        if (expires <= trip.Ends)
            return new PassportWarning(profile, trip, true, $"{profile.Name}'s passport runs out on {when}, before {trip.Name} is over");
        if (expires < trip.Ends.AddMonths(PassportMonths))
            return new PassportWarning(profile, trip, false,
                $"{profile.Name}'s passport runs out on {when}, within six months of coming home from {trip.Name}; many countries won't let them in");
        return null;
    }

    /// <summary>The passport problems on every trip not over yet, soonest trip first.</summary>
    public static IReadOnlyList<PassportWarning> Warnings(IEnumerable<Trip> trips, IEnumerable<TravelProfile> profiles, DateOnly today)
    {
        var all = profiles.ToList();
        return [.. Trips.Upcoming(trips, today).SelectMany(trip => OnTrip(trip, all).Select(p => Check(p, trip))).OfType<PassportWarning>()];
    }

    /// <summary>One line a trip shows for a traveller: "Window seat · vegetarian · from Leeds Bradford · passport to May 2031".</summary>
    public static string Summary(TravelProfile profile)
    {
        var parts = new List<string?>
        {
            profile.Seat switch { SeatChoice.Aisle => "Aisle seat", SeatChoice.Window => "Window seat", _ => null },
            profile.Dietary,
            profile.Airports is { Length: > 0 } a ? "flies from " + a : null,
            profile.Stations is { Length: > 0 } s ? "trains from " + s : null,
            profile.PassportExpires is { } e ? "passport to " + e.ToString("MMM yyyy", CultureInfo.InvariantCulture) : "no passport details",
            profile.Cards.Count > 0 ? Wording.Count(profile.Cards.Count, "card") : null,
        };
        return string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    public static string CardLabel(CardKind kind) => kind switch
    {
        CardKind.FrequentFlyer => "Frequent flyer",
        CardKind.Railcard => "Railcard",
        CardKind.Hotel => "Hotel loyalty",
        _ => "Card",
    };

    /// <summary>The key a passport's renewal is found by.</summary>
    public static string PassportSource(TravelProfile profile) => "passport:" + profile.Id;

    /// <summary>
    /// The renewals with the profile's passport in step: a passport renewal is added for a new expiry date, the
    /// existing one moved when the date changes, and taken off when the date is cleared. Everything else as it was.
    /// </summary>
    public static IReadOnlyList<Renewal> WithPassport(IReadOnlyList<Renewal> renewals, TravelProfile profile, DateTimeOffset now)
    {
        var source = PassportSource(profile);
        var there = renewals.FirstOrDefault(r => r.Source == source);
        if (profile.PassportExpires is not { } expires)
            return there is null ? renewals : [.. renewals.Where(r => r != there)];
        var name = profile.Name.Trim() + "'s passport";
        var kept = there is null
            ? new Renewal
            {
                Id = Renewal.NewId(), Name = name, Kind = RenewalKind.Passport, RenewsOn = expires, PeriodMonths = 120,
                For = profile.For ?? profile.PrincipalId, Provider = profile.PassportCountry is { Length: > 0 } c ? c + " passport office" : null,
                Source = source, Created = now,
            }
            : there with { RenewsOn = expires, Name = name };
        return there is not null && there == kept ? renewals : [.. renewals.Where(r => r != there), kept];
    }
}

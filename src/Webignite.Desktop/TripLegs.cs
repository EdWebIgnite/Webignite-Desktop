using Webignite.Core.Travel;

namespace Webignite.Desktop;

/// <summary>
/// Trip legs changed from outside the Trips page: a booking mail made into a leg, a file kept with a leg from Files,
/// a leg put in the diary. Trips are kept in setting <c>trips</c>; each change offers Undo and its note opens the trip.
/// </summary>
public static class TripLegs
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    /// <summary>Puts a leg in the diary of the person the trip is for, with Undo. Returns why not, or null.</summary>
    public static string? AddToDiary(AppServices services, Leg leg, string? forWhom)
    {
        var diary = forWhom is { } who && services.Settings.Diaries.Calendars.Any(c => c.Key == who) ? who : null;
        var entry = Trips.ToEvent(leg, diary);
        if (services.Store.GetEvent(entry.Id) is not null)
            return $"{leg.Title} is in the diary already.";
        var made = services.Store.SaveEvent(entry);
        services.AreasChanged?.Invoke(["calendar"]);
        services.OfferUndo($"Put {made.Title} in the diary", () =>
        {
            services.Store.DeleteEvent(made.Id);
            services.AreasChanged?.Invoke(["calendar"]);
        });
        return null;
    }

    /// <summary>Adds a leg to a trip, or to a new trip made from it when <paramref name="tripId"/> is null; Undo takes it off again.</summary>
    public static Trip AddLeg(AppServices services, string? tripId, Leg leg)
    {
        var before = services.Settings.Trips;
        var trip = tripId is not null && before.FirstOrDefault(t => t.Id == tripId) is { } found ? Trips.WithLeg(found, leg) : Trips.FromLeg(leg);
        services.Settings.Trips = [.. before.Where(t => t.Id != trip.Id), trip];
        services.ShowNote?.Invoke(tripId is null ? $"New trip: {trip.Name}" : $"Added to {trip.Name}", $"{Trips.Name(leg.Kind)}: {leg.Title}. Click to open the trip and check it. Ctrl+Z takes it off again.",
            () => services.Go.Trip(trip.Id));
        services.Undo.Add($"Added {leg.Title} to {trip.Name}", () => services.Settings.Trips = TakeOff(services.Settings.Trips, trip.Id, leg.Id, tripId is null));
        return trip;
    }

    private static IReadOnlyList<Trip> TakeOff(IReadOnlyList<Trip> trips, string tripId, string legId, bool wholeTrip) =>
        wholeTrip ? [.. trips.Where(t => t.Id != tripId)]
            : [.. trips.Select(t => t.Id == tripId ? t with { Legs = [.. t.Legs.Where(l => l.Id != legId)] } : t)];

    /// <summary>Keeps a file with a leg (an e-ticket, a confirmation), with Undo.</summary>
    public static void AddFile(AppServices services, string tripId, string legId, string path)
    {
        if (services.Settings.Trips.FirstOrDefault(t => t.Id == tripId) is not { } trip || trip.Legs.FirstOrDefault(l => l.Id == legId) is not { } leg)
            return;
        services.Settings.Trips = [.. services.Settings.Trips.Select(t => t.Id == tripId ? Trips.WithFile(t, legId, path) : t)];
        services.OfferUndo($"Kept {Path.GetFileName(path)} with {leg.Title}", () =>
            services.Settings.Trips = [.. services.Settings.Trips.Select(t => t.Id == tripId
                ? t with { Legs = [.. t.Legs.Select(l => l.Id == legId ? l with { Files = [.. l.Files.Where(f => !string.Equals(f, path, StringComparison.OrdinalIgnoreCase))] } : l)] }
                : t)]);
    }

    /// <summary>The upcoming trips, each a submenu of its legs, to keep a file with one.</summary>
    public static MenuLine FileMenu(AppServices services, string path)
    {
        var trips = Trips.Upcoming(services.Settings.Trips, Today);
        return MenuLine.Sub("Add to a trip leg", [.. trips.Select(trip => MenuLine.Sub(trip.Name,
            [.. Trips.InOrder(trip).Select(leg => new MenuLine($"{leg.Date:d MMM}  {Trips.Name(leg.Kind)}: {leg.Title}", () => AddFile(services, trip.Id, leg.Id, path)))],
            "No legs yet"))], "No trips coming up");
    }
}

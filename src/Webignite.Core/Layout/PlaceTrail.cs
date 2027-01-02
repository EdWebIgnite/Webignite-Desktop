namespace Webignite.Core.Layout;

/// <summary>A place in the app: the page (<paramref name="Page"/>, one open copy of it) and what is open on it, as the page names it.</summary>
public sealed record AppPlace(string Page, string Spot)
{
    /// <summary>This place is what is left when something open at <paramref name="other"/> is closed: an invoice's list, a task's project.</summary>
    public bool IsAbove(AppPlace other) => Page == other.Page && Spot != other.Spot && (Spot.Length == 0 || other.Spot.StartsWith(Spot + "/", StringComparison.Ordinal));
}

/// <summary>
/// Where the person has been in the app, for the back arrow: every place in the order it was visited, as a browser
/// keeps them. Back goes one further back each time, forward comes back again, and going somewhere new from there
/// drops what was forward. Closing what was open (its own Back, Esc) when the list it came from was the place before
/// counts as going back, so the arrow doesn't open it again.
/// </summary>
public sealed class PlaceTrail
{
    public const int Most = 100;

    private readonly List<AppPlace> back = [];
    private readonly List<AppPlace> forward = [];

    public AppPlace? Now { get; private set; }

    public bool CanGoBack => back.Count > 0;
    public bool CanGoForward => forward.Count > 0;

    /// <summary>The person is at <paramref name="place"/> now. Nothing happens when they were there already.</summary>
    public void Visit(AppPlace place)
    {
        if (place == Now)
            return;
        if (Now is { } from && back.Count > 0 && back[^1] == place && place.IsAbove(from))
        {
            back.RemoveAt(back.Count - 1);
            forward.Add(from);
            Now = place;
            return;
        }
        if (Now is { } left)
            back.Add(left);
        if (back.Count > Most)
            back.RemoveAt(0);
        forward.Clear();
        Now = place;
    }

    /// <summary>
    /// One place back. <paramref name="show"/> opens it and says whether it could: one that is gone (a deleted
    /// client) is left out and the one before it is tried. False when there was none left.
    /// </summary>
    public bool Back(Func<AppPlace, bool> show) => Step(back, forward, show);

    /// <summary>One place forward again, as <see cref="Back"/>.</summary>
    public bool Forward(Func<AppPlace, bool> show) => Step(forward, back, show);

    private bool Step(List<AppPlace> from, List<AppPlace> onto, Func<AppPlace, bool> show)
    {
        while (from.Count > 0)
        {
            var place = from[^1];
            from.RemoveAt(from.Count - 1);
            if (place == Now || !show(place))
                continue;
            if (Now is { } left)
                onto.Add(left);
            Now = place;
            return true;
        }
        return false;
    }
}

namespace Webignite.Core.Layout;

/// <summary>
/// Where the person has been within one page, for its back arrow: each place they left, newest last. Going back
/// takes the newest off, and is not itself remembered, so pressing back again goes further back rather than
/// forward again. A place left for itself is not kept twice in a row, and only the last <see cref="Most"/> are kept.
/// </summary>
public sealed class BackTrail<T>(IEqualityComparer<T>? same = null)
{
    public const int Most = 30;

    private readonly List<T> places = [];
    private readonly IEqualityComparer<T> same = same ?? EqualityComparer<T>.Default;

    public bool CanGoBack => places.Count > 0;

    /// <summary>The person went from <paramref name="from"/> to <paramref name="to"/>. Nothing is kept when the two are the same.</summary>
    public void Moved(T from, T to)
    {
        if (same.Equals(from, to))
            return;
        if (places.Count > 0 && same.Equals(places[^1], from))
            return;
        places.Add(from);
        if (places.Count > Most)
            places.RemoveAt(0);
    }

    /// <summary>Takes the place to go back to, or false when there is none.</summary>
    public bool TryBack(out T place)
    {
        if (places.Count == 0)
        {
            place = default!;
            return false;
        }
        place = places[^1];
        places.RemoveAt(places.Count - 1);
        return true;
    }
}

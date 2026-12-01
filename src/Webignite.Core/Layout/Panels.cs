namespace Webignite.Core.Layout;

/// <summary>
/// How the panes of a page are laid out: their order left to right, how wide each one is, and which are
/// hidden. Saved per page, so the app opens the way it was left.
/// </summary>
public sealed record PanelLayout
{
    /// <summary>Every pane the page has, left to right, hidden ones included.</summary>
    public IReadOnlyList<string> Order { get; init; } = [];

    /// <summary>Widths in pixels for panes that were dragged. A pane not here keeps its usual width.</summary>
    public IReadOnlyDictionary<string, double> Widths { get; init; } = new Dictionary<string, double>();

    public IReadOnlyList<string> Hidden { get; init; } = [];

    public bool IsShown(string pane) => !Hidden.Contains(pane, StringComparer.Ordinal);
}

public static class Panels
{
    /// <summary>Narrower than this and a pane is no use; dragging stops here.</summary>
    public const double MinWidth = 160;

    public static PanelLayout Default(params string[] panes) => new() { Order = panes };

    /// <summary>The panes on screen, left to right.</summary>
    public static List<string> Visible(PanelLayout layout) => layout.Order.Where(layout.IsShown).ToList();

    /// <summary>The last pane showing can't be hidden, or there would be nothing left on the page.</summary>
    public static bool CanHide(PanelLayout layout, string pane) => layout.IsShown(pane) && Visible(layout).Count > 1;

    /// <summary>
    /// Which pane the small handle on the divider between <paramref name="left"/> and <paramref name="right"/>
    /// folds away: the side one, never the page's main pane, so a side pane folds to a strip at its own edge
    /// (My day's task pane goes back to the right, not My day to the left). With no main pane named, the left one.
    /// </summary>
    public static string HandleFor(string left, string right, string? main) => left == main ? right : left;

    public static PanelLayout Show(PanelLayout layout, string pane, bool show)
    {
        if (!layout.Order.Contains(pane, StringComparer.Ordinal))
            return layout;
        if (show)
            return layout with { Hidden = layout.Hidden.Where(h => h != pane).ToList() };
        if (!CanHide(layout, pane))
            return layout;
        return layout with { Hidden = [.. layout.Hidden, pane] };
    }

    /// <summary>Moves a pane one place left (-1) or right (+1), past hidden panes so the change is visible.</summary>
    public static PanelLayout Move(PanelLayout layout, string pane, int by)
    {
        var visible = Visible(layout);
        var at = visible.IndexOf(pane);
        if (at < 0 || by == 0)
            return layout;
        var to = Math.Clamp(at + Math.Sign(by), 0, visible.Count - 1);
        if (to == at)
            return layout;
        // Swap with its visible neighbour, keeping hidden panes where they were.
        var other = visible[to];
        var order = layout.Order.ToList();
        var i = order.IndexOf(pane);
        var j = order.IndexOf(other);
        (order[i], order[j]) = (order[j], order[i]);
        return layout with { Order = order };
    }

    public static bool CanMove(PanelLayout layout, string pane, int by)
    {
        var visible = Visible(layout);
        var at = visible.IndexOf(pane);
        return at >= 0 && at + Math.Sign(by) >= 0 && at + Math.Sign(by) < visible.Count;
    }

    /// <summary>Remembers a dragged width, never narrower than <see cref="MinWidth"/>.</summary>
    public static PanelLayout Resize(PanelLayout layout, string pane, double width)
    {
        if (!layout.Order.Contains(pane, StringComparer.Ordinal) || double.IsNaN(width) || double.IsInfinity(width))
            return layout;
        var widths = new Dictionary<string, double>(layout.Widths) { [pane] = Math.Round(Math.Max(MinWidth, width)) };
        return layout with { Widths = widths };
    }

    /// <summary>
    /// The widths the fixed panes get in the room there is, so nothing runs off the window after it shrinks or moves
    /// to a smaller screen. The last pane, which takes what's left, keeps at least a quarter of the room (and up to
    /// <see cref="LastMinWidth"/> while that is no more than half); the others
    /// shrink in proportion, never below <see cref="MinWidth"/>. Wanted widths that fit come back as they are, so the
    /// remembered widths return on a bigger screen.
    /// </summary>
    public static IReadOnlyList<double> Fit(IReadOnlyList<double> wanted, double room)
    {
        if (wanted.Count == 0 || room <= 0 || double.IsNaN(room) || double.IsInfinity(room))
            return wanted;
        // The last pane keeps a quarter of the room, or enough to read in (LastMinWidth) while that's no more than half.
        var spare = room - Math.Max(Math.Max(MinWidth, room / 4), Math.Min(LastMinWidth, room / 2));
        var total = wanted.Sum();
        if (total <= spare)
            return wanted;
        var floor = MinWidth * wanted.Count;
        if (spare <= floor)
            return [.. wanted.Select(_ => MinWidth)];
        var scale = (spare - floor) / (total - floor);
        return [.. wanted.Select(w => Math.Floor(MinWidth + Math.Max(0, w - MinWidth) * scale))];
    }

    /// <summary>The least the last pane (the one that takes what's left, such as Mail's reader) gets before side panes fold.</summary>
    public const double LastMinWidth = 340;

    /// <summary>A side pane is folded rather than squeezed narrower than this (or its own width, if less).</summary>
    public const double SideMinWidth = 260;

    /// <summary>
    /// The side panes to fold to their strip for now because the window is too narrow: so long as the last pane would
    /// get less than <see cref="LastMinWidth"/> with the others at their width (no more than <see cref="SideMinWidth"/>),
    /// fold one more, from the left. Never the last pane, the page's main pane, or one the person opened again by its
    /// strip (<paramref name="kept"/>). Nothing is saved; they come back when there's room. <paramref name="wanted"/>
    /// is the width of each showing pane but the last; <paramref name="room"/> the width the panes share.
    /// </summary>
    public static IReadOnlySet<string> Squeezed(IReadOnlyList<string> visible, IReadOnlyList<double> wanted, double room, string? main,
        IReadOnlySet<string>? kept = null, double strip = 28)
    {
        var folded = new HashSet<string>(StringComparer.Ordinal);
        if (visible.Count < 2 || room <= 0 || double.IsNaN(room) || double.IsInfinity(room))
            return folded;
        double Need() => visible.Take(visible.Count - 1).Select((pane, i) => folded.Contains(pane) ? strip : Math.Min(i < wanted.Count ? wanted[i] : SideMinWidth, SideMinWidth)).Sum() + LastMinWidth;
        foreach (var pane in visible.Take(visible.Count - 1))
        {
            if (Need() <= room)
                break;
            if (pane != main && kept?.Contains(pane) != true)
                folded.Add(pane);
        }
        return folded;
    }

    /// <summary>
    /// A saved layout against the panes the page has now: panes added since go on the right, panes that no
    /// longer exist are dropped. The result always has every current pane exactly once.
    /// </summary>
    public static PanelLayout Reconcile(PanelLayout? saved, params string[] panes)
    {
        if (saved is null)
            return Default(panes);
        var order = saved.Order.Where(p => panes.Contains(p, StringComparer.Ordinal)).Distinct().ToList();
        order.AddRange(panes.Where(p => !order.Contains(p, StringComparer.Ordinal)));
        var layout = saved with
        {
            Order = order,
            Hidden = saved.Hidden.Where(h => panes.Contains(h, StringComparer.Ordinal)).Distinct().ToList(),
            Widths = saved.Widths.Where(w => panes.Contains(w.Key, StringComparer.Ordinal)).ToDictionary(w => w.Key, w => Math.Max(MinWidth, w.Value)),
        };
        return Visible(layout).Count == 0 ? layout with { Hidden = [] } : layout;
    }
}

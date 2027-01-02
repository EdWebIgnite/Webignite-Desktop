namespace Webignite.Core.Layout;

/// <summary>
/// How the sidebar was left: tucked away or showing, which groups of pages are folded up, and the order
/// the entries are in. Saved, so the app opens the way it was left.
/// </summary>
public sealed record SidebarLayout
{
    /// <summary>Tucked away to a thin strip with only the button that brings it back.</summary>
    public bool Hidden { get; init; }

    /// <summary>Folded to a narrow strip of page icons, names on hover. Hidden wins when both are set.</summary>
    public bool Icons { get; init; }

    public SidebarMode Mode => Hidden ? SidebarMode.Hidden : Icons ? SidebarMode.Icons : SidebarMode.Open;

    /// <summary>Groups folded up to just their heading.</summary>
    public IReadOnlyList<string> Folded { get; init; } = [];

    /// <summary>
    /// Every entry top to bottom, pages and headings, once the person has moved something. Empty means the
    /// app's own order. A heading's key starts with <see cref="Sidebar.HeadingMark"/>.
    /// </summary>
    public IReadOnlyList<string> Order { get; init; } = [];

    /// <summary>
    /// Pages and tools taken off the menus: the sidebar, the open menu and the dock alike. They keep their
    /// place in <see cref="Order"/>, so one put back returns to where it was. Search and shortcuts still reach them.
    /// </summary>
    public IReadOnlyList<string> Off { get; init; } = [];

    /// <summary>
    /// The small tools have been moved off the menus onto the Tools page once (<see cref="Sidebar.TuckTools"/>).
    /// After that, which of them show on the menus is the person's choice, kept in <see cref="Off"/> like the rest.
    /// </summary>
    public bool ToolsTucked { get; init; }

    /// <summary>Tools the app got later that were kept off the menus once too (<see cref="Sidebar.TuckAdded"/>).</summary>
    public IReadOnlyList<string> Tucked { get; init; } = [];

    public bool IsOpen(string group) => !Folded.Contains(group, StringComparer.Ordinal);

    /// <summary>Taken off the menus. Overview never is (<see cref="Sidebar.First"/>), even when a layout from before says so.</summary>
    public bool IsOff(string key) => key != Sidebar.First && Off.Contains(key, StringComparer.Ordinal);
}

/// <summary>The three ways the sidebar can be: open with names, folded to icons, or tucked away.</summary>
public enum SidebarMode
{
    Open,
    Icons,
    Hidden,
}

/// <summary>
/// The rules for the sidebar. Entries are keys: a page is its page name, a heading is "#" and the group's
/// name. A page belongs to the nearest heading above it; pages above the first heading belong to no group.
/// The last heading and what follows it (the spacer and Settings) stay at the bottom.
/// </summary>
public static class Sidebar
{
    public const string HeadingMark = "#";

    /// <summary>
    /// Overview, the page the app opens on, is always the first entry, above every group, and stays on the menus: it
    /// is the way home, as Settings is the way to everything else.
    /// </summary>
    public const string First = "Overview";

    public static string Heading(string group) => HeadingMark + group;
    public static bool IsHeading(string key) => key.StartsWith(HeadingMark, StringComparison.Ordinal);

    /// <summary>The headings in Planner's own list, which fold as the groups do.</summary>
    public const string PlannerWork = "planner-work", PlannerPlan = "planner-plan";

    /// <summary>How it shows: a window too narrow for the names has icons instead, whatever is saved.</summary>
    public static SidebarMode Showing(SidebarLayout layout, bool narrow) =>
        narrow && layout.Mode == SidebarMode.Open ? SidebarMode.Icons : layout.Mode;

    /// <summary>
    /// The button and Ctrl+B go round the three: open, then icons only, then tucked away, then open again. It goes on
    /// from what is on screen, so in a narrow window, where open shows as icons, it is icons and tucked away in turn.
    /// </summary>
    public static SidebarLayout Toggle(SidebarLayout layout, bool narrow = false) => Show(layout, Showing(layout, narrow) switch
    {
        SidebarMode.Open => SidebarMode.Icons,
        SidebarMode.Icons => SidebarMode.Hidden,
        _ => SidebarMode.Open,
    });

    public static SidebarLayout Show(SidebarLayout layout, SidebarMode mode) =>
        layout with { Hidden = mode == SidebarMode.Hidden, Icons = mode == SidebarMode.Icons };

    /// <summary>Folds a group up or opens it out. A group not on the sidebar is left alone.</summary>
    public static SidebarLayout Fold(SidebarLayout layout, string group, bool open)
    {
        if (open)
            return layout.IsOpen(group) ? layout : layout with { Folded = layout.Folded.Where(g => g != group).ToList() };
        return layout.IsOpen(group) ? layout with { Folded = [.. layout.Folded, group] } : layout;
    }

    /// <summary>
    /// Whether an entry may be taken off the menus. Headings can't (a group with nothing showing goes by itself),
    /// nor Settings, which is the way back, nor Planner's Home, which Planner opens on, nor Overview (<see cref="First"/>).
    /// </summary>
    public static bool CanTakeOff(string key) => !IsHeading(key) && key is not ("Settings" or "Home" or First);

    /// <summary>Takes an entry off every menu. It keeps its place for when it is put back.</summary>
    public static SidebarLayout TakeOff(SidebarLayout layout, string key) =>
        !CanTakeOff(key) || layout.IsOff(key) ? layout : layout with { Off = [.. layout.Off, key] };

    /// <summary>Puts an entry back on the menus, where it was.</summary>
    public static SidebarLayout PutBack(SidebarLayout layout, string key) =>
        layout.IsOff(key) ? layout with { Off = [.. layout.Off.Where(k => k != key)] } : layout;

    /// <summary>Everything back on the menus.</summary>
    public static SidebarLayout PutAllBack(SidebarLayout layout) => layout.Off.Count == 0 ? layout : layout with { Off = [] };

    /// <summary>
    /// The usual entries the person took off go back on the menus. What lives on an area's page stays as it is: off
    /// unless pinned, and a pinned one stays pinned.
    /// </summary>
    public static SidebarLayout PutAllBack(SidebarLayout layout, IReadOnlyList<string> tools) =>
        layout.Off.All(key => tools.Contains(key, StringComparer.Ordinal)) ? layout
            : layout with { Off = [.. layout.Off.Where(key => tools.Contains(key, StringComparer.Ordinal))] };

    /// <summary>
    /// The first time the areas' pages exist, what isn't used every day comes off the menus: it lives on its area's
    /// page, and what the person pins there shows on the menus again. Done once, so a pinned one stays pinned.
    /// </summary>
    public static SidebarLayout TuckTools(SidebarLayout layout, IReadOnlyList<string> tools) =>
        layout.ToolsTucked ? layout : layout with { ToolsTucked = true, Off = [.. layout.Off.Union(tools, StringComparer.Ordinal)] };

    /// <summary>
    /// Tools added to the app after the menus became a shortlist stay off them as well, each once, so an update doesn't
    /// grow someone's menu and one pinned afterwards stays pinned.
    /// </summary>
    public static SidebarLayout TuckAdded(SidebarLayout layout, IReadOnlyList<string> added)
    {
        var fresh = added.Except(layout.Tucked, StringComparer.Ordinal).ToList();
        return fresh.Count == 0 ? layout : layout with { Tucked = [.. layout.Tucked, .. fresh], Off = [.. layout.Off.Union(fresh, StringComparer.Ordinal)] };
    }

    /// <summary>
    /// The menu keys of what is on the dock: a page by its name, a tool, and for a group everything under its heading.
    /// Someone who uses the dock keeps these on the menus when the rest moves to the areas' pages, as the dock is
    /// their shortlist already and only shows what is on the menus.
    /// </summary>
    public static List<string> OnDock(IReadOnlyList<string> dock, IReadOnlyList<string> defaults)
    {
        var keys = new List<string>();
        foreach (var name in dock)
        {
            if (DockKeys.AsTool(name) is { } tool)
                keys.Add("tool-" + tool);
            else if (DockKeys.AsGroup(name) is { } group)
                keys.AddRange(defaults.Where(key => !IsHeading(key) && GroupOf(defaults, key) == group));
            else
                keys.Add(name);
        }
        return keys;
    }

    /// <summary>Whether one of the usual entries has been taken off the menus (one that lives on an area's page doesn't count).</summary>
    public static bool HasTakenOff(SidebarLayout layout, IReadOnlyList<string> defaults, IReadOnlyList<string> tools) =>
        TakenOff(layout, defaults).Any(key => !tools.Contains(key, StringComparer.Ordinal));

    /// <summary>
    /// What the menus show, top to bottom: the entries in the person's order without those taken off, and
    /// without a heading left with nothing under it. The last heading stays: it is the space above Settings.
    /// </summary>
    public static List<string> Shown(SidebarLayout layout, IReadOnlyList<string> defaults)
    {
        var order = Resolve(layout, defaults).Where(key => !layout.IsOff(key)).ToList();
        var last = order.FindLastIndex(IsHeading);
        for (var i = order.Count - 1; i >= 0; i--)
        {
            if (i != last && IsHeading(order[i]) && (i == order.Count - 1 || IsHeading(order[i + 1])))
                order.RemoveAt(i);
        }
        return order;
    }

    /// <summary>The entries taken off that still exist, in the app's own order, for the list of what can be added.</summary>
    public static List<string> TakenOff(SidebarLayout layout, IReadOnlyList<string> defaults) => [.. defaults.Where(layout.IsOff)];

    /// <summary>Back to the app's own order with every group open. Hidden or showing stays as it is.</summary>
    public static SidebarLayout Reset(SidebarLayout layout) => layout with { Order = [], Folded = [] };

    /// <summary>
    /// The entries top to bottom: the saved order where there is one, with anything the app has added since
    /// slotted in after the entry it follows by default, and anything that no longer exists dropped. Overview is
    /// first whatever was saved: an order saved while it sat under Planner has it moved to the top.
    /// </summary>
    public static List<string> Resolve(SidebarLayout layout, IReadOnlyList<string> defaults)
    {
        var order = layout.Order.Where(defaults.Contains).Distinct().ToList();
        if (order.Count == 0)
            order = [.. defaults];
        else
        {
            for (var i = 0; i < defaults.Count; i++)
            {
                if (order.Contains(defaults[i]))
                    continue;
                var after = i == 0 ? -1 : order.IndexOf(defaults[i - 1]);
                order.Insert(after + 1, defaults[i]);
            }
        }
        if (order.Remove(First))
            order.Insert(0, First);
        return order;
    }

    /// <summary>The heading a page sits under, or null above the first heading.</summary>
    public static string? GroupOf(IReadOnlyList<string> order, string page)
    {
        string? group = null;
        foreach (var key in order)
        {
            if (IsHeading(key))
                group = key[HeadingMark.Length..];
            else if (key == page)
                return group;
        }
        return null;
    }

    /// <summary>Whether it can go that way. <paramref name="hidden"/> says what else isn't on the menus (a feature switched off).</summary>
    public static bool CanMove(SidebarLayout layout, IReadOnlyList<string> defaults, string key, int by, Func<string, bool>? hidden = null) =>
        Moved(Resolve(layout, defaults), key, by, k => layout.IsOff(k) || hidden?.Invoke(k) == true) is not null;

    /// <summary>
    /// Moves a page one place up (-1) or down (+1), past headings too, so it can change group. Moves a
    /// heading with its whole group, past the neighbouring group. Nothing moves into or out of the bottom. What isn't on
    /// the menus is stepped over, or the move would change nothing anyone can see.
    /// </summary>
    public static SidebarLayout Move(SidebarLayout layout, IReadOnlyList<string> defaults, string key, int by, Func<string, bool>? hidden = null)
    {
        var moved = Moved(Resolve(layout, defaults), key, by, k => layout.IsOff(k) || hidden?.Invoke(k) == true);
        return moved is null ? layout : layout with { Order = moved };
    }

    public static bool CanMoveTo(SidebarLayout layout, IReadOnlyList<string> defaults, string key, string target, bool below) =>
        MovedTo(Resolve(layout, defaults), key, target, below) is { } moved && !moved.SequenceEqual(Resolve(layout, defaults));

    /// <summary>
    /// Drops an entry next to another, as when it's dragged: just above <paramref name="target"/>, or just below
    /// it. A page can land anywhere above the bottom, so it can change group; dropped just below a heading it
    /// goes first in that group. A heading takes its pages with it and lands before the target's group when
    /// dropped above that group's heading, otherwise after the group. Nothing moves into or out of the bottom.
    /// </summary>
    public static SidebarLayout MoveTo(SidebarLayout layout, IReadOnlyList<string> defaults, string key, string target, bool below)
    {
        var order = Resolve(layout, defaults);
        var moved = MovedTo(order, key, target, below);
        return moved is null || moved.SequenceEqual(order) ? layout : layout with { Order = moved };
    }

    private static List<string>? MovedTo(List<string> order, string key, string target, bool below)
    {
        var at = order.IndexOf(key);
        var to = order.IndexOf(target);
        var pinned = order.FindLastIndex(IsHeading);
        if (at < 0 || to < 0 || key == target || pinned < 0 || at >= pinned || to > pinned || (to == pinned && below)
            || key == First || (target == First && !below))
            return null;
        if (!IsHeading(key))
        {
            var rest = order.Where(k => k != key).ToList();
            var place = rest.IndexOf(target) + (below ? 1 : 0);
            rest.Insert(place, key);
            return rest;
        }
        var firstHeading = order.FindIndex(IsHeading);
        if (to < firstHeading)
            return null;
        var blocks = Blocks(order, firstHeading, pinned);
        var source = blocks.Find(b => b.Start == at);
        // The pinned heading itself stands for the end of the last group.
        var into = to == pinned ? blocks[^1] : blocks.Find(b => to >= b.Start && to < b.Start + b.Length);
        if (into == source)
            return null;
        var before = to != pinned && to == into.Start && !below;
        var block = order.Skip(source.Start).Take(source.Length).ToList();
        var others = order.Take(source.Start).Concat(order.Skip(source.Start + source.Length)).ToList();
        var anchor = others.IndexOf(order[into.Start]) + (before ? 0 : into.Length);
        others.InsertRange(anchor, block);
        return others;
    }

    private static List<string>? Moved(List<string> order, string key, int by, Func<string, bool> hidden)
    {
        var at = order.IndexOf(key);
        var pinned = order.FindLastIndex(IsHeading);
        if (at < 0 || by == 0 || pinned < 0 || at >= pinned || key == First)
            return null;
        var step = Math.Sign(by);
        if (!IsHeading(key))
        {
            var to = at + step;
            while (to >= 0 && to < pinned && !IsHeading(order[to]) && hidden(order[to]))
                to += step;
            if (to < 0 || to >= pinned || order[to] == First)
                return null;
            order.RemoveAt(at);
            order.Insert(to, key);
            return order;
        }
        // A heading takes its pages with it and swaps with the group next to it.
        var firstHeading = order.FindIndex(IsHeading);
        var blocks = Blocks(order, firstHeading, pinned);
        var block = blocks.FindIndex(b => b.Start == at);
        var other = block + step;
        // A group with nothing showing isn't on the menus either.
        while (other >= 0 && other < blocks.Count && order.Skip(blocks[other].Start + 1).Take(blocks[other].Length - 1).All(hidden))
            other += step;
        if (other < 0 || other >= blocks.Count)
            return null;
        var moving = order.GetRange(at, blocks[block].Length);
        var to2 = step < 0 ? blocks[other].Start : blocks[other].Start + blocks[other].Length - moving.Count;
        order.RemoveRange(at, moving.Count);
        order.InsertRange(to2, moving);
        return order;
    }

    // The movable groups: each heading with its pages, from the first heading up to the pinned one.
    private static List<(int Start, int Length)> Blocks(List<string> order, int from, int to)
    {
        var blocks = new List<(int, int)>();
        var start = from;
        for (var i = from + 1; i <= to; i++)
        {
            if (IsHeading(order[i]))
            {
                blocks.Add((start, i - start));
                start = i;
            }
        }
        return blocks;
    }

    /// <summary>
    /// A saved layout against the sidebar as it is now: a group that no longer exists is forgotten. When the app
    /// has a group the saved order doesn't know, the order starts afresh, as the new group takes pages from the
    /// others and would otherwise stand empty with its pages left where they were.
    /// </summary>
    public static SidebarLayout Reconcile(SidebarLayout? saved, params string[] groups)
    {
        if (saved is null)
            return new SidebarLayout();
        var newGroup = saved.Order.Count > 0 && groups.Any(g => !saved.Order.Contains(Heading(g), StringComparer.Ordinal));
        return saved with
        {
            Folded = saved.Folded.Where(g => g is PlannerWork or PlannerPlan || groups.Contains(g, StringComparer.Ordinal)).Distinct().ToList(),
            Order = newGroup ? [] : saved.Order,
        };
    }
}

using System.Globalization;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Renewals;
using Webignite.Core.Retainers;

namespace Webignite.Core.Layout;

/// <summary>How the app's pages are reached: the sidebar, or a dock along the bottom.</summary>
public enum MenuKind
{
    /// <summary>
    /// The list down the left. No longer offered: Webignite has no side tray, so the tabs across the top (with their
    /// drawers) and the dock are the way round. A PC that saved it still reads its settings and gets the dock.
    /// </summary>
    Sidebar,

    /// <summary>
    /// One button that opened the whole menu over the page. No longer offered (nobody used it), but a PC that saved
    /// it must still read its settings, so the name stays and <see cref="MenuKinds.Offered"/> turns it into the dock.
    /// </summary>
    Button,

    /// <summary>A bar of the pages used most along the bottom, with the rest behind More.</summary>
    Dock,
}

public static class MenuKinds
{
    /// <summary>
    /// The menu to show for what was saved: always the dock. The Menu button and the sidebar are gone; the dock
    /// keeps the page the whole width, and More opens every page, as the button did.
    /// </summary>
    public static MenuKind Offered(MenuKind saved) => MenuKind.Dock;
}

/// <summary>Where the way round the app sits: the tabs across the top, the dock along the bottom, or both.</summary>
public enum MenuPlaces
{
    /// <summary>The tabs across the top only, with their drawers; the dock is off. The start for everyone.</summary>
    Top,

    /// <summary>The dock along the bottom only; the tabs across the top are hidden.</summary>
    Dock,

    /// <summary>The tabs across the top and the dock along the bottom.</summary>
    Both,

    /// <summary>The side menu down the left, as Webignite always had it; no tabs across the top and no dock.</summary>
    Side,
}

public static class MenuPlacesRules
{
    public static bool ShowsTabs(MenuPlaces places) => places is MenuPlaces.Top or MenuPlaces.Both;

    public static bool ShowsDock(MenuPlaces places) => places is MenuPlaces.Dock or MenuPlaces.Both;

    public static bool ShowsSide(MenuPlaces places) => places == MenuPlaces.Side;

    /// <summary>
    /// Where the menu goes for a PC that saved its menu before the choice of places: the side menu for one that had
    /// the sidebar, the dock for one that had the dock. Asked once; what is picked in Settings after that stays.
    /// </summary>
    public static MenuPlaces Moved(MenuKind saved, MenuPlaces places) => places != MenuPlaces.Top ? places : saved switch
    {
        MenuKind.Sidebar => MenuPlaces.Side,
        MenuKind.Dock => MenuPlaces.Dock,
        _ => places,
    };
}

/// <summary>The few words beside a page in the menu saying how things stand there, and whether something is late.</summary>
public sealed record MenuFigure(string Text, bool Late = false);

/// <summary>Everything the menu's figures are worked out from, read by the app when the menu opens.</summary>
public sealed record MenuFacts
{
    public required DateOnly Today { get; init; }
    public IReadOnlyList<StoredDocument> Documents { get; init; } = [];
    public int UnreadMail { get; init; }
    public IReadOnlyList<Renewal> Renewals { get; init; } = [];
    public IReadOnlyList<Retainer> Retainers { get; init; } = [];

    /// <summary>The retainer invoices already drafted (their keys), so one isn't counted as still to go out.</summary>
    public IReadOnlySet<string> Drafted { get; init; } = new HashSet<string>();

    /// <summary>What came in so far this month.</summary>
    public decimal ReceivedThisMonth { get; init; }

    /// <summary>The currency <see cref="ReceivedThisMonth"/> is in; null for the app's.</summary>
    public string? Currency { get; init; }

    public IReadOnlyList<Client> Clients { get; init; } = [];
}

/// <summary>
/// What the menu says beside its pages, worked out with the same rules the pages themselves use. Keyed by the
/// page's name, as Core doesn't know the pages themselves. A page with nothing to say has no figure.
/// </summary>
public static class MenuFigures
{
    public static IReadOnlyDictionary<string, MenuFigure> For(IReadOnlyList<StoredDocument> documents, DateOnly today, int unreadMail = 0) =>
        For(new MenuFacts { Today = today, Documents = documents, UnreadMail = unreadMail });

    public static IReadOnlyDictionary<string, MenuFigure> For(MenuFacts facts)
    {
        var today = facts.Today;
        var documents = facts.Documents;
        var figures = new Dictionary<string, MenuFigure>();
        var owed = Receivables.Owed(documents);
        if (owed > 0)
            figures["Invoices"] = new MenuFigure(Money.ShowWholeSum(documents.Select(d => (Receivables.Outstanding(d), d.Document.Currency))) + " owed", documents.Any(d => Receivables.IsOverdue(d, today)));
        var out_ = Receivables.QuotesOut(documents, today);
        if (out_ > 0)
            figures["Quotes"] = new MenuFigure(Money.ShowWholeSum(documents.Where(d => Receivables.IsOpenQuote(d, today)).Select(d => (d.Document.Total ?? 0, d.Document.Currency))) + " out");
        var waiting = Approvals.Waiting(documents).Count;
        if (waiting > 0)
            figures["Overview"] = new MenuFigure(string.Create(CultureInfo.InvariantCulture, $"{waiting} waiting"));
        if (facts.UnreadMail > 0)
            figures["Mail"] = new MenuFigure(string.Create(CultureInfo.InvariantCulture, $"{facts.UnreadMail} unread"));
        if (facts.ReceivedThisMonth > 0)
            figures["Money"] = new MenuFigure(Money.ShowWholeSum([(facts.ReceivedThisMonth, facts.Currency)]) + " in");
        if (Renewing(facts.Renewals, today) is { } renewing)
            figures["Renewals"] = renewing;
        if (GoingOut(facts.Retainers, facts.Drafted, today) is { } goingOut)
            figures["Retainers"] = goingOut;
        // Domains and hosting is a tab on the retainers' page (Recurring): its figure shows there when one is late,
        // or when no retainer has anything to say.
        if (figures.TryGetValue("Renewals", out var renews) && (renews.Late || !figures.ContainsKey("Retainers")))
            figures["Retainers"] = renews;
        // Billing is quotes, invoices, money and what recurs in one entry: it says the most pressing of theirs. Something
        // late comes first, then what is owed, what is out on quotes, what recurs, and what came in.
        string[] billing = ["Invoices", "Retainers", "Quotes", "Money"];
        var said = billing.Where(figures.ContainsKey).Select(page => figures[page]).ToList();
        if ((said.FirstOrDefault(f => f.Late) ?? said.FirstOrDefault()) is { } pressing)
            figures["Billing"] = pressing;
        var building = facts.Clients.Count(Onboarding.InProgress);
        if (building > 0)
            figures["Clients"] = new MenuFigure(building == 1 ? "1 new site" : string.Create(CultureInfo.InvariantCulture, $"{building} new sites"));
        return figures;
    }

    // Past its date comes first, as that is the one that can cost a client their site.
    private static MenuFigure? Renewing(IReadOnlyList<Renewal> renewals, DateOnly today)
    {
        var overdue = renewals.Count(r => RenewalRules.State(r, today) == RenewalState.Overdue);
        if (overdue > 0)
            return new MenuFigure(string.Create(CultureInfo.InvariantCulture, $"{overdue} overdue"), Late: true);
        var soon = renewals.Where(r => RenewalRules.State(r, today) == RenewalState.DueSoon).OrderBy(r => r.RenewsOn).ToList();
        return soon.Count switch
        {
            0 => null,
            1 => new MenuFigure("1 renews " + Wording.Day(soon[0].RenewsOn, today)),
            _ => new MenuFigure(string.Create(CultureInfo.InvariantCulture, $"{soon.Count} renew soon")),
        };
    }

    // The next day retainer invoices are drafted, and how many that day.
    private static MenuFigure? GoingOut(IReadOnlyList<Retainer> retainers, IReadOnlySet<string> drafted, DateOnly today)
    {
        var next = retainers.Select(r => RetainerSchedule.NextDate(r, drafted, today)).Where(d => d is not null).Select(d => d!.Value).ToList();
        if (next.Count == 0)
            return null;
        var first = next.Min();
        var count = next.Count(d => d == first);
        var when = first <= today ? "today" : first.Year == today.Year && first.Month == today.Month ? "on the " + (first.Day == 31 ? "31st" : Wording.DayOfMonth(first.Day)) : Wording.Day(first, today);
        return new MenuFigure(count == 1 ? $"1 goes out {when}" : string.Create(CultureInfo.InvariantCulture, $"{count} go out {when}"));
    }
}

/// <summary>The tabs across the top of a page that is several pages in one (Billing).</summary>
public static class PageTabs
{
    /// <summary>A tab's name, with how many wait there after it when any do: "Invoices · 2".</summary>
    public static string Title(string name, int waiting) =>
        waiting > 0 ? string.Create(CultureInfo.InvariantCulture, $"{name} · {waiting}") : name;
}

/// <summary>Which pages sit on the dock, by name, in order. The person adds and takes off their own.</summary>
public static class DockPages
{
    /// <summary>More than this and the dock no longer fits a small window.</summary>
    public const int Most = 12;

    /// <summary>What the dock holds until the person changes it.</summary>
    public static readonly IReadOnlyList<string> Usual = ["Overview", "Mail", "Home", "Billing", "Files", "Notes"];

    /// <summary>
    /// The dock as saved, without pages the app no longer has, or the usual ones when nothing is saved. Overview, the
    /// page the app opens on, is always first (<see cref="Sidebar.First"/>), even on a dock saved without it.
    /// </summary>
    public static IReadOnlyList<string> Shown(IReadOnlyList<string>? saved, IReadOnlyCollection<string> known) =>
        [.. Pinned(Moved(saved ?? Usual)).Where(known.Contains).Distinct().Take(Most)];

    private static IReadOnlyList<string> Pinned(IReadOnlyList<string> dock) => [Sidebar.First, .. dock.Where(p => p != Sidebar.First)];

    /// <summary>
    /// A dock saved before clients, quotes, invoices, money and what recurs became tabs of one entry (Clients and
    /// billing, kept as "Billing"): it stands where the first of them stood, once.
    /// </summary>
    public static IReadOnlyList<string> Moved(IReadOnlyList<string> dock) =>
        [.. dock.Select(page => page is "Clients" or "Quotes" or "Invoices" or "Money" or "Retainers" ? "Billing" : page).Distinct()];

    public static bool CanAdd(IReadOnlyList<string> dock, string page) => !dock.Contains(page) && dock.Count < Most;

    public static IReadOnlyList<string> Add(IReadOnlyList<string> dock, string page) => CanAdd(dock, page) ? [.. dock, page] : dock;

    /// <summary>Overview can't be taken off, nor the last page: an empty dock would leave only More.</summary>
    public static bool CanRemove(IReadOnlyList<string> dock, string page) => page != Sidebar.First && dock.Contains(page) && dock.Count > 1;

    public static IReadOnlyList<string> Remove(IReadOnlyList<string> dock, string page) => CanRemove(dock, page) ? [.. dock.Where(p => p != page)] : dock;

    /// <summary>
    /// The dock to save after a change to what shows on it. What is saved but doesn't show just now (taken off the
    /// menus, or of a feature that is switched off) stays, after the one it followed, for when it is back.
    /// </summary>
    public static IReadOnlyList<string> Kept(IReadOnlyList<string>? saved, IReadOnlyList<string> shown, IReadOnlyList<string> changed)
    {
        var before = Pinned(Moved(saved ?? Usual)).Distinct().ToList();
        var kept = changed.ToList();
        for (var i = 0; i < before.Count; i++)
        {
            if (shown.Contains(before[i]) || kept.Contains(before[i]))
                continue;
            var after = before.Take(i).LastOrDefault(kept.Contains);
            kept.Insert(after is null ? kept.Count : kept.IndexOf(after) + 1, before[i]);
        }
        return kept;
    }

    /// <summary>
    /// Moves one along the dock, to just before or just after another. The dock is left as it is when either isn't
    /// on it, or when one is moved onto itself. Overview stays first: it isn't moved, and nothing goes before it.
    /// </summary>
    public static IReadOnlyList<string> Move(IReadOnlyList<string> dock, string page, string beside, bool after)
    {
        if (page == beside || !dock.Contains(page) || !dock.Contains(beside) || page == Sidebar.First || (beside == Sidebar.First && !after))
            return dock;
        var moved = dock.Where(p => p != page).ToList();
        moved.Insert(moved.IndexOf(beside) + (after ? 1 : 0), page);
        return moved;
    }
}

/// <summary>
/// The order of what is in a tab's ribbon. Until the person drags something it is the app's own; after that theirs is
/// kept for that tab, by the names <see cref="DockKeys"/> gives pages and tools.
/// </summary>
public static class RibbonOrder
{
    /// <summary>
    /// What the ribbon shows, in the person's order. Something the app has added since comes after what it follows in
    /// the app's own order.
    /// </summary>
    /// <param name="saved">The order the person left the ribbon in, or null when nothing was moved.</param>
    /// <param name="shown">What is in the ribbon now, in the app's own order.</param>
    public static IReadOnlyList<string> Shown(IReadOnlyList<string>? saved, IReadOnlyList<string> shown) =>
        saved is null ? shown : [.. Merged(saved, shown).Where(shown.Contains)];

    /// <summary>
    /// Drops one just before or just after another. What isn't in the ribbon for now, such as a page of a feature that
    /// is switched off, keeps its place for when it is back. Null when nothing would move.
    /// </summary>
    public static IReadOnlyList<string>? Move(IReadOnlyList<string>? saved, IReadOnlyList<string> shown, string item, string beside, bool after)
    {
        if (item == beside || !shown.Contains(item) || !shown.Contains(beside))
            return null;
        var order = Merged(saved ?? [], shown);
        order.Remove(item);
        order.Insert(order.IndexOf(beside) + (after ? 1 : 0), item);
        return order.Where(shown.Contains).SequenceEqual(Shown(saved, shown)) ? null : order;
    }

    private static List<string> Merged(IReadOnlyList<string> saved, IReadOnlyList<string> shown)
    {
        var order = saved.Distinct().ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            if (!order.Contains(shown[i]))
                order.Insert(i == 0 ? 0 : order.IndexOf(shown[i - 1]) + 1, shown[i]);
        }
        return order;
    }
}

/// <summary>
/// What a name on the dock stands for. A page goes by its own name ("Mail"), as it always has; a tool and a whole
/// group of the menu carry what they are in front, so a saved dock from before still reads the same.
/// </summary>
public static class DockKeys
{
    private const string ToolMark = "tool:";
    private const string GroupMark = "group:";

    public static string Tool(string kind) => ToolMark + kind;

    public static string Group(string key) => GroupMark + key;

    /// <summary>The tool's kind, when the name is a tool's.</summary>
    public static string? AsTool(string key) => key.StartsWith(ToolMark, StringComparison.Ordinal) ? key[ToolMark.Length..] : null;

    /// <summary>The group's key, when the name is a group's. A group on the dock opens a short list of what is in it.</summary>
    public static string? AsGroup(string key) => key.StartsWith(GroupMark, StringComparison.Ordinal) ? key[GroupMark.Length..] : null;
}

/// <summary>The small things that can sit beside the dock, in the space left and right of it.</summary>
public enum BarWidget { Today, Clock, Timer, Chat, Search, QuickNote, Sync, Notifications, Browser }

/// <summary>Which side of the dock.</summary>
public enum BarSide { Left, Right }

/// <summary>What sits left and right of the dock, in order.</summary>
public sealed record BarLayout(IReadOnlyList<BarWidget> Left, IReadOnlyList<BarWidget> Right)
{
    public IEnumerable<BarWidget> All => Left.Concat(Right);
}

/// <summary>What sits beside the dock. The person adds, moves and takes off their own.</summary>
public static class DockBar
{
    /// <summary>What a new install shows: the day on the left, Sync now, chat and the time on the right.</summary>
    public static readonly BarLayout Usual = new([BarWidget.Today], [BarWidget.Sync, BarWidget.Chat, BarWidget.Clock]);

    /// <summary>
    /// Tucked away and never on the bar: the timer, as the work isn't billed by the hour (Time is still under More and
    /// in search, with what it kept). A bar saved with it shows without it.
    /// </summary>
    public static bool IsTucked(BarWidget widget) => widget == BarWidget.Timer;

    /// <summary>Everything a person can put beside the dock.</summary>
    public static IReadOnlyList<BarWidget> Offered { get; } = [.. Enum.GetValues<BarWidget>().Where(w => !IsTucked(w))];

    /// <summary>What each is called where the person picks them.</summary>
    public static string Name(BarWidget widget) => widget switch
    {
        BarWidget.Today => "Today's date",
        BarWidget.Clock => "Clock",
        BarWidget.Timer => "Timer",
        BarWidget.Chat => "Chat",
        BarWidget.Search => "Search",
        BarWidget.QuickNote => "Quick note",
        BarWidget.Sync => "Sync now",
        BarWidget.Notifications => "Notifications",
        BarWidget.Browser => "Browser",
        _ => throw new ArgumentOutOfRangeException(nameof(widget), widget, null),
    };

    /// <summary>
    /// The bar as saved, or the usual one when nothing is saved. Names this version doesn't know are left out, and
    /// one saved on both sides stays only where it comes first. Both sides empty is allowed: that is a bare dock.
    /// </summary>
    public static BarLayout Shown(IReadOnlyList<string>? left, IReadOnlyList<string>? right)
    {
        if (left is null && right is null)
            return Usual;
        var seen = new HashSet<BarWidget>();
        List<BarWidget> Read(IReadOnlyList<string>? saved) =>
            [.. (saved ?? []).Select(name => Enum.TryParse<BarWidget>(name, out var widget) && Enum.IsDefined(widget) ? widget : (BarWidget?)null)
                .Where(widget => widget is not null && !IsTucked(widget.Value) && seen.Add(widget.Value)).Select(widget => widget!.Value)];
        var onLeft = Read(left);
        return new(onLeft, Read(right));
    }

    /// <summary>What isn't on the bar yet, in the order of <see cref="BarWidget"/>.</summary>
    public static IReadOnlyList<BarWidget> Available(BarLayout bar) => [.. Offered.Except(bar.All)];

    /// <summary>Adds one at the end of a side. One already on the bar moves to that side.</summary>
    public static BarLayout Add(BarLayout bar, BarWidget widget, BarSide side)
    {
        var without = Remove(bar, widget);
        return side == BarSide.Left ? without with { Left = [.. without.Left, widget] } : without with { Right = [.. without.Right, widget] };
    }

    public static BarLayout Remove(BarLayout bar, BarWidget widget) =>
        new([.. bar.Left.Where(w => w != widget)], [.. bar.Right.Where(w => w != widget)]);

    /// <summary>Moves one to the other side of the dock, or leaves the bar as it is when it isn't on it.</summary>
    public static BarLayout Across(BarLayout bar, BarWidget widget) =>
        bar.Left.Contains(widget) ? Add(bar, widget, BarSide.Right) : bar.Right.Contains(widget) ? Add(bar, widget, BarSide.Left) : bar;

    /// <summary>The names to save for a side.</summary>
    public static IReadOnlyList<string> Saved(IReadOnlyList<BarWidget> side) => [.. side.Select(w => w.ToString())];
}

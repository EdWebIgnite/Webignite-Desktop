using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Layout;

namespace Webignite.Desktop.ViewModels;

/// <summary>A page or tool in a tab's drawer: an icon over a short name.</summary>
public sealed partial class DrawerItem(string title, string icon, Action open, Action close, Action? popOut = null) : ObservableObject
{
    /// <summary>Its name in the order kept for the ribbon: the page's or the tool's, as on the dock.</summary>
    public string Key { get; init; } = title;

    /// <summary>The page it opens, to mark it in the ribbon while it is on screen; null for a tool or Templates.</summary>
    public Desktop.Page? Page { get; init; }

    /// <summary>Its page is the one on screen.</summary>
    [ObservableProperty] public partial bool IsCurrent { get; set; }

    /// <summary>The middle button: the page in a window of its own. A tool has a window of its own already.</summary>
    public void PopOut()
    {
        close();
        (popOut ?? open)();
    }

    public string Title { get; } = title;
    public string Icon { get; } = icon;

    [RelayCommand]
    private void Open()
    {
        close();
        open();
    }
}

/// <summary>
/// The drawers under the tabs across the top. Resting the pointer on a tab opens a small drawer of that area's
/// pages and tools, each an icon with a short name; clicking the tab itself still opens the whole area. This is the
/// way round the app in place of a side tray. What a drawer holds is made when it opens.
/// </summary>
public sealed partial class MainDrawerPart(MainViewModel main, AppServices services) : ObservableObject
{
    /// <summary>The tab whose drawer is open, or null when none is.</summary>
    [ObservableProperty] public partial AppArea? Area { get; private set; }

    /// <summary>What the open drawer holds.</summary>
    [ObservableProperty] public partial IReadOnlyList<DrawerItem> Items { get; private set; } = [];

    public bool IsOpen => Area is not null;

    partial void OnAreaChanged(AppArea? value) => OnPropertyChanged(nameof(IsOpen));

    /// <summary>Opens a tab's drawer. An area with one page only has no drawer: its tab is enough.</summary>
    public void Show(AppArea area)
    {
        var items = For(area);
        if (items.Count < 2)
        {
            Close();
            return;
        }
        Items = items;
        Area = area;
    }

    public void Close()
    {
        Area = null;
        Items = [];
    }

    // The ribbon, as Word has one: under the tabs, the pages and tools of the tab whose page is on screen, the page
    // itself marked. It follows the page; a page that belongs to no tab (Settings) leaves it as it was.

    /// <summary>The tab whose pages the ribbon shows.</summary>
    [ObservableProperty] public partial AppArea? RibbonArea { get; private set; }

    /// <summary>Which area the ribbon shows, for its icons' colour: one is true at a time.</summary>
    public bool RibbonIsMail => RibbonArea == AppArea.Mail;
    public bool RibbonIsPlanner => RibbonArea == AppArea.Planner;
    public bool RibbonIsAccounts => RibbonArea == AppArea.Business;
    public bool RibbonIsComputer => RibbonArea == AppArea.Computer;
    public bool RibbonIsTools => RibbonArea == AppArea.Tools;

    partial void OnRibbonAreaChanged(AppArea? value)
    {
        foreach (var name in new[] { nameof(RibbonIsMail), nameof(RibbonIsPlanner), nameof(RibbonIsAccounts), nameof(RibbonIsComputer), nameof(RibbonIsTools) })
            OnPropertyChanged(name);
        FollowMail();
    }

    /// <summary>
    /// The Mail page on screen while the ribbon shows Mail's pages: its buttons (Archive, Delete and the rest) go in the
    /// ribbon after a divider, as small icons when it is folded, and the page leaves its own row out. Null with no tabs
    /// across the top, and while a click on another tab shows that tab's ribbon.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsStrip))]
    public partial MailViewModel? RibbonMail { get; private set; }

    partial void OnRibbonMailChanged(MailViewModel? oldValue, MailViewModel? newValue)
    {
        oldValue?.ActionsInRibbon = false;
        newValue?.ActionsInRibbon = true;
    }

    /// <summary>Looks again at whether the ribbon has Mail's buttons: the page on screen, the menu or the ribbon's tab changed.</summary>
    internal void FollowMail() =>
        RibbonMail = main.MenuPart.HasTopTabs && RibbonArea == AppArea.Mail && main.Current is { IsBuilt: true, Page: MailViewModel mail } ? mail : null;

    /// <summary>There is something in the ribbon's strip: the pages, or while folded only Mail's buttons.</summary>
    public bool ShowsStrip => ShowsRibbon || (HasRibbon && RibbonMail is not null);

    /// <summary>What the ribbon shows, made when its tab changes.</summary>
    [ObservableProperty] public partial IReadOnlyList<DrawerItem> RibbonItems { get; private set; } = [];

    /// <summary>The ribbon folded away (Ctrl+F1, or the arrow at its end), kept for next time.</summary>
    public bool RibbonFolded
    {
        get => services.Settings.Appearance.RibbonFolded;
        set
        {
            if (value == RibbonFolded)
                return;
            services.Settings.Appearance = services.Settings.Appearance with { RibbonFolded = value };
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowsRibbon));
            OnPropertyChanged(nameof(ShowsStrip));
        }
    }

    public bool ShowsRibbon => !RibbonFolded && RibbonItems.Count > 0;

    /// <summary>The ribbon's strip is there at all: not on Overview, which has none (<see cref="Clear"/>).</summary>
    public bool HasRibbon => RibbonItems.Count > 0;

    partial void OnRibbonItemsChanged(IReadOnlyList<DrawerItem> value)
    {
        OnPropertyChanged(nameof(ShowsRibbon));
        OnPropertyChanged(nameof(HasRibbon));
        OnPropertyChanged(nameof(ShowsStrip));
    }

    /// <summary>Overview is on screen: no ribbon, so the strip goes and the page has the room.</summary>
    public void Clear()
    {
        RibbonArea = null;
        RibbonItems = [];
    }

    [RelayCommand]
    private void ToggleRibbon() => RibbonFolded = !RibbonFolded;

    /// <summary>The page on screen changed: the ribbon shows its tab's pages, with it marked.</summary>
    public void Follow(AppArea? area, Desktop.Page? page)
    {
        if (area is { } shown && shown != RibbonArea)
        {
            RibbonArea = shown;
            RibbonItems = For(shown);
        }
        foreach (var item in RibbonItems)
            item.IsCurrent = item.Page is { } p && p == page;
    }

    /// <summary>The ribbon made again for the tab it shows, e.g. after the personal assistant tools were switched on or off.</summary>
    public void Refresh()
    {
        if (RibbonArea is { } area)
            RibbonItems = For(area);
    }

    /// <summary>Drops something in the ribbon beside another, as when it's dragged; the order is kept for that tab.</summary>
    public void MoveInRibbon(DrawerItem item, DrawerItem beside, bool after)
    {
        if (RibbonArea is not { } area || RibbonOrder.Move(SavedOrder(area), [.. Usual(area).Select(i => i.Key)], item.Key, beside.Key, after) is not { } order)
            return;
        KeepOrder(area, order);
        // The same buttons in their new places, so the open page stays marked.
        RibbonItems = Sorted(area, RibbonItems);
    }

    /// <summary>The ribbon on screen was put in an order of the person's own.</summary>
    public bool RibbonMoved => RibbonArea is { } area && SavedOrder(area) is not null;

    /// <summary>The ribbon on screen back in the app's own order.</summary>
    public void UsualRibbonOrder()
    {
        if (RibbonArea is not { } area || !RibbonMoved)
            return;
        KeepOrder(area, null);
        var usual = Usual(area).Select(i => i.Key).ToList();
        RibbonItems = [.. RibbonItems.OrderBy(i => usual.IndexOf(i.Key))];
    }

    private IReadOnlyList<string>? SavedOrder(AppArea area) => services.Settings.Appearance.RibbonOrder?.GetValueOrDefault(area.ToString());

    private void KeepOrder(AppArea area, IReadOnlyList<string>? order)
    {
        var all = new Dictionary<string, IReadOnlyList<string>>(services.Settings.Appearance.RibbonOrder ?? new Dictionary<string, IReadOnlyList<string>>());
        if (order is null)
            all.Remove(area.ToString());
        else
            all[area.ToString()] = order;
        services.Settings.Appearance = services.Settings.Appearance with { RibbonOrder = all.Count == 0 ? null : all };
    }

    private IReadOnlyList<DrawerItem> Sorted(AppArea area, IReadOnlyList<DrawerItem> items)
    {
        if (SavedOrder(area) is not { } saved)
            return items;
        var order = RibbonOrder.Shown(saved, [.. Usual(area).Select(i => i.Key)]).ToList();
        return [.. items.OrderBy(i => order.IndexOf(i.Key))];
    }

    /// <summary>What a tab's drawer and ribbon hold, in the person's own order where they dragged them about.</summary>
    public IReadOnlyList<DrawerItem> For(AppArea area) => Sorted(area, Usual(area));

    // In the order the area's own page lists it.
    private List<DrawerItem> Usual(AppArea area)
    {
        var items = new List<DrawerItem>();
        void Page(string title, string icon, Desktop.Page page) => items.Add(new DrawerItem(title, icon, () => services.Go.To(page), Close, () => main.OpenInWindow(main[page])) { Key = page.ToString(), Page = page });
        void Tool(string title, string icon, ToolKind kind) => items.Add(new DrawerItem(title, icon, () => services.Go.Tool(kind), Close) { Key = DockKeys.Tool(kind.ToString()) });

        switch (area)
        {
            case AppArea.Mail:
                Page("Mail", "Mail", Desktop.Page.Mail);
                Page("Contacts", "Contacts", Desktop.Page.Contacts);
                break;
            case AppArea.Planner:
                // The Planner's own pages as its menu lists them, the template gallery for a new project, then the
                // person's own pages. Overview is a tab of its own, so it isn't here.
                // Its Inbox holds what others do on shared projects, so it waits until there is someone to share with.
                foreach (var module in main.Modules.Where(m => m.InPlanner && !m.OffRibbon && (m.Key != Desktop.Page.Inbox || services.MaySync) && !m.IsOff(services.Settings)))
                    Page(module.Title, module.Icon, module.Key);
                items.Add(new DrawerItem("Templates", "Clipboard", services.Go.NewProject, Close));
                Page("My pages", "Tiles", Desktop.Page.MyPages);
                break;
            case AppArea.Business:
                // Accounts: Clients and billing is five pages in one, each with its own place, as they're used most.
                foreach (var tab in main.BillingTabs)
                    Page(tab.Module.Title, tab.Module.Icon, tab.Module.Key);
                foreach (var entry in ToolCatalogue.All.Where(e => e.Area == AppArea.Business && e.Page is { } p && p != Desktop.Page.Billing))
                    Page(entry.Title, entry.Icon, entry.Page!.Value);
                break;
            default:
                foreach (var entry in ToolCatalogue.All.Where(e => e.Area == area))
                {
                    if (entry.Kind is { } kind)
                        Tool(entry.Title, entry.Icon, kind);
                    else if (entry.Page is { } page)
                        Page(entry.Title, entry.Icon, page);
                }
                break;
        }
        return items;
    }
}

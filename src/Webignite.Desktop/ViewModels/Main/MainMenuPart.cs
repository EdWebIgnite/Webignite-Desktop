using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Layout;

namespace Webignite.Desktop.ViewModels;

// The way round the app besides the tabs and their ribbon: a dock of the pages used most along the bottom (Settings,
// Look and feel, Menu), and More, which opens the whole menu over the page. The menu lists the ribbon's tabs in their
// order, each with its pages and tools under the tab's name, and picks through SelectedNav, so a page, a tool, a
// project or one of My pages opens the same way from any of them.
public sealed partial class MainMenuPart(AppServices services, MainViewModel main) : ViewModelBase
{
    public MenuKind Menu => services.Settings.Appearance.Menu;
    /// <summary>The dock is along the bottom: it is off unless the person chose it in Settings.</summary>
    public bool IsDockMenu => Menu == MenuKind.Dock && MenuPlacesRules.ShowsDock(services.Settings.Appearance.Places);

    /// <summary>The side menu is down the left (Settings, Look and feel, Menu: Side menu), in place of the tabs and the dock.</summary>
    public bool IsSidebarMenu => MenuPlacesRules.ShowsSide(services.Settings.Appearance.Places);

    /// <summary>The tabs across the top are showing: hidden when the person chose the dock alone or the side menu.</summary>
    public bool HasTopTabs => !IsSidebarMenu && (!IsDockMenu || MenuPlacesRules.ShowsTabs(services.Settings.Appearance.Places));

    /// <summary>
    /// There are no tabs across the top, so what sits beside them (the bell, the Browser, an update that is ready,
    /// the version) and the pages with everything in an area are on the whole menu instead.
    /// </summary>
    public bool HasNoTabs => !HasTopTabs;

    /// <summary>The whole menu is open over the page.</summary>
    [ObservableProperty] public partial bool IsMenuOpen { get; set; }

    /// <summary>The menu's columns, made each time it opens, so figures and the person's order are as they are now.</summary>
    public ObservableCollection<MenuColumn> MenuColumns { get; } = [];

    /// <summary>While editing: what has been taken off the menus, to put back with a click.</summary>
    public ObservableCollection<MenuEntry> MenuAvailable { get; } = [];

    public bool NothingAvailable => MenuAvailable.Count == 0;

    /// <summary>The pages on the dock.</summary>
    public ObservableCollection<MenuEntry> Dock { get; } = [];

    private MenuKind? lastKind;

    /// <summary>The look changed. Only a change of the menu's own kind closes the open menu; adding to the dock leaves it open.</summary>
    internal void MenuKindChanged()
    {
        if (lastKind is { } was && was != Menu)
            IsMenuOpen = false;
        lastKind = Menu;
        foreach (var name in new[] { nameof(Menu), nameof(IsDockMenu), nameof(HasTopTabs), nameof(HasNoTabs), nameof(IsSidebarMenu) })
            OnPropertyChanged(name);
        main.DrawerPart.FollowMail();
        FillDock();
        main.DockBarPart.FillBar();
    }

    [RelayCommand]
    private void ToggleMenu()
    {
        if (!IsMenuOpen)
            FillMenu();
        IsMenuOpen = !IsMenuOpen;
    }

    // However the menu is closed (Esc, a click beside it), editing ends with it.
    partial void OnIsMenuOpenChanged(bool value)
    {
        if (!value)
            IsMenuEditing = false;
    }

    /// <summary>Search, the Browser or chat, from the buttons on the whole menu: it makes way for what they open.</summary>
    [RelayCommand]
    private void FromMenu(string what)
    {
        IsMenuOpen = false;
        (what switch
        {
            "search" => main.Search.ShowCommand,
            "browser" => main.OpenBrowserCommand,
            _ => (System.Windows.Input.ICommand)main.OpenChatCommand,
        }).Execute(null);
    }

    [RelayCommand]
    private void CloseMenu()
    {
        IsMenuOpen = false;
        IsMenuEditing = false;
    }

    // Choosing what is on the menus, as a phone's quick settings are edited: the menu opens with a minus on each
    // entry, and what has been taken off waits under Available with a plus. It works from all three kinds of menu.

    /// <summary>The open menu is being edited: a click takes an entry off or puts it back, and entries can be dragged.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMenuBrowsing))]
    public partial bool IsMenuEditing { get; set; }

    public bool IsMenuBrowsing => !IsMenuEditing;

    /// <summary>True when one of the usual entries has been taken off, so Put the usual ones back has something to do.</summary>
    public bool HasMenuTakenOff => main.Sidebar.HasTakenOff;

    [RelayCommand]
    private void EditMenu()
    {
        IsMenuEditing = true;
        FillMenu();
        IsMenuOpen = true;
    }

    /// <summary>Done: back to the menu as it is used.</summary>
    [RelayCommand]
    private void DoneEditingMenu()
    {
        IsMenuEditing = false;
        FillMenu();
    }

    [RelayCommand]
    private void PutAllBackOnMenu() => main.Sidebar.PutAllBack();

    /// <summary>Drops an entry of the open menu beside another while editing; one that was off comes back on there.</summary>
    public void MoveInMenu(MenuEntry entry, MenuEntry target, bool below)
    {
        if (!CanMoveInMenu(entry, target))
            return;
        if (entry.IsOff)
            main.Sidebar.PutBack(entry.Item);
        main.Sidebar.MoveTo(entry.Item, target.Item, below);
    }

    public bool CanMoveInMenu(MenuEntry entry, MenuEntry target) =>
        IsMenuEditing && !ReferenceEquals(entry, target) && !target.IsOff && main.Sidebar.CanDrag(entry.Item) && main.Sidebar.CanDrag(target.Item)
        && !(entry.Item is Module { InPlanner: true }) && !(target.Item is Module { InPlanner: true });

    // What is on the menus changed: the dock drops what was taken off, and the open menu is drawn again.
    internal void MenusChanged()
    {
        OnPropertyChanged(nameof(HasMenuTakenOff));
        FillDock();
        if (IsMenuOpen)
            FillMenu();
    }

    [RelayCommand]
    private void PickFromMenu(MenuEntry? entry)
    {
        // A group on the dock opens its own short list; there is nothing to go to.
        if (entry is null || entry.Item is NavGroup or NavHeading)
            return;
        if (IsMenuEditing)
        {
            if (entry.IsOff)
                main.Sidebar.PutBack(entry.Item);
            else
                main.Sidebar.TakeOff(entry.Item);
            return;
        }
        IsMenuOpen = false;
        // The Planner entry opens Planner's Home; its own pages are in the menu's Planner column.
        main.SelectedNav = entry.Item is SectionLink ? main[Page.Home] : entry.Item;
    }

    [RelayCommand]
    private void AddToDock(MenuEntry? entry) => ChangeDock(entry, DockPages.Add);

    [RelayCommand]
    private void TakeOffDock(MenuEntry? entry) => ChangeDock(entry, DockPages.Remove);

    /// <summary>Drags one along the dock, to just before or after another.</summary>
    public void MoveOnDock(MenuEntry entry, MenuEntry beside, bool after)
    {
        if (entry.PageKey is not { } key || beside.PageKey is not { } target)
            return;
        var now = DockNow();
        var moved = DockPages.Move(now, key, target, after);
        if (!moved.SequenceEqual(now))
            KeepDock(now, moved);
    }

    /// <summary>
    /// Drags a page or tool to another place inside a group's list on the dock. It is the same order the sidebar and
    /// the menu behind More keep, so it changes there too.
    /// </summary>
    public void MoveInGroup(MenuEntry entry, MenuEntry beside, bool below)
    {
        if (CanMoveInGroup(entry, beside))
            main.Sidebar.MoveTo(entry.Item, beside.Item, below);
    }

    public bool CanMoveInGroup(MenuEntry entry, MenuEntry beside) =>
        !ReferenceEquals(entry, beside) && !entry.IsSection && !beside.IsSection && entry.Item is Module or ToolLink && beside.Item is Module or ToolLink
        && main.Sidebar.CanDrag(entry.Item) && main.Sidebar.CanDrag(beside.Item)
        && entry.Item is Module { InPlanner: true } == beside.Item is Module { InPlanner: true };

    /// <summary>The entry on the dock by its name there, as it stands now; null when it has been taken off.</summary>
    public MenuEntry? OnDock(string key) => Dock.FirstOrDefault(e => e.PageKey == key);

    private void ChangeDock(MenuEntry? entry, Func<IReadOnlyList<string>, string, IReadOnlyList<string>> change)
    {
        if (entry?.PageKey is not { } key)
            return;
        var now = DockNow();
        var changed = change(now, key);
        // Planner as a group takes the place of Planner's own button, which only opened its Home: one Planner, not two.
        var home = Page.Home.ToString();
        if (key == DockKeys.Group(MainViewModel.PlannerKey) && !now.Contains(key) && now.Contains(home))
            changed = [.. now.Select(k => k == home ? key : k)];
        KeepDock(now, changed);
        FillDock();
        if (IsMenuOpen)
            FillMenu();
    }

    // What is on the dock but not showing just now is kept for when it is back.
    private void KeepDock(IReadOnlyList<string> shown, IReadOnlyList<string> changed)
    {
        var look = services.Settings.Appearance;
        services.Settings.Appearance = look with { Dock = DockPages.Kept(look.Dock, shown, changed) };
    }

    /// <summary>Whether the entry is on the dock, and may be put on it, for the right-click of a row in one of its lists.</summary>
    public bool IsOnDock(MenuEntry entry) => entry.PageKey is { } key && DockNow().Contains(key);

    public bool CanGoOnDock(MenuEntry entry) => entry.PageKey is { } key && DockPages.CanAdd(DockNow(), key);

    // Pages and tools taken off the menus are off the dock too. A group stays while it has a name to show.
    private IReadOnlyList<string> DockNow() => DockPages.Shown(services.Settings.Appearance.Dock,
    [
        // Only what has an entry of its own: not an area's page of tiles, nor a page that is a tab of another (Billing's).
        .. main.Modules.Where(m => !m.IsArea && m.Under is null && !main.Sidebar.IsOff(m)).Select(m => m.Key.ToString()),
        .. main.Sidebar.OnMenus().OfType<ToolLink>().Select(t => DockKeys.Tool(t.Kind.ToString())),
        .. main.Sidebar.OnMenus().OfType<NavGroup>().Where(g => g.CanFold).Select(g => DockKeys.Group(g.Key)),
    ]);

    /// <summary>Makes the dock's entries; called when the menu kind, what is on the dock or the page on screen changes.</summary>
    internal void FillDock()
    {
        lastKind ??= Menu; // the kind the app started with, so the first change of kind is seen as one
        Dock.Clear();
        // While the app is still starting there is no page picked yet; the dock is filled once there is.
        if (!IsDockMenu || main.Selected is null)
            return;
        var keys = DockNow();
        var onMenus = main.Sidebar.OnMenus();
        foreach (var key in keys)
        {
            var canTakeOff = DockPages.CanRemove(keys, key);
            if (DockKeys.AsTool(key) is { } kind)
            {
                var tool = onMenus.OfType<ToolLink>().First(t => t.Kind.ToString() == kind);
                Dock.Add(new MenuEntry(tool, tool.Title, tool.Icon) { PageKey = key, OnDock = true, CanTakeOff = canTakeOff });
            }
            else if (DockKeys.AsGroup(key) is { } groupKey)
            {
                // A whole tab: a click opens a short list of what is in it, just above the dock, as its ribbon has it.
                // Planner's holds its own list: My day and Inbox, the projects under Work, the planning pages under Plan.
                var group = onMenus.OfType<NavGroup>().First(g => g.Key == groupKey);
                var inside = InList(group, keys);
                Dock.Add(new MenuEntry(group, group.Name, group.Icon)
                {
                    Counts = group,
                    PageKey = key, OnDock = true, CanTakeOff = canTakeOff, Inside = inside, IsCurrent = inside.Any(e => e.IsCurrent),
                });
            }
            else
            {
                var module = main.Modules.First(m => m.Key.ToString() == key);
                // A page with pages of its own under it opens a short list of them above the dock, as a group does:
                // Planner's button lists Planner's whole menu (its Home first), and a page such as My pages
                // lists itself and what the menu shows under it.
                var under = InList(module, keys);
                // Planner's Home stands for the whole of Planner on the dock, so it is named for it.
                Dock.Add(new MenuEntry(module, module.Key == Page.Home ? "Planner" : module.Title, module.Icon)
                {
                    Inside = under,
                    PageKey = key,
                    // A Planner page on the dock stays lit for the whole of Planner, as the sidebar's Planner entry does.
                    IsCurrent = main.IsOnScreen(module) || (module.Key == Page.Home && main.Selected.InPlanner && !keys.Contains(main.Selected.Key.ToString())),
                    Module = module,
                    Counts = module.Key == Page.Home ? main.PlannerSection : module,
                    OnDock = true,
                    CanTakeOff = canTakeOff,
                });
            }
        }
    }

    /// <summary>What the list of an entry on the dock holds as things stand now: read as it opens, as a project may have been made or renamed since.</summary>
    public IReadOnlyList<MenuEntry> ListOf(string key) => OnDock(key) is { } entry ? InList(entry.Item, DockNow()) : [];

    private List<MenuEntry> InList(object item, IReadOnlyList<string> dock) => item switch
    {
        NavGroup group => [.. InGroup(group, editing: false)
            .Select(i => i is NavHeading or Module { InPlanner: true } ? PlannerEntry(i) : Plain(i, dock)).OfType<MenuEntry>()],
        Module { Key: Page.Home } => [.. main.Sidebar.PlannerItems.Select(PlannerEntry).OfType<MenuEntry>()],
        Module module => UnderOnMenu(module, dock),
        _ => [],
    };

    /// <summary>
    /// What a tab's group holds on the menus, in order. Planner's own list (Home, Inbox, Projects with its projects,
    /// the planning pages) takes the place of the Planner entry and of Planner's pages, so each is listed once.
    /// </summary>
    private IEnumerable<object> InGroup(NavGroup group, bool editing)
    {
        var planned = false;
        var items = (editing ? main.Sidebar.OnMenus() : main.Sidebar.Unfolded())
            .SkipWhile(i => !ReferenceEquals(i, group)).Skip(1).TakeWhile(i => i is not NavGroup);
        foreach (var item in items)
        {
            if (item is SectionLink or Module { InPlanner: true })
            {
                if (planned)
                    continue;
                planned = true;
                foreach (var entry in main.Sidebar.PlannerItems)
                    if (entry is Module || (!editing && entry is SubLink or NavHeading { IsGap: false }))
                        yield return entry;
                continue;
            }
            yield return item;
        }
        // With no tabs to open it, the page with everything in the area comes last.
        if (!editing && HasNoTabs && group.Everything is { } everything)
            yield return everything;
    }

    // The page itself and the links the menu shows straight under it (the person's own pages under My pages);
    // empty when it has none, and then its button simply opens it.
    private List<MenuEntry> UnderOnMenu(Module module, IReadOnlyList<string> dock)
    {
        var links = main.Sidebar.Unfolded().SkipWhile(i => !ReferenceEquals(i, module)).Skip(1).TakeWhile(i => i is SubLink)
            .Select(i => Plain(i, dock)).OfType<MenuEntry>().ToList();
        return links.Count == 0 || Plain(module, dock) is not { } self ? [] : [self, .. links];
    }

    private MenuEntry? PlannerEntry(object item) => item switch
    {
        Module module when !main.Sidebar.IsOff(module) => new MenuEntry(module, module.Title, module.Icon)
            { PageKey = module.Key.ToString(), Module = module, IsCurrent = main.Selected == module && main.SelectedNav is not SubLink },
        SubLink link => new MenuEntry(link, link.Title, link.Icon) { IsCurrent = ReferenceEquals(main.SelectedNav, link) },
        NavHeading { IsGap: false } heading => new MenuEntry(heading, heading.Title, ""),
        _ => null,
    };

    // An entry as a group's short list shows it: no figures, only what it is and whether it is on screen.
    private MenuEntry? Plain(object item, IReadOnlyList<string> dock) => item switch
    {
        Module { IsArea: true } everything => Everything(everything),
        Module { InPlanner: false } module => new MenuEntry(module, module.Title, module.Icon)
            { PageKey = module.Key.ToString(), Module = module, IsCurrent = main.IsOnScreen(module), OnDock = dock.Contains(module.Key.ToString()) },
        ToolLink tool => new MenuEntry(tool, tool.Title, tool.Icon) { PageKey = DockKeys.Tool(tool.Kind.ToString()) },
        SectionLink section => new MenuEntry(section, section.Title, section.Icon) { IsCurrent = main.Selected.InPlanner },
        SubLink link => new MenuEntry(link, link.Title, link.Icon) { IsCurrent = ReferenceEquals(main.SelectedNav, link) },
        _ => null,
    };

    // "Everything in Tools": the area's page of tiles. It is not one of the entries a person puts on a menu or the dock.
    private MenuEntry Everything(Module page) => new(page, "Everything in " + page.Title, "Tiles") { IsCurrent = main.IsOnScreen(page) };

    private const string AboutTheApp = "Ignis";

    /// <summary>Folds a group of the open menu shut, or opens it again; kept, so the menu opens as it was left.</summary>
    [RelayCommand]
    private void FoldInMenu(MenuColumn? column)
    {
        if (column is not { CanFold: true } || IsMenuEditing)
            return;
        var folded = services.Settings.Appearance.MenuFolded ?? [];
        services.Settings.Appearance = services.Settings.Appearance with
        {
            MenuFolded = folded.Contains(column.Key) ? [.. folded.Where(k => k != column.Key)] : [.. folded, column.Key],
        };
        if (IsMenuOpen)
            FillMenu();
    }

    private void FillMenu()
    {
        // Read when the menu opens, so what it says is as things stand now.
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (received, currency) = Webignite.Core.Finance.MoneyCurrency.Together(services.Store.ListEntries(Webignite.Core.Dates.MonthStart(today), today), services.Settings.Companies);
        var figures = MenuFigures.For(new MenuFacts
        {
            Today = today,
            Documents = services.Documents.List(),
            UnreadMail = main[Page.Mail].Badge,
            Renewals = services.Store.ListRenewals(),
            Retainers = services.Store.ListRetainers(),
            Drafted = services.Store.DraftsMade().Keys.ToHashSet(),
            ReceivedThisMonth = Webignite.Core.Finance.Ledger.Sum(received, Webignite.Core.Finance.EntryKind.Received),
            Currency = currency,
            Clients = services.Clients.List(),
        });
        var dock = DockNow();
        MenuColumns.Clear();
        var folded = services.Settings.Appearance.MenuFolded ?? [];
        // A column for each of the ribbon's tabs, named as the tab is, holding what its ribbon holds, then Settings.
        // While editing, only what can be taken off or moved is listed, so not the links that come and go with a page.
        // Overview, above the groups as it is the first tab across the top, has a column of its own first.
        var first = Column("Overview", "overview");
        foreach (var item in main.Sidebar.OnMenus().TakeWhile(item => item is not NavGroup))
            if (Entry(item) is { } entry)
                first.Entries.Add(entry);
        Keep(first);
        var groups = main.Sidebar.OnMenus().OfType<NavGroup>().ToList();
        // A group with nothing on the menu still has its page with everything in it, before Settings at the end.
        if (HasNoTabs && !IsMenuEditing)
            groups.InsertRange(Math.Max(0, groups.Count - 1), main.Sidebar.Groups.Where(g => g.HasEverything && !groups.Contains(g)).ToList());
        foreach (var group in groups)
        {
            // The space above Settings has no name; what follows it is about the app itself.
            var column = group.CanFold ? Column(group.Name, group.Key) : new MenuColumn(AboutTheApp);
            // A tab can go on the dock whole, where it opens a short list of what is in it.
            if (group.CanFold && IsDockMenu && !IsMenuEditing && main.Sidebar.OnMenus().Contains(group))
            {
                var groupKey = DockKeys.Group(group.Key);
                column.Heading = new MenuEntry(group, group.Name, group.Icon)
                {
                    PageKey = groupKey, OnDock = dock.Contains(groupKey),
                    CanAdd = DockPages.CanAdd(dock, groupKey), CanTakeOff = DockPages.CanRemove(dock, groupKey),
                };
            }
            foreach (var item in InGroup(group, IsMenuEditing))
                if (item is not NavHeading && Entry(item) is { } entry)
                    column.Entries.Add(entry);
            Keep(column);
        }
        // What has been taken off, waiting to be put back.
        MenuAvailable.Clear();
        if (IsMenuEditing)
            foreach (var item in main.Sidebar.TakenOff())
                if (Entry(item) is { } entry)
                    MenuAvailable.Add(entry);
        OnPropertyChanged(nameof(NothingAvailable));

        // A group folds shut with a click on its heading, and stays so; while editing all are open to work in.
        MenuColumn Column(string title, string key) => new(title) { Key = key, IsFolded = !IsMenuEditing && folded.Contains(key) };

        void Keep(MenuColumn made)
        {
            if (made.Entries.Count > 0)
                MenuColumns.Add(made);
        }

        MenuEntry? Entry(object item) => Made(item) is { } made
            ? made with { Editing = IsMenuEditing, IsOff = main.Sidebar.IsOff(item), CanTakeOffMenu = main.Sidebar.CanTakeOff(item) }
            : null;

        MenuEntry? Made(object item)
        {
            switch (item)
            {
                case Module { IsArea: true } everything:
                    return Everything(everything);
                case Module module:
                    var key = module.Key.ToString();
                    var figure = figures.GetValueOrDefault(key);
                    return new MenuEntry(module, module.Title, module.Icon)
                    {
                        PageKey = key,
                        Figure = figure?.Text ?? (module.HasBadge ? module.Badge.ToString(System.Globalization.CultureInfo.CurrentCulture) : ""),
                        Late = figure?.Late ?? false,
                        IsCurrent = main.IsOnScreen(module),
                        Module = module,
                        OnDock = dock.Contains(key),
                        CanAdd = IsDockMenu && DockPages.CanAdd(dock, key),
                        CanTakeOff = IsDockMenu && DockPages.CanRemove(dock, key),
                    };
                case ToolLink tool:
                    var toolKey = DockKeys.Tool(tool.Kind.ToString());
                    return new MenuEntry(tool, tool.Title, tool.Icon)
                    {
                        PageKey = toolKey,
                        OnDock = dock.Contains(toolKey),
                        CanAdd = IsDockMenu && DockPages.CanAdd(dock, toolKey),
                        CanTakeOff = IsDockMenu && DockPages.CanRemove(dock, toolKey),
                    };
                case SectionLink section:
                    return new MenuEntry(section, section.Title, section.Icon) { IsCurrent = main.Selected.InPlanner };
                case SubLink link:
                    return new MenuEntry(link, link.Title, link.Icon) { IsCurrent = ReferenceEquals(main.SelectedNav, link) };
                default:
                    return null;
            }
        }
    }
}

/// <summary>A column of the open menu: a group's name and what is in it.</summary>
public sealed class MenuColumn(string title)
{
    public string Title { get; } = title;
    public ObservableCollection<MenuEntry> Entries { get; } = [];

    /// <summary>The name its folded state is kept under; empty for the one that can't be folded (Settings).</summary>
    public string Key { get; init; } = "";
    public bool CanFold => Key.Length > 0;
    public bool IsFolded { get; init; }
    public bool IsOpen => !IsFolded;
    public bool ShowsOpenMark => CanFold && IsOpen;

    /// <summary>The group itself, when it can go on the dock whole; null for the columns that aren't a group.</summary>
    public MenuEntry? Heading { get; set; }
    public bool CanGoOnDock => Heading is not null;

    /// <summary>The group isn't on the dock and the dock has no room left.</summary>
    public bool DockIsFull => Heading is { OnDock: false, CanAdd: false };

    public string? HeadingTip => !CanFold ? null
        : (IsFolded ? "Click to open this group." : "Click to fold this group shut.")
          + (Heading is null ? "" : Heading.OnDock ? " On the dock: right-click to take it off." : " Right-click to put the whole group on the dock.");
}

/// <summary>One thing the menu or the dock opens: a page, a tool, a project or one of My pages.</summary>
public sealed record MenuEntry(object Item, string Title, string Icon)
{
    /// <summary>The menu is being edited: a click takes it off or puts it back.</summary>
    public bool Editing { get; init; }

    /// <summary>It has been taken off the menus.</summary>
    public bool IsOff { get; init; }

    /// <summary>It may be taken off (Settings and Planner's Home may not).</summary>
    public bool CanTakeOffMenu { get; init; }

    public bool ShowsMinus => Editing && !IsOff && CanTakeOffMenu;
    public bool ShowsPlus => Editing && IsOff;
    public bool ShowsFigure => !Editing && HasFigure;

    /// <summary>What a click does while editing, for the tip.</summary>
    public string? EditTip => !Editing ? null : IsOff ? "Put it back on the menu" : CanTakeOffMenu ? "Take it off the menu" : "This one always stays";

    /// <summary>
    /// What it goes by on the dock: a page's own name, or a tool's or a group's with what it is in front
    /// (<see cref="Webignite.Core.Layout.DockKeys"/>). Null for what can't go on the dock (a project, one of My pages).
    /// </summary>
    public string? PageKey { get; init; }

    /// <summary>For a group on the dock: what is in it, shown in a short list above the dock when it is clicked.</summary>
    public IReadOnlyList<MenuEntry> Inside { get; init; } = [];
    public bool IsGroup => Item is NavGroup;

    /// <summary>On the dock, a click opens a short list above it (a group, or a page with pages under it) instead of a page.</summary>
    public bool OpensList => Inside.Count > 0;

    /// <summary>In a group's list: a small label over the entries that follow ("Work", "Plan"), not something to open.</summary>
    public bool IsSection => Item is NavHeading;

    /// <summary>In a group's list: a link under a page (a project under Projects), set in a little.</summary>
    public bool IsLink => Item is SubLink;
    public bool IsNotGroup => !IsGroup;

    /// <summary>The page itself, when it is one.</summary>
    public Module? Module { get; init; }

    /// <summary>What has its live count on the dock: a page (unread mail), or what its pages count together for a group and for Planner.</summary>
    public ICounted? Counts { get; init; }

    /// <summary>How things stand there, in a few words: "R 6 825 owed".</summary>
    public string Figure { get; init; } = "";
    public bool HasFigure => Figure.Length > 0;
    public bool Late { get; init; }

    /// <summary>It is what is on screen.</summary>
    public bool IsCurrent { get; init; }

    public bool OnDock { get; init; }
    public bool CanAdd { get; init; }
    public bool CanTakeOff { get; init; }
}

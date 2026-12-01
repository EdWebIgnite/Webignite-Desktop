using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Layout;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// What is on the menus (the open menu behind More and the dock) and in what order: the groups, which are the
/// ribbon's tabs, the pages and tools under each, what has been taken off and what was pinned from an area's page.
/// It began as the side tray's list, which is gone; the saved setting keeps its old name ("sidebar"). How it was left
/// is saved straight away.
/// </summary>
public sealed partial class SidebarViewModel : ObservableObject
{
    private readonly AppSettings settings;
    private readonly Dictionary<string, object> byKey;
    private readonly string[] defaults;
    private SidebarLayout layout;
    private readonly Dictionary<Page, (IReadOnlyList<SubLink> Above, IReadOnlyList<SubLink> Below)> links = [];

    private readonly string[] tools;

    /// <param name="all">Every entry in the app's own order: pages and the group headings between them.</param>
    /// <param name="tools">The keys of what starts off the menus: it lives on its area's page, and shows here once pinned there.</param>
    /// <param name="keep">Of those, what this person keeps on the menus all the same: what is on their dock, and their own pages.</param>
    public SidebarViewModel(AppSettings settings, IReadOnlyList<object> all, IReadOnlyList<string>? tools = null, Func<IReadOnlyList<string>, IReadOnlyList<string>>? keep = null)
    {
        this.settings = settings;
        byKey = all.ToDictionary(Key);
        defaults = [.. all.Select(Key)];
        this.tools = [.. (tools ?? []).Where(byKey.ContainsKey)];
        var groups = all.OfType<NavGroup>().Where(g => g.CanFold).ToList();
        layout = Sidebar.Reconcile(settings.Sidebar, [.. groups.Select(g => g.Key)]);
        // Once: the menus become the shortlist, and the rest moves to the areas' pages. Kept, so what is pinned later stays pinned.
        if (this.tools.Length > 0 && !layout.ToolsTucked)
        {
            var kept = keep?.Invoke(defaults) ?? [];
            var tucked = Sidebar.TuckTools(layout, [.. this.tools.Except(kept)]);
            layout = tucked;
            settings.Sidebar = layout;
        }
        foreach (var item in all)
        {
            switch (item)
            {
                case NavGroup group: group.Owner = this; break;
                case Module module: module.Sidebar = this; break;
                case ToolLink tool: tool.Sidebar = this; break;
                case SectionLink section: section.Sidebar = this; break;
            }
        }
        Items = [];
        PlannerItems = [];
        Pages = [];
        Apply();
    }

    /// <summary>A page's key on the menus.</summary>
    public static string KeyOf(Page page) => page.ToString();

    /// <summary>A small tool's key on the menus.</summary>
    public static string KeyOf(ToolKind kind) => "tool-" + kind;

    /// <summary>The key on the menus of a section with a sidebar of its own (Planner).</summary>
    public static string KeyOfSection(string section) => "section-" + section;

    /// <summary>Whether the entry with this key shows on the menus (one pinned from its area's page does).</summary>
    public bool IsOnMenus(string key) => byKey.ContainsKey(key) && !layout.IsOff(key);

    /// <summary>Pins an entry to the menus by its key, or takes it off again.</summary>
    public void ShowOnMenus(string key, bool show)
    {
        if (!byKey.TryGetValue(key, out var item))
            return;
        if (show)
            PutBack(item);
        else
            TakeOff(item);
    }

    private static string Key(object item) => item switch
    {
        NavGroup group => Sidebar.Heading(group.Key),
        Module module => KeyOf(module.Key),
        ToolLink tool => KeyOf(tool.Kind),
        SectionLink section => KeyOfSection(section.Key),
        _ => throw new ArgumentException("Not a sidebar entry", nameof(item)),
    };

    /// <summary>Headings, and the pages of groups that are open, with the links beside each page.</summary>
    public ObservableCollection<object> Items { get; }

    /// <summary>
    /// Planner's own list: My day and Inbox, Projects with each running project under Work, and the planning pages
    /// (Calendar, Time, Trips, Family) under Plan. The menu's Planner column and the dock's Planner list show it.
    /// </summary>
    public ObservableCollection<object> PlannerItems { get; }

    private readonly NavHeading workHeading = new("WORK");
    private readonly NavHeading planHeading = new("PLAN");
    private readonly NavHeading plannerGap = new("");

    /// <summary>Every page in the order the sidebar has them, folded or not. Ctrl+1 to Ctrl+9 count down this.</summary>
    public List<Module> Pages { get; }

    /// <summary>
    /// Entries that go with a page and open parts of it: for Projects, My tasks above it and each running project
    /// and the templates below; for My pages, each saved page. They move with the page and fold with its group.
    /// </summary>
    public void ShowLinks(Page page, IReadOnlyList<SubLink> above, IReadOnlyList<SubLink> below)
    {
        links[page] = (above, below);
        Apply();
    }

    /// <summary>The app's own order, every group open.</summary>
    [RelayCommand]
    private void Reset() => Change(Sidebar.Reset(layout));

    internal void Fold(NavGroup group, bool open) => Change(Sidebar.Fold(layout, group.Key, open));

    internal void Move(object item, int by) => Change(Sidebar.Move(layout, defaults, Key(item), by));

    internal bool CanMove(object item, int by) => Sidebar.CanMove(layout, defaults, Key(item), by);

    /// <summary>True for an entry that can be dragged: a page, a group heading, a tool or a section.</summary>
    public bool CanDrag(object item) => item is NavGroup { CanFold: true } or Module or ToolLink or SectionLink && byKey.ContainsKey(Key(item));

    /// <summary>Whether an entry dragged onto another would land just above it, or just below it.</summary>
    public bool CanMoveTo(object item, object target, bool below) =>
        CanDrag(item) && target is NavGroup or Module or ToolLink or SectionLink && byKey.ContainsKey(Key(target))
        && Sidebar.CanMoveTo(layout, defaults, Key(item), Key(target), below);

    /// <summary>Drops a dragged entry just above or below another; a heading takes its pages with it.</summary>
    public void MoveTo(object item, object target, bool below)
    {
        if (CanMoveTo(item, target, below))
            Change(Sidebar.MoveTo(layout, defaults, Key(item), Key(target), below));
    }

    // Choosing what is on the menus. What is taken off is off the sidebar, the open menu and the dock alike.

    /// <summary>Set by the main window's view model: opens the menu to choose what is on it.</summary>
    public Action? EditAsked { get; set; }

    [RelayCommand]
    private void Edit() => EditAsked?.Invoke();

    /// <summary>Raised when what is on the menus, or its order, changes, so the dock and the open menu follow.</summary>
    public event Action? LayoutChanged;

    public bool CanTakeOff(object item) => item is Module or ToolLink or SectionLink && byKey.ContainsKey(Key(item)) && Sidebar.CanTakeOff(Key(item));

    public bool IsOff(object item) => item is Module or ToolLink or SectionLink && layout.IsOff(Key(item));

    public void TakeOff(object item)
    {
        if (CanTakeOff(item))
            Change(Sidebar.TakeOff(layout, Key(item)));
    }

    public void PutBack(object item)
    {
        if (item is Module or ToolLink or SectionLink)
            Change(Sidebar.PutBack(layout, Key(item)));
    }

    /// <summary>The usual entries that were taken off go back on the menus; what was pinned from an area's page stays.</summary>
    public void PutAllBack() => Change(Sidebar.PutAllBack(layout, tools));

    /// <summary>True when one of the usual entries has been taken off the menus (what lives on an area's page doesn't count).</summary>
    public bool HasTakenOff => Sidebar.HasTakenOff(layout, defaults, tools);

    /// <summary>Every entry that is on the menus, headings too, in the person's order, whether its group is folded or not.</summary>
    public IReadOnlyList<object> OnMenus() => [.. Sidebar.Shown(layout, defaults).Select(key => byKey[key])];

    /// <summary>
    /// Everything on the menus as the sidebar lists it with every group open: headings, pages, tools and the links
    /// that sit beside a page (each of My pages). The open menu (the dock's More, or Ctrl+M) shows this, as a group
    /// folded in the sidebar has nowhere to be unfolded there.
    /// </summary>
    public IReadOnlyList<object> Unfolded()
    {
        var all = new List<object>();
        foreach (var item in OnMenus())
        {
            if (item is Module { InPlanner: false } module)
            {
                var (above, below) = links.GetValueOrDefault(module.Key, ([], []));
                all.AddRange(above);
                all.Add(module);
                all.AddRange(below);
            }
            else
                all.Add(item);
        }
        return all;
    }

    /// <summary>What has been taken off, in the app's own order.</summary>
    public IReadOnlyList<object> TakenOff() => [.. Sidebar.TakenOff(layout, defaults).Select(key => byKey[key])];

    private void Change(SidebarLayout changed)
    {
        if (changed == layout)
            return;
        layout = changed;
        settings.Sidebar = layout;
        Apply();
        LayoutChanged?.Invoke();
    }

    private void Apply()
    {
        // Only what is on the menus: entries taken off are left out, and a group left with nothing goes with them.
        var order = Sidebar.Shown(layout, defaults);
        var wanted = new List<object>();
        Pages.Clear();
        NavGroup? group = null;
        foreach (var key in order)
        {
            var item = byKey[key];
            if (item is NavGroup heading)
            {
                group = heading;
                heading.IsOpen = layout.IsOpen(heading.Key);
                wanted.Add(heading);
            }
            else if (item is Module { InPlanner: true } planned)
            {
                planned.Group = group;
                Pages.Add(planned);
            }
            else if (item is SectionLink section)
            {
                section.Group = group;
                if (group is null || !group.CanFold || group.IsOpen)
                    wanted.Add(section);
            }
            else if (item is Module module)
            {
                module.Group = group;
                Pages.Add(module);
                if (group is null || !group.CanFold || group.IsOpen)
                {
                    var (above, below) = links.GetValueOrDefault(module.Key, ([], []));
                    wanted.AddRange(above);
                    wanted.Add(module);
                    wanted.AddRange(below);
                }
            }
            else if (item is ToolLink tool)
            {
                tool.Group = group;
                if (group is null || !group.CanFold || group.IsOpen)
                    wanted.Add(tool);
            }
        }
        Rebuild(Items, wanted);
        BuildPlanner(order);
        foreach (var item in byKey.Values)
        {
            if (item is Module module)
                module.Changed();
            else if (item is ToolLink tool)
                tool.Changed();
            else if (item is SectionLink section)
                section.Changed();
            else if (item is NavGroup heading)
                heading.Changed();
        }
    }

    // Planner's own list, built from the Planner pages in the app's order and the links that go with Projects.
    private void BuildPlanner(List<string> order)
    {
        var pages = order.Select(k => byKey[k]).OfType<Module>().Where(m => m.InPlanner).ToList();
        var home = pages.FirstOrDefault(m => m.Key == Page.Home);
        var inbox = pages.FirstOrDefault(m => m.Key == Page.Inbox);
        var projects = pages.FirstOrDefault(m => m.Key == Page.Projects);
        var (above, below) = links.GetValueOrDefault(Page.Projects, ([], []));
        var wanted = new List<object>();
        if (home is not null)
            wanted.Add(home);
        // Inbox sits with Home at the top, as Asana's.
        if (inbox is not null)
            wanted.Add(inbox);
        wanted.Add(plannerGap);
        wanted.AddRange(above);
        if (projects is not null)
            wanted.Add(projects);
        wanted.Add(workHeading);
        wanted.AddRange(below);
        wanted.Add(planHeading);
        wanted.AddRange(pages.Where(m => m != home && m != inbox && m != projects));
        Rebuild(PlannerItems, wanted);
    }

    // Change a list in place so the ListBox keeps its scroll and the page stays selected.
    private static void Rebuild(ObservableCollection<object> list, List<object> wanted)
    {
        if (wanted.SequenceEqual(list))
            return;
        for (var i = list.Count - 1; i >= 0; i--)
            if (!wanted.Contains(list[i]))
                list.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = list.IndexOf(wanted[i]);
            if (at == i)
                continue;
            if (at >= 0)
                list.Move(at, i);
            else
                list.Insert(i, wanted[i]);
        }
    }
}

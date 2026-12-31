using Webignite.Core.Layout;

namespace Webignite.Core.Files;

/// <summary>
/// One tab in Files, as File Explorer has them along its top: where it is, and its own Back and Forward.
/// </summary>
public sealed class FolderTab(string location)
{
    public string Location { get; set; } = location;
    public Stack<string> Back { get; } = new();
    public Stack<string> Forward { get; } = new();

    /// <summary>Folders were renamed or moved: this place and those on Back and Forward are where they are now.</summary>
    public void Follow(IReadOnlyList<(string From, string To)> moves)
    {
        Location = FilePaths.Follow(Location, moves);
        foreach (var pile in new[] { Back, Forward })
        {
            var places = pile.Reverse().Select(p => FilePaths.Follow(p, moves)).ToList();
            pile.Clear();
            foreach (var place in places)
                pile.Push(place);
        }
    }

    /// <summary>A copy for Duplicate: the same place and the same Back and Forward, as Explorer's does.</summary>
    public FolderTab Copy()
    {
        var copy = new FolderTab(Location);
        foreach (var place in Back.Reverse())
            copy.Back.Push(place);
        foreach (var place in Forward.Reverse())
            copy.Forward.Push(place);
        return copy;
    }
}

/// <summary>
/// The tabs in Files, kept as File Explorer keeps them: a new tab opens just right of the one on screen, closing one
/// shows the one that took its place, the last tab can't be closed, and Ctrl+Tab goes round them.
/// </summary>
public sealed class FolderTabs
{
    /// <summary>More than this and the tabs would be too narrow to read.</summary>
    public const int Most = 20;

    private readonly List<FolderTab> tabs = [];

    public FolderTabs(string location) => tabs.Add(new FolderTab(location));

    public IReadOnlyList<FolderTab> All => tabs;
    public int Current { get; private set; }
    public FolderTab Shown => tabs[Current];
    public bool CanAdd => tabs.Count < Most;
    public bool CanClose => tabs.Count > 1;

    /// <summary>Opens a tab at a place, just right of the one on screen. It is shown unless asked not to (a middle click). Null when full.</summary>
    public FolderTab? Add(string location, bool show = true) => Insert(new FolderTab(location), show);

    /// <summary>A copy of a tab, just right of it, shown.</summary>
    public FolderTab? Duplicate(int index)
    {
        if (index < 0 || index >= tabs.Count || !CanAdd)
            return null;
        Current = index;
        return Insert(tabs[index].Copy(), show: true);
    }

    private FolderTab? Insert(FolderTab tab, bool show)
    {
        if (!CanAdd)
            return null;
        tabs.Insert(Current + 1, tab);
        if (show)
            Current++;
        return tab;
    }

    /// <summary>Closes a tab. The last one stays. Says whether it went.</summary>
    public bool Close(int index)
    {
        if (!CanClose || index < 0 || index >= tabs.Count)
            return false;
        tabs.RemoveAt(index);
        if (index == Current)
            Current = TabRules.AfterClose(index, tabs.Count);
        else if (index < Current)
            Current--;
        return true;
    }

    /// <summary>Closes every tab but this one.</summary>
    public void CloseOthers(int index)
    {
        if (index < 0 || index >= tabs.Count)
            return;
        var keep = tabs[index];
        tabs.Clear();
        tabs.Add(keep);
        Current = 0;
    }

    /// <summary>Closes the tabs to the right of this one.</summary>
    public void CloseToTheRight(int index)
    {
        if (index < 0 || index >= tabs.Count - 1)
            return;
        tabs.RemoveRange(index + 1, tabs.Count - index - 1);
        Current = Math.Min(Current, tabs.Count - 1);
    }

    public void Show(int index)
    {
        if (index >= 0 && index < tabs.Count)
            Current = index;
    }

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab: the next or the one before, going round.</summary>
    public void Step(bool backwards) => Current = (Current + (backwards ? -1 : 1) + tabs.Count) % tabs.Count;

    /// <summary>Moves a tab to another place in the row, as dragging it does.</summary>
    public void Move(int from, int to)
    {
        if (from < 0 || from >= tabs.Count || to < 0 || to >= tabs.Count || from == to)
            return;
        var shown = Shown;
        var tab = tabs[from];
        tabs.RemoveAt(from);
        tabs.Insert(to, tab);
        Current = tabs.IndexOf(shown);
    }
}

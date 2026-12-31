using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Files;

namespace Webignite.Desktop.ViewModels;

// Tabs along the top of Files, as File Explorer has them: each its own place with its own Back and Forward. A new
// tab (Ctrl+T or +) opens just right of the one on screen; a middle click on a folder opens it in a tab behind;
// Ctrl+W, the cross or a middle click on a tab closes it; Ctrl+Tab goes round them. The rules are in FolderTabs.
public sealed partial class FilesViewModel
{
    private readonly FolderTabs folderTabs = new("");

    private Stack<string> back => folderTabs.Shown.Back;
    private Stack<string> forward => folderTabs.Shown.Forward;

    /// <summary>The tabs as drawn, in order.</summary>
    public ObservableCollection<FolderTabRow> FolderTabs { get; } = [];

    public bool CanCloseFolderTab => folderTabs.CanClose;

    /// <summary>The tab on screen moved to a new place: its name follows.</summary>
    private void TabShows(string location)
    {
        folderTabs.Shown.Location = location;
        ListTabs();
    }

    // A folder renamed or moved here, in another tab or in the other pane: tabs in it, or below it, go along.
    private void TabsFollow(IReadOnlyList<(string From, string To)> moves)
    {
        foreach (var tab in folderTabs.All)
            tab.Follow(moves);
        if (!string.Equals(folderTabs.Shown.Location, Location, StringComparison.Ordinal))
            Show(folderTabs.Shown.Location);
        else
            ListTabs();
    }

    /// <summary>What a tab is called: the folder's name, the tag's, or Recent files.</summary>
    private string TitleOf(string location)
    {
        if (location.StartsWith(TagPrefix, StringComparison.Ordinal))
            return TagCalled(location)?.Name ?? "Tag";
        if (location == RecentsLocation)
            return "Recent files";
        return FilePaths.Crumbs(location).LastOrDefault().Name is { Length: > 0 } name ? name : location;
    }

    private void ListTabs()
    {
        var all = folderTabs.All;
        while (FolderTabs.Count > all.Count)
            FolderTabs.RemoveAt(FolderTabs.Count - 1);
        for (var i = 0; i < all.Count; i++)
        {
            if (i == FolderTabs.Count)
                FolderTabs.Add(new FolderTabRow(this));
            var row = FolderTabs[i];
            row.Tab = all[i];
            row.Title = TitleOf(all[i].Location);
            row.Tip = all[i].Location.StartsWith(TagPrefix, StringComparison.Ordinal) || all[i].Location == RecentsLocation ? row.Title : all[i].Location;
            row.IsCurrent = i == folderTabs.Current;
        }
        OnPropertyChanged(nameof(CanCloseFolderTab));
    }

    private void ShowTabOnScreen()
    {
        // A tag's tab whose tag has been taken off the list has nothing left to show.
        Show(StillThere(folderTabs.Shown.Location) ? folderTabs.Shown.Location : DefaultStart());
        ListTabs();
    }

    /// <summary>Ctrl+T or +: a new tab where Files starts, just right of this one.</summary>
    [RelayCommand]
    private void NewFolderTab()
    {
        if (folderTabs.Add(DefaultStart()) is null)
        {
            Say($"That's the most tabs ({Core.Files.FolderTabs.Most}). Close one first.", problem: true);
            return;
        }
        ShowTabOnScreen();
    }

    /// <summary>A folder in a tab of its own, behind the one on screen (a middle click), or shown.</summary>
    public void OpenInTab(string location, bool show = false)
    {
        if (folderTabs.Add(location, show) is null)
        {
            Say($"That's the most tabs ({Core.Files.FolderTabs.Most}). Close one first.", problem: true);
            return;
        }
        if (show)
            ShowTabOnScreen();
        else
            ListTabs();
    }

    internal void ShowTab(FolderTabRow row)
    {
        var at = FolderTabs.IndexOf(row);
        if (at < 0 || at == folderTabs.Current)
            return;
        folderTabs.Show(at);
        ShowTabOnScreen();
    }

    /// <summary>Closes a tab; says whether it went (the last one stays).</summary>
    public bool CloseTab(FolderTabRow? row = null)
    {
        var at = row is null ? folderTabs.Current : FolderTabs.IndexOf(row);
        var wasShown = at == folderTabs.Current;
        if (!folderTabs.Close(at))
            return false;
        if (wasShown)
            ShowTabOnScreen();
        else
            ListTabs();
        return true;
    }

    internal void CloseOtherTabs(FolderTabRow row)
    {
        var wasShown = row.IsCurrent;
        folderTabs.CloseOthers(FolderTabs.IndexOf(row));
        if (wasShown)
            ListTabs();
        else
            ShowTabOnScreen();
    }

    internal void CloseTabsToTheRight(FolderTabRow row)
    {
        var shown = folderTabs.Shown;
        folderTabs.CloseToTheRight(FolderTabs.IndexOf(row));
        if (folderTabs.Shown == shown)
            ListTabs();
        else
            ShowTabOnScreen();
    }

    internal void DuplicateTab(FolderTabRow row)
    {
        if (folderTabs.Duplicate(FolderTabs.IndexOf(row)) is null)
        {
            Say($"That's the most tabs ({Core.Files.FolderTabs.Most}). Close one first.", problem: true);
            return;
        }
        ShowTabOnScreen();
    }

    /// <summary>Ctrl+Tab, and with Shift the one before.</summary>
    public void StepTab(bool backwards)
    {
        if (folderTabs.All.Count < 2)
            return;
        folderTabs.Step(backwards);
        ShowTabOnScreen();
    }

    /// <summary>A tab dragged to a new place in the row.</summary>
    public void MoveTab(int from, int to)
    {
        folderTabs.Move(from, to);
        ListTabs();
    }
}

/// <summary>One tab along the top of Files: the place's name, and whether it is the one on screen.</summary>
public sealed partial class FolderTabRow(FilesViewModel owner) : ObservableObject
{
    internal FolderTab? Tab { get; set; }

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Tip { get; set; } = "";
    [ObservableProperty] public partial bool IsCurrent { get; set; }

    public FilesViewModel Owner => owner;

    [RelayCommand]
    private void Show() => owner.ShowTab(this);

    [RelayCommand]
    private void Close() => owner.CloseTab(this);

    [RelayCommand]
    private void CloseOthers() => owner.CloseOtherTabs(this);

    [RelayCommand]
    private void CloseToTheRight() => owner.CloseTabsToTheRight(this);

    [RelayCommand]
    private void Duplicate() => owner.DuplicateTab(this);

    [RelayCommand]
    private void New() => owner.NewFolderTabCommand.Execute(null);
}

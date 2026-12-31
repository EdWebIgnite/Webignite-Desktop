using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Files;
using Webignite.Desktop.Files;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// What Files does to files: new folders, renaming, the Recycle Bin, copy, cut and paste, bringing files in by
/// dragging, and Ctrl+Z to put the last change back. Each change is recorded before the next.
/// </summary>
public sealed partial class FilesViewModel
{
    private readonly Stack<FileChange> changes = new();

    public bool CanUndo => changes.Count > 0;
    public string UndoText => changes.TryPeek(out var last) ? "Undo: " + last.What : "Undo";

    private void Record(FileChange change)
    {
        changes.Push(change);
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(UndoText));
        UndoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Ctrl+Shift+N: a new folder here, ready to be named.</summary>
    [RelayCommand]
    private void NewFolder()
    {
        if (NotInTagView())
            return;
        string? made = null;
        Try(() => made = FileOps.NewFolder(Folder), "Couldn't make the folder");
        if (made is null)
            return;
        Record(new FileChange.Made([made]));
        ReadAgain(pick: made, rename: true);
    }

    // What was renamed or moved, in the results of a search: they follow, as the search isn't run again for it.
    private void HitsFollow(IReadOnlyList<(string From, string To)> moves)
    {
        if (searchHits is not { } hits)
            return;
        var now = new Dictionary<string, FileHit>(StringComparer.OrdinalIgnoreCase);
        foreach (var hit in hits.Values)
        {
            var path = FilePaths.Follow(hit.Entry.Path, moves);
            now[path] = path == hit.Entry.Path ? hit : hit with { Entry = hit.Entry with { Path = path, Name = Path.GetFileName(path) } };
        }
        searchHits = now;
    }

    // What was deleted, out of the results of a search.
    private void HitsGo(IReadOnlyList<string> paths)
    {
        if (searchHits is not { } hits)
            return;
        foreach (var gone in paths.Where(p => !File.Exists(p) && !Directory.Exists(p)))
            foreach (var hit in hits.Keys.Where(k => FilePaths.Follow(k, gone, "") != k).ToList())
                hits.Remove(hit);
    }

    /// <summary>F2: the name becomes a box to type in. Enter keeps it, Esc puts it back.</summary>
    public void StartRename(FileRowViewModel? row = null)
    {
        row ??= Selected.FirstOrDefault();
        if (row is null)
            return;
        foreach (var other in Items.OfType<FileRowViewModel>().Where(r => r.IsRenaming && r != row))
            other.IsRenaming = false;
        row.RenameText = row.Name;
        row.RenameProblem = "";
        row.IsRenaming = true;
        RenameStarted?.Invoke(row);
    }

    /// <summary>Set by the view: puts the cursor in the name box once it shows.</summary>
    public Action<FileRowViewModel>? RenameStarted { get; set; }

    [RelayCommand]
    private void Rename() => StartBulkRename();

    /// <summary>Keeps the typed name. Returns false while the name can't be used, with why under the box.</summary>
    public bool FinishRename(FileRowViewModel row)
    {
        if (!row.IsRenaming)
            return true;
        if (row.RenameText.Trim() == row.Name)
        {
            row.IsRenaming = false;
            return true;
        }
        if (FileNames.Problem(row.RenameText) is { } problem)
        {
            row.RenameProblem = problem;
            return false;
        }
        try
        {
            var to = FileOps.Rename(row.Entry.Path, row.RenameText);
            row.IsRenaming = false;
            Followed([(row.Entry.Path, to)]);
            Record(new FileChange.Renamed(row.Entry.Path, to));
            ReadAgain(pick: to);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            row.RenameProblem = e.Message;
            return false;
        }
    }

    // Tags, clients' and projects' folders, Favourites and search results go with what was renamed or moved.
    private void Followed(IReadOnlyList<(string From, string To)> moves)
    {
        HitsFollow(moves);
        FolderOffers.Moved(services, moves);
        if (moves.Any(m => Directory.Exists(m.To)))
            PlacesChanged();
    }

    public static void CancelRename(FileRowViewModel row) => row.IsRenaming = false;

    /// <summary>Delete: to the Recycle Bin, so it can be got back from there. Where there is none, Windows asks first.</summary>
    [RelayCommand]
    private async Task Delete()
    {
        var paths = SelectedPaths;
        if (paths.Count == 0)
            return;
        try
        {
            // A big folder or a slow network takes Windows a while, so the window stays usable meanwhile.
            var gone = OperatingSystem.IsWindows() ? await FileOps.DeleteAsync(paths) : FileOps.Delete(paths);
            Say(Webignite.Core.Files.Deleting.Said(Path.GetFileName(paths[0]), paths.Count, gone), problem: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say($"Couldn't delete it: {e.Message}", problem: true);
        }
        if (disposed)
            return;
        HitsGo(paths);
        ReadAgain();
    }

    /// <summary>Ctrl+C. The view also puts the files on Windows' clipboard, to paste in other programs.</summary>
    [RelayCommand]
    private void Copy()
    {
        if (Selected.Count == 0)
            return;
        services.FileClipboard.Set(SelectedPaths, cut: false);
        MarkCut();
        Say(Selected.Count == 1 ? $"Copied {Selected[0].Name}. Paste it where it should go." : $"Copied {Selected.Count} items.", problem: false);
    }

    /// <summary>Ctrl+X: moved when pasted, shown faded until then.</summary>
    [RelayCommand]
    private void Cut()
    {
        if (Selected.Count == 0)
            return;
        services.FileClipboard.Set(SelectedPaths, cut: true);
        MarkCut();
        Say(Selected.Count == 1 ? $"Cut {Selected[0].Name}. Paste it where it should go." : $"Cut {Selected.Count} items.", problem: false);
    }

    /// <summary>What was put on the clipboard last was cut, not copied.</summary>
    public bool IsCutNow => services.FileClipboard.Cut;

    private void MarkCut()
    {
        foreach (var row in Items.OfType<FileRowViewModel>())
            row.IsCut = services.FileClipboard.IsCut(row.Entry.Path);
    }

    /// <summary>Ctrl+V: what was copied or cut in Files goes here; failing that, files the view found on Windows' clipboard.</summary>
    public void Paste(IReadOnlyList<string>? fromWindows = null, bool cutInWindows = false)
    {
        if (NotInTagView())
            return;
        var clipboard = services.FileClipboard;
        if (fromWindows is not null)
        {
            clipboard.Check(fromWindows);
            MarkCut();
        }
        var paths = clipboard.Paths.Count > 0 ? clipboard.Paths : fromWindows ?? [];
        paths = [.. paths.Where(p => File.Exists(p) || Directory.Exists(p))];
        if (paths.Count == 0)
        {
            Say("There's nothing to paste.", problem: false);
            return;
        }
        Bring(paths, move: clipboard.Paths.Count > 0 ? clipboard.Cut : cutInWindows);
        if (clipboard.Cut)
            clipboard.Clear();
    }

    [RelayCommand]
    private void PasteHere() => Paste();

    /// <summary>Files dropped here or pasted: copied, or moved when cut (or dragged with Shift held).</summary>
    public void Bring(IReadOnlyList<string> paths, bool move, string? into = null)
    {
        if (into is null && NotInTagView())
            return;
        into ??= Folder;
        if (ToQueue(paths, move, into))
        {
            Queue(paths, move, into);
            return;
        }
        var done = new List<(string From, string To)>();
        var problem = "";
        try
        {
            if (move)
                FileOps.Move(paths, into, done);
            else
                FileOps.Copy(paths, into, done);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            problem = e.Message;
        }
        // Those that went before one failed count too: their tags go with them, and Undo puts them back.
        if (done.Count > 0 && move)
        {
            Followed(done);
            Record(new FileChange.Moved(done));
        }
        else if (done.Count > 0)
        {
            foreach (var (from, to) in done)
                services.FileTags.Copied(from, to);
            Record(new FileChange.Made([.. done.Select(d => d.To)]));
        }
        var did = move ? "Moved" : "Copied";
        if (problem.Length > 0)
            Say($"Couldn't {(move ? "move" : "copy")} {(paths.Count == 1 ? "it" : "them all")}: {problem}"
                + (done.Count > 0 ? $" {did} {done.Count} of {paths.Count} before that; Undo puts {(done.Count == 1 ? "it" : "them")} back." : ""), problem: true);
        else if (done.Count == 0)
            Say(paths.Count == 1 ? $"{Path.GetFileName(paths[0].TrimEnd('\\', '/'))} is here already." : "They're here already.", problem: false);
        else
        {
            var where = into == Folder ? "here" : "to " + Path.GetFileName(into.TrimEnd('\\', '/'));
            Say($"{did} {(done.Count == 1 ? Path.GetFileName(done[0].To) : $"{done.Count} items")} {where}.", problem: false);
        }
        ReadAgain();
    }

    /// <summary>Ctrl+Z: puts back the last rename, move, copy or new folder made here.</summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (!changes.TryPeek(out var last))
            return;
        var back = false;
        var made = last is FileChange.Made { Paths: var were } ? were : [];
        IReadOnlyList<(string From, string To)> home = last switch
        {
            FileChange.Renamed r => [(r.To, r.From)],
            FileChange.RenamedMany many => [.. many.Items.Select(i => (i.To, i.From))],
            FileChange.Moved moved => [.. moved.Items.Select(i => (i.To, i.From))],
            _ => [],
        };
        Try(() =>
        {
            back = last.Undo();
            Say(back ? "Put back: " + last.What.ToLowerInvariant() + "." : "Nothing was put back.", problem: false);
        }, "Couldn't put it back");
        // Tags and links go back with the file. When a move went only part of the way back, those that did.
        if (!back)
            home = last is FileChange.Moved ? [.. home.Where(h => There(h.To) && !There(h.From))] : [];
        Followed(home);
        HitsGo(made);
        // One that failed stays, to try again once what was in the way is gone (a file open elsewhere).
        if (back || !last.CanTryAgain)
            changes.Pop();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(UndoText));
        UndoCommand.NotifyCanExecuteChanged();
        ReadAgain();
    }

    private static bool There(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>The path to put on the clipboard for "Copy path": the picked items', or this folder's.</summary>
    public string PathsToCopy() => Selected.Count == 0 ? Folder : string.Join(Environment.NewLine, SelectedPaths);

    [RelayCommand]
    private void OpenWith()
    {
        if (Selected.FirstOrDefault() is { IsFolder: false } row)
            Try(() =>
            {
                if (OperatingSystem.IsWindows())
                    WindowsShell.OpenWith(row.Entry.Path);
            }, "Couldn't open it");
    }

    [RelayCommand]
    private void ShowInExplorer()
    {
        var path = Selected.FirstOrDefault()?.Entry.Path ?? Folder;
        Try(() =>
        {
            if (OperatingSystem.IsWindows())
                WindowsShell.ShowInExplorer(path);
            else if (OperatingSystem.IsMacOS())
                MacFiles.ShowInFinder(path);
        }, "Couldn't open Explorer");
    }

    [RelayCommand]
    private void Properties()
    {
        var path = Selected.FirstOrDefault()?.Entry.Path ?? Folder;
        Try(() =>
        {
            if (OperatingSystem.IsWindows())
                WindowsShell.Properties(path);
        }, "Couldn't show its properties");
    }

    [RelayCommand]
    private void OpenPicked()
    {
        if (Selected.Count == 1)
            Open(Selected[0]);
        // In an Open box the files picked together are the pick, not something to open in their own programs.
        else if (PickFile is { } pick)
        {
            if (Selected.FirstOrDefault(r => !r.IsFolder) is { } first)
                pick(first);
        }
        else
            OpenEach([.. Selected]);
    }

    // Several at once: folders in tabs of their own, pictures together in the viewer, the rest in their own programs.
    private void OpenEach(IReadOnlyList<FileRowViewModel> rows)
    {
        var pictures = rows.Where(r => !r.IsFolder && FileKinds.IsPicture(r.Name)).Select(r => r.Entry.Path).ToList();
        foreach (var row in rows.Where(r => !r.IsFolder).Reverse())
            Remember(row.Entry.Path);
        foreach (var row in rows)
            if (row.IsFolder)
                OpenInNewTab(row);
            else if (!FileKinds.IsPicture(row.Name))
                Try(() => FileOps.Open(row.Entry.Path), "Couldn't open it");
        if (pictures.Count > 0)
            services.Go.Picture(pictures[0], pictures.Count > 1 ? pictures : null);
    }

    /// <summary>Ctrl+click or a middle click on a folder: it opens in a Files tab of its own.</summary>
    public void OpenInNewTab(FileRowViewModel row)
    {
        if (row.IsFolder)
            OpenInNewTab(row.Entry.Path);
    }

    /// <summary>A folder in a tab of its own along the top of Files, behind the one on screen, as Explorer's middle click does.</summary>
    public void OpenInNewTab(string folder) => OpenInTab(folder);

    [RelayCommand]
    private void OpenPickedInNewTab()
    {
        foreach (var row in Selected.Where(r => r.IsFolder))
            OpenInNewTab(row);
    }

    // Tags

    /// <summary>Right-click, Tags: puts the tag on everything picked, or takes it off when they all have it.</summary>
    [RelayCommand]
    private void ToggleTag(FileTag tag)
    {
        if (Selected.Count == 0)
            return;
        var on = !Selected.All(r => r.Tags.Any(t => t.Id == tag.Id));
        services.FileTags.Set(SelectedPaths, tag.Id, on);
        Say(on ? $"Tagged {Picked()} {tag.Name}." : $"Took {tag.Name} off {Picked()}.", problem: false);
    }

    private string Picked() => Selected.Count == 1 ? Selected[0].Name : $"{Selected.Count} items";

    /// <summary>The Tags button: only files with this tag in the folder, or all again (null).</summary>
    [RelayCommand]
    private void FilterBy(FileTag? tag)
    {
        FilterTag = tag;
        Lay(SelectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>From a tag, Recents or search results: opens the folder a file is in, with the file picked.</summary>
    public void ShowInItsFolder(FileRowViewModel row) => ShowInItsFolder(row.Entry.Path);

    public void ShowInItsFolder(string path)
    {
        if (FilePaths.Parent(path) is not { } parent)
            return;
        GoTo(parent);
        Pick(path);
    }

    // Tags changed here, in another Files tab or in Settings: the side list and the rows show it.
    private void TagsChanged(object? sender, EventArgs e)
    {
        PlacesChanged();
        OnPropertyChanged(nameof(AllTags));
        if (ShowingTag is { } shown)
        {
            if (TagCalled(TagPrefix + shown.Id) is not { } now)
            {
                GoTo(Folder);
                return;
            }
            ShowingTag = now;
        }
        if (FilterTag is { } filter)
            FilterTag = services.FileTags.Tags.FirstOrDefault(t => t.Id == filter.Id);
        ListTabs();
        // Only a tag's own list has other files in it now; a folder has the same ones, with other tags.
        if (IsTagView && !IsTypingName)
            Load(keepSelection: true, scroll: false);
        else
            LayAgain();
    }

    private bool NotInTagView()
    {
        if (!IsGathered)
            return false;
        Say("Open a folder first: these files come from all over.", problem: false);
        return true;
    }
}

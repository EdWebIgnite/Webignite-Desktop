using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Files;
using Webignite.Desktop.Files;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Files: an explorer for every folder on the PC, with the client folders (e.g. C:\Projects) at the top of its
/// side list. It can be open in several tabs or windows at once, each on its own folder. A folder is watched
/// while it is shown, and thumbnails are drawn only for what is on screen; both stop when the page is let go.
/// The changes it makes are in FilesViewModel.Actions.cs.
/// </summary>
public sealed partial class FilesViewModel : ViewModelBase, IRefreshable, IDisposable, ITabTitle, IHasPanes, IGoesBack
{
    private readonly AppServices services;
    private readonly DispatcherTimer reloadSoon = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private FileSystemWatcher? watcher;
    private IReadOnlyList<FileEntry> entries = [];
    private bool loaded;
    private bool disposed;

    public FilesViewModel(AppServices services, string? start = null, bool secondPane = false, bool offerSecondPane = false)
    {
        this.services = services;
        IsSecondPane = secondPane;
        // Only the Files page itself offers two folders side by side; a box picking a file never does.
        CanSplit = offerSecondPane && !secondPane;
        // The second pane keeps its own widths, and starts without the places list, which the first pane has.
        Panels = new PanelsViewModel(services.Settings, secondPane ? "files2" : "files", [("places", "Places"), ("files", "Files")]);
        if (secondPane && Panels["places"].IsShown && Panels.CanHide("places"))
            Panels["places"].IsShown = false;
        var settings = services.Settings.Files;
        View = settings.View;
        Sort = settings.Sort;
        Descending = settings.Descending;
        Grouping = settings.Grouping;
        ThumbnailSize = settings.ThumbnailSize;
        ShowDetails = settings.ShowDetails;
        searchSoon.Tick += SearchTick;
        reloadSoon.Tick += (_, _) =>
        {
            reloadSoon.Stop();
            Reread();
        };
        Places = BuildPlaces();
        FetchPlaceIcons();
        services.FileTags.Changed += TagsChanged;
        services.FilesMoved += TabsFollow;
        loaded = true;
        GoTo(start ?? DefaultStart());
        // Two folders side by side when they were last time.
        if (CanSplit && services.Settings.Files.DualPane)
            OtherPane = new FilesViewModel(services, Folder, secondPane: true);
    }

    /// <summary>
    /// When the explorer is picking files for something else (Open, Save): which files to show, folders always
    /// showing, and what opening a file does instead of opening it.
    /// </summary>
    public Func<string, bool>? PickFilter { get; set; }

    public Action<FileRowViewModel>? PickFile { get; set; }

    /// <summary>Shows the folder a file is in, with the file picked, e.g. "Show in folder" from a client's page.</summary>
    public void Reveal(string path)
    {
        if (Path.GetDirectoryName(path.TrimEnd('\\', '/')) is not { Length: > 0 } folder)
            return;
        GoTo(folder);
        Pick(path);
    }

    // The row to pick, and maybe rename, once a folder on the network has been read.
    private (string Path, bool Rename)? pickWhenRead;
    private bool readingLater;

    /// <summary>
    /// Picks one file or folder in the list, as soon as the list is there. One the Show or Tags filter hides brings
    /// everything back, as it was asked for by name.
    /// </summary>
    private void Pick(string path, bool rename = false)
    {
        if (readingLater)
        {
            pickWhenRead = (path, rename);
            return;
        }
        FileRowViewModel? Row() => Items.OfType<FileRowViewModel>().FirstOrDefault(r => FileTags.Same(r.Entry.Path, path));
        if (Row() is null && (IsFiltered || IsShowFiltered) && entries.FirstOrDefault(e => FileTags.Same(e.Path, path)) is { } hidden
            && (hidden.IsFolder || PickFilter?.Invoke(hidden.Name) != false))
            ShowEverything();
        if (Row() is not { } row)
            return;
        Selected = [row];
        Restored?.Invoke(Selected, true);
        PickChanged();
        if (rename)
            StartRename(row);
    }

    /// <summary>The side list and the files: the side list can be hidden, moved and sized.</summary>
    public PanelsViewModel Panels { get; }

    /// <summary>The rows and, when grouped, their headings, in order.</summary>
    public ObservableCollection<object> Items { get; } = [];

    /// <summary>The side list: client folders, the usual folders, and the drives.</summary>
    public IReadOnlyList<FilePlaceGroup> Places { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Crumbs), nameof(TabTitle), nameof(CanGoUp))]
    public partial string Folder { get; private set; } = "";

    /// <summary>The tag whose files are shown, from every folder, instead of a folder; null for a folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTagView), nameof(Crumbs), nameof(TabTitle), nameof(CanGoUp), nameof(KindHeading), nameof(EmptyTitle), nameof(EmptyText))]
    public partial FileTag? ShowingTag { get; private set; }

    /// <summary>Only files with this tag are shown in the folder; null for all.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TagFilterText), nameof(IsFiltered), nameof(EmptyTitle), nameof(EmptyText))]
    public partial FileTag? FilterTag { get; private set; }

    public bool IsTagView => ShowingTag is not null;

    /// <summary>Recent files, from every folder, instead of a folder.</summary>
    [ObservableProperty] public partial bool ShowingRecents { get; private set; }

    /// <summary>The list holds files from many folders (a tag, Recents, or search results), not one folder's.</summary>
    public bool IsGathered => IsTagView || ShowingRecents || IsSearching;

    private void GatheredChanged()
    {
        OnPropertyChanged(nameof(IsGathered));
        OnPropertyChanged(nameof(KindHeading));
        OnPropertyChanged(nameof(Crumbs));
        OnPropertyChanged(nameof(TabTitle));
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyText));
        UpCommand.NotifyCanExecuteChanged();
    }
    public bool IsFiltered => FilterTag is not null;
    public string TagFilterText => FilterTag?.Name ?? "Tags";

    /// <summary>A tag's files come from many folders, so that column says which.</summary>
    public string KindHeading => IsGathered ? "Folder" : ShowingSpace ? "Share" : "Kind";

    public string EmptyTitle =>
        IsSearching ? (searchRunning ? "Searching…" : $"Nothing found for “{SearchText.Trim()}”")
        : IsTagView ? "Nothing has this tag yet"
        : ShowingRecents ? "No recent files yet"
        : IsFiltered ? $"Nothing here is tagged {FilterTag!.Name}"
        : IsShowFiltered ? $"Nothing here is {FilterLabel.ToLowerInvariant()}"
        : "This folder is empty";

    public string EmptyText =>
        IsSearching ? (SearchInside ? "Check the spelling, or search a folder higher up." : "Tick Words inside files to look inside PDFs, Word and text files too.")
        : IsTagView ? "Right-click a file or folder and choose Tags to add it."
        : ShowingRecents ? "Files you open from here show up in this list."
        : IsFiltered ? "Pick Tags, then All files, to see everything again."
        : IsShowFiltered ? "Pick Show, then Show everything, to see it all again."
        : "Drag files here to copy them in, or make a new folder.";

    /// <summary>The tags, for the Tags button and the right-click menu.</summary>
    public IReadOnlyList<FileTag> AllTags => services.FileTags.Tags;

    // Back and forward hold folders and tag views alike; a tag view is "tag:" and its id.
    private const string TagPrefix = "tag:";

    private const string RecentsLocation = "recents:";

    private string Location => ShowingTag is { } tag ? TagPrefix + tag.Id : ShowingRecents ? RecentsLocation : Folder;

    [ObservableProperty] public partial string AddressText { get; set; } = "";
    [ObservableProperty] public partial bool EditingAddress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsThumbnails), nameof(IsList), nameof(IsDetails), nameof(IsColumns), nameof(IsListLike), nameof(ColumnsScroll), nameof(ViewIcon))]
    public partial FileView View { get; set; }

    [ObservableProperty] public partial FileSort Sort { get; set; }
    [ObservableProperty] public partial bool Descending { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGrouped))]
    public partial FileGrouping Grouping { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GridIconSize))]
    public partial int ThumbnailSize { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; set; } = "";

    [ObservableProperty] public partial bool MessageIsProblem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewing))]
    public partial AttachmentPreviewViewModel? Preview { get; set; }

    [ObservableProperty] public partial string StatusText { get; set; } = "";

    public bool IsThumbnails => View == FileView.Thumbnails;
    public bool IsList => View == FileView.List;
    public bool IsDetails => View == FileView.Details;
    public bool IsColumns => View == FileView.Columns;

    /// <summary>Rows look like the list view in list and column views.</summary>
    public bool IsListLike => IsList || IsColumns;
    public bool HasMessage => Message.Length > 0;
    public bool IsPreviewing => Preview is not null;
    public bool CanGoUp => !IsTagView && !ShowingRecents && FilePaths.Parent(Folder) is not null;
    public bool IsEmpty => !Items.OfType<FileRowViewModel>().Any();

    public IReadOnlyList<FileCrumb> Crumbs => ShowingTag is { } tag
        ? [new FileCrumb("Tagged " + tag.Name, TagPrefix + tag.Id, this)]
        : ShowingRecents ? [new FileCrumb("Recent files", RecentsLocation, this)]
        : [.. FilePaths.Crumbs(Folder).Select(c => new FileCrumb(c.Name, c.Path, this))];

    public string? TabTitle => ShowingTag is { } tag ? tag.Name : ShowingRecents ? "Recent files" : Folder.Length == 0 ? null : FilePaths.Crumbs(Folder).LastOrDefault().Name;

    /// <summary>The rows picked in the view, kept in step by the view.</summary>
    public IReadOnlyList<FileRowViewModel> Selected { get; set; } = [];

    public IReadOnlyList<string> SelectedPaths => [.. Selected.Select(r => r.Entry.Path)];

    /// <summary>The client folder (e.g. C:\Projects) when it is set or there; otherwise Documents.</summary>
    private string DefaultStart()
    {
        if (ClientRoot() is { } root)
            return root;
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return documents.Length > 0 && Directory.Exists(documents) ? documents : Path.GetPathRoot(Environment.CurrentDirectory) ?? "/";
    }

    /// <summary>
    /// Where client folders live: the one set in Settings, else C:\Projects when it exists. One on the network is taken at
    /// its word, as looking whether it's there can hold the window up.
    /// </summary>
    public string? ClientRoot() => services.Settings.Files.ClientRoot is { Length: > 0 } set && SlowToRead(set) ? set : FileOps.ClientRoot(services.Settings.Files);

    // The clients' folders when they are on the network: read in the background once, and again on F5.
    private IReadOnlyList<string>? slowClientFolders;
    private bool fetchingClientFolders;

    private IReadOnlyList<string> ClientFolderList(string root)
    {
        if (!SlowToRead(root))
            return FileOps.ClientFolderChoices(services.Settings.Files);
        if (slowClientFolders is null && !fetchingClientFolders)
            FetchClientFolders().Forget("Reading the client folders");
        return slowClientFolders ?? [];
    }

    private async Task FetchClientFolders()
    {
        fetchingClientFolders = true;
        try
        {
            var settings = services.Settings.Files;
            slowClientFolders = await Task.Run(() => FileOps.ClientFolderChoices(settings));
        }
        finally
        {
            fetchingClientFolders = false;
        }
        if (!disposed)
            PlacesChanged();
    }

    private List<FilePlaceGroup> BuildPlaces()
    {
        var groups = new List<FilePlaceGroup>();
        if (ClientRoot() is { } root)
        {
            var folders = ClientFolderList(root);
            var clients = services.Clients.List()
                .Select(c => (Client: c, Match: ClientFolders.For(c, folders)))
                .Where(c => c.Match.Fit == ClientFolders.Fit.Sure && c.Match.Folder is not null)
                .Select(c => new FilePlace(c.Client.Name, c.Match.Folder!, "Folder", this) { Tone = "FolderIconLine", FillTone = "FolderIcon" })
                .ToList();
            groups.Add(new FilePlaceGroup(ClientsHeading, [new FilePlace("All client folders", root, "Clients", this) { Tone = "FileIconDoc" }, .. clients], this));
        }
        groups.Add(new FilePlaceGroup(FavouritesHeading,
        [
            new FilePlace("Recent files", RecentsLocation, "Time", this) { Tone = "FileIconDoc" },
            .. services.Settings.Files.Favourites.Select(f => new FilePlace(Path.GetFileName(f.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : f, f, "Folder", this)
                { IsFavourite = true, Tone = "FolderIconLine", FillTone = "FolderIcon" }),
        ], this));
        if (services.FileTags.Tags.Count > 0)
            groups.Add(new FilePlaceGroup(TagsHeading, [.. services.FileTags.Tags.Select(t => new FilePlace(t.Name, TagPrefix + t.Id, "Tag", this) { Colour = t.Colour })], this));
        groups.Add(new FilePlaceGroup(FolderHeading, [.. FileOps.UsualFolders().Select(f =>
        {
            var (icon, tone) = UsualFolderLook(f.Name);
            return new FilePlace(f.Name, f.Path, icon, this) { Tone = tone };
        })], this));
        groups.Add(new FilePlaceGroup(DrivesHeading, [.. FileOps.Drives().Select(d => new FilePlace(d.Name, d.Path, "HardDrive", this))], this));
        return groups;
    }

    // Moving about

    /// <summary>Shows a folder, or a tag's files ("tag:final"), adding the one before to Back.</summary>
    public void GoTo(string path)
    {
        path = path.Trim().Trim('"');
        if (path.Length == 0)
            return;
        // "D:" alone means wherever a program last was on that drive; what's meant is the drive.
        if (path.Length == 2 && path[1] == ':' && OperatingSystem.IsWindows())
            path += "\\";
        if (path.StartsWith(TagPrefix, StringComparison.Ordinal))
        {
            if (TagCalled(path) is null)
                return;
        }
        else if (path != RecentsLocation && !SlowToRead(path) && !Directory.Exists(path))
        {
            Say($"There's no folder at {path}.", problem: true);
            return;
        }
        if (Location.Length > 0 && !string.Equals(Location, path, StringComparison.OrdinalIgnoreCase))
        {
            back.Push(Location);
            forward.Clear();
        }
        Show(path);
    }

    /// <summary>Shows every file and folder with this tag, from all over the PC.</summary>
    public void ShowTag(FileTag tag) => GoTo(TagPrefix + tag.Id);

    private FileTag? TagCalled(string location) =>
        services.FileTags.Tags.FirstOrDefault(t => TagPrefix + t.Id == location);

    private void Show(string location)
    {
        var tag = location.StartsWith(TagPrefix, StringComparison.Ordinal) ? TagCalled(location) : null;
        if (tag is null && location.StartsWith(TagPrefix, StringComparison.Ordinal))
            return; // a tag taken off the list since
        StopSearch(clear: true);
        CloseQuickLook();
        StopCounting();
        pickWhenRead = null;
        ShowingTag = tag;
        ShowingRecents = location == RecentsLocation;
        if (tag is null && !ShowingRecents)
            Folder = location;
        TabShows(location);
        MarkPlace();
        AddressText = Folder;
        EditingAddress = false;
        ClosePreview();
        Say("", problem: false);
        GatheredChanged();
        StopWatching();
        if (!IsGathered && SlowToRead(Folder))
        {
            LoadLater(Folder, fresh: true, keepSelection: false).Forget("Reading a folder");
        }
        else
        {
            Load(keepSelection: false);
            if (!IsGathered)
                Watch();
            BuildColumns();
        }
        BulkRename = null;
        CountSizes();
        BackCommand.NotifyCanExecuteChanged();
        ForwardCommand.NotifyCanExecuteChanged();
        UpCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanGoBack));
    }

    // The back arrow, Esc and the mouse's back button go to the folder before, as Back (Alt+Left) does.
    public bool CanGoBack => back.Count > 0;

    public void GoBack() => Back();
    private bool CanGoForward() => forward.Count > 0;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back() => Step(back, forward);

    // To the last place on one pile, putting this one on the other. A tag taken off the list since is passed over.
    private void Step(Stack<string> from, Stack<string> onto)
    {
        while (from.TryPop(out var place))
        {
            if (!StillThere(place))
                continue;
            onto.Push(Location);
            Show(place);
            return;
        }
        BackCommand.NotifyCanExecuteChanged();
        ForwardCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanGoBack));
    }

    private bool StillThere(string location) => !location.StartsWith(TagPrefix, StringComparison.Ordinal) || TagCalled(location) is not null;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Forward() => Step(forward, back);

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void Up()
    {
        if (FilePaths.Parent(Folder) is { } parent)
            GoTo(parent);
    }

    /// <summary>The address bar: a path typed and Enter pressed.</summary>
    [RelayCommand]
    private void GoToAddress() => GoTo(AddressText);

    [RelayCommand]
    private void EditAddress()
    {
        AddressText = Folder;
        EditingAddress = true;
    }

    [RelayCommand]
    private void StopEditingAddress()
    {
        AddressText = Folder;
        EditingAddress = false;
    }

    /// <summary>Double-click or Enter: a folder opens here, a picture in the picture viewer, a PDF in the preview, anything else in its program.</summary>
    public void Open(FileRowViewModel row)
    {
        if (row.Entry.IsFolder)
        {
            GoTo(row.Entry.Path);
            return;
        }
        if (PickFile is { } pick)
        {
            pick(row);
            return;
        }
        Remember(row.Entry.Path);
        if (FileKinds.IsPicture(row.Name))
        {
            services.Go.Picture(row.Entry.Path);
            return;
        }
        if (FileKinds.CanPreview(row.Name))
        {
            ShowPreview(row.Entry.Path);
            return;
        }
        Try(() => FileOps.Open(row.Entry.Path), "Couldn't open it");
    }

    public void ShowPreview(string path)
    {
        ClosePreview();
        var preview = new AttachmentPreviewViewModel(Path.GetFileName(path), () => Try(() => FileOps.Open(path), "Couldn't open it"), null, ClosePreview);
        Preview = preview;
        LoadPreviewAsync(preview, path).Forget("Showing the file");
    }

    private async Task LoadPreviewAsync(AttachmentPreviewViewModel preview, string path)
    {
        byte[] data;
        try
        {
            data = await File.ReadAllBytesAsync(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (Preview == preview)
            {
                ClosePreview();
                Say($"Couldn't open it: {e.Message}", problem: true);
            }
            return;
        }
        await preview.Load(data, FileKinds.IsPdf(path) ? Webignite.Core.Mail.PreviewKind.Pdf : Webignite.Core.Mail.PreviewKind.Picture);
    }

    [RelayCommand]
    private void ClosePreview()
    {
        Preview?.Free();
        Preview = null;
    }

    public void Refresh()
    {
        if (!loaded)
            return;
        PlacesChanged();
        OnPropertyChanged(nameof(AllTags));
        ReadAgain(keepSelection: true);
    }

    /// <summary>F5 and the Refresh button: everything looked at afresh, folder sizes and a search too.</summary>
    public void RefreshAll()
    {
        slowClientFolders = null;
        foreach (var entry in entries.Where(e => e.IsFolder))
            recount.Add(entry.Path);
        Refresh();
        if (IsSearching)
            StartSearch();
        CountSizes();
    }

    // The list

    /// <summary>Reads the folder again and lays out the rows, sorted and grouped. Pictures' thumbnails are let go.</summary>
    /// <summary>Whether a folder is read off the screen's thread. Tests say so for a folder of their own.</summary>
    internal Func<string, bool> SlowToRead { get; init; } = FileOps.OnNetwork;

    /// <summary>Reads a slow folder, off the screen's thread. Tests hold it back here.</summary>
    internal Func<string, IReadOnlyList<FileEntry>> ReadSlowly { get; init; } = folder => FileOps.List(folder);

    private int reading;

    private bool IsTypingName => Items.OfType<FileRowViewModel>().Any(r => r.IsRenaming);

    // Something changed in the folder on screen. While a name is being typed it waits, as the list is made again.
    private void Reread()
    {
        if (IsTypingName)
        {
            reloadSoon.Start();
            return;
        }
        recount.UnionWith(changedFolders);
        changedFolders.Clear();
        ReadAgain(keepSelection: true);
        CountSizes();
    }

    // The same rows laid out again (a folder's size came in, a tag changed). A name being typed is left alone till it's done.
    private void LayAgain()
    {
        if (IsTypingName)
            reloadSoon.Start();
        else
            Lay(SelectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase), scroll: false);
    }

    // The list read again after a change, off the screen's thread for a folder on the network. The list stays where it is
    // scrolled to, unless there is one to pick.
    private void ReadAgain(bool keepSelection = false, string? pick = null, bool rename = false)
    {
        if (!IsGathered && SlowToRead(Folder))
            LoadLater(Folder, fresh: false, keepSelection).Forget("Reading a folder");
        else
            Load(keepSelection, scroll: false);
        if (pick is not null)
            Pick(pick, rename);
    }

    private const string ReadingText = "Reading the folder…";

    // A folder on the network, read in the background. A folder opened meanwhile, or a later read, wins.
    private async Task LoadLater(string folder, bool fresh, bool keepSelection)
    {
        var turn = ++reading;
        readingLater = true;
        if (fresh)
        {
            entries = [];
            Lay(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            Say(ReadingText, problem: false);
        }
        IReadOnlyList<FileEntry> read = [];
        var problem = "";
        try
        {
            read = await Task.Run(() => ReadSlowly(folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = $"Couldn't read {folder}: {e.Message}";
        }
        if (disposed || turn != reading)
            return;
        readingLater = false;
        var pick = pickWhenRead;
        pickWhenRead = null;
        if (IsGathered || !string.Equals(Folder, folder, StringComparison.OrdinalIgnoreCase))
            return;
        if (IsTypingName)
        {
            reloadSoon.Start();
            return;
        }
        entries = read;
        Lay(keepSelection ? SelectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase), scroll: fresh);
        if (problem.Length > 0 || Message == ReadingText)
            Say(problem, problem: problem.Length > 0);
        if (pick is { } wanted)
            Pick(wanted.Path, wanted.Rename);
        if (problem.Length > 0)
            return;
        // The first read that gets here, which isn't always the first one started.
        if (watcher is null)
        {
            Watch();
            BuildColumns();
        }
        CountSizes();
    }

    private void Load(bool keepSelection, bool scroll = true)
    {
        reading++;
        readingLater = false;
        pickWhenRead = null;
        var picked = keepSelection ? SelectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            entries = searchHits is { } hits ? [.. hits.Values.Select(h => h.Entry)]
                : ShowingTag is { } tag ? [.. services.FileTags.With(tag.Id).Select(FileOps.Entry).OfType<FileEntry>()]
                : ShowingRecents ? [.. services.Settings.FileRecents.Select(FileOps.Entry).OfType<FileEntry>()]
                : FileOps.List(Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            entries = [];
            Say($"Couldn't read {Folder}: {e.Message}", problem: true);
        }
        Lay(picked, scroll);
    }

    private void Lay(HashSet<string> picked, bool scroll = true)
    {
        FreeRows();
        Items.Clear();
        var tags = services.FileTags;
        var shown = FilterTag is { } filter ? entries.Where(e => tags.TagsOf(e.Path).Any(t => t.Id == filter.Id)) : entries;
        if (PickFilter is { } keep)
            shown = shown.Where(e => e.IsFolder || keep(e.Name));
        if (ShowKind != KindFilter.All || ShowDate != DateFilter.Any)
        {
            var day = DateOnly.FromDateTime(DateTime.Today);
            shown = shown.Where(e => FileFilters.Keeps(e, ShowKind, ShowDate, day));
        }
        // Searching a tag's files or Recents: only the names, as you type; a folder is searched below by the searcher.
        if (IsSearching && searchHits is null)
            shown = shown.Where(e => FileSearch.NameMatches(e.Name, SearchText));
        // Recents keep the order they were opened in, newest first, unless sorted by another column.
        var sorted = ShowingSpace ? BySpace(shown)
            : ShowingRecents && Sort == FileSort.Name && !IsSearching ? [.. shown]
            : FileLists.Sort(shown, Sort, Descending);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var rows = new List<FileRowViewModel>();
        var groups = FileLists.Group(sorted, Grouping, today, e => tags.TagsOf(e.Path).FirstOrDefault()?.Name, [.. tags.Tags.Select(t => t.Name)]);
        foreach (var (heading, group) in groups)
        {
            if (heading.Length > 0)
                Items.Add(new FileHeaderRow(heading, group.Count));
            foreach (var entry in group)
            {
                var row = new FileRowViewModel(entry, this)
                {
                    IsCut = services.FileClipboard.IsCut(entry.Path),
                    Tags = tags.TagsOf(entry.Path),
                    Snippet = searchHits is { } hits && hits.TryGetValue(entry.Path, out var hit) ? hit.Snippet : null,
                    FolderSize = entry.IsFolder && folderSizes.TryGetValue(entry.Path, out var counted) ? counted : null,
                    SpacePart = SpacePart(entry),
                };
                rows.Add(row);
                Items.Add(row);
            }
        }
        Selected = [.. rows.Where(r => picked.Contains(r.Entry.Path))];
        Restored?.Invoke(Selected, scroll);
        OnPropertyChanged(nameof(IsEmpty));
        PickChanged();
    }

    /// <summary>
    /// Set by the view: picks rows again after the list was laid out afresh, and scrolls to them when told to. When the list
    /// only changed under the person (a download landing), it stays where they had it.
    /// </summary>
    public Action<IReadOnlyList<FileRowViewModel>, bool>? Restored { get; set; }

    public void UpdateStatus()
    {
        var count = Items.OfType<FileRowViewModel>().Count();
        var items = (count == 1 ? "1 item" : $"{count} items") + (ShowingTag is { } tag ? $" tagged {tag.Name}" : FilterTag is { } filter ? $" tagged {filter.Name}" : "");
        if (IsSearching && searchHits is not null)
            items = SearchStatus(count);
        if (SpaceStatus() is { } space)
            items += ", " + space;
        StatusText = Selected.Count switch
        {
            0 => items,
            1 when Selected[0].Entry.Size is { } size => $"{items}, 1 picked ({FileSizes.Format(size)})",
            var n => $"{items}, {n} picked" + (Selected.All(r => r.Entry.Size is not null) ? $" ({FileSizes.Format(Selected.Sum(r => r.Entry.Size ?? 0))})" : ""),
        };
    }

    partial void OnViewChanged(FileView value)
    {
        KeepLook();
        BuildColumns();
    }
    partial void OnThumbnailSizeChanged(int value) => KeepLook();

    partial void OnSortChanged(FileSort value)
    {
        SortMarksChanged();
        KeepLook();
        Lay(SelectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    partial void OnDescendingChanged(bool value)
    {
        SortMarksChanged();
        KeepLook();
        Lay(SelectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    partial void OnGroupingChanged(FileGrouping value)
    {
        KeepLook();
        Lay(SelectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    // How folders are shown is the same in every tab, and kept for next time.
    private void KeepLook()
    {
        if (loaded)
            services.Settings.Files = services.Settings.Files with { View = View, Sort = Sort, Descending = Descending, Grouping = Grouping, ThumbnailSize = ThumbnailSize };
    }

    [RelayCommand]
    private void ShowAs(FileView view) => View = view;

    /// <summary>A column heading clicked: sorts by it, or the other way round when it already is.</summary>
    [RelayCommand]
    private void SortBy(FileSort by)
    {
        if (Sort == by)
        {
            Descending = !Descending;
            return;
        }
        Sort = by;
        Descending = by is FileSort.Modified or FileSort.Size;
    }

    [RelayCommand]
    private void GroupBy(FileGrouping by) => Grouping = by;

    // Watching

    // While a folder is on screen, changes made elsewhere (a download landing, a save from Word) show by themselves.
    private void Watch()
    {
        StopWatching();
        try
        {
            watcher = new FileSystemWatcher(Folder)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false,
            };
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Renamed += Changed;
            watcher.Changed += Changed;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            StopWatching();
        }
    }

    // Folders in this one with something new in them, to be added up again in Space.
    private readonly HashSet<string> changedFolders = new(StringComparer.OrdinalIgnoreCase);

    private void Changed(object sender, FileSystemEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        changedFolders.Add(e.FullPath);
        reloadSoon.Stop();
        reloadSoon.Start();
    });

    private void StopWatching()
    {
        if (watcher is null)
            return;
        watcher.EnableRaisingEvents = false;
        watcher.Created -= Changed;
        watcher.Deleted -= Changed;
        watcher.Renamed -= Changed;
        watcher.Changed -= Changed;
        watcher.Dispose();
        watcher = null;
    }

    private void FreeRows()
    {
        foreach (var row in Items.OfType<FileRowViewModel>())
            row.Free();
    }

    /// <summary>Closed or let go: the folder stops being watched and every thumbnail and preview is let go.</summary>
    public void Dispose()
    {
        disposed = true;
        OtherPane?.Dispose();
        OtherPane = null;
        StopCounting();
        StopWatchingJobs();
        services.FileTags.Changed -= TagsChanged;
        services.FilesMoved -= TabsFollow;
        StopSearch(clear: false);
        searchSoon.Stop();
        CloseQuickLook();
        Details?.Free();
        Details = null;
        StopWatching();
        reloadSoon.Stop();
        FreeRows();
        Items.Clear();
        foreach (var place in Places.SelectMany(g => g.Places))
            place.ShellIcon = null;
        Icons.Dispose();
        ClosePreview();
        GC.SuppressFinalize(this);
    }

    private void Say(string message, bool problem)
    {
        Message = message;
        MessageIsProblem = problem;
    }

    private void Try(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Say($"{what}: {e.Message}", problem: true);
        }
    }
}

/// <summary>One file or folder in the list.</summary>
public sealed partial class FileRowViewModel(FileEntry entry, FilesViewModel owner) : ViewModelBase
{
    private bool loading;
    private bool freed;

    public FileEntry Entry => entry;
    public FilesViewModel Owner => owner;
    public string Name => entry.Name;
    public string Kind => entry.Kind;
    public string SizeText => FileSizes.Format(entry.Size ?? FolderSize);

    /// <summary>A folder's size with everything in it, once added up (Space).</summary>
    public long? FolderSize { get; init; }

    /// <summary>Its share of the folder's space, 0 to 1, for the bar in Space.</summary>
    public double SpacePart { get; init; }

    public double SpaceBar => Math.Max(2, SpacePart * 120);
    public string SpaceText => SpacePart <= 0 ? "" : SpacePart < 0.01 ? "under 1%" : SpacePart.ToString("P0", System.Globalization.CultureInfo.CurrentCulture);
    public bool HasSpace => owner.ShowingSpace;
    public string ModifiedText => entry.Modified.ToString("g", System.Globalization.CultureInfo.CurrentCulture);
    public bool IsFolder => entry.IsFolder;
    public bool IsPicture => !entry.IsFolder && FileKinds.IsPicture(entry.Name);

    /// <summary>The line icon for the row, from Styles/Icons.axaml, shown until (or unless) Windows gives its own.</summary>
    public string Icon => FileIcons.For(entry.Name, entry.IsFolder).Icon;

    /// <summary>The line icon's colour by kind of file, a palette brush; a folder is filled yellow as well.</summary>
    public string ToneBrush => FileIcons.Brush(FileIcons.For(entry.Name, entry.IsFolder).Tone);

    public string? FillBrush => entry.IsFolder ? "FolderIcon" : null;

    /// <summary>Windows' own icon (or, in the thumbnails view, its thumbnail of a PDF or video), when on Windows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShellIcon), nameof(ShowsGridShellIcon), nameof(ShowsGridIcon))]
    public partial Bitmap? ShellIcon { get; private set; }

    public bool HasShellIcon => ShellIcon is not null;

    private int iconPixels;

    /// <summary>
    /// Called when the row comes on screen: asks Windows for its icon at this many pixels (a thumbnail when big),
    /// shared with the other rows of the same kind. Off Windows nothing happens and the line icon stays.
    /// </summary>
    public void LoadIcon(int pixels)
    {
        if (freed || iconPixels == pixels || !OperatingSystem.IsWindows())
            return;
        iconPixels = pixels;
        var big = pixels > 48;
        var key = big && !entry.IsFolder ? FileIcons.ThumbnailKey(entry.Path, entry.Modified, pixels) : FileIcons.ShellKey(entry.Path, entry.IsFolder, pixels);
        owner.Icons.Fetch(key, entry.Path, pixels, thumbnail: big && !entry.IsFolder, icon =>
        {
            if (!freed && iconPixels == pixels)
                ShellIcon = icon;
        });
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThumbnail), nameof(ShowsGridShellIcon), nameof(ShowsGridIcon))]
    public partial Bitmap? Thumbnail { get; private set; }

    public bool HasThumbnail => Thumbnail is not null;

    // In the thumbnails view: a picture's own thumbnail, else Windows' big icon, else the line icon.
    public bool ShowsGridShellIcon => HasShellIcon && !HasThumbnail;
    public bool ShowsGridIcon => !HasShellIcon && !HasThumbnail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTags), nameof(TagText))]
    public partial IReadOnlyList<FileTag> Tags { get; set; } = [];

    public bool HasTags => Tags.Count > 0;
    public string TagText => string.Join(", ", Tags.Select(t => t.Name));

    /// <summary>The words around a search hit inside the file, shown as the row's tip and in the details pane.</summary>
    public string? Snippet { get; init; }

    public string Tip => Snippet ?? entry.Path;

    /// <summary>The Kind column; in a tag's view, the folder the file is in, as the files come from all over.</summary>
    public string KindText => owner.IsGathered ? System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(entry.Path.TrimEnd('\\', '/')) ?? "") : Kind;

    [ObservableProperty] public partial bool IsCut { get; set; }
    [ObservableProperty] public partial bool IsRenaming { get; set; }
    [ObservableProperty] public partial string RenameText { get; set; } = "";
    [ObservableProperty] public partial string RenameProblem { get; set; } = "";

    /// <summary>Called when the row comes on screen in the thumbnails view: draws a small copy of the picture, off the screen's thread.</summary>
    public void LoadThumbnail(int width)
    {
        if (!IsPicture || loading || Thumbnail is not null || freed)
            return;
        loading = true;
        Draw(width).Forget("Drawing a thumbnail");
    }

    private async Task Draw(int width)
    {
        try
        {
            var bitmap = await Task.Run(() => UprightPicture.ToWidth(entry.Path, Math.Max(width, 32)));
            if (freed)
                bitmap.Dispose();
            else
                Thumbnail = bitmap;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // A picture that can't be read just shows its icon.
        }
        finally
        {
            loading = false;
        }
    }

    /// <summary>Lets go of the thumbnail, once nothing is drawing it.</summary>
    public void Free()
    {
        freed = true;
        ShellIcon = null; // shared with other rows, and freed with the page
        var thumbnail = Thumbnail;
        Thumbnail = null;
        if (thumbnail is not null)
            Dispatcher.UIThread.Post(thumbnail.Dispose, DispatcherPriority.Background);
    }
}

/// <summary>A group's heading in the list, when grouped by kind or date.</summary>
public sealed record FileHeaderRow(string Heading, int Count)
{
    public string CountText => Count == 1 ? "1 item" : $"{Count} items";
}

/// <summary>One folder on the way, in the address bar.</summary>
public sealed partial class FileCrumb(string name, string path, FilesViewModel owner) : ViewModelBase
{
    public string Name => name;
    public string Path => path;

    [RelayCommand]
    private void Go() => owner.GoTo(path);
}

/// <summary>A heading in the side list and its places; it folds up, and stays folded next time.</summary>
public sealed partial class FilePlaceGroup(string title, IReadOnlyList<FilePlace> places, FilesViewModel owner) : ViewModelBase
{
    public string Title => title;
    public IReadOnlyList<FilePlace> Places => places;

    [ObservableProperty] public partial bool IsOpen { get; private set; } = !owner.IsFolded(title);

    [RelayCommand]
    private void Toggle()
    {
        IsOpen = !IsOpen;
        owner.Fold(title, !IsOpen);
    }
}

/// <summary>A place in the side list: a client's folder, a usual folder or a drive.</summary>
public sealed partial class FilePlace(string name, string path, string icon, FilesViewModel owner) : ViewModelBase
{
    public string Name => name;
    public string Path => path;
    public string Icon => icon;

    /// <summary>A tag's colour; its dot shows in place of the icon.</summary>
    public string? Colour { get; init; }

    /// <summary>The line icon's colour (a palette brush), and a fill for a folder's yellow.</summary>
    public string Tone { get; init; } = "Muted";

    public string? FillTone { get; init; }

    /// <summary>Windows' own icon for a usual folder or a drive, when on Windows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShellIcon), nameof(ShowsLineIcon))]
    public partial Bitmap? ShellIcon { get; set; }

    public bool HasShellIcon => ShellIcon is not null;
    public bool ShowsLineIcon => !HasColour && !HasShellIcon;

    /// <summary>The place you're in: drawn as a pill with the accent bar.</summary>
    [ObservableProperty] public partial bool IsCurrent { get; set; }

    /// <summary>A folder pinned to Favourites, which can be taken off again from its right-click menu.</summary>
    public bool IsFavourite { get; init; }

    [RelayCommand]
    private void RemoveFavourite() => owner.RemoveFavourite(path);

    public bool HasColour => Colour is not null;

    [RelayCommand]
    private void Go() => owner.GoTo(path);
}

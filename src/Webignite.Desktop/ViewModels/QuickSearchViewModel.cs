using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Search;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Ctrl+K: one box that finds clients, projects and tasks, quotes, invoices, mail, to-dos, notes, site logins, files and renewals, and
/// the app's pages, tools and Settings sections.
/// Files are found by name, by tag, and (once typing stops) by the words inside them.
/// </summary>
public sealed partial class QuickSearchViewModel(AppServices services, Action<SearchHit> open, Func<Page, bool>? pageOff = null) : ViewModelBase
{
    /// <summary>
    /// The pages and tools (the catalogue, and Planner's own pages) and the Settings sections, so their names find
    /// them. Keys: "page:Renewals", "tool:Snippets", "setting:backups"; <see cref="PlaceOpens"/> reads them back.
    /// </summary>
    public static IReadOnlyList<SearchPlace> Places { get; } =
    [
        .. ToolCatalogue.All.Where(e => e.Kind is not null || e.Page is not null)
            .Select(e => new SearchPlace(e.Kind is { } kind ? "tool:" + kind : "page:" + e.Page, e.Title, e.About)),
        new("page:" + Page.Home, "My day", "Today's meetings, your tasks and who you're waiting on."),
        new("page:" + Page.Projects, "Projects", "Projects and their tasks, as a list or a board."),
        new("page:" + Page.Calendar, "Calendar", "The month, the week and the diary."),
        new("page:" + Page.Time, "Time", "Time kept on tasks and clients."),
        new("page:" + Page.Renewals, "Renewals", "Contracts, subscriptions, insurance and licences: what expires or renews."),
        .. SettingsViewModel.Sections.Select(s => new SearchPlace("setting:" + s.Key, s.Title, "", IsSetting: true)),
    ];


    /// <summary>What a place's key opens: a page, a tool, or a Settings section by its key.</summary>
    public static (Page? Page, ToolKind? Tool, string? Setting) PlaceOpens(SearchPlace place)
    {
        var (kind, name) = place.Key.IndexOf(':', StringComparison.Ordinal) is var cut and > 0 ? (place.Key[..cut], place.Key[(cut + 1)..]) : ("", place.Key);
        return kind switch
        {
            "page" when Enum.TryParse<Page>(name, out var page) => (page, null, null),
            "tool" when Enum.TryParse<ToolKind>(name, out var tool) => (null, tool, null),
            "setting" => (null, null, name),
            _ => (null, null, null),
        };
    }

    private const int WaitBeforeLookingInside = 400;
    private const int ShortestToLookInside = 3;

    // Read when the box opens; mail and file names join when they're in. Each is kept apart, so one arriving
    // late never pushes out another.
    private SearchSources opened = new();
    private IReadOnlyList<Webignite.Core.Mail.MailSummary> mail = [];
    private IReadOnlyList<string> files = [];
    private Dictionary<string, string> tagWords = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> insideWords = new(StringComparer.OrdinalIgnoreCase);
    private int opening; // counts up per opening, so a read finishing after the box closed or opened again is dropped
    private CancellationTokenSource? lookingInside;

    public ObservableCollection<SearchHit> Results { get; } = [];

    [ObservableProperty] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial string Query { get; set; } = "";
    [ObservableProperty] public partial SearchHit? Chosen { get; set; }

    public bool NothingFound => Query.Trim().Length > 0 && Results.Count == 0 && !StillReading;

    /// <summary>Nothing yet, but mail, file names or the words inside files are still being read.</summary>
    public bool StillLooking => Query.Trim().Length > 0 && Results.Count == 0 && StillReading;

    private bool readingMail, readingFiles, readingInside;
    private bool StillReading => readingMail || readingFiles || readingInside;

    private void SayWhetherFound()
    {
        OnPropertyChanged(nameof(NothingFound));
        OnPropertyChanged(nameof(StillLooking));
    }
    public bool ShowHint => Query.Trim().Length == 0;

    [RelayCommand]
    public void Show()
    {
        var at = ++opening;
        var projects = pageOff?.Invoke(Page.Projects) != true;
        opened = new SearchSources
        {
            Clients = services.Clients.List(),
            Documents = services.Documents.List(),
            Tasks = services.Store.ListTasks(),
            Projects = projects ? services.Projects.Projects() : [],
            ProjectTasks = projects ? services.Projects.EveryTask() : [],
            Notes = services.Notes.List(),
            Logins = services.Clients.AllLogins(),
            People = services.Contacts.List(),
            // The pages of features switched off are left out.
            Places = [.. Places.Where(p => !(PlaceOpens(p).Page is { } page && pageOff?.Invoke(page) == true))],
        };
        mail = [];
        files = [];
        insideWords = new(StringComparer.OrdinalIgnoreCase);
        tagWords = TagWords();
        readingMail = readingFiles = true;
        Query = "";
        Results.Clear();
        IsOpen = true;
        Refresh();
        // Mail has to be unlocked message by message, so it's read off the screen's thread; the box opens straight away.
        var accounts = services.Store.ListMailAccounts().Select(a => a.Id).ToList();
        MailLoaded = LoadMail(accounts, at);
        MailLoaded.Forget("Reading mail for search");
        FilesLoaded = LoadFiles(Files.FileOps.ClientRoot(services.Settings.Files), services.Settings.FileRecents, at);
        FilesLoaded.Forget("Reading file names for search");
    }

    /// <summary>Done once the mail has joined the search, e.g. for the screenshot tool to wait on.</summary>
    public Task MailLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Done once file names have joined the search.</summary>
    public Task FilesLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Done once the words inside files have been looked through for what's typed now.</summary>
    public Task InsideLoaded { get; private set; } = Task.CompletedTask;

    // Each tagged file, with its tags' names, so "needs client ok" finds the files tagged with it.
    private Dictionary<string, string> TagWords()
    {
        var words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in services.FileTags.Tags)
            foreach (var path in services.FileTags.With(tag.Id))
                words[path] = words.TryGetValue(path, out var more) ? more + " · " + tag.Name : tag.Name;
        return words;
    }

    private async Task LoadMail(IReadOnlyList<string> accounts, int at)
    {
        try
        {
            var found = await Task.Run(() => services.Store.FindMail(accounts, _ => true, 1500));
            if (IsOpen && at == opening)
                mail = found;
        }
        finally
        {
            if (at == opening)
                readingMail = false;
        }
        if (IsOpen && at == opening)
            Refresh();
    }

    private async Task LoadFiles(string? root, IReadOnlyList<string> recents, int at)
    {
        try
        {
            var found = await Files.FileIndex.ReadAsync(root, recents);
            if (IsOpen && at == opening)
                files = found;
        }
        finally
        {
            if (at == opening)
                readingFiles = false;
        }
        if (IsOpen && at == opening)
            Refresh();
    }

    // The file names, tags, mail and words are let go when the box closes; they're read again next time.
    public void Hide()
    {
        IsOpen = false;
        opening++;
        readingMail = readingFiles = readingInside = false;
        lookingInside?.Cancel();
        lookingInside = null;
        opened = new SearchSources();
        mail = [];
        files = [];
        tagWords = new(StringComparer.OrdinalIgnoreCase);
        insideWords = new(StringComparer.OrdinalIgnoreCase);
        Results.Clear();
    }

    partial void OnQueryChanged(string value)
    {
        insideWords = new(StringComparer.OrdinalIgnoreCase);
        Refresh();
        LookInside(value);
    }

    // Once typing stops, the client folders are looked through for files with these words inside (text, Word, PDF).
    private void LookInside(string query)
    {
        lookingInside?.Cancel();
        lookingInside = null;
        readingInside = false;
        var root = Files.FileOps.ClientRoot(services.Settings.Files);
        if (!IsOpen || root is null || query.Trim().Length < ShortestToLookInside)
        {
            InsideLoaded = Task.CompletedTask;
            SayWhetherFound();
            return;
        }
        readingInside = true;
        SayWhetherFound();
        var stop = new CancellationTokenSource();
        lookingInside = stop;
        InsideLoaded = LookInsideAsync(root, query, stop.Token);
        InsideLoaded.Forget("Looking inside files for search");
    }

    private async Task LookInsideAsync(string root, string query, CancellationToken stop)
    {
        try
        {
            await Task.Delay(WaitBeforeLookingInside, stop);
            await Files.FileSearcher.Run(root, query, inside: true, found: hits =>
            {
                if (stop.IsCancellationRequested)
                    return;
                foreach (var hit in hits.Where(h => h.Snippet is not null))
                    insideWords[hit.Entry.Path] = hit.Snippet!;
                Refresh();
            }, lookedAt: _ => { }, stop);
        }
        catch (OperationCanceledException)
        {
            // Typing carried on, or the box closed.
        }
        finally
        {
            if (!stop.IsCancellationRequested)
            {
                readingInside = false;
                SayWhetherFound();
            }
        }
    }

    private SearchSources Sources()
    {
        var words = new Dictionary<string, string>(tagWords, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, snippet) in insideWords)
            words[path] = words.TryGetValue(path, out var tags) ? tags + " · " + snippet : snippet;
        return opened with { Mail = mail, Files = files, FileWords = words };
    }

    private void Refresh()
    {
        // The one picked stays picked as more results come in, so arrowing down isn't undone.
        var picked = Chosen;
        Results.Clear();
        foreach (var hit in QuickSearch.Find(Query, Sources()))
            Results.Add(hit);
        Chosen = Results.FirstOrDefault(h => picked is not null && h.IsSame(picked)) ?? Results.FirstOrDefault();
        SayWhetherFound();
        OnPropertyChanged(nameof(ShowHint));
    }

    public void Move(int step)
    {
        if (Results.Count == 0)
            return;
        var index = Chosen is null ? -1 : Results.IndexOf(Chosen);
        Chosen = Results[Math.Clamp(index + step, 0, Results.Count - 1)];
    }

    public void OpenChosen()
    {
        if (Chosen is not { } hit)
            return;
        Hide();
        open(hit);
    }
}

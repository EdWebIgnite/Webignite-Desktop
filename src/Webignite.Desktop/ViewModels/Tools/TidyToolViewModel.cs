using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Files;
using Webignite.Core.Projects;
using Webignite.Desktop.Files;

namespace Webignite.Desktop.ViewModels;

// Folder tidy-up: the files lying loose in a folder (Downloads to start), each with the folder it looks to belong in.
// Nothing moves until the button is clicked, and Undo puts the last lot back.
public sealed partial class TidyToolViewModel : ViewModelBase, IDisposable
{
    /// <summary>The most files listed at once; the rest come up as these are dealt with.</summary>
    public const int MostFiles = 500;

    private readonly AppServices services;
    private int looks;
    private bool closed;

    public TidyToolViewModel(AppServices services)
    {
        this.services = services;
        RuleKind = Kinds[0];
        ShowRules();
    }

    public void Dispose() => closed = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookCommand))]
    public partial string TidyFolder { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookCommand), nameof(MoveCommand), nameof(UndoMoveCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial string Summary { get; set; } = "";
    [ObservableProperty] public partial bool IsProblem { get; set; }

    public ObservableCollection<TidyFileView> Files { get; } = [];
    public bool HasFiles => Files.Count > 0;

    /// <summary>True when there are files and something could be said about where clients' folders are, but no folder for them is set.</summary>
    public bool NeedsClientFolder => FileOps.ClientRoot(services.Settings.Files) is null;

    private List<TidyFileView> Going => [.. Files.Where(f => f.IsTicked && f.Place is not null)];

    public string MoveText => Going.Count switch
    {
        0 => "Tick the files to move",
        1 => "Move 1 file",
        var n => $"Move {n:N0} files",
    };

    /// <summary>The window opened with no folder asked for: the one looked through last, or Downloads.</summary>
    public void Start()
    {
        if (TidyFolder.Length > 0)
            return;
        TidyFolder = services.Settings.Tidy.Folder is { } last && Directory.Exists(last) ? last : AppServices.DownloadsFolder();
        Look().Forget("Looking through a folder to tidy");
    }

    /// <summary>Looks through this folder. Used by Files' right-click.</summary>
    public void StartTidy(string folder)
    {
        TidyFolder = folder;
        Look().Forget("Looking through a folder to tidy", tell: true);
    }

    private bool CanLook() => !IsBusy && TidyFolder.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanLook))]
    private async Task Look()
    {
        var folder = TidyFolder.Trim().Trim('"');
        var turn = ++looks;
        IsBusy = true;
        IsProblem = false;
        try
        {
            var rules = services.Settings.Tidy.Rules;
            var places = Places();
            var found = await Task.Run(() =>
            {
                if (!Directory.Exists(folder))
                    return null;
                // A rule whose folder is gone, or on a drive that isn't plugged in, suggests nothing.
                var there = rules.Where(r => Directory.Exists(r.Folder)).ToList();
                return FileLists.Sort(FileOps.List(folder).Where(e => !FolderTidy.LeftOut(e, DateTime.Now)), FileSort.Modified, descending: true)
                    .Select(e => (Entry: e, Place: FolderTidy.Suggest(e, there, places))).ToList();
            });
            if (turn != looks || closed)
                return;
            Files.Clear();
            if (found is null)
            {
                Say("There is no folder at that address.", problem: true);
            }
            else
            {
                foreach (var (entry, place) in found.OrderBy(f => f.Place is null).Take(MostFiles))
                    Files.Add(new TidyFileView(entry, place, this));
                var placed = found.Count(f => f.Place is not null);
                Say(FolderTidy.Summary(found.Count, placed) + (found.Count > MostFiles ? $" The first {MostFiles:N0} are shown." : ""));
                if (!string.Equals(services.Settings.Tidy.Folder, folder, StringComparison.Ordinal))
                    services.Settings.Tidy = services.Settings.Tidy with { Folder = folder };
            }
            Head();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (turn == looks)
                Say("That folder couldn't be read: " + e.Message, problem: true);
        }
        finally
        {
            if (turn == looks)
                IsBusy = false;
            TicksChanged();
        }
    }

    /// <summary>Every client's and open project's folder that is known for sure, and what in a name points to it.</summary>
    private List<TidyPlace> Places()
    {
        var places = new List<TidyPlace>();
        var folders = FileOps.ClientFolderChoices(services.Settings.Files);
        var projects = ProjectRules.Listed(services.Projects.Projects(), showDone: false).Where(p => p.ClientId is not null).ToLookup(p => p.ClientId);
        var numbers = services.Documents.List().Where(d => OwnInvoicing.NumberOf(d) is not null).ToLookup(d => ClientDirectory.Key(d.Document.Customer.Name), d => OwnInvoicing.NumberOf(d)!);
        foreach (var client in services.Clients.List())
        {
            if (ClientFolders.For(client, folders) is not { Fit: ClientFolders.Fit.Sure, Folder: { } folder } || !Directory.Exists(folder))
                continue;
            List<string> names = [.. new[] { client.Company, client.Name }.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!)];
            places.Add(new TidyPlace(folder, client.Called, names, [.. numbers[ClientDirectory.Key(client.Name)]]));
            var inside = projects[client.Id].Any() ? FileOps.Folders(folder) : [];
            foreach (var project in projects[client.Id])
            {
                if (WorkFolders.ForProject(project.Id, project.Name, services.Settings.Files, inside) is { Fit: ClientFolders.Fit.Sure, Folder: { } home } && Directory.Exists(home))
                    places.Add(new TidyPlace(home, project.Name, [.. new[] { project.Name, project.For }.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!)], With: names));
            }
        }
        return places;
    }

    internal string Short(string folder) => WorkFolders.Short(folder, FileOps.ClientRoot(services.Settings.Files));

    private void Say(string text, bool problem = false) => (Summary, IsProblem) = (text, problem);

    // The headings over the two parts of the list.
    private void Head()
    {
        TidyFileView? above = null;
        foreach (var file in Files)
        {
            file.Heading = above is not null && above.Known == file.Known ? "" : file.Known ? "These look to have a place" : "Nothing says where these go";
            above = file;
        }
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(NeedsClientFolder));
    }

    internal void TicksChanged()
    {
        OnPropertyChanged(nameof(MoveText));
        MoveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void TickAll()
    {
        foreach (var file in Files.Where(f => f.Place is not null))
            file.IsTicked = true;
    }

    [RelayCommand]
    private void UntickAll()
    {
        foreach (var file in Files)
            file.IsTicked = false;
    }

    private bool CanMove() => !IsBusy && Going.Count > 0;

    [RelayCommand(CanExecute = nameof(CanMove))]
    private async Task Move()
    {
        var going = Going;
        IsBusy = true;
        var done = new List<(string From, string To)>();
        var failed = new List<string>();
        try
        {
            await Task.Run(() =>
            {
                foreach (var file in going)
                {
                    try
                    {
                        if (File.Exists(file.Entry.Path))
                            FileOps.Move([file.Entry.Path], file.Place!.Folder, done);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // One open in another program stays where it is, and the rest still go.
                        failed.Add(file.Name);
                    }
                }
            });
        }
        finally
        {
            IsBusy = false;
        }
        FolderOffers.Moved(services, done);
        var went = done.Select(d => d.From).ToHashSet();
        foreach (var file in Files.Where(f => went.Contains(f.Entry.Path)).ToList())
            Files.Remove(file);
        lastMove = done.Count > 0 ? new FileChange.Moved(done) : lastMove;
        Head();
        TicksChanged();
        UndoChanged();
        Say((done.Count == 1 ? "1 file moved." : $"{done.Count:N0} files moved.")
            + (failed.Count > 0 ? $" Couldn't move {string.Join(", ", failed.Take(3))}{(failed.Count > 3 ? $" and {failed.Count - 3} more" : "")}: open in another program, perhaps." : ""), failed.Count > 0);
    }

    private FileChange.Moved? lastMove;

    public bool CanUndoMove => lastMove is not null && !IsBusy;
    public string UndoText => lastMove is { Items.Count: var n } ? (n == 1 ? "Put it back" : $"Put the {n:N0} back") : "";

    private void UndoChanged()
    {
        OnPropertyChanged(nameof(CanUndoMove));
        OnPropertyChanged(nameof(UndoText));
        UndoMoveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanUndoMove))]
    private async Task UndoMove()
    {
        if (lastMove is not { } last)
            return;
        var problem = "";
        IsBusy = true;
        try
        {
            await Task.Run(last.Undo);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = e.Message;
        }
        finally
        {
            IsBusy = false;
        }
        var back = last.Items.Where(i => File.Exists(i.From) && !File.Exists(i.To)).Select(i => (i.To, i.From)).ToList();
        FolderOffers.Moved(services, back);
        // One that couldn't go back can be tried again.
        lastMove = problem.Length > 0 && last.CanTryAgain ? last : null;
        UndoChanged();
        await Look();
        if (problem.Length > 0)
            Say("Not all of them went back: " + problem, problem: true);
    }

    /// <summary>The person picked a folder for a file nothing was known about, or another one than suggested.</summary>
    internal void Picked(TidyFileView file, string folder)
    {
        if (FilePaths.IsIn(file.Entry.Path, folder))
        {
            Say($"{file.Name} is in that folder already.");
            return;
        }
        file.Place = new TidySuggestion(folder, "You picked it");
        file.IsTicked = true;
        file.CanRemember = FolderTidy.Like(file.Entry, folder, "") is not null;
    }

    internal void Remember(TidyFileView file)
    {
        if (file.Place is not { } place || FolderTidy.Like(file.Entry, place.Folder, Guid.NewGuid().ToString("N")) is not { } rule)
            return;
        file.CanRemember = false;
        Keep(rule);
    }

    private bool Keep(TidyRule rule)
    {
        var (changed, problem) = FolderTidy.Add(services.Settings.Tidy, rule);
        RuleProblem = problem;
        if (changed is null)
            return false;
        services.Settings.Tidy = changed;
        ShowRules();
        // Others like it on the list take the folder too, unless one was picked for them by hand.
        foreach (var file in Files.Where(f => !f.ByHand && !FilePaths.IsIn(f.Entry.Path, rule.Folder) && FolderTidy.Fits(f.Entry, changed.Rules[0])))
        {
            file.Place = new TidySuggestion(changed.Rules[0].Folder, "Your rule: " + FolderTidy.Say(changed.Rules[0]));
            file.IsTicked = true;
        }
        Say($"{FolderTidy.Say(changed.Rules[0])} will be suggested for {Short(changed.Rules[0].Folder)} from now on.");
        return true;
    }

    // The person's own rules, under the list.
    public ObservableCollection<TidyRuleView> Rules { get; } = [];
    public bool HasRules => Rules.Count > 0;
    public string RulesTitle => Rules.Count == 0 ? "Your rules" : $"Your rules ({Rules.Count})";

    public IReadOnlyList<Choice<KindFilter>> Kinds { get; } =
        [.. new[] { KindFilter.All, KindFilter.Pdfs, KindFilter.Pictures, KindFilter.Documents, KindFilter.Videos, KindFilter.Zips }.Select(k => new Choice<KindFilter>(FileFilters.Name(k), k))];

    [ObservableProperty] public partial bool RulesOpen { get; set; }
    [ObservableProperty] public partial string RuleWords { get; set; } = "";
    [ObservableProperty] public partial Choice<KindFilter> RuleKind { get; set; }
    [ObservableProperty] public partial string RuleFolder { get; set; } = "";
    [ObservableProperty] public partial string RuleProblem { get; set; } = "";

    private void ShowRules()
    {
        Rules.Clear();
        foreach (var rule in services.Settings.Tidy.Rules)
            Rules.Add(new TidyRuleView(rule, Short(rule.Folder), this));
        OnPropertyChanged(nameof(HasRules));
        OnPropertyChanged(nameof(RulesTitle));
    }

    [RelayCommand]
    private void FoldRules() => RulesOpen = !RulesOpen;

    [RelayCommand]
    private void AddRule()
    {
        if (!Keep(new TidyRule { Id = Guid.NewGuid().ToString("N"), Words = RuleWords, Kind = RuleKind.Value, Folder = RuleFolder }))
            return;
        (RuleWords, RuleFolder, RuleKind) = ("", "", Kinds[0]);
    }

    internal void Remove(TidyRule rule)
    {
        services.Settings.Tidy = FolderTidy.Remove(services.Settings.Tidy, rule.Id);
        ShowRules();
        Look().Forget("Looking through a folder to tidy");
    }

    internal void Show(string path)
    {
        services.Go.ShowFile(path);
        services.Go.MainToFront();
    }
}

/// <summary>One file on the tidy-up's list, and where it looks to belong.</summary>
public sealed partial class TidyFileView(FileEntry entry, TidySuggestion? place, TidyToolViewModel tool) : ObservableObject
{
    public FileEntry Entry { get; } = entry;
    public string Name => Entry.Name;
    public string About => $"{Entry.Kind}, {FileSizes.Format(Entry.Size)}, {Entry.Modified.ToString("d", System.Globalization.CultureInfo.CurrentCulture)}";

    /// <summary>Whether it had a place when the folder was looked through, so a row doesn't jump as one is picked.</summary>
    public bool Known { get; } = place is not null;

    /// <summary>A folder the person picked for it, which a new rule leaves alone.</summary>
    public bool ByHand { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlace), nameof(PlaceText), nameof(PlaceTip), nameof(PickText))]
    public partial TidySuggestion? Place { get; set; } = place;

    [ObservableProperty] public partial bool IsTicked { get; set; } = place is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHeading))]
    public partial string Heading { get; set; } = "";

    /// <summary>Whether "Always for files like this" is offered: after a folder was picked by hand.</summary>
    [ObservableProperty] public partial bool CanRemember { get; set; }

    public bool HasHeading => Heading.Length > 0;
    public bool HasPlace => Place is not null;
    public string PlaceText => Place is { } p ? tool.Short(p.Folder) : "";
    public string PlaceTip => Place is { } p ? p.Folder : "";
    public string PickText => Place is null ? "Pick a folder…" : "Another folder…";

    partial void OnIsTickedChanged(bool value) => tool.TicksChanged();
    partial void OnPlaceChanged(TidySuggestion? value) => tool.TicksChanged();

    public void Pick(string folder)
    {
        ByHand = true;
        tool.Picked(this, folder);
    }

    [RelayCommand]
    private void Remember() => tool.Remember(this);

    [RelayCommand]
    private void Show() => tool.Show(Entry.Path);
}

public sealed partial class TidyRuleView(TidyRule rule, string folder, TidyToolViewModel tool)
{
    public string Text { get; } = FolderTidy.Say(rule);
    public string Folder { get; } = folder;

    [RelayCommand]
    private void Remove() => tool.Remove(rule);
}

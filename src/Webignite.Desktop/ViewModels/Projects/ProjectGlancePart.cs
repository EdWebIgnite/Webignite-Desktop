using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Layout;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// All projects at a glance: on the Projects page while no project is open, every running project in one table, with its
// client, status, next milestone, progress, due date, last status update, overdue tasks and who's on it. The columns
// sort, the rows filter and group, and how it was left is kept on this PC (ProjectGlance in Core holds the rules).
// Switched off in Settings, Features (All projects at a glance), the page shows "Pick a project" as before.
public sealed partial class ProjectGlancePart : ViewModelBase
{
    /// <summary>How many faces show under Who's on it before "+3".</summary>
    public const int Faces = 4;

    private readonly AppServices services;
    private readonly ProjectsViewModel page;
    private bool filling;

    public ProjectGlancePart(AppServices services, ProjectsViewModel page)
    {
        this.services = services;
        this.page = page;
        NameHead = new(GlanceSort.Name, "Project", this);
        ClientHead = new(GlanceSort.Client, "Client", this);
        StatusHead = new(GlanceSort.Status, "Status", this);
        MilestoneHead = new(GlanceSort.Milestone, "Next milestone", this);
        ProgressHead = new(GlanceSort.Progress, "Progress", this);
        DueHead = new(GlanceSort.Due, "Due", this);
        UpdatedHead = new(GlanceSort.Updated, "Last update", this);
        OverdueHead = new(GlanceSort.Overdue, "Overdue", this);
        NeededHead = new(GlanceSort.Needed, "Needed", this);
        FeedbackHead = new(GlanceSort.Feedback, "Feedback", this);
        page.PropertyChanged += PageChanged;
    }

    /// <summary>All projects at a glance is switched on (and this is the Projects page, not My day).</summary>
    public bool IsOn => !page.IsMyDay && services.Settings.Features.Has(Feature.ProjectGlance);

    /// <summary>The table shows: switched on and no project, My tasks or Templates open.</summary>
    public bool Shows => IsOn && page.IsClosed;

    /// <summary>"Pick a project" shows instead, while the table is switched off.</summary>
    public bool ShowsPick => !IsOn && page.IsClosed;

    public ObservableCollection<GlanceGroupRow> Groups { get; } = [];

    [ObservableProperty] public partial string CountLine { get; private set; } = "";

    /// <summary>No project is running at all.</summary>
    [ObservableProperty] public partial bool NoProjects { get; private set; }

    /// <summary>Projects are running but the filters leave none.</summary>
    [ObservableProperty] public partial bool NoMatches { get; private set; }

    [ObservableProperty] public partial bool IsFiltered { get; private set; }

    public GlanceHead NameHead { get; }
    public GlanceHead ClientHead { get; }
    public GlanceHead StatusHead { get; }
    public GlanceHead MilestoneHead { get; }
    public GlanceHead ProgressHead { get; }
    public GlanceHead DueHead { get; }
    public GlanceHead UpdatedHead { get; }
    public GlanceHead OverdueHead { get; }

    public GlanceHead NeededHead { get; }
    public GlanceHead FeedbackHead { get; }

    private IEnumerable<GlanceHead> Heads => [NameHead, ClientHead, StatusHead, MilestoneHead, ProgressHead, DueHead, UpdatedHead, OverdueHead, NeededHead, FeedbackHead];

    /// <summary>The column with what is still needed from the client, while that feature is on.</summary>
    public bool ShowsNeeded => services.Settings.Features.Has(Feature.ClientNeeds);

    /// <summary>The column with the client's latest rating, while that feature is on.</summary>
    public bool ShowsFeedback => services.Settings.Features.Has(Feature.Feedback);

    /// <summary>The table's columns; one whose feature is off has no width.</summary>
    public string TableColumns => $"*>170,140,110,190,120,110,110,80,{(ShowsNeeded ? "90" : "=0")},{(ShowsFeedback ? "90" : "=0")},=140";

    public double TableWidth => 1080 + (ShowsNeeded ? 90 : 0) + (ShowsFeedback ? 90 : 0);

    // The filters and grouping, as lists to pick from.

    [ObservableProperty] public partial IReadOnlyList<GlanceChoice<string?>> ClientChoices { get; private set; } = [];
    [ObservableProperty] public partial GlanceChoice<string?>? Client { get; set; }

    public IReadOnlyList<GlanceChoice<ProjectHealth?>> StatusChoices { get; } =
    [
        new("Any status", null),
        new("Off track", ProjectHealth.OffTrack),
        new("At risk", ProjectHealth.AtRisk),
        new("On track", ProjectHealth.OnTrack),
        new("No status yet", ProjectHealth.None),
    ];

    [ObservableProperty] public partial GlanceChoice<ProjectHealth?>? Status { get; set; }

    [ObservableProperty] public partial IReadOnlyList<GlanceChoice<GlanceShared>> SharedChoices { get; private set; } = [];
    [ObservableProperty] public partial GlanceChoice<GlanceShared>? Shared { get; set; }

    /// <summary>The shared filter shows only when some projects are shared and some aren't.</summary>
    [ObservableProperty] public partial bool ShowsShared { get; private set; }

    [ObservableProperty] public partial bool OverdueOnly { get; set; }

    public IReadOnlyList<GlanceChoice<GlanceGroup>> GroupChoices { get; } =
    [
        new("No groups", GlanceGroup.None),
        new("Group by status", GlanceGroup.Status),
        new("Group by client", GlanceGroup.Client),
    ];

    [ObservableProperty] public partial GlanceChoice<GlanceGroup>? Group { get; set; }

    partial void OnClientChanged(GlanceChoice<string?>? value) => Changed();
    partial void OnStatusChanged(GlanceChoice<ProjectHealth?>? value) => Changed();
    partial void OnSharedChanged(GlanceChoice<GlanceShared>? value) => Changed();
    partial void OnOverdueOnlyChanged(bool value) => Changed();
    partial void OnGroupChanged(GlanceChoice<GlanceGroup>? value) => Changed();

    private void PageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ProjectsViewModel.IsClosed))
            return;
        OnPropertyChanged(nameof(Shows));
        OnPropertyChanged(nameof(ShowsPick));
        if (Shows)
            Load();
    }

    /// <summary>A filter or the grouping picked: kept on this PC and the table drawn again.</summary>
    private void Changed()
    {
        if (filling)
            return;
        services.Settings.ProjectGlanceView = services.Settings.ProjectGlanceView with
        {
            ClientId = Client?.Value,
            Health = Status?.Value,
            Shared = Shared?.Value ?? GlanceShared.All,
            OverdueOnly = OverdueOnly,
            Group = Group?.Value ?? GlanceGroup.None,
        };
        Load();
    }

    /// <summary>A column's heading clicked: sorted by it, or the other way round when it already was.</summary>
    internal void SortBy(GlanceSort sort)
    {
        var now = services.Settings.ProjectGlanceView;
        services.Settings.ProjectGlanceView = now with { Sort = sort, Descending = now.Sort == sort && !now.Descending };
        Load();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        services.Settings.ProjectGlanceView = services.Settings.ProjectGlanceView with
        {
            ClientId = null, Health = null, Shared = GlanceShared.All, OverdueOnly = false,
        };
        Load();
    }

    /// <summary>The All projects entry on the list of projects: whatever was open closes and the table shows.</summary>
    [RelayCommand]
    private void ShowAll() => page.ShowAll();

    [RelayCommand]
    private void Open(GlanceItem item) => page.OpenProject(item.Id);

    /// <summary>Fills the table from the projects as they are now; nothing is read while it isn't showing.</summary>
    public void Load()
    {
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(Shows));
        OnPropertyChanged(nameof(ShowsPick));
        OnPropertyChanged(nameof(ShowsNeeded));
        OnPropertyChanged(nameof(ShowsFeedback));
        OnPropertyChanged(nameof(TableColumns));
        OnPropertyChanged(nameof(TableWidth));
        if (!Shows)
        {
            Groups.Clear();
            return;
        }
        var settings = services.Settings.ProjectGlanceView;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var clients = services.Clients.List().ToDictionary(c => c.Id, c => c.Name);
        string ClientName(string? id) => id is not null && clients.TryGetValue(id, out var name) ? name : "";
        var team = services.Team();
        var teamIds = new[] { team.Me?.Id, team.Partner?.Id }.OfType<string>().ToList();
        var projects = services.Projects.Projects();
        var running = ProjectRules.Listed(projects, showDone: false);
        var tasks = running.SelectMany(p => services.Projects.AllTasks(p.Id));
        var rows = ProjectGlance.Rows(running, tasks, ClientName, teamIds, today);

        FillChoices(rows, settings);

        var shown = ProjectGlance.Sorted(ProjectGlance.Filter(rows, settings), settings.Sort, settings.Descending);
        var people = services.Settings.Features.Has(Feature.ProjectPeople);
        var names = new Dictionary<string, string>();
        string? Contact(string id)
        {
            if (!names.TryGetValue(id, out var name))
                names[id] = name = services.Store.GetContact(id)?.Name ?? "";
            return name.Length > 0 ? name : null;
        }
        Groups.Clear();
        foreach (var (title, items) in ProjectGlance.Groups(shown, settings.Group))
            Groups.Add(new GlanceGroupRow(title, [.. items.Select(r => new GlanceItem(r, today,
                [.. r.Team.Select(team.NameOf), .. people ? r.ClientPeople.Select(Contact).OfType<string>() : []]))]));
        NoProjects = rows.Count == 0;
        NoMatches = rows.Count > 0 && shown.Count == 0;
        IsFiltered = settings.IsFiltered;
        CountLine = rows.Count == 0 ? "" : ProjectGlance.CountText(shown.Count, rows.Count);
        foreach (var head in Heads)
            head.Show(settings);
    }

    private void FillChoices(IReadOnlyList<GlanceRow> rows, GlanceSettings settings)
    {
        filling = true;
        try
        {
            ClientChoices =
            [
                new("Any client", null),
                .. rows.Where(r => r.Project.ClientId is not null && r.ClientName.Length > 0)
                    .DistinctBy(r => r.Project.ClientId).OrderBy(r => r.ClientName, StringComparer.CurrentCultureIgnoreCase)
                    .Select(r => new GlanceChoice<string?>(r.ClientName, r.Project.ClientId)),
            ];
            // Filtered on a client with nothing running any more: still in the list, so it's plain why nothing shows.
            if (settings.ClientId is { } filtered && ClientChoices.All(c => c.Value != filtered))
                ClientChoices = [.. ClientChoices, new(services.Clients.Get(filtered)?.Name ?? "A client no longer here", filtered)];
            Client = ClientChoices.FirstOrDefault(c => c.Value == settings.ClientId) ?? ClientChoices[0];
            Status = StatusChoices.FirstOrDefault(c => c.Value == settings.Health) ?? StatusChoices[0];
            var partner = services.Team().Partner?.Name ?? "your partner";
            SharedChoices =
            [
                new("Shared and not", GlanceShared.All),
                new($"Shared with {partner}", GlanceShared.Shared),
                new("On this PC only", GlanceShared.Personal),
            ];
            Shared = SharedChoices.First(c => c.Value == settings.Shared);
            ShowsShared = settings.Shared != GlanceShared.All || (rows.Any(r => r.Project.Shared) && rows.Any(r => !r.Project.Shared));
            OverdueOnly = settings.OverdueOnly;
            Group = GroupChoices.First(c => c.Value == settings.Group);
        }
        finally
        {
            filling = false;
        }
    }
}

/// <summary>A choice in one of All projects' lists: what it says and what it picks.</summary>
public sealed record GlanceChoice<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

/// <summary>A column heading of All projects: clicked, the rows sort by it; the arrow shows which way.</summary>
public sealed partial class GlanceHead(GlanceSort sort, string title, ProjectGlancePart part) : ObservableObject
{
    public string Title { get; } = title;

    [ObservableProperty] public partial bool IsSorted { get; private set; }
    [ObservableProperty] public partial bool IsUp { get; private set; }
    [ObservableProperty] public partial bool IsDown { get; private set; }

    internal void Show(GlanceSettings settings)
    {
        IsSorted = settings.Sort == sort;
        IsUp = IsSorted && !settings.Descending;
        IsDown = IsSorted && settings.Descending;
    }

    [RelayCommand]
    private void Sort() => part.SortBy(sort);
}

/// <summary>A group of rows under its title (by status or client), or all of them under none.</summary>
public sealed record GlanceGroupRow(string Title, IReadOnlyList<GlanceItem> Items)
{
    public bool HasTitle => Title.Length > 0;
    public string Count => Items.Count.ToString(CultureInfo.CurrentCulture);
}

/// <summary>One project's row in All projects, as the table shows it.</summary>
public sealed class GlanceItem(GlanceRow row, DateOnly today, IReadOnlyList<string> who)
{
    public string Id => row.Project.Id;
    public string Name => row.Project.Name;
    public string Client => row.ClientName.Length > 0 ? row.ClientName : "None";
    public bool HasClient => row.ClientName.Length > 0;
    public ProjectHealth Health => row.Health;
    public string StatusText => row.Health == ProjectHealth.None ? "No status" : ProjectLooks.Label(row.Health);
    public bool HasStatus => row.Health != ProjectHealth.None;

    public string Milestone => row.NextMilestone?.Title ?? "None";
    public bool HasMilestone => row.NextMilestone is not null;
    public string MilestoneWhen => row.NextMilestone?.Due is { } due ? Wording.Day(due, today) : "No date";
    public bool MilestoneLate => row.NextMilestone?.Due is { } due && due < today;

    public string Progress => ProjectGlance.ProgressText(row.Progress);
    public double Share => row.Progress.Share * 100;
    public bool HasTasks => row.Progress.Total > 0;

    public string Due => row.Due is { } due ? due.ToString("d MMM yyyy", CultureInfo.CurrentCulture) : "None";
    public bool HasDue => row.Due is not null;
    public bool DueLate => row.Due is { } due && due < today;

    public string Updated => ProjectGlance.UpdatedText(row.LastUpdate, today, TimeZoneInfo.Local);
    public bool HasUpdate => row.LastUpdate is not null;

    public int Overdue => row.Overdue;
    public bool HasOverdue => row.Overdue > 0;
    public string OverdueText => row.Overdue == 0 ? "None" : row.Overdue.ToString(CultureInfo.CurrentCulture);

    public bool HasNeeded => row.Needed > 0;
    public bool NeededLate => row.NeededLate > 0;
    public string NeededText => row.Needed == 0 ? "None" : row.NeededLate == 0 ? row.Needed.ToString(CultureInfo.CurrentCulture) : $"{row.Needed}, {row.NeededLate} late";

    public bool HasRating => row.Rating is not null;
    public string FeedbackText => row.Rating is { } rating ? ProjectFeedback.RatingText(rating) : row.FeedbackWaiting ? "Asked" : "None";

    /// <summary>The first few faces on it: your team first, then the client's people.</summary>
    public IReadOnlyList<string> Faces { get; } = [.. who.Take(ProjectGlancePart.Faces)];

    /// <summary>"+3" when more are on it than show.</summary>
    public string More => who.Count > ProjectGlancePart.Faces ? $"+{who.Count - ProjectGlancePart.Faces}" : "";
    public bool HasMore => who.Count > ProjectGlancePart.Faces;
    public bool HasNobody => who.Count == 0;

    /// <summary>Everyone on it, by name, on hover.</summary>
    public string WhoTip => who.Count == 0 ? "Nobody yet" : string.Join(", ", who);
}

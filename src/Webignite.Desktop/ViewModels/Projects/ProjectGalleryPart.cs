using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// The template gallery, as Asana's: the templates that come with the app filed by category, the person's own under
// My templates, and a blank project. A template opens to show what's in it, with a name and a start date to use it.
public sealed partial class ProjectGalleryPart(AppServices services, ProjectsViewModel page) : ViewModelBase
{
    /// <summary>The page went to or left the template gallery: what depends on that says so.</summary>
    internal void GalleryShownChanged()
    {
        OnPropertyChanged(nameof(IsGallery));
        OnPropertyChanged(nameof(IsPreviewing));
        OnPropertyChanged(nameof(GalleryEmpty));
    }

    public const string AllTemplates = "All";
    public const string MyTemplates = "My templates";

    /// <summary>The chips along the top: all, the person's own, then each category that has templates.</summary>
    public IReadOnlyList<GalleryChip> GalleryChips => galleryChips ??= [.. new[] { AllTemplates, MyTemplates }.Concat(BuiltInTemplates.Categories).Select(c => new GalleryChip(c, page))];

    private IReadOnlyList<GalleryChip>? galleryChips;

    [ObservableProperty] public partial string GalleryCategory { get; private set; } = AllTemplates;

    partial void OnGalleryCategoryChanged(string value)
    {
        foreach (var chip in GalleryChips)
            chip.IsOn = chip.Name == value;
    }

    public ObservableCollection<GalleryCard> GalleryCards { get; } = [];

    /// <summary>
    /// The project a template is being picked for (Use a template on a project made blank), or null when the gallery
    /// starts a new project. Picking one lays it on that project's board instead.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApplying), nameof(IsStartingNew), nameof(ApplyWords), nameof(ApplyHeading), nameof(ApplyReplaces), nameof(ApplyEmpty), nameof(ApplyQuestion))]
    public partial ApplyTarget? ApplyTo { get; internal set; }

    public bool IsApplying => ApplyTo is not null;
    public bool IsStartingNew => ApplyTo is null;

    /// <summary>Over the gallery while picking for a project: "Pick a template for Black Orange Website".</summary>
    public string ApplyHeading => ApplyTo is { } to ? $"Pick a template for {to.Project.Name}" : "";

    /// <summary>The button in an opened template, picking for a project: "Use on Black Orange Website".</summary>
    public string ApplyWords => ApplyTo is { } to ? $"Use on {to.Project.Name}" : "";

    /// <summary>The project has nothing on its board yet, so the template goes on without a question.</summary>
    public bool ApplyEmpty => ApplyTo is { Tasks: 0, Headings: 0 };

    /// <summary>The project has tasks or columns already: the button asks first, as they are replaced.</summary>
    public bool ApplyReplaces => ApplyTo is not null && !ApplyEmpty;

    public string ApplyQuestion => ApplyTo is { } to
        ? $"Replace what's on the board ({Webignite.Core.Wording.Count(to.Tasks, "task")}, {Webignite.Core.Wording.Count(to.Headings, "column")})? Files, mail and notes stay. Undo puts the board back."
        : "";

    public bool GalleryEmpty => page.IsTemplates && Previewing is null && GalleryCards.Count == 0;

    /// <summary>The template opened to look at, or null for the gallery.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewing), nameof(IsGallery), nameof(GalleryEmpty))]
    public partial GalleryCard? Previewing { get; internal set; }

    public bool IsPreviewing => page.IsTemplates && Previewing is not null;
    public bool IsGallery => page.IsTemplates && Previewing is null;

    /// <summary>The opened template's headings, each with its tasks, as the project will start.</summary>
    public IReadOnlyList<GalleryHeading> PreviewHeadings { get; private set; } = [];

    [ObservableProperty] public partial string PreviewName { get; set; } = "";
    [ObservableProperty] public partial DateTime? PreviewStart { get; set; }

    public void ShowCategory(string category)
    {
        GalleryCategory = category;
        Previewing = null;
        ListTemplates();
    }

    internal void ListTemplates()
    {
        GalleryCards.Clear();
        var mine = page.Templates.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Select(t => GalleryCard.Mine(t, page));
        // The assistant's routines only while the personal assistant tools are on.
        var builtIn = BuiltInTemplates.All.Where(t => t.Category != BuiltInTemplates.Assistant || services.Settings.PaTools).Select(t => GalleryCard.Of(t, page));
        var shown = GalleryCategory switch
        {
            AllTemplates => mine.Concat(builtIn),
            MyTemplates => mine,
            _ => builtIn.Where(c => c.Category == GalleryCategory),
        };
        foreach (var card in shown)
            GalleryCards.Add(card);
        OnPropertyChanged(nameof(GalleryEmpty));
        OnPropertyChanged(nameof(IsGallery));
        OnPropertyChanged(nameof(IsPreviewing));
    }

    /// <summary>Opens a template to see its headings and tasks, with the name and start date to use it with.</summary>
    public void Preview(GalleryCard card)
    {
        Previewing = card;
        PreviewName = page.NewProjectName.Trim().Length > 0 ? page.NewProjectName.Trim() : card.Name;
        PreviewStart = DateTime.Today;
        var under = card.Template.Tasks.ToLookup(t => ProjectRules.HeadingAt(card.Template, t) ?? -1, t => t.Subtasks.Count > 0 ? $"{t.Title} ({t.Subtasks.Count} subtasks)" : t.Title);
        PreviewHeadings = [.. under[-1].Any() ? new[] { new GalleryHeading("No heading", [.. under[-1]]) } : [],
            .. card.Template.Headings.Select((h, at) => new GalleryHeading(h, [.. under[at]]))];
        OnPropertyChanged(nameof(PreviewHeadings));
    }

    [RelayCommand]
    private void BackToGallery() => Previewing = null;

    /// <summary>Starts a project from the opened template, named as typed, its dates counted from the start date.</summary>
    [RelayCommand]
    private void UseTemplate()
    {
        if (Previewing is not { } card)
            return;
        page.SaveTyped();
        var start = DateOnly.FromDateTime(PreviewStart ?? DateTime.Today);
        if (ApplyTo is { } to)
        {
            LayOn(to.Project, card, start);
            return;
        }
        var saved = page.Ours(() => services.Projects.AddFromTemplate(card.Template, PreviewName, start));
        // A board template opens on its board.
        if (card.Board)
            page.StartLayout(saved.Id, new ProjectLayout { Board = true });
        // One that runs for most of a year opens where it can be seen whole.
        else if (page.HasTimelinePhases && card.Template.Tasks.Max(t => t.DueDay) > 240)
            page.StartLayout(saved.Id, new ProjectLayout { Timeline = true, Zoom = TimelineZoom.Quarters });
        // A template from the gallery brings its own colour and icon, as Asana's do.
        if (card.Icon is { } icon && card.Colour is { } colour)
            saved = page.Ours(() => services.Projects.Change(saved.Id, p => p with { Icon = icon, Colour = colour })).Saved ?? saved;
        Previewing = null;
        page.NewProjectName = "";
        page.ListMessage = "";
        page.ShowList();
        page.Show(saved);
    }

    // Use a template on a project made blank: its board becomes the template's, once, with Undo; it opens on the
    // board when the template is a board.
    private void LayOn(Project project, GalleryCard card, DateOnly start)
    {
        var laid = page.Ours(() => services.Projects.LayTemplate(project.Id, card.Template, start));
        Previewing = null;
        ApplyTo = null;
        if (laid is null)
        {
            page.ListMessage = $"{project.Name} has a template already.";
            return;
        }
        if (card.Board)
            page.StartLayout(project.Id, page.LayoutOf(project.Id) with { Board = true });
        page.ShowList();
        if (services.Projects.Get(project.Id) is { } now)
            page.Show(now);
        services.OfferUndo($"Used the template {card.Name}", () => services.Projects.UndoTemplate(laid));
    }

    [RelayCommand]
    private void RemovePreviewed()
    {
        if (Previewing is { IsMine: true } card)
        {
            Previewing = null;
            page.RemoveTemplate(card.Template);
        }
    }

    /// <summary>A blank project, from the gallery's button, as Asana's.</summary>
    [RelayCommand]
    private void BlankProject() => page.NewProjectCommand.Execute(null);
}

/// <summary>The project a template is being picked for, with how much is on its board now (for the question).</summary>
public sealed record ApplyTarget(Project Project, int Tasks, int Headings);

/// <summary>A template in the gallery: its square, name and what it's for.</summary>
public sealed partial class GalleryCard(ProjectTemplate template, string category, string description, string? icon, string? colour, bool board, ProjectsViewModel page)
{
    public ProjectTemplate Template { get; } = template;
    public string Name => Template.Name;
    public string Category { get; } = category;
    public string Description { get; } = description;
    public string? Icon { get; } = icon;
    public string? Colour { get; } = colour;
    public bool Board { get; } = board;
    public bool IsMine => Category == ProjectGalleryPart.MyTemplates;

    /// <summary>The square's look: the template's own, or a grey board for the person's own templates.</summary>
    public string TileIcon => Icon ?? "Board";
    public string TileColour => Colour ?? "CoolGrey";

    public string About => $"{Count(Template.Headings.Count, "heading")}, {Count(Template.Tasks.Count, "task")}";

    private static string Count(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    public static GalleryCard Of(BuiltInTemplate t, ProjectsViewModel page) => new(t.Template, t.Category, t.Description, t.Icon, t.Colour, t.Board, page);

    public static GalleryCard Mine(ProjectTemplate t, ProjectsViewModel page) =>
        new(t, ProjectGalleryPart.MyTemplates, "Saved from one of your projects.", null, null, false, page);

    [RelayCommand]
    private void Open() => page.GalleryPart.Preview(this);
}

/// <summary>A category along the top of the gallery; the one picked is a pill.</summary>
public sealed partial class GalleryChip : ObservableObject
{
    private readonly ProjectsViewModel page;

    public GalleryChip(string name, ProjectsViewModel page)
    {
        this.page = page;
        Name = name;
        IsOn = name == page.GalleryPart.GalleryCategory;
    }

    public string Name { get; }

    [ObservableProperty] public partial bool IsOn { get; set; }

    [RelayCommand]
    private void Show() => page.GalleryPart.ShowCategory(Name);
}

/// <summary>A heading in a template's preview, with its tasks.</summary>
public sealed record GalleryHeading(string Name, IReadOnlyList<string> Tasks);

using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Calendar;
using Webignite.Core.Layout;
using Webignite.Core.People;
using Webignite.Core.Projects;
using Webignite.Desktop.Controls;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Settings, Colours: the shared colour list (the presets and the person's own, to add to and take off), what the
/// calendar's chips are coloured by, and each thing that can be colour-coded with its colour and a way back to its
/// default: the top bar's areas, people and companies, diaries, entry kinds and task labels. Every change keeps at
/// once and offers Undo. Projects take their colour on the project itself.
/// </summary>
public sealed partial class SettingsColoursViewModel : ObservableObject
{
    private readonly AppServices services;
    private bool loading;

    public SettingsColoursViewModel(AppServices services)
    {
        this.services = services;
        Load();
    }

    internal AppServices Services => services;

    public IReadOnlyList<LibraryColour> Presets => ColourLibrary.Presets;
    public ObservableCollection<MyColourRow> Mine { get; } = [];
    public bool HasMine => Mine.Count > 0;

    /// <summary>The colour the add row's picker is on, to add with Add.</summary>
    [ObservableProperty] public partial string NewColour { get; set; } = "#3D9970";

    public ObservableCollection<ColourCodeRow> Areas { get; } = [];
    public ObservableCollection<ColourCodeRow> People { get; } = [];
    public ObservableCollection<ColourCodeRow> Companies { get; } = [];
    public ObservableCollection<ColourCodeRow> Diaries { get; } = [];
    public ObservableCollection<ColourCodeRow> Kinds { get; } = [];
    public ObservableCollection<ColourCodeRow> Labels { get; } = [];

    public bool HasPeople => People.Count > 0 || Companies.Count > 0;
    public bool HasDiaries => Diaries.Count > 0;
    public bool HasLabels => Labels.Count > 0;

    public sealed record ChipChoice(ChipColouring Value, string Label)
    {
        public override string ToString() => Label;
    }

    public static IReadOnlyList<ChipChoice> ChipChoices { get; } =
        [new(ChipColouring.Diary, "The diary they are in"), new(ChipColouring.Person, "The person they are for"), new(ChipColouring.Kind, "The kind of entry")];

    /// <summary>What the calendar's chips are coloured by.</summary>
    public ChipChoice ChipsBy
    {
        get => ChipChoices.First(c => c.Value == services.Settings.ColourCoding.ChipsBy);
        set
        {
            if (value is null || loading || value.Value == services.Settings.ColourCoding.ChipsBy)
                return;
            var was = services.Settings.ColourCoding.ChipsBy;
            services.Settings.ColourCoding = services.Settings.ColourCoding with { ChipsBy = value.Value };
            OnPropertyChanged();
            services.OfferUndo($"Chips coloured by {value.Label.ToLowerInvariant()}", () =>
            {
                services.Settings.ColourCoding = services.Settings.ColourCoding with { ChipsBy = was };
                OnPropertyChanged(nameof(ChipsBy));
            });
        }
    }

    // Everything the rows are made of, to see whether any of it changed.
    private string Read() => System.Text.Json.JsonSerializer.Serialize(new object[]
    {
        services.Settings.ColourLibrary, services.Settings.ColourCoding, services.Team(), services.Settings.Companies, services.Settings.Diaries.Calendars, AllLabels(),
    });

    private string read = "";

    /// <summary>Read again when something here was changed elsewhere, such as on the other PC; otherwise the rows stay as they are.</summary>
    public void Refresh()
    {
        if (Read() != read)
            Load();
    }

    public void Load()
    {
        loading = true;
        read = Read();
        // The top bar follows at once, here as in the window, which also listens.
        AreaColours.Apply(services.Settings.ColourCoding);
        Mine.Clear();
        foreach (var colour in services.Settings.ColourLibrary.Mine.Where(c => !ColourLibrary.IsPreset(c.Hex)))
            Mine.Add(new MyColourRow(colour, this));

        var coding = services.Settings.ColourCoding;
        Areas.Clear();
        foreach (var area in ColourCoding.Areas)
        {
            var own = ColourCoding.AreaColour(coding, area);
            Areas.Add(new ColourCodeRow(area, own ?? LookColour(area), own is not null, "Back to the look's colours",
                colour => SetArea(area, colour), () => SetArea(area, null)));
        }

        var team = services.Team();
        People.Clear();
        for (var i = 0; i < team.People.Count; i++)
        {
            var person = team.People[i];
            var fallback = ColourCoding.PersonDefault(i, person.Family);
            People.Add(new ColourCodeRow(person.Name, person.Colour, person.Colour != fallback, "Reset to default",
                colour => SetPerson(person.Id, colour), () => SetPerson(person.Id, fallback)));
        }
        var companies = services.Settings.Companies.Companies;
        Companies.Clear();
        for (var i = 0; i < companies.Count; i++)
        {
            var company = companies[i];
            var fallback = ColourCoding.CompanyDefault(i);
            Companies.Add(new ColourCodeRow(company.Name, company.Colour, company.Colour != fallback, "Reset to default",
                colour => SetCompany(company.Id, colour), () => SetCompany(company.Id, fallback)));
        }

        var diaries = services.Settings.Diaries.Calendars;
        Diaries.Clear();
        for (var i = 0; i < diaries.Count; i++)
        {
            var diary = diaries[i];
            var fallback = ColourCoding.DiaryDefault(i, diary, ColourCoding.PersonOf(team.People, diary));
            Diaries.Add(new ColourCodeRow(diary.Name, diary.Colour, diary.Colour != fallback, "Reset to default",
                colour => SetDiary(diary.Key, colour), () => SetDiary(diary.Key, fallback)));
        }

        Kinds.Clear();
        foreach (var kind in EventKinds.All)
            Kinds.Add(new ColourCodeRow(EventKinds.Label(kind), ColourCoding.KindColour(coding, kind), ColourCoding.KindChanged(coding, kind), "Reset to default",
                colour => SetKind(kind, colour), () => SetKind(kind, null)));

        Labels.Clear();
        foreach (var tag in AllLabels())
            Labels.Add(new ColourCodeRow(tag, ColourCoding.TagColour(coding, tag), coding.Tags.ContainsKey(ColourCoding.TagKey(tag)), "Reset to default",
                colour => SetLabel(tag, colour), () => SetLabel(tag, null)));

        OnPropertyChanged(nameof(HasMine));
        OnPropertyChanged(nameof(HasPeople));
        OnPropertyChanged(nameof(HasDiaries));
        OnPropertyChanged(nameof(HasLabels));
        OnPropertyChanged(nameof(ChipsBy));
        loading = false;
    }

    // Every label on a task in any project, once, in order.
    private IReadOnlyList<string> AllLabels() =>
        ProjectRules.AllTags(services.Projects.Projects().SelectMany(p => services.Projects.AllTasks(p.Id)));

    // The colour an area has in the look in use, to show beside "Back to the look's colours".
    private static string LookColour(string area)
    {
        if (Avalonia.Application.Current is { } app && app.TryFindResource(AreaColours.Key(area), app.ActualThemeVariant, out var found) && found is ISolidColorBrush brush)
            return $"#{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}";
        return "#586BA4";
    }

    // Each change keeps at once, shows, and can be undone.
    private void Changed(string what, Action undo)
    {
        Load();
        services.OfferUndo(what, () =>
        {
            undo();
            Load();
        });
    }

    internal void SetArea(string area, string? colour)
    {
        var was = services.Settings.ColourCoding;
        if (ColourCoding.AreaColour(was, area) == ColourLibrary.Hex(colour))
            return;
        // Back to the look's colours first, so the colour shown for the look is its own and not the one picked.
        services.Settings.ColourCoding = ColourCoding.WithArea(was, area, colour);
        Changed(colour is null ? $"{area} is back to the look's colours" : $"Changed the colour of {area}", () =>
            services.Settings.ColourCoding = ColourCoding.WithArea(services.Settings.ColourCoding, area, ColourCoding.AreaColour(was, area)));
    }

    internal void SetPerson(string id, string colour)
    {
        var team = services.Team();
        if (team.People.FirstOrDefault(p => p.Id == id) is not { } person || person.Colour == colour)
            return;
        services.Settings.Team = team with { People = [.. team.People.Select(p => p.Id == id ? p with { Colour = colour } : p)] };
        Changed($"Changed {person.Name}'s colour", () =>
        {
            var now = services.Team();
            services.Settings.Team = now with { People = [.. now.People.Select(p => p.Id == id ? p with { Colour = person.Colour } : p)] };
        });
    }

    internal void SetCompany(string id, string colour)
    {
        var all = services.Settings.Companies.Companies;
        if (all.FirstOrDefault(c => c.Id == id) is not { } company || company.Colour == colour)
            return;
        services.Settings.Companies = new CompanySettings { Companies = [.. all.Select(c => c.Id == id ? c with { Colour = colour } : c)] };
        Changed($"Changed {company.Name}'s colour", () => services.Settings.Companies = new CompanySettings
        {
            Companies = [.. services.Settings.Companies.Companies.Select(c => c.Id == id ? c with { Colour = company.Colour } : c)],
        });
    }

    internal void SetDiary(string key, string colour)
    {
        var diaries = services.Settings.Diaries;
        if (diaries.Calendars.FirstOrDefault(c => c.Key == key) is not { } diary || diary.Colour == colour)
            return;
        services.Settings.Diaries = diaries with { Calendars = [.. diaries.Calendars.Select(c => c.Key == key ? c with { Colour = colour } : c)] };
        Changed($"Changed the colour of {diary.Name}'s diary", () =>
        {
            var now = services.Settings.Diaries;
            services.Settings.Diaries = now with { Calendars = [.. now.Calendars.Select(c => c.Key == key ? c with { Colour = diary.Colour } : c)] };
        });
    }

    internal void SetKind(EventKind kind, string? colour)
    {
        var was = services.Settings.ColourCoding;
        var before = ColourCoding.KindColour(was, kind);
        if (before == (ColourLibrary.Hex(colour) ?? EventKinds.DefaultColour(kind)))
            return;
        services.Settings.ColourCoding = ColourCoding.WithKind(was, kind, colour);
        Changed($"Changed the colour of {EventKinds.Label(kind).ToLowerInvariant()} entries", () =>
            services.Settings.ColourCoding = ColourCoding.WithKind(services.Settings.ColourCoding, kind, before));
    }

    internal void SetLabel(string tag, string? colour)
    {
        var was = services.Settings.ColourCoding;
        var before = ColourCoding.TagColour(was, tag);
        if (before == (ColourLibrary.Hex(colour) ?? ColourLibrary.For(ColourCoding.TagKey(tag))))
            return;
        services.Settings.ColourCoding = ColourCoding.WithTag(was, tag, colour);
        Changed($"Changed the colour of the label {tag}", () =>
            services.Settings.ColourCoding = ColourCoding.WithTag(services.Settings.ColourCoding, tag, before));
    }

    [RelayCommand]
    private void PickNew(string colour) => NewColour = colour;

    [RelayCommand]
    private void AddColour() => MyColours.Add(services, NewColour, Load);

    internal void Remove(LibraryColour colour) => MyColours.Remove(services, colour.Hex, Load);

    internal void Rename(LibraryColour colour, string name)
    {
        var before = services.Settings.ColourLibrary;
        var after = ColourLibrary.Rename(before, colour.Hex, name);
        if (after.Mine.SequenceEqual(before.Mine))
            return;
        services.Settings.ColourLibrary = after;
        services.OfferUndo($"Renamed {colour.Name}", () =>
        {
            services.Settings.ColourLibrary = ColourLibrary.Rename(services.Settings.ColourLibrary, colour.Hex, colour.Name);
            Load();
        });
    }

    /// <summary>Projects take their colour on the project: opens Projects.</summary>
    [RelayCommand]
    private void OpenProjects() => services.Go.To(Page.Projects);
}

/// <summary>One of the person's own colours in Settings, Colours: its swatch, its name to type over, and Remove.</summary>
public sealed partial class MyColourRow(LibraryColour colour, SettingsColoursViewModel owner) : ObservableObject
{
    public LibraryColour Colour => colour;
    public string Hex => colour.Hex;

    [ObservableProperty] public partial string Name { get; set; } = colour.Name;

    /// <summary>Keeps a new name: on Enter, or on leaving the box.</summary>
    [RelayCommand]
    private void Keep() => owner.Rename(colour, Name);

    [RelayCommand]
    private void Remove() => owner.Remove(colour);
}

/// <summary>
/// One thing that can be colour-coded in Settings, Colours: its name, its colour (as a chip with readable writing and
/// as a colour button), and a way back to its default when it has been changed.
/// </summary>
public sealed partial class ColourCodeRow(string name, string colour, bool changed, string resetLabel, Action<string> pick, Action reset) : ObservableObject
{
    public string Name => name;

    /// <summary>The colour as kept: #RRGGBB, or a category colour's name from before.</summary>
    public string Colour => colour;

    /// <summary>The colour for the colour button: a name is shown as the palette has it.</summary>
    public string? Code => ColourBrushes.HexOf(colour);

    public IBrush? Back => ColourBrushes.Of(colour);
    public IBrush Ink => ColourBrushes.Ink(colour);
    public bool Changed => changed;
    public string ResetLabel => resetLabel;

    [RelayCommand]
    private void Pick(string picked)
    {
        if (ColourLibrary.Hex(picked) is { } hex)
            pick(hex);
    }

    [RelayCommand]
    private void Reset() => reset();
}

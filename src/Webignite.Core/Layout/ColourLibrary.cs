using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Projects;
using Webignite.Core.Tools;

namespace Webignite.Core.Layout;

/// <summary>A colour in the shared list: its code as kept (#RRGGBB, invariant) and what it is called.</summary>
public sealed record LibraryColour(string Hex, string Name);

/// <summary>The colours the person added to the shared list, beside the presets. Shared with the other PC.</summary>
public sealed record ColourLibrarySettings
{
    public IReadOnlyList<LibraryColour> Mine { get; init; } = [];
}

/// <summary>
/// The one list of colours offered wherever a colour is picked: a preset set that sits well with the brand colours,
/// then the person's own. Removing a colour only takes it off the list: things already in it keep their colour.
/// </summary>
public static class ColourLibrary
{
    public const string SettingName = "colours";

    public const int LongestName = 30;

    /// <summary>The presets: the brand's blues, gold, tangerine and coral, with greens, teals, purples, pinks and greys round them.</summary>
    public static IReadOnlyList<LibraryColour> Presets { get; } =
    [
        new("#586BA4", "Smart blue"), new("#324376", "French blue"), new("#7FA7E0", "Sky"), new("#4FB3BF", "Aqua"),
        new("#2A9D8F", "Teal"), new("#5E9E6E", "Fern"), new("#9BC57A", "Leaf"), new("#F5DD90", "Light gold"),
        new("#F2B84B", "Mustard"), new("#F68E5F", "Tangerine"), new("#F76C5E", "Coral"), new("#C8553D", "Brick"),
        new("#E07AA6", "Rose"), new("#B565A7", "Orchid"), new("#8E6CC4", "Lavender"), new("#5B4B8A", "Plum"),
        new("#A8896C", "Sand"), new("#8D99AE", "Slate"), new("#5C6370", "Graphite"),
    ];

    /// <summary>The presets, then the person's own in the order added.</summary>
    public static IReadOnlyList<LibraryColour> All(ColourLibrarySettings settings) =>
        [.. Presets, .. settings.Mine.Where(m => !IsPreset(m.Hex))];

    public static bool IsPreset(string? hex) => Hex(hex) is { } h && Presets.Any(p => p.Hex == h);

    /// <summary>A colour as it is kept: #RRGGBB in capitals, from #abc, abcdef or #ABCDEF; null for anything else.</summary>
    public static string? Hex(string? text)
    {
        var code = (text ?? "").Trim().TrimStart('#');
        return code.Length is 3 or 6 && code.All(Uri.IsHexDigit) && Colours.Parse("#" + code) is { } rgb ? rgb.Hex : null;
    }

    /// <summary>What a colour is called in the list, or its code when it isn't in it.</summary>
    public static string NameOf(ColourLibrarySettings settings, string colour) =>
        Hex(colour) is { } hex ? All(settings).FirstOrDefault(c => c.Hex == hex)?.Name ?? hex : colour;

    /// <summary>Adds a colour of the person's own. One already in the list (a preset or theirs) changes nothing.</summary>
    public static ColourLibrarySettings Add(ColourLibrarySettings settings, string colour, string? name = null)
    {
        if (Hex(colour) is not { } hex || All(settings).Any(c => c.Hex == hex))
            return settings;
        var called = Tidy(name) ?? hex;
        return settings with { Mine = [.. settings.Mine, new LibraryColour(hex, called)] };
    }

    /// <summary>Renames one of the person's colours; presets keep their names. An empty name puts the code back.</summary>
    public static ColourLibrarySettings Rename(ColourLibrarySettings settings, string colour, string name) =>
        Hex(colour) is { } hex
            ? settings with { Mine = [.. settings.Mine.Select(c => c.Hex == hex ? c with { Name = Tidy(name) ?? hex } : c)] }
            : settings;

    /// <summary>Takes one of the person's colours off the list, saying where it was, so Undo can put it back there.</summary>
    public static (ColourLibrarySettings Settings, LibraryColour? Removed, int At) Remove(ColourLibrarySettings settings, string colour)
    {
        var hex = Hex(colour);
        var at = settings.Mine.ToList().FindIndex(c => c.Hex == hex);
        if (at < 0)
            return (settings, null, -1);
        return (settings with { Mine = [.. settings.Mine.Where((_, i) => i != at)] }, settings.Mine[at], at);
    }

    /// <summary>Puts a removed colour back where it was (Undo), unless it is in the list again already.</summary>
    public static ColourLibrarySettings Restore(ColourLibrarySettings settings, LibraryColour colour, int at)
    {
        if (settings.Mine.Any(c => c.Hex == colour.Hex))
            return settings;
        var list = settings.Mine.ToList();
        list.Insert(Math.Clamp(at, 0, list.Count), colour);
        return settings with { Mine = list };
    }

    /// <summary>A preset for a name, always the same for the same name, so a new label starts in a colour of its own.</summary>
    public static string For(string name)
    {
        var sum = 0;
        foreach (var c in name.Trim().ToUpperInvariant())
            sum = (sum * 31 + c) % 9973;
        return Presets[sum % Presets.Count].Hex;
    }

    private static string? Tidy(string? name)
    {
        var t = (name ?? "").Trim();
        return t.Length == 0 ? null : t.Length > LongestName ? t[..LongestName] : t;
    }
}

/// <summary>Black or white writing on a coloured chip, whichever reads better on it.</summary>
public static class ColourInk
{
    /// <summary>The dark ink: a soft black, as the app's text is.</summary>
    public const string Dark = "#1B1D22";

    public const string Light = "#FFFFFF";

    /// <summary>The ink for writing on a colour (#RRGGBB); dark when the colour can't be read.</summary>
    public static string On(string? colour)
    {
        if (Colours.Parse(colour) is not { } back)
            return Dark;
        var dark = Colours.Parse(Dark)!.Value;
        var light = Colours.Parse(Light)!.Value;
        // Ties and near-ties go to dark ink, which reads better on mid colours at small sizes.
        return Colours.Contrast(back, light) > Colours.Contrast(back, dark) * 1.15 ? Light : Dark;
    }

    public static bool IsLight(string? colour) => On(colour) == Light;
}

/// <summary>What kind of diary entry something is, for colouring chips by kind.</summary>
public enum EventKind
{
    Meeting,
    Call,
    Visit,
    Travel,
    School,
    Deadline,
    Family,
    Personal,
}

/// <summary>The small fixed set of entry kinds, their names and colours, and the guess made from an entry.</summary>
public static partial class EventKinds
{
    public static IReadOnlyList<EventKind> All { get; } = Enum.GetValues<EventKind>();

    public static string Label(EventKind kind) => kind switch
    {
        EventKind.Call => "Call",
        EventKind.Visit => "Visit",
        EventKind.Travel => "Travel",
        EventKind.School => "School",
        EventKind.Deadline => "Deadline",
        EventKind.Family => "Family",
        EventKind.Personal => "Personal",
        _ => "Meeting",
    };

    /// <summary>What each kind starts in, from the presets.</summary>
    public static string DefaultColour(EventKind kind) => kind switch
    {
        EventKind.Call => "#2A9D8F",
        EventKind.Visit => "#F68E5F",
        EventKind.Travel => "#8E6CC4",
        EventKind.School => "#F2B84B",
        EventKind.Deadline => "#F76C5E",
        EventKind.Family => "#E07AA6",
        EventKind.Personal => "#5E9E6E",
        _ => "#586BA4",
    };

    // Whole words, so "training", "butterfly" and "constraints" aren't trips, and "long term plan" isn't school.
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(flights?|fly|flying|trains?|airport|travel|travelling|traveling|ferry|eurostar|taxi|drive to|check[- ]in)\b")]
    private static partial System.Text.RegularExpressions.Regex TravelWords { get; }

    [System.Text.RegularExpressions.GeneratedRegex(@"school|\b(nursery|(first|second|third|fourth|half|school|end of|start of) term|term ([1-4]|starts|begins|ends|dates)|inset|parents'? evening|pick-?up|drop-?off)\b")]
    private static partial System.Text.RegularExpressions.Regex SchoolWords { get; }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b(calls?|calling|zoom|teams|phone|telephone|video)\b")]
    private static partial System.Text.RegularExpressions.Regex CallWords { get; }

    /// <summary>
    /// A guess at an entry's kind: travel or school by its words, a call when it has a link to join, family when it is
    /// in a family diary, personal when private, a visit when it has a place to go, otherwise a meeting.
    /// </summary>
    public static EventKind Guess(CalendarEvent entry, bool familyDiary = false)
    {
        var title = entry.Title.ToLowerInvariant().Replace('’', '\'');
        if (TravelWords.IsMatch(title))
            return EventKind.Travel;
        if (SchoolWords.IsMatch(title))
            return EventKind.School;
        if (!string.IsNullOrWhiteSpace(entry.JoinLink) || CallWords.IsMatch(title))
            return EventKind.Call;
        return Settle(entry.Private ? EventKind.Personal
            : !string.IsNullOrWhiteSpace(entry.Location) && !entry.Location.Contains("://", StringComparison.Ordinal) ? EventKind.Visit
            : EventKind.Meeting, familyDiary);
    }

    /// <summary>A guess made without knowing the diary, settled once it is known: a plain meeting, visit or private entry in a family diary is family.</summary>
    public static EventKind Settle(EventKind guessed, bool familyDiary) =>
        familyDiary && guessed is EventKind.Meeting or EventKind.Visit or EventKind.Personal ? EventKind.Family : guessed;

    /// <summary>The kind of anything on the calendar: a task due is a deadline; an entry has its guess, settled for its diary.</summary>
    public static EventKind Of(AgendaItem item, bool familyDiary) =>
        item.Kind is AgendaKind.Task or AgendaKind.ProjectTask or AgendaKind.QuoteExpires or AgendaKind.InvoiceDue
            ? EventKind.Deadline
            : Settle(item.EventKind, familyDiary);
}

/// <summary>What calendar chips are coloured by: the diary they are in, the person it is for, or the kind of entry.</summary>
public enum ChipColouring
{
    Diary,
    Person,
    Kind,
}

/// <summary>
/// The colours of things that have no record of their own to keep one on: the top bar's areas, entry kinds, the
/// labels on tasks, and what calendar chips are coloured by. Only what was changed is kept; the rest is its default.
/// Shared with the other PC.
/// </summary>
public sealed record ColourCodingSettings
{
    public ChipColouring ChipsBy { get; init; } = ChipColouring.Diary;

    /// <summary>An area's colour by its name ("Mail", "Planner", "Accounts", "Computer", "Tools"); missing is the look's own.</summary>
    public IReadOnlyDictionary<string, string> Areas { get; init; } = new Dictionary<string, string>();

    /// <summary>An entry kind's colour by its name; missing is <see cref="EventKinds.DefaultColour"/>.</summary>
    public IReadOnlyDictionary<string, string> Kinds { get; init; } = new Dictionary<string, string>();

    /// <summary>A label's colour by the label in lower case; missing is a preset picked from its name.</summary>
    public IReadOnlyDictionary<string, string> Tags { get; init; } = new Dictionary<string, string>();
}

/// <summary>The rules for <see cref="ColourCodingSettings"/>: each thing's colour, changing it, and putting it back.</summary>
public static class ColourCoding
{
    public const string SettingName = "colour-coding";

    /// <summary>The areas across the top of the window, by the name their colours are kept under.</summary>
    public static IReadOnlyList<string> Areas { get; } = ["Mail", "Planner", "Accounts", "Computer", "Tools"];

    /// <summary>An area's own colour, or null for the look's (the palette's Area colours).</summary>
    public static string? AreaColour(ColourCodingSettings settings, string area) =>
        settings.Areas.TryGetValue(area, out var colour) ? ColourLibrary.Hex(colour) : null;

    public static ColourCodingSettings WithArea(ColourCodingSettings settings, string area, string? colour) =>
        settings with { Areas = With(settings.Areas, area, colour) };

    public static string KindColour(ColourCodingSettings settings, EventKind kind) =>
        settings.Kinds.TryGetValue(kind.ToString(), out var colour) && ColourLibrary.Hex(colour) is { } hex ? hex : EventKinds.DefaultColour(kind);

    public static bool KindChanged(ColourCodingSettings settings, EventKind kind) => settings.Kinds.ContainsKey(kind.ToString());

    public static ColourCodingSettings WithKind(ColourCodingSettings settings, EventKind kind, string? colour) =>
        settings with { Kinds = With(settings.Kinds, kind.ToString(), colour == EventKinds.DefaultColour(kind) ? null : colour) };

    public static string TagKey(string tag) => tag.Trim().ToLowerInvariant();

    /// <summary>A label's colour: the one picked, or a preset from its name so labels differ from the start.</summary>
    public static string TagColour(ColourCodingSettings settings, string tag) =>
        settings.Tags.TryGetValue(TagKey(tag), out var colour) && ColourLibrary.Hex(colour) is { } hex ? hex : ColourLibrary.For(TagKey(tag));

    public static ColourCodingSettings WithTag(ColourCodingSettings settings, string tag, string? colour) =>
        settings with { Tags = With(settings.Tags, TagKey(tag), colour == ColourLibrary.For(TagKey(tag)) ? null : colour) };

    /// <summary>
    /// Whose diary this is: the person kept under the diary's key, or by its name, or the family person for a family
    /// diary. Null when it is nobody's in particular.
    /// </summary>
    public static Principal? PersonOf(IReadOnlyList<Principal> people, DiaryCalendar? diary) =>
        diary is null ? null
        : people.FirstOrDefault(p => p.Id.Equals(diary.Key, StringComparison.OrdinalIgnoreCase))
          ?? people.FirstOrDefault(p => p.Name.Equals(diary.Name, StringComparison.OrdinalIgnoreCase))
          ?? (diary.Family ? people.FirstOrDefault(p => p.Family) : null);

    /// <summary>
    /// The colour a calendar chip takes, as kept (#RRGGBB or a category colour's name), or null for the usual look.
    /// Only entries and tasks are coloured; quote and invoice dates keep their own look unless coloured by kind.
    /// </summary>
    public static string? ChipColour(ColourCodingSettings settings, AgendaItem item, DiaryCalendar? diary, Principal? person)
    {
        var entry = item.Kind == AgendaKind.Event;
        return settings.ChipsBy switch
        {
            ChipColouring.Kind when entry || item.Kind is AgendaKind.Task or AgendaKind.ProjectTask => KindColour(settings, EventKinds.Of(item, diary?.Family == true)),
            ChipColouring.Person when entry => person?.Colour ?? diary?.Colour,
            ChipColouring.Diary when entry => diary?.Colour,
            _ => null,
        };
    }

    /// <summary>The stripe down a chip's edge: the person's colour when the diary is someone's, else the chip's own.</summary>
    public static string? StripeColour(AgendaItem item, Principal? person, string? chip) =>
        item.Kind == AgendaKind.Event && person is not null ? person.Colour : chip;

    private static Dictionary<string, string> With(IReadOnlyDictionary<string, string> all, string key, string? colour)
    {
        var next = new Dictionary<string, string>(all, StringComparer.Ordinal);
        if (ColourLibrary.Hex(colour) is { } hex)
            next[key] = hex;
        else
            next.Remove(key);
        return next;
    }

    // The order people, companies and diaries start in: calm, well apart, the brand blue first.
    private static readonly string[] PersonOrder = ["#586BA4", "#2A9D8F", "#F68E5F", "#8E6CC4", "#F2B84B", "#4FB3BF", "#5E9E6E", "#B565A7"];
    private static readonly string[] CompanyOrder = ["#324376", "#C8553D", "#5B4B8A", "#A8896C", "#9BC57A", "#7FA7E0", "#F76C5E", "#8D99AE"];
    private const string FamilyColour = "#E07AA6";

    /// <summary>A person's colour to start with, or to go back to: by where they are in the list; the family is rose.</summary>
    public static string PersonDefault(int index, bool family) => family ? FamilyColour : PersonOrder[Math.Max(0, index) % PersonOrder.Length];

    /// <summary>A company's colour to start with, or to go back to, by where it is in the list.</summary>
    public static string CompanyDefault(int index) => CompanyOrder[Math.Max(0, index) % CompanyOrder.Length];

    /// <summary>A diary's colour to start with, or to go back to: its person's when it is someone's, else by where it is in the list.</summary>
    public static string DiaryDefault(int index, DiaryCalendar diary, Principal? person) =>
        person?.Colour is { } colour && colour.Length > 0 ? colour : PersonDefault(index, diary.Family);

    /// <summary>A kept colour written for a tip: the name it has in the list, or its code.</summary>
    public static string Describe(ColourLibrarySettings library, string? colour) =>
        string.IsNullOrEmpty(colour) ? "No colour" : ColourLibrary.Hex(colour) is not null ? ColourLibrary.NameOf(library, colour)
        : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(colour);
}

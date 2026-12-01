using Avalonia.Media;
using Webignite.Core.Calendar;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Desktop.Controls;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// What a calendar chip is painted with: a soft tint of its colour (none keeps the chip's usual background) and a
/// stripe down its edge. Shared per pair of colours.
/// </summary>
public sealed record ChipLook(IBrush? Back, IBrush Stripe);

/// <summary>
/// Works out each calendar chip's colours from the settings as they are now (<see cref="ColourCoding.ChipColour"/>):
/// by diary, by person or by kind. Made once per refresh of a calendar, so the settings are read once, not per chip;
/// the brushes are shared, so a busy week holds a handful.
/// </summary>
public sealed class ChipPainter
{
    private readonly ColourCodingSettings coding;
    private readonly Dictionary<string, DiaryCalendar> diaries;
    private readonly IReadOnlyList<Principal> people;
    private readonly Dictionary<(string?, string?), ChipLook?> made = [];

    public ChipPainter(AppServices services)
        : this(services.Settings.ColourCoding, services.Settings.Diaries, services.Team().People)
    {
    }

    public ChipPainter(ColourCodingSettings coding, DiarySettings diaries, IReadOnlyList<Principal> people)
    {
        this.coding = coding;
        this.diaries = diaries.Calendars.GroupBy(c => c.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        this.people = people;
    }

    /// <summary>The chip's look, or null for the usual one.</summary>
    public ChipLook? Look(AgendaItem item)
    {
        var diary = item.Calendar is { } key ? diaries.GetValueOrDefault(key) : null;
        var person = ColourCoding.PersonOf(people, diary);
        var chip = ColourCoding.ChipColour(coding, item, diary, person);
        if (chip is null)
            return null;
        var stripe = ColourCoding.StripeColour(item, person, chip);
        // A task due takes the deadline colour down its edge only: a week of tasks filled in one colour drowns the entries.
        var tinted = item.Kind == AgendaKind.Event;
        if (made.TryGetValue((chip, tinted ? stripe : "edge:" + stripe), out var look))
            return look;
        var edge = ColourBrushes.Of(stripe) ?? ColourBrushes.Of(chip);
        look = edge is null ? null : new ChipLook(tinted ? ColourBrushes.Soft(chip) : null, edge);
        made[(chip, tinted ? stripe : "edge:" + stripe)] = look;
        return look;
    }

    /// <summary>The colour an entry shows in on its own (My day's meetings): its chip colour, else its diary's.</summary>
    public IBrush? Colour(CalendarEvent entry)
    {
        var item = new AgendaItem(entry.Date, AgendaKind.Event, entry.Title, entry.Start, entry.Id) { Calendar = entry.Calendar, EventKind = EventKinds.Guess(entry) };
        return Look(item)?.Stripe;
    }
}

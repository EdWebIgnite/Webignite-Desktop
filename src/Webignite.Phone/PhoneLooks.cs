using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Webignite.Phone;

/// <summary>Light or dark: as the phone is set, or always one of them (Settings, on the phone).</summary>
public enum PhoneLook
{
    AsThePhone,
    Light,
    Dark,
}

/// <summary>Which colours the phone wears, each with a light and a dark side (Styles/Palette.Colours.axaml).</summary>
public enum PhoneColours
{
    Blue,
    Webignite,
    Ocean,
    Midnight,
    Dusk,
    Warm,

    /// <summary>Styles/Palette.axaml on its own, as the phone has always been.</summary>
    BlackAndWhite,
}

/// <summary>The shape of the phone app: room, corners, and which of the colours goes where. The colours are <see cref="PhoneColours"/>'s.</summary>
public enum PhoneStyle
{
    /// <summary>A coloured header, a colour for each tab, and cards that lift off the page.</summary>
    Bright,

    /// <summary>As the phone has always been. Nothing is laid over it.</summary>
    Classic,

    /// <summary>More room and larger text, as on the PC.</summary>
    Airy,
}

/// <summary>
/// Keeps the phone's looks and puts them on the screen: light or dark, the colours, and the style. The colours are a
/// set laid over the palette, so what is on screen follows at once. A style is the rules in Styles/Looks, which only
/// count under a frame with that style's class (look-bright, look-airy).
/// </summary>
public static class PhoneLooks
{
    private const string Name = "phone-look";
    private const string ColoursName = "phone-colours";
    private const string StyleName = "phone-style";

    private static readonly (string Key, double Airy)[] Sizes = [("Text12", 14), ("Text14", 16), ("Text16", 18), ("Text20", 24)];

    // The app's frame, held weakly: Android makes a new one when it opens Ignis again.
    private static readonly List<WeakReference<StyledElement>> frames = [];
    private static IResourceProvider? laid;
    private static PhoneStyle style = PhoneStyle.Classic;

    public static PhoneLook Get(PhoneServices services) => Read(services, Name, PhoneLook.AsThePhone);

    public static PhoneColours Colours(PhoneServices services) => Read(services, ColoursName, PhoneColours.Blue);

    public static PhoneStyle Style(PhoneServices services) => Read(services, StyleName, PhoneStyle.Bright);

    private static T Read<T>(PhoneServices services, string name, T first) where T : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(services);
        return Enum.TryParse<T>(services.Store.GetSetting<string>(name), out var kept) && Enum.IsDefined(kept) ? kept : first;
    }

    public static void Set(PhoneServices services, PhoneLook look)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Store.SetSetting(Name, look.ToString());
        Apply(look);
    }

    public static void Set(PhoneServices services, PhoneColours colours)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Store.SetSetting(ColoursName, colours.ToString());
        Apply(colours);
    }

    public static void Set(PhoneServices services, PhoneStyle picked)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Store.SetSetting(StyleName, picked.ToString());
        Apply(picked);
    }

    /// <summary>All three as they were kept, before the first screen is made.</summary>
    public static void Apply(PhoneServices services)
    {
        Apply(Get(services));
        Apply(Colours(services));
        Apply(Style(services));
    }

    /// <summary>What Avalonia is asked for: the phone's own setting is <see cref="ThemeVariant.Default"/>.</summary>
    public static ThemeVariant Variant(PhoneLook look) => look switch
    {
        PhoneLook.Light => ThemeVariant.Light,
        PhoneLook.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    public static void Apply(PhoneLook look)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = Variant(look);
    }

    public static void Apply(PhoneColours colours)
    {
        if (Application.Current is not { } app)
            return;
        var next = Set(app, colours);
        var merged = app.Resources.MergedDictionaries;
        var at = laid is null ? -1 : merged.IndexOf(laid);
        if (next is not null && at >= 0)
            merged[at] = next;
        else if (next is not null)
            merged.Add(next);
        else if (at >= 0)
            merged.RemoveAt(at);
        laid = next;
        // Fluent works its switches, ticks and focus out from an accent it is handed, one for each side.
        if (app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent)
            foreach (var (variant, fluents) in fluent.Palettes)
                if (app.TryGetResource("SystemAccentColor", variant, out var accent) && accent is Color colour)
                    fluents.Accent = colour;
    }

    public static void Apply(PhoneStyle picked)
    {
        style = picked;
        if (Application.Current is { } app)
        {
            foreach (var (key, airy) in Sizes)
            {
                if (picked == PhoneStyle.Airy)
                    app.Resources[key] = airy;
                else
                    app.Resources.Remove(key);
            }
        }
        frames.RemoveAll(f => !f.TryGetTarget(out _));
        foreach (var frame in frames)
            if (frame.TryGetTarget(out var target))
                Mark(target);
    }

    /// <summary>The app's frame takes the style in use, and any picked while it is open.</summary>
    public static void Follow(StyledElement frame)
    {
        frames.RemoveAll(f => !f.TryGetTarget(out _));
        frames.Add(new WeakReference<StyledElement>(frame));
        Mark(frame);
    }

    /// <summary>The colour a set is known by, for its circle in Settings, on the side (light or dark) showing now.</summary>
    public static IBrush? Sample(PhoneColours colours) =>
        Application.Current is { } app && (Set(app, colours) ?? Plain(app)) is { } set
            && set.TryGetResource("BarFill", app.ActualThemeVariant, out var fill) ? fill as IBrush : null;

    private static IResourceProvider? Set(Application app, PhoneColours colours) =>
        colours != PhoneColours.BlackAndWhite && app.TryGetResource("Colours" + colours, null, out var set) ? set as IResourceProvider : null;

    private static IResourceProvider? Plain(Application app) =>
        app.Resources.MergedDictionaries.FirstOrDefault(d => d != laid && d.TryGetResource("BarFill", app.ActualThemeVariant, out _));

    private static void Mark(StyledElement frame)
    {
        frame.Classes.Set("look-bright", style == PhoneStyle.Bright);
        frame.Classes.Set("look-airy", style == PhoneStyle.Airy);
    }
}

/// <summary>The clock a time picker shows: 24 hours or am and pm, as the phone's region tells the time everywhere else.</summary>
public static class PhoneClock
{
    public static string Identifier => Core.Phone.PhoneDates.Is24Hour(System.Globalization.CultureInfo.CurrentCulture) ? "24HourClock" : "12HourClock";
}

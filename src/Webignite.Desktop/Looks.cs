using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;

namespace Webignite.Desktop;

/// <summary>The shape of the app: spacing, corners, edges and text sizes. Colours are the palette's, whichever style.</summary>
public enum LookStyle
{
    /// <summary>The look the app has always had. Nothing is laid over it.</summary>
    Classic,

    /// <summary>More room, flat cards and soft filled boxes, on the same soft page as Classic.</summary>
    Airy,
}

/// <summary>
/// The side tray's tone, from when there was one. Nothing uses it now; it stays so a saved look still reads.
/// </summary>
public enum SidebarTone
{
    Dark,
    Light,
}

/// <summary>
/// Lays a style over the app's own. Classic is the styles in Styles/Controls.axaml and each view, untouched; any
/// other style is a set of files under Styles/Looks/{style}/ that are only read the first time it is picked:
/// Controls.axaml over the whole app, and one per page (Mail.axaml) over that page's own styles, as a page's styles
/// have the say over the app's. Every rule in those files starts with Window.look-{style}, and each window carries
/// that class only while the style is picked, so going back to Classic switches the rules off by themselves, on
/// parts already on screen too (taking a style's file away again doesn't reach the insides of controls that are
/// already drawn). Which palette colour goes where can change too (a light sidebar takes the
/// cards' colours), but every colour still comes from the palette in use.
/// </summary>
public static class Looks
{
    private const string Folder = "/Styles/Looks/";

    private static readonly string[] SwappedKeys = ["Nav", "NavHover", "NavSelected", "NavText", "NavMuted"];

    // The text sizes of Styles/Sizes.axaml, by name, and what Airy makes them: a size up, as small grey text is what
    // tires the eyes, and the larger ones a size up with them so headings and figures keep their place above it.
    private static readonly (string Key, double Airy)[] Sizes =
    [
        ("Text10", 11), ("Text10x5", 11.5), ("Text11", 12), ("Text11x5", 12.5), ("Text12", 13), ("Text12x5", 13.5), ("Text13", 14),
        ("Text14", 15), ("Text15", 16), ("Text16", 17), ("Text17", 18), ("Text18", 19), ("Text20", 21), ("Text22", 23), ("Text24", 25), ("Text30", 31), ("Text44", 45), ("Text48", 49),
    ];

    // Pages that asked for their part of the style, and the windows that are open, held weakly so each is still
    // let go when closed.
    private static readonly List<(WeakReference<StyledElement> View, string Page)> pages = [];
    private static readonly List<WeakReference<Window>> windows = [];

    static Looks() => Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => Follow(window));

    public static LookStyle Style { get; private set; }

    // Goes on every window with the style, so the eased styles in Styles/Motion.axaml reach the chat, a mail being
    // written, a tool's window and a popped-out page as well, and follow the setting while they are open.
    private static Motion motion = Motion.Full;

    /// <summary>Call after <see cref="Palettes.Apply"/>: the dock's colours are worked out from the palette in use.</summary>
    public static void Apply(AppearanceSettings settings)
    {
        if (Application.Current is not { } app)
            return;
        Style = settings.Style;
        motion = WindowsMotion.Effective(settings.Motion);
        if (Style != LookStyle.Classic && !Has(app.Styles, "Controls"))
            app.Styles.Add(Include("Controls"));
        pages.RemoveAll(p => !p.View.TryGetTarget(out _));
        foreach (var (view, page) in pages)
            if (view.TryGetTarget(out var target))
                Lay(target, page);
        windows.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var window in windows)
            if (window.TryGetTarget(out var target))
                Mark(target);
        ApplyColours(app, settings);
    }

    /// <summary>
    /// Gives something that is about to be shown in a pop-up the look pop-ups have (Styles/DockPop.axaml). The file
    /// is read the first time a pop-up opens, as none is on screen when the app starts.
    /// </summary>
    public static void PopUps(StyledElement content)
    {
        const string file = "/Styles/DockPop.axaml";
        if (!content.Styles.OfType<StyleInclude>().Any(s => s.Source?.OriginalString.EndsWith(file, StringComparison.Ordinal) == true))
            content.Styles.Add(new StyleInclude((Uri?)null) { Source = new Uri("avares://Webignite" + file) });
    }

    /// <summary>
    /// Gives a table (Controls/Table.cs) the table look (Styles/Tables.axaml), and the style in use's part of it.
    /// Kept on the table rather than the app: there, every row and heading class was tried on each Button and Border
    /// in the app, tables or not, and each carried a record of every one of them.
    /// </summary>
    public static void Table(StyledElement table)
    {
        const string file = "/Styles/Tables.axaml";
        if (!table.Styles.OfType<StyleInclude>().Any(s => s.Source?.OriginalString.EndsWith(file, StringComparison.Ordinal) == true))
            table.Styles.Insert(0, new StyleInclude((Uri?)null) { Source = new Uri("avares://Webignite" + file) });
        Attach(table, "Tables");
    }

    /// <summary>A page asks for its part of the style in use, and of any picked while it is open.</summary>
    public static void Attach(StyledElement view, string page)
    {
        pages.RemoveAll(p => !p.View.TryGetTarget(out _));
        pages.Add((new WeakReference<StyledElement>(view), page));
        Lay(view, page);
    }

    /// <summary>A window takes the style in use, and any picked while it is open. Windows do this as they open; one
    /// that is drawn without being shown calls it itself.</summary>
    public static void Follow(Window window)
    {
        windows.RemoveAll(w => !w.TryGetTarget(out var known) || ReferenceEquals(known, window));
        windows.Add(new WeakReference<Window>(window));
        Mark(window);
    }

    private static void Mark(Window window)
    {
        foreach (var style in Enum.GetValues<LookStyle>())
            if (style != LookStyle.Classic)
                window.Classes.Set("look-" + style.ToString().ToLowerInvariant(), style == Style);
        window.Classes.Set("motion-full", motion == Motion.Full);
        window.Classes.Set("motion-reduced", motion == Motion.Reduced);
    }

    private static void Lay(StyledElement view, string page)
    {
        if (Style != LookStyle.Classic && !Has(view.Styles, page))
            view.Styles.Add(Include(page));
    }

    private static bool Has(Styles styles, string file) =>
        styles.OfType<StyleInclude>().Any(s => s.Source?.OriginalString.EndsWith($"{Folder}{Style}/{file}.axaml", StringComparison.Ordinal) == true);

    private static StyleInclude Include(string file) =>
        new((Uri?)null) { Source = new Uri($"avares://Webignite{Folder}{Style}/{file}.axaml") };

    // Which palette colour goes where, and the small text sizes: both by name, so what is on screen follows at once.
    /// <summary>How solid the dock's glass is: 1 would be its colour itself, with nothing of the page showing through.</summary>
    public const double GlassStrength = 0.8;

    private static void ApplyColours(Application app, AppearanceSettings settings)
    {
        // Colours a light side tray once laid over the palette's own, cleared in case a look from then is still set.
        foreach (var key in SwappedKeys)
            app.Resources.Remove(key);
        // The dock's own colours: a dark dock is the palette's dark "Nav" colour; a light dock is paper, which is
        // white in every look, so it stands out on a dark page. Its body is glass: let through a little, so the page under a
        // floating dock shows faintly.
        var light = settings.DockTone == DockTone.Light;
        var body = Find(light ? "Paper" : "Nav");
        Set("DockSolid", body);
        if (body is ISolidColorBrush solid)
            app.Resources["DockGlass"] = new SolidColorBrush(solid.Color, GlassStrength);
        Set("DockText", Find(light ? "PaperText" : "NavText"));
        Set("DockHover", Find(light ? "PaperShade" : "NavHover"));
        Set("DockLine", Find(light ? "PaperLine" : "NavSelected"));
        foreach (var (key, airy) in Sizes)
        {
            if (settings.Style == LookStyle.Airy)
                app.Resources[key] = airy;
            else
                app.Resources.Remove(key);
        }

        IBrush? Find(string key) => app.TryGetResource(key, app.ActualThemeVariant, out var found) ? found as IBrush : null;

        void Set(string key, IBrush? brush)
        {
            if (brush is not null)
                app.Resources[key] = brush;
        }
    }
}

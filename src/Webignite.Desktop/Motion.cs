using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Styling;

namespace Webignite.Desktop;

/// <summary>How much the app moves: fades and small slides, only colour fades, or nothing at all.</summary>
public enum Motion
{
    Full,
    Reduced,
    Off,
}

/// <summary>The computer's own choice about movement (Windows or a Mac), which full motion gives way to.</summary>
public static class WindowsMotion
{
    private const uint GetClientAreaAnimation = 0x1042;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);

    /// <summary>
    /// The motion to use: Full gives way to Reduced when "Animation effects" is off in Windows (Accessibility,
    /// Visual effects), so someone who asked Windows for less movement gets it here too. The other choices stand.
    /// </summary>
    public static Motion Effective(Motion chosen)
    {
        if (chosen == Motion.Full && OperatingSystem.IsMacOS())
            return Webignite.Core.Mac.ObjC.Ask(Webignite.Core.Mac.ObjC.Send(Webignite.Core.Mac.ObjC.Class("NSWorkspace"), "sharedWorkspace"), "accessibilityDisplayShouldReduceMotion")
                ? Motion.Reduced : chosen;
        if (chosen != Motion.Full || !OperatingSystem.IsWindows())
            return chosen;
        var on = 1;
        return SystemParametersInfo(GetClientAreaAnimation, 0, ref on, 0) && on == 0 ? Motion.Reduced : chosen;
    }
}

/// <summary>Look settings kept on this PC.</summary>
public sealed record AppearanceSettings
{
    public Motion Motion { get; init; } = Motion.Full;
    public Theme Theme { get; init; } = Theme.Light;
    public DarkPalette DarkPalette { get; init; } = DarkPalette.Webignite;
    public LightPalette LightPalette { get; init; } = LightPalette.Webignite;

    /// <summary>Spacing, corners and text sizes; see <see cref="Looks"/>.</summary>
    public LookStyle Style { get; init; } = LookStyle.Classic;

    /// <summary>The side tray's tone, no longer offered or used: kept so saved settings read as before.</summary>
    public SidebarTone Sidebar { get; init; } = SidebarTone.Dark;

    /// <summary>How pages are reached: the sidebar, or a dock along the bottom.</summary>
    public Webignite.Core.Layout.MenuKind Menu { get; init; } = Webignite.Core.Layout.MenuKind.Dock;

    /// <summary>Where the way round sits: the tabs across the top (the start), the dock, or both.</summary>
    public Webignite.Core.Layout.MenuPlaces Places { get; init; } = Webignite.Core.Layout.MenuPlaces.Top;

    /// <summary>The ribbon under the tabs is folded away (Ctrl+F1).</summary>
    public bool RibbonFolded { get; init; }

    /// <summary>The order of what is in each tab's ribbon, by the tab's name, for the tabs the person changed (<see cref="Webignite.Core.Layout.RibbonOrder"/>).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? RibbonOrder { get; init; }

    /// <summary>The pages on the dock, by name, in order; null until the person changes them (<see cref="Webignite.Core.Layout.DockPages"/>).</summary>
    public IReadOnlyList<string>? Dock { get; init; }

    /// <summary>
    /// The dock floats over the bottom of the page, which then uses the window's full height. Off, the dock has a
    /// strip of its own under the page.
    /// </summary>
    public bool DockFloats { get; init; }

    /// <summary>The dock and the panels beside it as dark glass or light, whatever the look: a dark dock disappears on a dark page.</summary>
    public DockTone DockTone { get; init; } = DockTone.Dark;

    /// <summary>What sits left and right of the dock, by name, in order; both null until the person changes them (<see cref="Webignite.Core.Layout.DockBar"/>).</summary>
    public IReadOnlyList<string>? BarLeft { get; init; }
    public IReadOnlyList<string>? BarRight { get; init; }

    /// <summary>The groups folded shut in the open menu, by name; null until the person folds one.</summary>
    public IReadOnlyList<string>? MenuFolded { get; init; }
}

/// <summary>The colour of the dock's glass.</summary>
public enum DockTone
{
    Dark,
    Light,
}

/// <summary>Light, dark, or whatever Windows is set to.</summary>
public enum Theme
{
    Light,
    Dark,
    FollowWindows,
}

/// <summary>
/// The dark looks, in Styles/Palette.Dark.*.axaml: Webignite's own (the one a new install starts with, the brand
/// colours on graphite, the pair of the Webignite light look) and the others. Asana's is read from Asana's own colours.
/// </summary>
public enum DarkPalette
{
    Graphite,
    Midnight,
    Warm,
    Asana,

    /// <summary>A dusky slate with muted pastels on it (Styles/Palette.Dark.Dusk.axaml).</summary>
    Dusk,

    /// <summary>Webignite's brand colours on graphite (Styles/Palette.Dark.Webignite.axaml), the default.</summary>
    Webignite,

    /// <summary>Webignite's dark look with its greys a step lighter, in between (Styles/Palette.Dark.WebigniteSoft.axaml).</summary>
    WebigniteSoft,
}

/// <summary>
/// The light looks: Webignite's brand colours on a light grey (Styles/Palette.Light.Webignite.axaml, the one a new
/// install starts with), the plain one the app came with (Styles/Palette.axaml), or Asana's (Styles/Palette.Light.Asana.axaml).
/// </summary>
public enum LightPalette
{
    Standard,
    Asana,
    Webignite,
}

/// <summary>
/// A new page fades in and rises a few pixels while the old one fades out. With reduced motion it only fades,
/// quicker. The window's Motion setting picks which, or none.
/// </summary>
public sealed class FadeRise(TimeSpan duration, double rise) : IPageTransition
{
    public async Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken)
    {
        var easing = new CubicEaseOut();
        var tasks = new List<Task>();
        if (from is not null)
        {
            tasks.Add(new Animation
            {
                Duration = duration / 2,
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 0d) } },
                },
            }.RunAsync(from, cancellationToken));
        }
        if (to is not null)
        {
            to.IsVisible = true;
            var fadeIn = new Animation
            {
                Duration = duration,
                Easing = easing,
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                },
            };
            if (rise > 0)
            {
                to.RenderTransform = new TranslateTransform();
                fadeIn.Children[0].Setters.Add(new Setter(TranslateTransform.YProperty, rise));
                fadeIn.Children[1].Setters.Add(new Setter(TranslateTransform.YProperty, 0d));
            }
            tasks.Add(fadeIn.RunAsync(to, cancellationToken));
        }
        await Task.WhenAll(tasks);
        if (from is not null && !cancellationToken.IsCancellationRequested)
            from.IsVisible = false;
    }

    /// <summary>The page change for a Motion setting, or null for none.</summary>
    public static IPageTransition? For(Motion motion) => motion switch
    {
        Motion.Full => new FadeRise(TimeSpan.FromMilliseconds(240), 10),
        Motion.Reduced => new FadeRise(TimeSpan.FromMilliseconds(120), 0),
        _ => null,
    };
}

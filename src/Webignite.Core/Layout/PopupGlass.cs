namespace Webignite.Core.Layout;

/// <summary>What the PC says about frosted glass behind pop-ups, read when a pop-up opens.</summary>
/// <param name="IsWindows">Running on Windows: glass is a Windows thing, so elsewhere (and in Snapshot) it is never tried.</param>
/// <param name="WindowsBuild">Windows' build number; 22000 and up is Windows 11.</param>
/// <param name="TransparencyEffects">Windows' "Transparency effects" switch (Personalisation, Colours).</param>
/// <param name="EnergySaver">Battery or energy saver is on, which turns Windows' own glass off too.</param>
/// <param name="HighContrast">A high-contrast theme is on, which wants plain solid colours.</param>
public sealed record GlassConditions(bool IsWindows, int WindowsBuild, bool TransparencyEffects, bool EnergySaver, bool HighContrast);

/// <summary>
/// Whether menus and flyouts get a frosted (acrylic) surface or the plain solid one. Glass is only asked for on
/// Windows 11, where Windows rounds the pop-up's corners and gives it its own shadow; on Windows 10 the blur lags
/// and keeps square corners, so the solid surface reads better there. Even when asked for, the pop-up keeps the solid
/// surface unless Windows actually grants the blur.
/// </summary>
public static class PopupGlass
{
    /// <summary>The first build of Windows 11.</summary>
    public const int Windows11 = 22000;

    public static bool Ask(GlassConditions pc) =>
        pc.IsWindows && pc.WindowsBuild >= Windows11 && pc.TransparencyEffects && !pc.EnergySaver && !pc.HighContrast;
}

using Avalonia;
using Webignite.Core.Layout;
using Webignite.Desktop.Controls;

namespace Webignite.Desktop;

/// <summary>
/// The top bar's areas in the person's own colours (Settings, Colours): an area given a colour has its palette brush
/// (AreaMail, AreaPlanner, ...) laid over the look's in the app's own resources, which win over the palette's;
/// "Back to the look's colours" takes it away again, so the palette's shows through. Dark mode keeps the colour picked.
/// </summary>
public static class AreaColours
{
    /// <summary>The palette brush an area's colour is kept under, by the name it has in <see cref="ColourCoding.Areas"/>.</summary>
    public static string Key(string area) => "Area" + area;

    public static void Apply(ColourCodingSettings coding)
    {
        if (Application.Current is not { } app)
            return;
        foreach (var area in ColourCoding.Areas)
        {
            var key = Key(area);
            if (ColourCoding.AreaColour(coding, area) is { } colour && ColourBrushes.Of(colour) is { } brush)
            {
                if (!app.Resources.TryGetValue(key, out var was) || !Equals(was, brush))
                    app.Resources[key] = brush;
            }
            else if (app.Resources.ContainsKey(key))
                app.Resources.Remove(key);
        }
    }
}

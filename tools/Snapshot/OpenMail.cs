using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using TheArtOfDev.HtmlRenderer.Avalonia;

/// <summary>
/// The body of the open mail. Kept out of Program, as only naming the part that draws mails there loads it at the
/// start, and the check that opening the app loads nothing heavy would see it.
/// </summary>
internal static class OpenMail
{
    private static HtmlPanel Of(Window window) => window.GetVisualDescendants().OfType<HtmlPanel>().First(p => p.IsEffectivelyVisible);

    /// <summary>Clicks down the mail until some words are picked, and gives them.</summary>
    public static string Click(Window window, Action<Point> click)
    {
        var body = Of(window);
        for (var y = 6; y < 120; y += 8)
        {
            click(body.TranslatePoint(new Point(20, y), window)!.Value);
            if (body.SelectedText?.Trim() is { Length: > 0 } words)
                return words;
        }
        return "";
    }

    public static void Clear(Window window) => Of(window).ClearSelection();
}

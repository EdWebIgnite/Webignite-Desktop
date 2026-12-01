using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Webignite.Desktop.Showcase;

/// <summary>
/// Finds what a tour step talks about, on screen: a control by its Name, "type:SomeView" (the first control of that
/// kind), "card:Heading" (the card a heading with those words sits in) or "text:Words" (the button or line with
/// exactly those words). Only what can be seen counts.
/// </summary>
public static class TourTargets
{
    public static readonly string[] Kinds = ["type:", "card:", "text:"];

    public static Control? Find(Visual root, string target)
    {
        var shown = root.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Bounds.Height > 0);
        if (target.StartsWith("type:", StringComparison.Ordinal))
        {
            var type = target[5..];
            return shown.FirstOrDefault(c => c.GetType().Name == type);
        }
        if (target.StartsWith("card:", StringComparison.Ordinal))
            return Words(shown, target[5..]) is { } heading ? CardAround(heading) : null;
        if (target.StartsWith("text:", StringComparison.Ordinal))
        {
            var words = target[5..];
            var button = shown.OfType<Button>().FirstOrDefault(b => b.Content as string == words);
            if (button is not null)
                return button;
            return Words(shown, words) is { } line ? line.FindAncestorOfType<Button>() is { } around && Near(line, around) ? around : line : null;
        }
        return shown.FirstOrDefault(c => c.Name == target);
    }

    private static TextBlock? Words(IEnumerable<Control> shown, string words) =>
        shown.OfType<TextBlock>().FirstOrDefault(t => t.Text == words);

    // A line inside a button (a link made of a few lines) outlines the whole button.
    private static bool Near(Control inner, Control outer)
    {
        var steps = 0;
        for (var at = inner.GetVisualParent(); at is not null && steps < 6; at = at.GetVisualParent(), steps++)
            if (ReferenceEquals(at, outer))
                return true;
        return false;
    }

    // The card a heading sits in: the nearest border marked as a card, or failing that the nearest border.
    private static Control CardAround(Control heading)
    {
        Border? first = null;
        var steps = 0;
        for (var at = heading.GetVisualParent(); at is not null && steps < 8; at = at.GetVisualParent(), steps++)
        {
            if (at is not Border border)
                continue;
            if (border.Classes.Contains("card"))
                return border;
            first ??= border;
        }
        return first ?? heading;
    }
}

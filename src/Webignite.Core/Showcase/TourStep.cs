namespace Webignite.Core.Showcase;

/// <summary>
/// One step of the showcase tour. A title card fills the window with <see cref="Heading"/> and a line under it;
/// any other step opens <see cref="Page"/> (a page's name, as the Desktop's Page list has it), does
/// <see cref="Do"/> on the demo (an action's key, see the Desktop's TourActions), then shows <see cref="Caption"/>
/// with <see cref="Target"/> outlined.
/// </summary>
/// <remarks>
/// A target is a control's Name, or "type:SomeView" (the first control of that kind on screen), "card:Heading"
/// (the card a heading with those words sits in) or "text:Words" (a button or line with exactly those words).
/// </remarks>
public sealed record TourStep
{
    /// <summary>The part of the day it belongs to, e.g. "Mail", shown in the progress line.</summary>
    public required string Section { get; init; }

    /// <summary>Set on a title card: the big words in the middle of the window.</summary>
    public string? Heading { get; init; }

    public string? Page { get; init; }
    public string? Do { get; init; }
    public string? Target { get; init; }

    /// <summary>The words on screen: the caption under a step, or the line under a title card's heading.</summary>
    public string Caption { get; init; } = "";

    public bool IsCard => Heading is not null;

    /// <summary>A section's title card, with an optional short line under it.</summary>
    public static TourStep Card(string section, string heading, string line = "") =>
        new() { Section = section, Heading = heading, Caption = line };

    /// <summary>A step on a page: what to do there, what to outline, and what to say.</summary>
    public static TourStep On(string section, string page, string caption, string? target = null, string? @do = null) =>
        new() { Section = section, Page = page, Caption = caption, Target = target, Do = @do };
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace Webignite.Core.Mail;

/// <summary>
/// Makes mail as Outlook, Word and newsletter tools write it fit the app's light viewer, which knows less than a
/// browser. Only how the mail is shown here changes: the mail itself, and what a reply quotes, are left alone.
///
/// What it puts right:
/// - sizes given in inches, centimetres or points (Word sizes pictures that way), which the viewer ignores, so a
///   signature's logo was drawn at its full size;
/// - pictures and tables wider than the reading pane, which ran off the side: a wide picture now shrinks to fit,
///   keeping its shape, and a table made 600 wide for a browser takes the width there is, up to its own;
/// - Word's own tags (&lt;o:p&gt;) and its notes to Outlook (&lt;!--[if mso]&gt;), which swallowed blank lines or
///   showed as stray text;
/// - links dressed as buttons ("Pay now", "Review and approve"), which lost their padding and height, or vanished,
///   also when the look comes from the mail's style sheet (class="btn") or from the cell around the link;
/// - colours given in the short form (background: #ff6a00), which the viewer skips, leaving white words on white;
/// - room above and below words in a line (a coloured label), which the viewer draws out of place, cutting the
///   words off at the top;
/// - boxes side by side, boxes dressed as tables and cards held to a width, which mail builders lay their mail out
///   with and the viewer can't, so the mail was blank or its words lay on top of each other (<see cref="MailBoxes"/>).
/// </summary>
public static partial class MailTidy
{
    /// <summary>A table or cell at least this wide was sized for a browser window, not for a reading pane.</summary>
    public const int WideFrom = 400;

    /// <summary>A picture at least this big both ways is a picture, not a spacer used to push things apart.</summary>
    public const int PictureFrom = 40;

    // A paragraph holding nothing but a space is how Word writes a blank line; the viewer gives it no height.
    private static Dictionary<string, string> Last(MatchCollection matches)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in matches)
            found[m.Groups["name"].Value.ToLowerInvariant()] = m.Groups["v"].Value.Trim();
        return found;
    }

    [GeneratedRegex(@"(?<open><p\b[^>]*>(?:\s*<(?:span|b|i|font)\b[^>]*>)*)\s*(?:&nbsp;|\u00A0)\s*(?<close>(?:</(?:span|b|i|font)>\s*)*</p>)", RegexOptions.IgnoreCase)]
    private static partial Regex BlankParagraphs();

    [GeneratedRegex(@"</?o:p\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex WordParagraphMarks();

    // Notes meant for Outlook alone. The "if !mso" kind holds what everyone else should see, so its content stays.
    [GeneratedRegex(@"<!--\[if\s+(?!\s*!)[^\]]*\]>(?!\s*<!--\s*-->).*?<!\[endif\]-->", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex OutlookOnly();

    [GeneratedRegex(@"<!--\[if[^\]]*\]>\s*<!--\s*-->|<!--\[if[^\]]*\]>\s*<!-->|<!--\[if[^\]]*\]>|<!--\s*<!\[endif\]-->|<!\[endif\]-->", RegexOptions.IgnoreCase)]
    private static partial Regex ConditionMarks();

    [GeneratedRegex(@"<(?<tag>img|table|td|th)\b(?<rest>[^>]*)>|(?<end></table\s*>)", RegexOptions.IgnoreCase)]
    private static partial Regex SizedTags();

    [GeneratedRegex(@"\sstyle\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)')", RegexOptions.IgnoreCase)]
    private static partial Regex StyleAttribute();

    [GeneratedRegex(@"\s(?<name>width|height)\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s>]+))", RegexOptions.IgnoreCase)]
    private static partial Regex SizeAttribute();

    [GeneratedRegex(@"(?<![\w-])(?<name>(?:max-|min-)?(?:width|height))\s*:\s*(?<n>[0-9]*\.?[0-9]+)\s*(?<unit>in|cm|mm|pt|pc)\b", RegexOptions.IgnoreCase)]
    private static partial Regex OtherUnits();

    [GeneratedRegex(@"(?<![\w-])(?<name>width|height|max-width)\s*:\s*(?<v>[^;]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Declarations();

    public static string Tidy(string html)
    {
        if (string.IsNullOrEmpty(html))
            return html;
        var tidy = OutlookOnly().Replace(html, "");
        tidy = ConditionMarks().Replace(tidy, "");
        tidy = WordParagraphMarks().Replace(tidy, "");
        tidy = BlankParagraphs().Replace(tidy, "${open}<br>${close}");
        tidy = MailBoxes.Arrange(tidy);
        tidy = WithBackgroundColours(tidy);
        var classes = LinkClasses(tidy);
        tidy = ButtonLinks().Replace(tidy, link => AsButton(link, classes));
        tidy = InlineTags().Replace(tidy, FlatInline);
        // Which of the tables we are inside were made to give way, innermost last: their cells give way with them.
        var tables = new Stack<bool>();
        var sized = SizedTags().Replace(tidy, m =>
        {
            if (m.Groups["end"].Success)
            {
                if (tables.Count > 0)
                    tables.Pop();
                return m.Value;
            }
            var tag = m.Groups["tag"].Value.ToLowerInvariant();
            // A tag closed in itself (<img ... />) is written without the slash; the viewer reads both the same.
            var (attributes, before, after, gaveWay) = Sized(tag, m.Groups["rest"].Value.TrimEnd().TrimEnd('/'), tables.Count > 0 && tables.Peek());
            if (tag == "table")
                tables.Push(gaveWay);
            return before + "<" + m.Groups["tag"].Value + attributes + ">" + after;
        });
        return WithRoundCorners(sized.Contains(PictureWrapper, StringComparison.Ordinal) ? BlocksAroundPictures(sized) : sized);
    }

    /// <summary>The viewer rounds by one radius, and one bigger than half a box's height is drawn wrong, so round ends stop here.</summary>
    public const int RoundestCorner = 16;

    [GeneratedRegex(@"(?<![\w-])border-radius\s*:\s*(?<v>[0-9.]+(?:px)?)(?![\w.%])", RegexOptions.IgnoreCase)]
    private static partial Regex Radius();

    // A tag in a line is drawn with its corners turned inside out, so only boxes are rounded.
    [GeneratedRegex(@"<(?:table|td|th|div|p|h[1-6])\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BoxTags();

    // The viewer has its own name for rounded corners. Written beside the usual one, on the tags themselves.
    private static string WithRoundCorners(string html) =>
        html.Contains("border-radius", StringComparison.OrdinalIgnoreCase)
            ? BoxTags().Replace(html, m => Radius().Replace(m.Value, r => PixelsOf(r.Groups["v"].Value) is > 0 and var radius
                ? r.Value + ";corner-radius:" + Px(Math.Min(radius, RoundestCorner)) : r.Value))
            : html;

    // The start of the wrapper a wide picture is put in to shrink with the pane.
    private const string PictureWrapper = "<table cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;max-width:";

    private static readonly HashSet<string> Inline = new(StringComparer.OrdinalIgnoreCase)
    {
        "span", "a", "b", "i", "u", "strong", "em", "font", "small", "big", "sub", "sup", "s", "strike", "mark", "label",
    };

    private static readonly HashSet<string> Empty = new(StringComparer.OrdinalIgnoreCase)
    {
        "br", "img", "hr", "meta", "input", "link", "col", "area", "base", "wbr", "source",
    };

    [GeneratedRegex(@"<(?<close>/)?(?<name>[a-zA-Z][a-zA-Z0-9:]*)\b[^>]*?(?<self>/)?>|<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex AnyTag();

    /// <summary>
    /// A wide picture's wrapper takes its width from what it sits in, and inside a span or link (Outlook puts a
    /// signature's picture in a span in a paragraph) the viewer gives it none, so the picture vanished. Every inline
    /// tag it sits in, up to the paragraph or cell, is made a block, which looks the same as the picture fills the line.
    /// </summary>
    private static string BlocksAroundPictures(string html)
    {
        var open = new List<(string Name, int At, int Length)>();
        var widen = new SortedDictionary<int, int>();
        foreach (Match m in AnyTag().Matches(html))
        {
            if (!m.Groups["name"].Success)
                continue;
            var name = m.Groups["name"].Value;
            if (m.Groups["close"].Success)
            {
                var last = open.FindLastIndex(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (last >= 0)
                    open.RemoveRange(last, open.Count - last);
                continue;
            }
            if (string.CompareOrdinal(html, m.Index, PictureWrapper, 0, PictureWrapper.Length) == 0)
                for (var i = open.Count - 1; i >= 0 && Inline.Contains(open[i].Name); i--)
                    widen[open[i].At] = open[i].Length;
            if (!m.Groups["self"].Success && !Empty.Contains(name))
                open.Add((name, m.Index, m.Length));
        }
        if (widen.Count == 0)
            return html;
        var builder = new System.Text.StringBuilder(html);
        foreach (var (at, length) in widen.Reverse())
            builder.Remove(at, length).Insert(at, AsBlock(html.Substring(at, length)));
        return builder.ToString();
    }

    // An opening tag with display:block added to its style, or a style holding only that.
    private static string AsBlock(string tag)
    {
        if (StyleAttribute().Match(tag) is { Success: true } style)
        {
            var value = style.Groups["v"];
            var joined = Join(value.Value, "display:block").Replace("\"", "'", StringComparison.Ordinal);
            return tag[..style.Index] + " style=\"" + joined + "\"" + tag[(style.Index + style.Length)..];
        }
        var end = tag.EndsWith("/>", StringComparison.Ordinal) ? tag.Length - 2 : tag.Length - 1;
        return tag[..end].TrimEnd() + " style=\"display:block\"" + tag[end..];
    }

    [GeneratedRegex(@"<a\b(?<attrs>[^>]*)>(?<inner>(?:(?!</?a\b|<table\b|<div\b|<p\b).)*?)</a\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ButtonLinks();

    // A link made to look like a button (a background colour, with padding or a height) is how most senders write
    // "Pay now" and "Review and approve". The viewer gives a link no padding or height, so the words sat jammed in
    // a strip, or the button vanished. A one-cell table of the same colour and size is something it draws properly.
    private static string AsButton(Match link, IReadOnlyDictionary<string, string> classes)
    {
        var attributes = link.Groups["attrs"].Value;
        // The look a class in the mail's style sheet gives it comes first, and what the link says itself wins.
        var fromClasses = ClassAttribute().Match(attributes) is { Success: true } named
            ? string.Join(";", named.Groups["v"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => classes.GetValueOrDefault(n)).OfType<string>())
            : "";
        var own = StyleAttribute().Match(attributes) is { Success: true } styled ? styled.Groups["v"].Value : "";
        if (fromClasses.Length == 0 && own.Length == 0)
            return link.Value;
        var parts = (fromClasses + ";" + own).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Split(':', 2)).Where(d => d.Length == 2)
            .Select(d => (Name: d[0].Trim().ToLowerInvariant(), Value: d[1].Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim())).ToList();
        string? Value(params string[] names) => parts.LastOrDefault(d => names.Contains(d.Name)).Value;
        var colour = ColourIn(Value("background-color") ?? Value("background") ?? "");
        var padding = Value("padding");
        var height = PixelsOf(Value("height")) ?? PixelsOf(Value("line-height"));
        var padded = padding is not null || parts.Any(d => d.Name.StartsWith("padding-", StringComparison.Ordinal));
        if (colour is null)
        {
            // With no colour of its own it is a button only when it has room above and below its words: the colour
            // is the cell's around it ("bulletproof" buttons), and the room was drawn out of place, cutting them off.
            if (!(Vertical(padding) >= 4 || PixelsOf(Value("padding-top")) >= 4))
                return link.Value;
        }
        else if (!padded && height is not >= 24)
            return link.Value; // a highlighted word, not a button

        string[] boxOnly = ["background", "background-color", "background-image", "padding", "display", "height", "line-height", "width", "min-width", "max-width", "border", "border-radius", "box-sizing", "margin", "vertical-align"];
        var cell = new List<string>();
        if (colour is not null)
            cell.Add("background-color:" + colour);
        // A set height becomes room above and below the words rather than a fixed box, so words that wrap onto a
        // second line (a long button in a narrow pane) make the button taller instead of being cut off.
        if (height >= 24)
        {
            var around = Math.Max(6, Math.Round((height.Value - 22) / 2)).ToString(CultureInfo.InvariantCulture);
            var sides = padding?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } given ? given.Length > 1 ? given[1] : given[0] : "20px";
            cell.Add($"padding:{around}px {sides}");
        }
        else
            cell.Add("padding:" + (padding ?? "10px 20px"));
        cell.AddRange(parts.Where(d => d.Name.StartsWith("padding-", StringComparison.Ordinal) || d.Name is "border" or "border-radius").Select(d => d.Name + ":" + d.Value));
        var text = string.Join(";", parts.Where(d => !boxOnly.Contains(d.Name) && !d.Name.StartsWith("padding-", StringComparison.Ordinal) && !d.Name.StartsWith("margin-", StringComparison.Ordinal))
            .Select(d => d.Name + ":" + d.Value));
        // At the top of its cell, which is only as high as the button: words in the middle of a cell inside other tables
        // are drawn too low, and cut off.
        var size = PixelsOf(Value("width")) is >= 24 and var width ? $" width=\"{Math.Round(width).ToString(CultureInfo.InvariantCulture)}\"" : "";
        // Its class is taken off once its look is written out, or the style sheet would put the room back inside the cell.
        var rest = StyleAttribute().Replace(fromClasses.Length > 0 ? ClassAttribute().Replace(attributes, "") : attributes, "").TrimEnd();
        return $"<table cellpadding=\"0\" cellspacing=\"0\" border=\"0\"><tr><td align=\"center\" valign=\"top\"{size} style=\"{string.Join(";", cell).Replace("\"", "'", StringComparison.Ordinal)}\">"
            + $"<a{rest}{(text.Length > 0 ? " style=\"" + text.Replace("\"", "'", StringComparison.Ordinal) + "\"" : "")}>{link.Groups["inner"].Value}</a></td></tr></table>";
    }

    [GeneratedRegex(@"\sclass\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s>]+))", RegexOptions.IgnoreCase)]
    private static partial Regex ClassAttribute();

    [GeneratedRegex(@"<style\b[^>]*>(?<css>.*?)</style\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex StyleBlocks();

    [GeneratedRegex(@"/\*.*?\*/|@media[^{]*\{(?:[^{}]*\{[^{}]*\})*[^{}]*\}", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CommentsAndMedia();

    [GeneratedRegex(@"(?<selectors>[^{}]+)\{(?<body>[^{}]*)\}")]
    private static partial Regex Rules();

    [GeneratedRegex(@"^(?:a)?\.(?<name>[\w-]+)(?::link|:visited)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ClassSelector();

    [GeneratedRegex(@"(?<![\w-])background\s*:\s*(?<v>[^;}""']+)", RegexOptions.IgnoreCase)]
    private static partial Regex BackgroundShorthand();

    [GeneratedRegex(@"url\([^)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Urls();

    [GeneratedRegex(@"#[0-9a-f]{3,8}\b|(?:rgba?|hsla?)\([^)]*\)|\b(?:white|black|red|green|blue|yellow|orange|purple|pink|brown|gray|grey|silver|gold|navy|teal|maroon|olive|lime|aqua|cyan|fuchsia|magenta|indigo|violet|crimson|coral|tomato|salmon|khaki|beige|ivory|lavender|turquoise|whitesmoke|gainsboro|lightgray|lightgrey|darkgray|darkgrey|dimgray|dimgrey)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ColourWord();

    [GeneratedRegex(@"<(?<tag>span|a|b|i|u|strong|em|font|small|big|mark|label|code)\b(?<rest>[^>]*)>", RegexOptions.IgnoreCase)]
    private static partial Regex InlineTags();

    /// <summary>
    /// The colour in a background given the short way: #ff6a00 from "#ff6a00 url(x.png) no-repeat", the first colour of
    /// a gradient, or null when it names none (a picture alone, transparent).
    /// </summary>
    public static string? ColourIn(string background)
    {
        var match = ColourWord().Match(Urls().Replace(background.Replace("!important", "", StringComparison.OrdinalIgnoreCase), ""));
        return match.Success ? match.Value : null;
    }

    // Next to each colour given the short way, the same colour as background-color, the one the viewer draws.
    // Only in styles: on a tag, or in the mail's style sheet.
    private static string WithBackgroundColours(string html)
    {
        string Expand(string css) => BackgroundShorthand().Replace(css, m =>
            ColourIn(m.Groups["v"].Value) is { } colour
                ? m.Value.TrimEnd() + ";background-color:" + colour + (m.Groups["v"].Value.Contains("!important", StringComparison.OrdinalIgnoreCase) ? " !important" : "")
                : m.Value);
        var styled = StyleBlocks().Replace(html, m => m.Value[..(m.Groups["css"].Index - m.Index)] + Expand(m.Groups["css"].Value)
            + m.Value[(m.Groups["css"].Index - m.Index + m.Groups["css"].Length)..]);
        return StyleAttribute().Replace(styled, m => m.Value[..(m.Groups["v"].Index - m.Index)] + Expand(m.Groups["v"].Value)
            + m.Value[(m.Groups["v"].Index - m.Index + m.Groups["v"].Length)..]);
    }

    // What the mail's style sheet says for each plain class (.btn, a.btn), outside its rules for small screens.
    private static Dictionary<string, string> LinkClasses(string html)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match block in StyleBlocks().Matches(html))
            foreach (Match rule in Rules().Matches(CommentsAndMedia().Replace(block.Groups["css"].Value, "")))
                foreach (var selector in rule.Groups["selectors"].Value.Split(','))
                    if (ClassSelector().Match(selector.Trim()) is { Success: true } named)
                        found[named.Groups["name"].Value] = found.TryGetValue(named.Groups["name"].Value, out var before)
                            ? before + ";" + rule.Groups["body"].Value : rule.Groups["body"].Value;
        return found;
    }

    // The top of a padding written the short way ("14px 36px" is 14), in pixels.
    private static double? Vertical(string? padding) =>
        padding?.Replace("!important", "", StringComparison.OrdinalIgnoreCase).Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } values ? PixelsOf(values[0]) : null;

    // Room above and below words in a line (a coloured label, a link) is drawn out of place by the viewer and cuts
    // the words off at the top, so a tag in a line keeps only the room at its sides.
    private static string FlatInline(Match tag)
    {
        if (StyleAttribute().Match(tag.Groups["rest"].Value) is not { Success: true } styled)
            return tag.Value;
        var changed = false;
        var kept = new List<string>();
        foreach (var declaration in styled.Groups["v"].Value.Split(';'))
        {
            var pair = declaration.Split(':', 2);
            var name = pair[0].Trim().ToLowerInvariant();
            if (pair.Length == 2 && name is "padding-top" or "padding-bottom")
            {
                changed |= PixelsOf(pair[1]) is not 0;
                continue;
            }
            if (pair.Length == 2 && name == "padding")
            {
                var values = pair[1].Replace("!important", "", StringComparison.OrdinalIgnoreCase).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var (top, right, bottom, left) = values.Length switch
                {
                    1 => (values[0], values[0], values[0], values[0]),
                    2 => (values[0], values[1], values[0], values[1]),
                    3 => (values[0], values[1], values[2], values[1]),
                    >= 4 => (values[0], values[1], values[2], values[3]),
                    _ => ("0", "0", "0", "0"),
                };
                if (PixelsOf(top) is not 0 || PixelsOf(bottom) is not 0)
                {
                    changed = true;
                    kept.Add($"padding:0 {right} 0 {left}");
                    continue;
                }
            }
            if (declaration.Trim().Length > 0)
                kept.Add(declaration.Trim());
        }
        if (!changed)
            return tag.Value;
        var rest = tag.Groups["rest"].Value;
        var value = styled.Groups["v"];
        var at = value.Index;
        return "<" + tag.Groups["tag"].Value + rest[..at] + string.Join(";", kept) + rest[(at + value.Length)..] + ">";
    }

    /// <summary>A length in the units Word uses, as pixels: 2.5in is 240.</summary>
    public static double Pixels(double number, string unit) => unit.ToLowerInvariant() switch
    {
        "in" => number * 96,
        "cm" => number * 96 / 2.54,
        "mm" => number * 96 / 25.4,
        "pt" => number * 96 / 72,
        "pc" => number * 16,
        _ => number,
    };

    private static string Px(double pixels) => Math.Round(pixels).ToString(CultureInfo.InvariantCulture) + "px";

    // One tag's attributes, with its sizes made ones the viewer follows and that fit the pane.
    private static (string Attributes, string Before, string After, bool GaveWay) Sized(string tag, string attributes, bool inTableThatGaveWay)
    {
        var style = StyleAttribute().Match(attributes) is { Success: true } s ? s.Groups["v"].Value : "";
        style = OtherUnits().Replace(style, m => m.Groups["name"].Value + ":" +
            Px(Pixels(double.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture), m.Groups["unit"].Value)));
        // A size given twice (Outlook and some builders write width="600" width="100%") counts once: the last, as browsers do.
        var styled = Last(Declarations().Matches(style));
        var typed = Last(SizeAttribute().Matches(attributes));
        // How wide it asks to be, in pixels; null when it doesn't say, or says so as a share of the room.
        double? width = PixelsOf(styled.GetValueOrDefault("width")) ?? PixelsOf(typed.GetValueOrDefault("width"));

        if (tag == "img")
        {
            double? height = PixelsOf(styled.GetValueOrDefault("height")) ?? PixelsOf(typed.GetValueOrDefault("height"));
            var stated = width ?? (styled.ContainsKey("width") || typed.ContainsKey("width") ? null : NaturalWidth(attributes));
            // A wide, thin spacer (there to push things apart) is as wide as its room and keeps its height.
            if (stated >= WideFrom && height < PictureFrom)
            {
                attributes = Without(StyleAttribute().Replace(attributes, ""), "width");
                style = Join(WithoutDeclaration(WithoutDeclaration(style, "width"), "max-width"), "width:100%");
                return (attributes.TrimEnd() + " style=\"" + style.Replace("\"", "'", StringComparison.Ordinal) + "\"", "", "", false);
            }
            // A small picture is drawn at the size it states.
            if (stated is not >= WideFrom)
            {
                attributes = StyleAttribute().Replace(attributes, "");
                return (style.Trim().Length == 0 ? attributes : attributes.TrimEnd() + " style=\"" + style.Replace("\"", "'", StringComparison.Ordinal).Trim() + "\"", "", "", false);
            }
            // A wide picture fills a wrapper that takes the room there is, up to the picture's own width. The viewer
            // keeps a picture's shape when its width is a share of its room and its height is left to follow, which
            // it doesn't do for a plain "no wider than"; and the wrapper stops a small pane's picture being blown up
            // in a big one.
            attributes = Without(Without(StyleAttribute().Replace(attributes, ""), "height"), "width");
            style = Join(WithoutDeclaration(WithoutDeclaration(WithoutDeclaration(style, "height"), "width"), "max-width"), "width:100%;height:auto");
            return (attributes.TrimEnd() + " style=\"" + style.Replace("\"", "'", StringComparison.Ordinal) + "\"",
                $"<table cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"width:100%;max-width:{Px(stated.Value)};border-collapse:collapse\"><tr><td style=\"padding:0\">",
                "</td></tr></table>", false);
        }
        var gaveWay = false;
        if (width >= WideFrom)
        {
            attributes = Without(attributes, "width");
            style = WithoutDeclaration(WithoutDeclaration(style, "width"), "max-width");
            // A wide table takes the room there is, up to the width it was made for; a wide cell follows its table.
            if (tag == "table")
            {
                style = Join(style, $"width:100%;max-width:{Px(width.Value)}");
                gaveWay = true;
            }
        }
        else if (tag != "table" && inTableThatGaveWay && width >= PictureFrom)
        {
            // In a table that had to give way, a column's fixed width would be kept at its neighbours' cost (a
            // signature's logo squeezed thin beside its text), so columns share the room by what is in them.
            // Narrow ones, there as gaps, keep theirs.
            attributes = Without(attributes, "width");
            style = WithoutDeclaration(style, "width");
        }

        attributes = StyleAttribute().Replace(attributes, "");
        return (style.Trim().Length == 0 ? attributes : attributes.TrimEnd() + " style=\"" + style.Replace("\"", "'", StringComparison.Ordinal).Trim() + "\"", "", "", gaveWay);
    }

    [GeneratedRegex(@"\ssrc\s*=\s*[""']?data:image/(?<kind>png|gif|jpeg|jpg);base64,(?<data>[A-Za-z0-9+/=]{24,})", RegexOptions.IgnoreCase)]
    private static partial Regex EmbeddedPicture();

    // How wide a picture carried inside the mail really is, read from its first bytes; null when it can't be told.
    private static double? NaturalWidth(string attributes)
    {
        if (EmbeddedPicture().Match(attributes) is not { Success: true } m)
            return null;
        var data = m.Groups["data"].Value;
        var kind = m.Groups["kind"].Value.ToLowerInvariant();
        // Only as much as holds the size: the start for PNG and GIF, further in for JPEG.
        var take = Math.Min(data.Length, kind is "png" or "gif" ? 44 : 87_380) / 4 * 4;
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(data[..take]);
        }
        catch (FormatException)
        {
            return null;
        }
        return PictureWidth(bytes);
    }

    /// <summary>The width of a PNG, GIF or JPEG from the bytes at its start; null for anything else or too few bytes.</summary>
    public static double? PictureWidth(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G')
            return (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        if (bytes.Length >= 10 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F')
            return bytes[6] | (bytes[7] << 8);
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            var at = 2;
            while (at + 9 < bytes.Length && bytes[at] == 0xFF)
            {
                var marker = bytes[at + 1];
                // The frame headers hold the size; the ones skipped here are tables, not frames.
                if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                    return (bytes[at + 7] << 8) | bytes[at + 8];
                at += 2 + ((bytes[at + 2] << 8) | bytes[at + 3]);
            }
        }
        return null;
    }

    private static double? PixelsOf(string? value)
    {
        if (value is null)
            return null;
        var v = value.Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (v.EndsWith("px", StringComparison.OrdinalIgnoreCase))
            v = v[..^2];
        return double.TryParse(v, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static string Without(string attributes, string name) =>
        SizeAttribute().Replace(attributes, m => m.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase) ? "" : m.Value);

    private static string WithoutDeclaration(string style, string name) =>
        string.Join(";", style.Split(';').Where(d => d.Trim().Length > 0 && !d.TrimStart().StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)
            && !(d.TrimStart().StartsWith(name, StringComparison.OrdinalIgnoreCase) && d.TrimStart()[name.Length..].TrimStart().StartsWith(':'))));

    private static string Join(string style, string more) => style.Trim().Length == 0 ? more : style.Trim().TrimEnd(';') + ";" + more;
}

using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Webignite.Core.Mail;

/// <summary>
/// Works out how each part of a mail should look, as a browser would, and writes it on the part itself. The app's
/// viewer reads style sheets only in part: it followed rules meant for a phone's screen, and missed others altogether.
/// Lengths and colours written in ways the viewer doesn't know are put in ways it does.
/// </summary>
internal static partial class MailCss
{
    /// <summary>The width a mail is laid out for: what its rules for small and big screens are checked against.</summary>
    public const double PaneWidth = 700;

    private const int MostRules = 4000;

    [GeneratedRegex(@"/\*.*?(\*/|$)|<!--|-->", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"^(?<tag>\*|[\w-]+)?(?<rest>(?:\.[\w-]+|#[\w-]+|\[[^\]]+\])*)$")]
    private static partial Regex Compound();

    [GeneratedRegex(@"\.(?<class>[\w-]+)|#(?<id>[\w-]+)|\[\s*(?<name>[\w-]+)\s*(?:(?<how>[~^$*|]?=)\s*[""']?(?<value>[^""'\]]*?)[""']?\s*)?\]")]
    private static partial Regex Parts();

    [GeneratedRegex(@"\(\s*(?<name>[\w-]+)\s*(?::\s*(?<value>[^)]+))?\)")]
    private static partial Regex Conditions();

    [GeneratedRegex(@"var\(\s*(?<name>--[\w-]+)\s*(?:,(?<else>[^()]*(?:\([^()]*\)[^()]*)*))?\)")]
    private static partial Regex Variables();

    [GeneratedRegex(@"(?<![\w.#-])(?<n>-?\d*\.?\d+)rem\b", RegexOptions.IgnoreCase)]
    private static partial Regex RootSizes();

    [GeneratedRegex(@"(?:rgb|hsl)a?\((?<v>[^)]*)\)|#(?:[0-9a-f]{8}|[0-9a-f]{4})\b", RegexOptions.IgnoreCase)]
    private static partial Regex OtherColours();

    [GeneratedRegex(@"calc\(\s*(?<a>-?[\d.]+)(?<ua>px|%)\s*(?<op>[+-])\s*(?<b>[\d.]+)(?<ub>px|%)\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Sums();

    private sealed record Step(string? Tag, List<(string Kind, string Name, string How, string Value)> Tests, bool ChildOnly);

    private sealed record Rule(List<Step> Steps, int Weight, int Order, List<(string Name, string Value, bool Important)> Look);

    /// <summary>Gives every tag its full look in <see cref="MailNode.Style"/>, and takes the style sheets out.</summary>
    public static void Apply(MailNode root)
    {
        var sheets = new List<MailNode>();
        Find(root, sheets);
        var rules = new List<Rule>();
        foreach (var sheet in sheets)
        {
            if (Holds(sheet.Attribute("media") ?? ""))
                ReadRules(Comments().Replace(sheet.Children.Count > 0 ? sheet.Children[0].Text : "", " "), rules, 0);
            sheet.Parent!.Children.Remove(sheet);
        }
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rule in rules)
            foreach (var (name, value, _) in rule.Look)
                if (name.StartsWith("--", StringComparison.Ordinal))
                    variables[name] = value;
        // Only the rules that could fit a tag are tried on it, found by the class, id or tag they end on.
        var byKey = new Dictionary<string, List<Rule>>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            var last = rule.Steps[^1];
            var named = last.Tests.Find(t => t.Kind is "." or "#");
            var key = named.Kind is not null ? named.Kind + named.Name : last.Tag ?? "*";
            if (!byKey.TryGetValue(key, out var list))
                byKey[key] = list = [];
            list.Add(rule);
        }
        Style(root, byKey, variables);
    }

    private static void Find(MailNode node, List<MailNode> sheets)
    {
        foreach (var child in node.Children)
            if (child.Name == "style")
                sheets.Add(child);
            else
                Find(child, sheets);
    }

    private static void Style(MailNode node, Dictionary<string, List<Rule>> rules, Dictionary<string, string> variables)
    {
        foreach (var child in node.Children)
        {
            if (child.IsText)
                continue;
            var fits = new List<Rule>();
            void Try(string key)
            {
                if (rules.TryGetValue(key, out var some))
                    fits.AddRange(some.Where(r => Fits(child, r.Steps, r.Steps.Count - 1)));
            }
            Try("*");
            Try(child.Name);
            if (child.Attribute("id") is { Length: > 0 } id)
                Try("#" + id);
            foreach (var one in Classes(child).Distinct(StringComparer.OrdinalIgnoreCase))
                Try("." + one);
            var look = fits.OrderBy(r => r.Weight).ThenBy(r => r.Order).SelectMany(r => r.Look)
                .Concat(Declarations(WebUtility.HtmlDecode(child.Attribute("style") ?? ""))).ToList();
            child.Style = [.. look.Where(d => !d.Important).Concat(look.Where(d => d.Important))
                .Select(d => (d.Name, Value: Plain(d.Name, d.Value, variables))).Where(d => d.Value.Length > 0)];
            // The same thing said again further on makes the first saying of it idle.
            if (child.Style.Count > 1)
                child.Style = [.. child.Style.Where((d, i) => child.Style.FindLastIndex(o => o.Name == d.Name) == i)];
            // The viewer draws no gradients: the first colour of one stands in, or white words would be lost on white.
            if (child.Get("background-image") is { } picture && child.Get("background-color") is null && child.Get("background") is null
                && child.Attribute("bgcolor") is null && picture.Contains("gradient(", StringComparison.OrdinalIgnoreCase) && MailTidy.ColourIn(picture) is { } first)
                child.Style.Add(("background-color", first));
            Style(child, rules, variables);
        }
    }

    private static string[] Classes(MailNode node) =>
        node.Attribute("class")?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];

    private static bool Fits(MailNode node, List<Step> steps, int at)
    {
        if (!Fits(node, steps[at]))
            return false;
        if (at == 0)
            return true;
        for (var up = node.Parent; up is not null; up = up.Parent)
        {
            if (Fits(up, steps, at - 1))
                return true;
            if (steps[at].ChildOnly)
                return false;
        }
        return false;
    }

    private static bool Fits(MailNode node, Step step)
    {
        if (step.Tag is not null && step.Tag != node.Name)
            return false;
        foreach (var (kind, name, how, value) in step.Tests)
        {
            var fits = kind switch
            {
                "." => Classes(node).Contains(name, StringComparer.OrdinalIgnoreCase),
                "#" => string.Equals(node.Attribute("id"), name, StringComparison.OrdinalIgnoreCase),
                _ => node.Attribute(name) is { } has && how switch
                {
                    "" => true,
                    "=" => has.Trim().Equals(value, StringComparison.OrdinalIgnoreCase),
                    "~=" => has.Split(' ').Contains(value, StringComparer.OrdinalIgnoreCase),
                    "^=" => value.Length > 0 && has.StartsWith(value, StringComparison.OrdinalIgnoreCase),
                    "$=" => value.Length > 0 && has.EndsWith(value, StringComparison.OrdinalIgnoreCase),
                    "*=" => value.Length > 0 && has.Contains(value, StringComparison.OrdinalIgnoreCase),
                    _ => false,
                },
            };
            if (!fits)
                return false;
        }
        return true;
    }

    private static void ReadRules(string css, List<Rule> rules, int depth)
    {
        var at = 0;
        while (at < css.Length && rules.Count < MostRules)
        {
            var open = css.IndexOf('{', at);
            if (open < 0)
                return;
            var end = Closing(css, open);
            var head = css[at..open].Trim();
            var body = css[(open + 1)..end];
            at = Math.Min(css.Length, end + 1);
            // "@import ...;" and the like stand alone before the rule they run into, and a stray "}" is nothing.
            if (head.LastIndexOfAny([';', '}']) is >= 0 and var before)
                head = head[(before + 1)..].Trim();
            if (head.StartsWith('@'))
            {
                if (depth < 4 && head.StartsWith("@media", StringComparison.OrdinalIgnoreCase) && Holds(head[6..]))
                    ReadRules(body, rules, depth + 1);
                continue;
            }
            var look = Declarations(body);
            if (look.Count == 0)
                continue;
            foreach (var selector in head.Split(','))
                if (Steps(selector) is { } steps)
                    rules.Add(new Rule(steps, steps.Sum(s => s.Tests.Sum(t => t.Kind == "#" ? 10_000 : 100) + (s.Tag is null ? 0 : 1)), rules.Count, look));
        }
    }

    private static int Closing(string css, int open)
    {
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            if (css[i] == '{')
                depth++;
            else if (css[i] == '}' && --depth == 0)
                return i;
        }
        return css.Length;
    }

    // "table.wrap > td a" as its steps; null for what can't be told from the mail alone (:hover, ::before) or isn't known.
    private static List<Step>? Steps(string selector)
    {
        var steps = new List<Step>();
        var child = false;
        foreach (var part in selector.Replace(">", " > ", StringComparison.Ordinal).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ">")
            {
                child = true;
                continue;
            }
            var plain = part.Equals(":root", StringComparison.OrdinalIgnoreCase) ? "html" : part.EndsWith(":link", StringComparison.OrdinalIgnoreCase) ? part[..^5] : part;
            if (Compound().Match(plain) is not { Success: true } match || plain.Length == 0)
                return null;
            var tests = Parts().Matches(match.Groups["rest"].Value).Select(p =>
                p.Groups["class"].Success ? (".", p.Groups["class"].Value, "", "")
                : p.Groups["id"].Success ? ("#", p.Groups["id"].Value, "", "")
                : ("[", p.Groups["name"].Value.ToLowerInvariant(), p.Groups["how"].Value, p.Groups["value"].Value.Trim())).ToList();
            var tag = match.Groups["tag"].Value.ToLowerInvariant();
            steps.Add(new Step(tag is "" or "*" ? null : tag, tests, child));
            child = false;
        }
        return steps.Count is 0 or > 8 ? null : steps;
    }

    /// <summary>Whether rules for this kind of screen count here: a light one, as wide as a reading pane.</summary>
    internal static bool Holds(string media)
    {
        if (string.IsNullOrWhiteSpace(media))
            return true;
        return media.Split(',').Any(one =>
        {
            var words = Conditions().Replace(one, " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.ToLowerInvariant()).Where(w => w is not ("and" or "only")).ToList();
            if (words.Any(w => w is not ("screen" or "all")))
                return false;
            return Conditions().Matches(one).All(c =>
            {
                var value = c.Groups["value"].Value.Trim();
                return c.Groups["name"].Value.ToLowerInvariant() switch
                {
                    "min-width" => Pixels(value) <= PaneWidth,
                    "max-width" => Pixels(value) >= PaneWidth,
                    "prefers-color-scheme" => value.Equals("light", StringComparison.OrdinalIgnoreCase),
                    _ => false,
                };
            });
        });
    }

    /// <summary>"color: red; width: 10px !important" as its parts. A ; inside brackets or quotes ends nothing.</summary>
    internal static List<(string Name, string Value, bool Important)> Declarations(string css)
    {
        var found = new List<(string, string, bool)>();
        var start = 0;
        var brackets = 0;
        var quote = '\0';
        for (var i = 0; i <= css.Length; i++)
        {
            var c = i < css.Length ? css[i] : ';';
            if (i < css.Length)
            {
                if (quote != '\0')
                {
                    if (c == quote)
                        quote = '\0';
                    continue;
                }
                if (c is '"' or '\'')
                    quote = c;
                else if (c == '(')
                    brackets++;
                else if (c == ')')
                    brackets--;
                if (c != ';' || brackets > 0)
                    continue;
            }
            var one = css[start..i];
            start = i + 1;
            var colon = one.IndexOf(':');
            if (colon <= 0)
                continue;
            var name = one[..colon].Trim();
            name = name.StartsWith("--", StringComparison.Ordinal) ? name : name.ToLowerInvariant();
            var value = one[(colon + 1)..].Trim();
            var important = value.LastIndexOf('!') is >= 0 and var mark && value[(mark + 1)..].Trim().Equals("important", StringComparison.OrdinalIgnoreCase);
            if (important)
                value = value[..value.LastIndexOf('!')].TrimEnd();
            // Notes to Outlook and to one browser say nothing to the viewer.
            if (value.Length > 0 && !name.StartsWith("mso-", StringComparison.Ordinal) && !name.StartsWith("-webkit-", StringComparison.Ordinal)
                && !name.StartsWith("-moz-", StringComparison.Ordinal) && !name.StartsWith("-ms-", StringComparison.Ordinal))
                found.Add((name, value, important));
        }
        return found;
    }

    // A value in words the viewer knows, or empty when it has none and is better left out.
    private static string Plain(string name, string value, Dictionary<string, string> variables)
    {
        if (name.StartsWith("--", StringComparison.Ordinal))
            return "";
        for (var i = 0; i < 4 && value.Contains("var(", StringComparison.Ordinal); i++)
            value = Variables().Replace(value, m => variables.TryGetValue(m.Groups["name"].Value, out var set) ? set : m.Groups["else"].Value.Trim());
        if (value.Contains("var(", StringComparison.Ordinal) || value.Length > 20_000)
            return "";
        if (value.Equals("initial", StringComparison.OrdinalIgnoreCase) || value.Equals("unset", StringComparison.OrdinalIgnoreCase) || value.Equals("revert", StringComparison.OrdinalIgnoreCase))
            return "";
        if (name.EndsWith("color", StringComparison.Ordinal) && value.Length > 0 && value[0] is '"' or '\'')
            return ""; // color: '#333' says nothing, in a browser either
        if (name == "border-radius" && value.EndsWith("em", StringComparison.OrdinalIgnoreCase) && Pixels(value) is { } radius)
            return Number(radius) + "px";
        // The viewer knows a weight by name only.
        if (name == "font-weight" && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var weight))
            return weight >= 600 ? "bold" : "normal";
        // A picture carried in the mail, or an address, is no place to look for lengths and colours.
        if (value.Contains("url(", StringComparison.OrdinalIgnoreCase))
            return value;
        value = RootSizes().Replace(value, m => Number(double.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) * 16) + "px");
        if (value.Contains("calc(", StringComparison.OrdinalIgnoreCase))
            value = Sums().Replace(value, Sum);
        if (value.Contains("calc(", StringComparison.OrdinalIgnoreCase) || value.Contains("clamp(", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("min(", StringComparison.OrdinalIgnoreCase) || value.StartsWith("max(", StringComparison.OrdinalIgnoreCase))
            return "";
        if (name == "font-size" && value.EndsWith('%') && double.TryParse(value[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var share))
            return Number(share / 100) + "em";
        return OtherColours().Replace(value, m => PlainColour(m.Value));
    }

    // calc(100% - 40px) is the share; the few pixels off it can't be said here.
    private static string Sum(Match m)
    {
        var (a, b) = (double.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture));
        if (m.Groups["ua"].Value != m.Groups["ub"].Value)
            return m.Groups["ua"].Value == "%" ? Number(a) + "%" : Number(b) + "%";
        return Number(m.Groups["op"].Value == "+" ? a + b : a - b) + m.Groups["ua"].Value;
    }

    private static string Number(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);

    /// <summary>A see-through colour, or one given by hue, as the plain colour it makes on white; "transparent" when nothing of it shows.</summary>
    internal static string PlainColour(string colour)
    {
        double red, green, blue, alpha = 1;
        if (colour.StartsWith('#'))
        {
            var hex = colour.Length == 5 ? string.Concat(colour.Skip(1).Select(c => new string(c, 2))) : colour[1..];
            var all = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            (red, green, blue, alpha) = (all >> 24, (all >> 16) & 255, (all >> 8) & 255, (all & 255) / 255.0);
        }
        else
        {
            var inside = colour[(colour.IndexOf('(', StringComparison.Ordinal) + 1)..].TrimEnd(')');
            var values = inside.Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries);
            var numbers = new double[4];
            numbers[3] = 1;
            if (values.Length is < 3 or > 4)
                return colour;
            for (var i = 0; i < values.Length; i++)
            {
                var text = values[i].Replace("deg", "", StringComparison.OrdinalIgnoreCase);
                var percent = text.EndsWith('%');
                if (!double.TryParse(percent ? text[..^1] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
                    return colour;
                if (percent)
                    numbers[i] /= i == 3 ? 100 : colour.StartsWith("hsl", StringComparison.OrdinalIgnoreCase) ? 100 : 100 / 255.0;
            }
            alpha = numbers[3];
            (red, green, blue) = colour.StartsWith("hsl", StringComparison.OrdinalIgnoreCase)
                ? FromHue(numbers[0], numbers[1], numbers[2]) : (numbers[0], numbers[1], numbers[2]);
        }
        alpha = Math.Clamp(alpha, 0, 1);
        if (alpha < 0.02)
            return "transparent";
        int OnWhite(double part) => (int)Math.Round(Math.Clamp(part, 0, 255) * alpha + 255 * (1 - alpha));
        return $"#{OnWhite(red):x2}{OnWhite(green):x2}{OnWhite(blue):x2}";
    }

    private static (double, double, double) FromHue(double hue, double saturation, double light)
    {
        double Part(double n)
        {
            var k = (n + (hue % 360 + 360) % 360 / 30) % 12;
            return 255 * (light - saturation * Math.Min(light, 1 - light) * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)));
        }
        return (Part(0), Part(8), Part(4));
    }

    /// <summary>A length in pixels, or null when it isn't one (a share, "auto", nothing).</summary>
    internal static double? Pixels(string? value)
    {
        if (value is null)
            return null;
        var text = value.Trim();
        var digits = text.Length;
        while (digits > 0 && (char.IsAsciiLetter(text[digits - 1]) || text[digits - 1] == '%'))
            digits--;
        if (!double.TryParse(text[..digits], NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return null;
        return text[digits..].ToLowerInvariant() switch
        {
            "" or "px" => number,
            "em" or "rem" => number * 16,
            "in" or "cm" or "mm" or "pt" or "pc" => MailTidy.Pixels(number, text[digits..]),
            _ => null,
        };
    }

    /// <summary>50 for "50%", or null when it isn't a share.</summary>
    internal static double? Share(string? value) =>
        value?.Trim() is { Length: > 1 } text && text.EndsWith('%')
        && double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var share) ? share : null;
}

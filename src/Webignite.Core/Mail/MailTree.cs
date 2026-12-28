using System.Net;
using System.Text;

namespace Webignite.Core.Mail;

/// <summary>
/// A piece of a mail's HTML: a tag with what is in it, or (when <see cref="Name"/> is empty) words, kept as written.
/// Reads mail as browsers do where it matters: a cell or list item left open ends where the next one starts, and a
/// stray closing tag never closes anything outside the cell it is in.
/// </summary>
internal sealed class MailNode
{
    /// <summary>Mail nested deeper than this is left as it came: following it could run out of room.</summary>
    public const int Deepest = 250;

    /// <summary>The tag in small letters, or empty for words.</summary>
    public string Name { get; set; } = "";

    /// <summary>The words as written, still encoded. Only when <see cref="Name"/> is empty.</summary>
    public string Text { get; init; } = "";

    public List<(string Name, string? Value)> Attributes { get; init; } = [];
    public List<MailNode> Children { get; set; } = [];
    public MailNode? Parent { get; set; }

    /// <summary>Everything the mail says about how this looks, weakest first, so the last of a name counts.</summary>
    public List<(string Name, string Value)> Style { get; set; } = [];

    public bool IsText => Name.Length == 0;
    public bool IsBlank => IsText && string.IsNullOrWhiteSpace(Text);

    public string? Attribute(string name)
    {
        foreach (var (key, value) in Attributes)
            if (key == name)
                return value ?? "";
        return null;
    }

    public void RemoveAttribute(string name) => Attributes.RemoveAll(a => a.Name == name);

    public string? Get(string property)
    {
        for (var i = Style.Count - 1; i >= 0; i--)
            if (Style[i].Name == property)
                return Style[i].Value;
        return null;
    }

    public void Set(string property, string value)
    {
        Style.RemoveAll(d => d.Name == property);
        Style.Add((property, value));
    }

    public void Drop(params ReadOnlySpan<string> properties)
    {
        foreach (var property in properties)
            Style.RemoveAll(d => d.Name == property);
    }

    /// <summary>A plain box with this look and these things in it.</summary>
    public static MailNode Box(IEnumerable<(string, string)> style, params IEnumerable<MailNode> children) =>
        new() { Name = "div", Style = [.. style], Children = [.. children] };

    /// <summary>This box, with what is in it told so.</summary>
    public MailNode Joined()
    {
        foreach (var child in Children)
            child.Parent = this;
        return this;
    }

    private static readonly HashSet<string> NeverHoldsAnything = new(StringComparer.Ordinal)
    {
        "br", "img", "hr", "meta", "input", "link", "col", "area", "base", "wbr", "source", "embed", "param", "track",
    };

    private static readonly HashSet<string> Blocks = new(StringComparer.Ordinal)
    {
        "address", "article", "aside", "blockquote", "center", "dd", "div", "dl", "dt", "fieldset", "figure", "footer",
        "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p", "pre", "section",
        "table", "ul",
    };

    public static bool IsBlockTag(string name) => Blocks.Contains(name);

    /// <summary>The whole mail as a tree, or null when it is nested too deep to follow.</summary>
    public static MailNode? Read(string html)
    {
        var root = new MailNode { Name = "#mail" };
        var open = new List<MailNode> { root };
        var at = 0;
        void Words(int from, int to)
        {
            if (to > from)
                Add(new MailNode { Text = html[from..to] });
        }
        void Add(MailNode node)
        {
            node.Parent = open[^1];
            open[^1].Children.Add(node);
        }
        while (at < html.Length)
        {
            var tag = html.IndexOf('<', at);
            if (tag < 0 || tag == html.Length - 1)
            {
                Words(at, html.Length);
                break;
            }
            var next = html[tag + 1];
            if (next is '!' or '?')
            {
                Words(at, tag);
                var comment = string.CompareOrdinal(html, tag, "<!--", 0, 4) == 0;
                var end = html.IndexOf(comment ? "-->" : ">", tag + 2, StringComparison.Ordinal);
                at = end < 0 ? html.Length : end + (comment ? 3 : 1);
                continue;
            }
            var closing = next == '/';
            var name = tag + (closing ? 2 : 1);
            if (name >= html.Length || !char.IsAsciiLetter(html[name]))
            {
                // A "<" that starts no tag ("a < b") is a word like any other.
                Words(at, tag);
                Add(new MailNode { Text = "&lt;" });
                at = tag + 1;
                continue;
            }
            Words(at, tag);
            var stop = name;
            while (stop < html.Length && !char.IsWhiteSpace(html[stop]) && html[stop] is not ('>' or '/'))
                stop++;
            var called = html[name..stop].ToLowerInvariant();
            var attributes = ReadAttributes(html, ref stop);
            at = stop;
            if (closing)
            {
                Close(open, called);
                continue;
            }
            MakeRoom(open, called);
            var node = new MailNode { Name = called, Attributes = attributes };
            Add(node);
            if (called is "style" or "title" or "textarea" or "xmp")
            {
                var end = html.IndexOf("</" + called, at, StringComparison.OrdinalIgnoreCase);
                var words = html[at..(end < 0 ? html.Length : end)];
                node.Children.Add(new MailNode { Text = words, Parent = node });
                var after = end < 0 ? -1 : html.IndexOf('>', end);
                at = after < 0 ? html.Length : after + 1;
            }
            else if (!NeverHoldsAnything.Contains(called))
            {
                open.Add(node);
                if (open.Count > Deepest)
                    return null;
            }
        }
        return root;
    }

    private static List<(string, string?)> ReadAttributes(string html, ref int at)
    {
        var found = new List<(string, string?)>();
        while (at < html.Length && html[at] != '>')
        {
            if (char.IsWhiteSpace(html[at]) || html[at] is '/' or '=' or '"' or '\'')
            {
                at++;
                continue;
            }
            var start = at;
            while (at < html.Length && !char.IsWhiteSpace(html[at]) && html[at] is not ('=' or '>' or '/'))
                at++;
            var name = html[start..at].ToLowerInvariant();
            while (at < html.Length && char.IsWhiteSpace(html[at]))
                at++;
            string? value = null;
            if (at < html.Length && html[at] == '=')
            {
                at++;
                while (at < html.Length && char.IsWhiteSpace(html[at]))
                    at++;
                if (at < html.Length && html[at] is '"' or '\'')
                {
                    var end = html.IndexOf(html[at], at + 1);
                    if (end < 0)
                        end = html.Length;
                    value = html[(at + 1)..end];
                    at = Math.Min(html.Length, end + 1);
                }
                else
                {
                    start = at;
                    while (at < html.Length && !char.IsWhiteSpace(html[at]) && html[at] != '>')
                        at++;
                    value = html[start..at];
                }
            }
            // Written twice, the first counts, as in browsers.
            if (!found.Exists(a => a.Item1 == name))
                found.Add((name, value));
        }
        if (at < html.Length)
            at++;
        return found;
    }

    private static void Close(List<MailNode> open, string name)
    {
        for (var i = open.Count - 1; i > 0; i--)
        {
            if (open[i].Name == name)
            {
                open.RemoveRange(i, open.Count - i);
                return;
            }
            if (open[i].Name is "td" or "th" && name is not ("tr" or "table" or "tbody" or "thead" or "tfoot"))
                return;
            if (open[i].Name == "table")
                return;
        }
    }

    // Ends what a new tag can't sit inside: the cell before this cell, the paragraph before this block.
    private static void MakeRoom(List<MailNode> open, string name)
    {
        string[] ends = name switch
        {
            "td" or "th" => ["td", "th"],
            "tr" => ["td", "th", "tr"],
            "tbody" or "thead" or "tfoot" => ["td", "th", "tr", "tbody", "thead", "tfoot"],
            "li" => ["li"],
            "dt" or "dd" => ["dt", "dd"],
            _ when Blocks.Contains(name) => ["p"],
            _ => [],
        };
        if (ends.Length == 0)
            return;
        var from = -1;
        for (var i = open.Count - 1; i > 0; i--)
        {
            var at = open[i].Name;
            if (Array.IndexOf(ends, at) >= 0)
                from = i;
            else if (at == "table" || (at is "td" or "th" or "ul" or "ol" or "dl") || (name is "li" or "dt" or "dd" && Blocks.Contains(at) && at != "p"))
                break;
        }
        if (from > 0)
            open.RemoveRange(from, open.Count - from);
    }

    /// <summary>The tree as HTML again.</summary>
    public string Write()
    {
        var builder = new StringBuilder();
        foreach (var child in Children)
            child.Write(builder);
        return builder.ToString();
    }

    private void Write(StringBuilder to)
    {
        if (IsText)
        {
            to.Append(Text);
            return;
        }
        to.Append('<').Append(Name);
        foreach (var (name, value) in Attributes)
        {
            if (name == "style")
                continue;
            to.Append(' ').Append(name);
            if (value is not null)
                to.Append("=\"").Append(value.Replace("\"", "&quot;", StringComparison.Ordinal)).Append('"');
        }
        if (Style.Count > 0)
            to.Append(" style=\"").Append(WebUtility.HtmlEncode(string.Join(";", Style.Select(d => d.Name + ":" + d.Value)).Replace('"', '\'')).Replace("&#39;", "'", StringComparison.Ordinal)).Append('"');
        to.Append('>');
        if (NeverHoldsAnything.Contains(Name))
            return;
        foreach (var child in Children)
            child.Write(to);
        to.Append("</").Append(Name).Append('>');
    }
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace Webignite.Core.Mail;

/// <summary>
/// Rebuilds how a mail is laid out into what the app's viewer draws. Mail builders (MJML, BEE, Unlayer, Mailchimp) put
/// their words in boxes that stand side by side, boxes dressed as tables, and cards held to a width in the middle.
/// The viewer draws none of those: the words fell on top of each other, or the mail was blank. Rows and cells it does
/// draw, so that is what they become:
/// - a box shown as a table gets the row its cells were missing;
/// - boxes beside each other (inline-block, float, flex, tables with align) become the cells of a row, a new row
///   starting where the width is used up;
/// - a box with a widest width, or centred by its margins, becomes a table that takes the room up to that width;
/// - what a browser hides (the preview line at the top) goes, as the viewer drew it in full.
/// </summary>
internal static partial class MailBoxes
{
    // What is known on the way down: how words line up, whether boxes are centred too, how wide it is here, whether
    // words are too small to see, whether this sits straight in a cell that centres what is in it, and whether the room
    // here is set rather than as wide as what is in it.
    private readonly record struct Place(string Align, bool CentreBoxes, double Width, bool Unseen, bool CentringCell, bool Solid = true);

    private static readonly string[] NewerBlocks =
        ["section", "header", "footer", "main", "article", "nav", "aside", "figure", "figcaption", "address", "details", "summary", "fieldset", "center"];

    /// <summary>The mail with its looks worked out and its boxes rebuilt; as it came when it is nested too deep to follow.</summary>
    public static string Arrange(string html)
    {
        try
        {
            if (!html.Contains('<', StringComparison.Ordinal) || MailNode.Read(html) is not { } root)
                return html;
            MailCss.Apply(root);
            Arrange(root, new Place("left", false, MailCss.PaneWidth, false, false));
            return root.Write();
        }
        catch (Exception e) when (e is ArgumentException or FormatException or IndexOutOfRangeException or InvalidOperationException or OverflowException)
        {
            // A mail written in a way nobody thought of still has to open.
            return html;
        }
    }

    private static void Arrange(MailNode node, Place place)
    {
        var kept = new List<MailNode>();
        foreach (var child in node.Children)
        {
            if (child.IsText)
            {
                // Words a pixel high or less are there to be missed; the viewer drew them at full size.
                if (!place.Unseen || child.IsBlank)
                    kept.AddRange(place.Unseen ? [new MailNode { Text = " " }] : LongWords(child));
                continue;
            }
            if (Hidden(child))
                continue;
            if (Array.IndexOf(NewerBlocks, child.Name) >= 0)
            {
                if (child.Name == "center")
                    child.Attributes.Add(("align", "center"));
                child.Name = "div";
            }
            kept.Add(child);
        }

        var display = Display(node);
        if (display is "flex" or "inline-flex" && !IsPart(node) && node.Name != "table")
        {
            var row = !(node.Get("flex-direction") ?? node.Get("flex-flow") ?? "").Contains("column", StringComparison.OrdinalIgnoreCase);
            node.Set("display", "block");
            if (row)
                kept = Rows([.. kept.Where(c => !c.IsBlank)], place, node.Get("justify-content") ?? "", flex: true);
        }
        else if (display is "table" or "inline-table" && node.Name != "table")
        {
            kept = TableRows(kept);
            node.Set("display", "table");
        }
        else if (display == "grid")
            node.Set("display", "block");
        else if (node.Name is not ("table" or "tbody" or "thead" or "tfoot" or "tr") && display is not ("table-row" or "table-row-group"))
            kept = SideBySide(kept, place);

        node.Children = [];
        var alone = kept.Count(c => !c.IsBlank) == 1;
        foreach (var child in kept)
        {
            if (child.IsText)
            {
                node.Children.Add(child);
                continue;
            }
            child.Parent = node;
            Borders(child);
            // The only cell in its row is as high as what is in it, so there is no middle to stand in. The viewer moved
            // its words down all the same, once for each table around it, and buttons were cut off at the bottom.
            if (alone && Display(child) == "table-cell" && (child.Get("height") ?? child.Attribute("height") ?? node.Get("height") ?? node.Attribute("height")) is null)
            {
                child.RemoveAttribute("valign");
                child.Set("vertical-align", "top");
            }
            var centring = place.CentringCell;
            Arrange(child, Inside(child, place, alone));
            node.Children.AddRange(Framed(child, place with { CentringCell = centring }));
        }
    }

    // A word longer than this (a web address, a code) may be broken anywhere, or it pushes its table off the side.
    [GeneratedRegex(@"(?:&(?!nbsp;|#160;|zwnj;|#8203;)#?\w+;|[^\s&\u00A0\u200B\u200C]){30,}")]
    private static partial Regex LongWord();

    private static List<MailNode> LongWords(MailNode words)
    {
        if (words.Text.Length < 30 || LongWord().Match(words.Text) is { Success: true } whole && whole.Length == words.Text.Length && words.Parent?.Get("word-break") == "break-all")
            return [words];
        var parts = new List<MailNode>();
        var at = 0;
        foreach (Match word in LongWord().Matches(words.Text))
        {
            if (word.Index > at)
                parts.Add(new MailNode { Text = words.Text[at..word.Index] });
            parts.Add(new MailNode { Name = "span", Style = [("word-break", "break-all")], Children = [new MailNode { Text = word.Value }] }.Joined());
            at = word.Index + word.Length;
        }
        if (at < words.Text.Length)
            parts.Add(at == 0 ? words : new MailNode { Text = words.Text[at..] });
        return parts;
    }

    // How things stand inside this tag.
    private static Place Inside(MailNode node, Place place, bool alone)
    {
        var typed = node.Name is "table" or "img" ? null : node.Attribute("align")?.Trim().ToLowerInvariant();
        var said = node.Get("text-align")?.ToLowerInvariant();
        var align = said ?? typed;
        if (align is null or "inherit" or "start")
            align = node.Name == "table" ? WordsIn(node, place) : place.Align;
        var unseen = MailCss.Pixels(node.Get("font-size")) is { } size && !(node.Get("font-size") ?? "").EndsWith("em", StringComparison.OrdinalIgnoreCase)
            ? size <= 1 : place.Unseen;
        var width = place.Width;
        if (Wide(node) is { } own)
            width = Math.Min(width, own);
        else if (MailCss.Share(node.Get("width") ?? node.Attribute("width")) is > 0 and < 100 and var share)
            width = width * share / 100;
        var cell = node.Name is "td" or "th" || Display(node) == "table-cell";
        return new Place(align, said is null && (typed is not null ? typed == "center" : place.CentreBoxes && node.Name != "table"), Math.Max(width, 40), unseen, cell && align == "center", Solid(node, cell, alone, place));
    }

    // How words line up in a table: align="center" around it puts the table in the middle, not the words in it, while
    // a style of text-align goes through to them. That is how browsers have it.
    private static string WordsIn(MailNode table, Place place) =>
        table.Get("text-align")?.ToLowerInvariant() ?? (place.CentreBoxes ? "left" : place.Align);

    private static bool Solid(MailNode node, bool cell, bool alone, Place place)
    {
        var sized = Wide(node) is not null || MailCss.Share(node.Get("width") ?? node.Attribute("width")) is not null;
        if (node.Name == "table" || Display(node) == "table")
            return sized && place.Solid;
        return place.Solid && (!cell || sized || alone);
    }

    // A box or table that has to be held to a width, put in the middle, or both.
    private static IEnumerable<MailNode> Framed(MailNode node, Place place)
    {
        var display = Display(node);
        if (node.Name == "a" && !IsShrunk(node) && node.Children.Exists(HoldsBlock))
            node.Set("display", "block"); // a table in a link vanished unless the link was a block
        if (node.Name == "span" && display == "inline-block" && node.Children.FindAll(c => !c.IsBlank) is [{ Name: "a" } link] && link.Style.Exists(d => d.Name.StartsWith("background", StringComparison.Ordinal)))
            node.Style = [("display", "block")]; // the edge round a button (Stripo): the button itself becomes a table, which a line can't hold
        if (node.Name == "table" || display == "table")
            return FramedTable(node, place);
        if (IsPart(node) || !(MailNode.IsBlockTag(node.Name) || display == "block") || node.Name is "li" or "a" or "img" or "hr" or "table" || display is "inline" or "inline-block")
            return [node];

        var (auto, centre) = Margins(node, place);
        var most = MailCss.Pixels(node.Get("max-width"));
        var width = MailCss.Pixels(node.Get("width"));
        var share = MailCss.Share(node.Get("width"));
        if (node.Get("height") is { } height && height.EndsWith('%'))
            node.Drop("height");
        if (most is null && width is null)
        {
            if (centre && share is > 0 and < 100)
            {
                node.Drop("width", "margin", "margin-left", "margin-right");
                return [Middle(node, share.Value, place)];
            }
            return [node];
        }
        var widest = most is { } m && width is { } w ? Math.Min(m, w) : most ?? width!.Value;
        if (widest < 24)
            return [node];
        // Room and edges are inside the width only when the mail says so.
        if (node.Get("box-sizing") != "border-box")
            widest += Sides(node);
        if (widest >= place.Width && !auto && !centre && width is null)
            return [node]; // held to more than there is: nothing to hold
        var outer = new List<(string, string)> { ("display", "table"), ("width", "100%"), ("max-width", Px(widest)) };
        var (top, bottom) = (Edge(node, "margin", 0), Edge(node, "margin", 2));
        node.Drop("width", "max-width", "min-width", "margin", "margin-left", "margin-right", "margin-top", "margin-bottom", "display", "overflow", "box-sizing", "vertical-align");
        node.Set("display", "table-cell");
        node.Set("vertical-align", "top");
        var held = MailNode.Box(outer, Row(node));
        if (centre)
        {
            if (node.Get("text-align") is null && node.Attribute("align") is null)
                node.Set("text-align", place.Align);
            held = place.CentringCell ? held : Centred(held);
        }
        if (top is not null)
            held.Set("margin-top", top);
        if (bottom is not null)
            held.Set("margin-bottom", bottom);
        return [held];
    }

    private static IEnumerable<MailNode> FramedTable(MailNode node, Place place)
    {
        var typed = node.Attribute("align")?.Trim().ToLowerInvariant();
        var (_, centre) = Margins(node, place);
        centre |= typed == "center";
        if (node.Name == "table")
            node.Drop("display", "float");
        // A table's align says where the table goes; the viewer took it for its words.
        if (typed is "center" or "left" or "right")
        {
            node.RemoveAttribute("align");
            if (typed != "center" && node.Get("text-align") is null)
                node.Set("text-align", place.Align);
        }
        if (MailCss.Share(node.Get("height")) is not null)
            node.Drop("height");
        var wide = node.Get("width") ?? node.Attribute("width");
        var most = MailCss.Pixels(node.Get("max-width"));
        // Without a width of its own a table with a widest width fills up to it only when it is a box dressed as one.
        centre |= place.CentringCell && place.CentreBoxes;
        if (node.Name == "table" && place.CentreBoxes && node.Get("text-align") is null)
            AlignWords(node, "left");
        if (!centre || (MailCss.Share(wide) is >= 100 && most is null))
            return [node];
        if (MailCss.Share(wide) is > 0 and < 100 and var share && most is null)
        {
            node.Drop("width", "margin", "margin-left", "margin-right");
            node.RemoveAttribute("width");
            node.Set("width", "100%");
            return [Middle(node, share, place)];
        }
        // The viewer puts a table in the middle when it takes a share of the room, never when its width is a number.
        if (!place.CentringCell || place.Solid)
            Give(node);
        AlignWords(node, WordsIn(node, place));
        node.Drop("text-align");
        if (place.CentringCell)
            return [node];
        var (top, bottom) = (Edge(node, "margin", 0), Edge(node, "margin", 2));
        node.Drop("margin", "margin-left", "margin-right", "margin-top", "margin-bottom");
        var held = Centred(node);
        if (top is not null)
            held.Set("margin-top", top);
        if (bottom is not null)
            held.Set("margin-bottom", bottom);
        return [held];
    }

    // A width in pixels as "the room there is, up to that".
    private static void Give(MailNode table)
    {
        if (MailCss.Pixels(table.Get("width") ?? table.Attribute("width")) is not { } width || width < 1)
            return;
        var most = MailCss.Pixels(table.Get("max-width")) is { } said ? Math.Min(said, width) : width;
        table.RemoveAttribute("width");
        table.Set("width", "100%");
        table.Set("max-width", Px(most));
    }

    // The viewer draws a table with joined borders a little too wide, so the mail could be scrolled sideways by a hair.
    // Where no cell has a border, joined borders look the same as no room between the cells.
    private static void Borders(MailNode node)
    {
        if (node.Name != "table")
            node.Drop("border-collapse");
        else if (node.Get("border-collapse")?.Trim().Equals("collapse", StringComparison.OrdinalIgnoreCase) != true)
        {
            // A table says so for itself, where the viewer let it follow the table around it.
            node.Drop("border-collapse");
            for (var up = node.Parent; up is not null; up = up.Parent)
                if (up.Get("border-collapse") == "collapse")
                {
                    node.Set("border-collapse", "separate");
                    break;
                }
        }
        else if (node.Attribute("border") is null or "" or "0" && !CellsHaveBorders(node))
        {
            node.Set("border-collapse", "separate");
            node.Set("border-spacing", "0");
            node.RemoveAttribute("cellspacing");
        }
        else
            node.Set("border-collapse", "collapse");
    }

    private static bool CellsHaveBorders(MailNode node) => node.Children.Exists(c => !c.IsText && (IsPart(c)
        && (c.Style.Exists(d => d.Name.StartsWith("border", StringComparison.Ordinal) && d.Name is not ("border-collapse" or "border-spacing" or "border-radius")
            && d.Value.Trim() is not ("0" or "0px" or "none")) || CellsHaveBorders(c))));

    // Says on each cell how its words line up. The viewer goes by the table's own word on it to place the table, so a
    // table with words to the left can only stand in the middle when its cells say so instead.
    private static void AlignWords(MailNode table, string align)
    {
        foreach (var child in table.Children)
        {
            if (child.IsText || child.Get("text-align") is not null || child.Attribute("align") is not null)
                continue;
            if (Display(child) == "table-cell")
                child.Set("text-align", align);
            else if (IsPart(child))
                AlignWords(child, align);
        }
    }

    private static MailNode Row(params IEnumerable<MailNode> cells) => MailNode.Box([("display", "table-row")], cells);

    private static MailNode Cell(string? width, params IEnumerable<MailNode> children)
    {
        var cell = MailNode.Box([("display", "table-cell"), ("vertical-align", "top")], children);
        if (width is not null)
            cell.Set("width", width);
        return cell;
    }

    private static MailNode Table(params IEnumerable<MailNode> rows) =>
        MailNode.Box([("display", "table"), ("width", "100%")], rows);

    private static MailNode Centred(MailNode node)
    {
        var cell = Cell(null, node);
        cell.Set("text-align", "center");
        return Table(Row(cell));
    }

    // The middle share of a row, with what is left over on either side. The viewer only centres what has a set width.
    private static MailNode Middle(MailNode node, double share, Place place)
    {
        var side = Percent((100 - share) / 2);
        var middle = Cell(Percent(share), node);
        middle.Set("text-align", place.Align);
        return Table(Row(Cell(side), middle, Cell(side)));
    }

    // The rows of a box shown as a table, with the row its cells were missing.
    private static List<MailNode> TableRows(List<MailNode> children)
    {
        var rows = new List<MailNode>();
        var loose = new List<MailNode>();
        void End()
        {
            if (loose.Exists(c => !c.IsBlank))
                rows.Add(Row(Cells(loose)));
            loose = [];
        }
        foreach (var child in children)
        {
            if (!child.IsText && Display(child) is "table-row" or "table-row-group" or "table-header-group" or "table-footer-group")
            {
                End();
                rows.Add(child);
            }
            else
                loose.Add(child);
        }
        End();
        return rows;
    }

    private static List<MailNode> Cells(List<MailNode> children)
    {
        var cells = new List<MailNode>();
        MailNode? between = null;
        foreach (var child in children)
        {
            if (!child.IsText && Display(child) == "table-cell")
            {
                cells.Add(child);
                between = null;
            }
            else if (between is not null)
                between.Children.Add(child);
            else if (!child.IsBlank)
                cells.Add(between = Cell(null, child));
        }
        // A builder writes a cell's width as the least and most it may be; the larger of the two is what shows.
        var widths = cells.ConvertAll(c => MailCss.Pixels(c.Get("width")) ?? (MailCss.Share(c.Get("width")) is null ? Larger(c) : null));
        var together = widths.Sum(w => w ?? 0);
        for (var i = 0; i < cells.Count; i++)
        {
            cells[i].Drop("min-width", "max-width", "float", "height");
            if (cells.Count == 1)
                cells[i].Drop("width");
            else if (widths[i] is { } width)
                // Cells made for a browser's width share the pane's, or the last would run off the side.
                cells[i].Set("width", widths.TrueForAll(w => w is not null) || together >= MailTidy.WideFrom ? Percent(width / Math.Max(together, 1) * 100) : Px(width));
        }
        return cells;
    }

    private static double? Larger(MailNode cell)
    {
        var (least, most) = (MailCss.Pixels(cell.Get("min-width")), MailCss.Pixels(cell.Get("max-width")));
        return least is null && most is null ? null : Math.Max(least ?? 0, most ?? 0);
    }

    // Finds boxes standing beside each other among these, and cells with no table around them.
    private static List<MailNode> SideBySide(List<MailNode> children, Place place)
    {
        if (!children.Exists(c => !c.IsText && (Beside(c) || (Display(c) is "table-cell" or "table-row" && c.Name is not ("td" or "th" or "tr")))))
            return children;
        var done = new List<MailNode>();
        for (var i = 0; i < children.Count;)
        {
            var child = children[i];
            if (child.IsText || child.Name is "td" or "th" or "tr")
            {
                done.Add(child);
                i++;
                continue;
            }
            Func<MailNode, bool>? fits = Display(child) is "table-cell" or "table-row" ? c => Display(c) is "table-cell" or "table-row"
                : Beside(child) ? Beside : null;
            if (fits is null)
            {
                done.Add(child);
                i++;
                continue;
            }
            var run = new List<MailNode>();
            var end = i;
            for (var j = i; j < children.Count && (children[j].IsBlank || (!children[j].IsText && fits(children[j]))); j++)
                if (!children[j].IsText)
                {
                    run.Add(children[j]);
                    end = j + 1;
                }
            if (fits != Beside)
                done.Add(MailNode.Box([("display", "table")], TableRows(run)));
            // A small box in a line of words stays where it is.
            else if (InALine(children, i - 1, -1) || InALine(children, end, 1))
                done.AddRange(children[i..end]);
            else
                done.AddRange(Rows(run, place, "", flex: false));
            i = end;
        }
        return done;
    }

    private static bool InALine(List<MailNode> children, int at, int step)
    {
        while (at >= 0 && at < children.Count && children[at].IsBlank)
            at += step;
        return at >= 0 && at < children.Count && (children[at].IsText
            || (children[at].Name is not ("br" or "img") && !MailNode.IsBlockTag(children[at].Name) && !HoldsBlock(children[at])));
    }

    // A box that stands next to its neighbour instead of under it.
    private static bool Beside(MailNode node)
    {
        if (node.IsText || node.Name is "td" or "th" or "tr" or "img" or "li" or "a")
            return false;
        if (node.Name != "table" && !MailNode.IsBlockTag(node.Name) && !HoldsBlock(node))
            return false;
        return Display(node) is "inline-block" or "inline-table" or "inline-flex"
            || (node.Get("float") ?? "").ToLowerInvariant() is "left" or "right"
            || (node.Name == "table" && node.Get("float") is null && node.Attribute("align")?.Trim().ToLowerInvariant() is "left" or "right");
    }

    // These boxes as rows of cells, a new row where the width is used up.
    private static List<MailNode> Rows(List<MailNode> run, Place place, string justify, bool flex)
    {
        var rows = new List<List<(MailNode Node, double? Share, double? Pixels)>>();
        double used = 0;
        foreach (var node in run)
        {
            var said = node.IsText ? null : node.Get("width") ?? node.Attribute("width") ?? (flex ? node.Get("flex-basis") : null) ?? OnlyCellsWidth(node);
            var share = MailCss.Share(said);
            var pixels = share is null ? MailCss.Pixels(said) : null;
            if (!node.IsText && MailCss.Pixels(node.Get("max-width")) is { } most)
            {
                // "100%, but no wider than 300" beside its like is a column of 300.
                if (share is null && pixels is null || share is { } s && s / 100 * place.Width > most)
                    (share, pixels) = (null, most);
                else if (pixels > most)
                    pixels = most;
            }
            var takes = share / 100 * place.Width ?? pixels ?? 1;
            if (rows.Count == 0 || (!flex && used + takes > place.Width + 2))
            {
                rows.Add([]);
                used = 0;
            }
            rows[^1].Add((node, share, pixels));
            used += takes;
        }
        return [.. rows.Select(row => AsRow(row, place, justify, flex))];
    }

    // The width of a table that leaves it to its one cell to say (Stripo), taken off that cell so it can give way.
    private static string? OnlyCellsWidth(MailNode node)
    {
        while (node.Name is "table" or "tbody" or "tr")
        {
            if (node.Children.FindAll(c => !c.IsBlank) is not [{ IsText: false } only])
                return null;
            node = only;
        }
        if (node.Name is not ("td" or "th") || (node.Get("width") ?? node.Attribute("width")) is not { } width)
            return null;
        node.Drop("width");
        node.RemoveAttribute("width");
        return width;
    }

    private static MailNode AsRow(List<(MailNode Node, double? Share, double? Pixels)> row, Place place, string justify, bool flex)
    {
        var right = !flex && row.TrueForAll(c => Side(c.Node) == "right");
        // Floats to the right come first in the mail and stand last in the line.
        var ordered = flex ? row : [.. row.Where(c => Side(c.Node) != "right"), .. row.Where(c => Side(c.Node) == "right").Reverse()];
        if (ordered.Count == 1 && !right && !flex)
        {
            var (only, share, _) = ordered[0];
            if (share is >= 100 || (share is null && only.Get("width") is null && only.Attribute("width") is null && only.Name == "div" && Side(only) == "left"))
            {
                Loosen(only, filled: share is not null);
                return only;
            }
        }
        var floats = !flex && row.Exists(c => Side(c.Node) is not null);
        var centre = flex ? justify.Contains("center", StringComparison.OrdinalIgnoreCase) || justify.Contains("around", StringComparison.OrdinalIgnoreCase) || justify.Contains("evenly", StringComparison.OrdinalIgnoreCase)
            : !floats && place.Align == "center";
        // Pushed to the two sides: by flex, or one floated left and one right.
        var apart = flex ? justify.Contains("between", StringComparison.OrdinalIgnoreCase) : !right && row.Exists(c => Side(c.Node) == "right");
        var toRight = right || (flex ? justify.Contains("end", StringComparison.OrdinalIgnoreCase) : !floats && place.Align == "right");
        // A table pushed to the right is drawn outside its cell and lost, so with one the columns share the room instead.
        apart &= !HoldsTable(ordered[^1].Node);
        var allPixels = ordered.TrueForAll(c => c.Pixels is not null);
        var anyShare = ordered.Exists(c => c.Share is not null);
        var noWidths = ordered.TrueForAll(c => c.Pixels is null && c.Share is null);
        var together = ordered.Sum(c => c.Pixels ?? 0);
        var shares = ordered.Sum(c => c.Share ?? (c.Pixels ?? 0) / place.Width * 100);

        var cells = new List<MailNode>();
        foreach (var (node, share, pixels) in ordered)
        {
            var width = allPixels ? Percent(pixels!.Value / Math.Max(together, 1) * 100)
                : share is { } s ? Percent(s) : pixels is { } p ? anyShare ? Percent(p / place.Width * 100) : Px(p) : null;
            var cell = Cell(width, node);
            if (!node.IsText)
            {
                if (node.Get("vertical-align") is ("middle" or "bottom") and var stands)
                    cell.Set("vertical-align", stands);
                Loosen(node, filled: (pixels ?? share) is not null);
            }
            if (centre || toRight)
                cell.Set("text-align", place.Align);
            cells.Add(cell);
        }
        if (apart && cells.Count > 1 && ordered[^1] is { Share: null, Pixels: null })
            cells[^1].Set("text-align", "right");

        if (!anyShare && !apart && (noWidths || allPixels))
        {
            // Only as wide as what is in them, or as their widths together: shares of a table held to a width come
            // out wrong in the viewer, so a table held to it goes around the one that is shared out.
            var table = MailNode.Box([("display", "table")], Row(cells));
            if (allPixels)
            {
                table.Set("width", "100%");
                var inside = Cell(null, table);
                inside.Set("text-align", place.Align);
                table = MailNode.Box([("display", "table"), ("width", "100%"), ("max-width", Px(together))], Row(inside));
            }
            else if (flex && !centre && !toRight)
                table.Set("width", "100%");
            if (centre && !place.CentringCell)
                return Centred(table);
            if (toRight)
                return Table(Row(Cell(Percent(Math.Clamp(100 - together / place.Width * 100, 0, 95))), Cell(null, table)));
            return table;
        }
        if (anyShare && shares < 98)
        {
            var spare = 100 - shares;
            if (centre || toRight)
                cells.Insert(0, Cell(Percent(centre ? spare / 2 : spare)));
            if (!toRight && ordered.TrueForAll(c => c.Share is not null || c.Pixels is not null))
                cells.Insert(floats && Side(ordered[^1].Node) == "right" ? cells.Count - 1 : cells.Count, Cell(Percent(centre ? spare / 2 : spare)));
        }
        return Table(Row(cells));
    }

    // Takes off what stood a box beside others, now that its cell does that.
    private static void Loosen(MailNode node, bool filled)
    {
        if (Display(node) is "inline-block" or "inline-table" or "inline-flex")
        {
            if (node.Name == "table" || Display(node) == "inline-block")
                node.Drop("display");
            else
                node.Set("display", Display(node) == "inline-table" ? "table" : "flex");
            if (node.Name != "table" && node.Get("display") is null)
                node.Set("display", "block");
        }
        node.Drop("float", "min-width", "vertical-align", "flex", "flex-basis", "width", "max-width");
        node.RemoveAttribute("width");
        if (node.Name == "table")
        {
            if (node.Attribute("align")?.Trim().ToLowerInvariant() is "left" or "right")
                node.RemoveAttribute("align");
            if (filled)
                node.Set("width", "100%");
        }
    }

    private static string? Side(MailNode node)
    {
        if (node.IsText)
            return null;
        var side = (node.Get("float") ?? (node.Name == "table" ? node.Attribute("align") : null))?.Trim().ToLowerInvariant();
        return side is "left" or "right" ? side : null;
    }

    private static string Display(MailNode node)
    {
        var display = node.Get("display")?.Trim().ToLowerInvariant();
        // A real table's own parts stay what they are: "display:block" on a cell is for a phone's screen.
        if (node.Name is "td" or "th")
            return "table-cell";
        return display ?? "";
    }

    // A real table's cells and rows, which can't be taken out of it, and what already is one.
    private static bool IsPart(MailNode node) =>
        node.Name is "td" or "th" or "tr" or "tbody" or "thead" or "tfoot" or "#mail" or "body" or "html"
        || Display(node) is "table-cell" or "table-row" or "table-row-group" or "table-header-group" or "table-footer-group";

    private static bool IsShrunk(MailNode node) => Display(node) is "inline-block" or "block" && !node.Children.Exists(HoldsBlock);

    private static bool HoldsTable(MailNode node) => node.Name == "table" || Display(node) == "table" || node.Children.Exists(HoldsTable);

    private static bool HoldsBlock(MailNode node) =>
        !node.IsText && (MailNode.IsBlockTag(node.Name) || Display(node) is "table" or "block" && node.Name != "img" || node.Children.Exists(HoldsBlock));

    private static bool Hidden(MailNode node)
    {
        if (node.Get("display")?.Trim().Equals("none", StringComparison.OrdinalIgnoreCase) == true)
            return true;
        if (node.Name is "td" or "th" or "tr" or "img")
            return false;
        if (node.Get("opacity") is { } seen && MailCss.Pixels(seen) == 0)
            return true;
        return node.Get("overflow")?.Contains("hidden", StringComparison.OrdinalIgnoreCase) == true
            && (MailCss.Pixels(node.Get("max-height")) <= 1 || MailCss.Pixels(node.Get("height")) == 0 || MailCss.Pixels(node.Get("max-width")) <= 1);
    }

    // Whether its margins put it in the middle, and whether it ends up there, by them or by what it sits in.
    private static (bool Auto, bool Centre) Margins(MailNode node, Place place)
    {
        var auto = Edge(node, "margin", 1) == "auto" && Edge(node, "margin", 3) == "auto";
        return (auto, auto || (place.CentreBoxes && Edge(node, "margin", 3) is null or "0" or "0px"));
    }

    // One side (0 top, 1 right, 2 bottom, 3 left) of a margin or padding, however it was written; the last word on it counts.
    private static string? Edge(MailNode node, string name, int side)
    {
        string[] sides = ["-top", "-right", "-bottom", "-left"];
        for (var i = node.Style.Count - 1; i >= 0; i--)
        {
            var (property, value) = node.Style[i];
            if (property == name + sides[side])
                return value.Trim();
            if (property != name)
                continue;
            var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length switch
            {
                0 => null,
                1 => parts[0],
                2 => parts[side % 2],
                3 => parts[side == 3 ? 1 : side],
                _ => parts[side],
            };
        }
        return null;
    }

    // The room and edges a box has at its left and right together.
    private static double Sides(MailNode node)
    {
        double Border(string name) => (node.Get(name) ?? node.Get("border"))?.Split(' ').Select(MailCss.Pixels).FirstOrDefault(p => p is not null) ?? 0;
        return Math.Max(0, MailCss.Pixels(Edge(node, "padding", 1)) ?? 0) + Math.Max(0, MailCss.Pixels(Edge(node, "padding", 3)) ?? 0)
            + Border("border-left") + Border("border-right");
    }

    private static double? Wide(MailNode node)
    {
        if (node.Name is "img")
            return null;
        var (width, most) = (MailCss.Pixels(node.Get("width") ?? node.Attribute("width")), MailCss.Pixels(node.Get("max-width")));
        return width is null ? most : most is null ? width : Math.Min(width.Value, most.Value);
    }

    private static string Px(double pixels) => Math.Round(pixels).ToString(CultureInfo.InvariantCulture) + "px";

    private static string Percent(double share) => Math.Round(share, 2).ToString(CultureInfo.InvariantCulture) + "%";
}

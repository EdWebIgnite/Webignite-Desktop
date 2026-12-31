using Webignite.Core.Tools;

namespace Webignite.Core.Documents;

/// <summary>
/// Where a block is put: inside a column (<see cref="Block"/> is its place in it), in a new column of a row
/// (<see cref="NewCell"/>), or in a new row of its own (<see cref="NewRow"/>).
/// </summary>
public sealed record DesignSpot(int Row, int Cell = 0, int Block = 0, bool NewCell = false, bool NewRow = false)
{
    public static DesignSpot OwnRow(int row) => new(row, NewRow: true);
    public static DesignSpot OwnColumn(int row, int cell) => new(row, cell, NewCell: true);
}

/// <summary>
/// Every change the design tool makes, each giving a new design. The page always keeps its number, the lines and the
/// totals, and the lines always have a row to themselves, as they run over pages.
/// </summary>
public static class DesignEditing
{
    public const int MostColumns = 4;
    private const double LeastShare = 0.08;

    /// <summary>What a quote or invoice can't do without. The number also carries Draft, PAID and VOID.</summary>
    public static bool IsNeeded(DesignBlockKind kind) => kind is DesignBlockKind.Number or DesignBlockKind.Lines or DesignBlockKind.Totals;

    /// <summary>Words, lines and spaces can be put on the page as often as wanted; the rest once.</summary>
    public static bool CanRepeat(DesignBlockKind kind) => kind is DesignBlockKind.Text or DesignBlockKind.Divider or DesignBlockKind.Space;

    public static string Label(DesignBlockKind kind) => kind switch
    {
        DesignBlockKind.Logo => "Logo",
        DesignBlockKind.Title => "Title",
        DesignBlockKind.Number => "Number",
        DesignBlockKind.From => "Your details",
        DesignBlockKind.To => "Client",
        DesignBlockKind.Facts => "Dates and reference",
        DesignBlockKind.Lines => "Lines",
        DesignBlockKind.Totals => "Totals",
        DesignBlockKind.Bank => "Banking details",
        DesignBlockKind.PayButton => "Pay now button",
        DesignBlockKind.Notes => "Notes",
        DesignBlockKind.Terms => "Terms",
        DesignBlockKind.Text => "Your own words",
        DesignBlockKind.Divider => "Line across",
        _ => "Space",
    };

    public static string Label(DesignColumnKind kind) => kind switch
    {
        DesignColumnKind.Index => "Line number",
        DesignColumnKind.Item => "Item",
        DesignColumnKind.Description => "Description",
        DesignColumnKind.Quantity => "Quantity",
        DesignColumnKind.Price => "Price",
        DesignColumnKind.Discount => "Discount",
        _ => "Amount",
    };

    /// <summary>The small heading a block has unless it is given another; empty for the ones without.</summary>
    public static string UsualHeading(DesignBlockKind kind) => kind switch
    {
        DesignBlockKind.From => "FROM",
        DesignBlockKind.To => "TO",
        DesignBlockKind.Bank => "HOW TO PAY",
        DesignBlockKind.Notes => "NOTES",
        DesignBlockKind.Terms => "TERMS",
        _ => "",
    };

    public static string UsualHeading(DesignColumnKind kind) => kind switch
    {
        DesignColumnKind.Index => "NO.",
        DesignColumnKind.Quantity => "QTY",
        _ => Label(kind).ToUpperInvariant(),
    };

    /// <summary>What can still be added: what isn't on the page yet, and what can be there more than once.</summary>
    public static IReadOnlyList<DesignBlockKind> CanAdd(DocumentDesign design, DocumentKind kind) =>
        [.. Enum.GetValues<DesignBlockKind>().Where(k => (CanRepeat(k) || !design.Has(k)) && !(kind == DocumentKind.Quote && k == DesignBlockKind.PayButton))];

    /// <summary>What a client may miss on it, in plain words: said beside the design, never stopping a save.</summary>
    public static IReadOnlyList<string> Missing(DocumentDesign design, DocumentKind kind)
    {
        var said = new List<string>();
        if (!design.Has(DesignBlockKind.To))
            said.Add("The client's name isn't on it.");
        if (!design.Has(DesignBlockKind.From))
            said.Add("Your business details aren't on it. A tax invoice needs them.");
        if (!design.Has(DesignBlockKind.Facts))
            said.Add(kind == DocumentKind.Quote ? "The date and how long it's valid aren't on it." : "The date and due date aren't on it.");
        if (kind == DocumentKind.Invoice && !design.Has(DesignBlockKind.Bank))
            said.Add("Your banking details aren't on it.");
        if (!design.Has(DesignBlockKind.Terms))
            said.Add("The terms aren't on it, nor what a discount depends on.");
        return said;
    }

    public static DocumentDesign Add(DocumentDesign design, DesignBlockKind kind, DesignSpot spot, string id) =>
        design.Has(kind) && !CanRepeat(kind) ? design : Put(design, new DesignBlock
        {
            Id = id,
            Kind = kind,
            Text = kind == DesignBlockKind.Text ? "Your own words" : null,
        }, spot);

    /// <summary>Moves a block. The column it leaves closes when that was the last thing in it, and so does its row.</summary>
    public static DocumentDesign Move(DocumentDesign design, string id, DesignSpot spot)
    {
        if (design.Block(id) is not { } block || StaysPut(design, id, spot))
            return design;
        // A column with only this in it moves along its own row as it is, so a full row has room for it too.
        if (spot.NewCell && spot.Row >= 0 && spot.Row < design.Rows.Count && design.Rows[spot.Row] is var full && full.Cells.Count >= MostColumns
            && full.Cells.ToList().FindIndex(c => c.Blocks.Count == 1 && c.Blocks[0].Id == id) is >= 0 and var from)
        {
            var cells = full.Cells.ToList();
            var to = Math.Clamp(spot.Cell, 0, cells.Count);
            cells.Insert(to, cells[from]);
            cells.RemoveAt(to <= from ? from + 1 : from);
            return ChangeRow(design, full.Id, r => r with { Cells = cells });
        }
        // The copy goes in first, under another id, so the spot still means what it did when it was picked.
        const string Moving = "moving";
        var put = Put(design, block with { Id = Moving }, spot);
        return ReferenceEquals(put, design) ? design : Change(Take(put, id), Moving, b => b with { Id = id });
    }

    public static DocumentDesign Remove(DocumentDesign design, string id) =>
        design.Block(id) is { } block && !IsNeeded(block.Kind) ? Take(design, id) : design;

    public static DocumentDesign Change(DocumentDesign design, string id, Func<DesignBlock, DesignBlock> change) =>
        design with
        {
            Rows = [.. design.Rows.Select(r => r.Cells.Any(c => c.Blocks.Any(b => b.Id == id))
                ? r with { Cells = [.. r.Cells.Select(c => c with { Blocks = [.. c.Blocks.Select(b => b.Id == id ? change(b) : b)] })] }
                : r)],
        };

    public static DocumentDesign ChangeRow(DocumentDesign design, string rowId, Func<DesignRow, DesignRow> change) =>
        design with { Rows = [.. design.Rows.Select(r => r.Id == rowId ? change(r) : r)] };

    /// <summary>Moves a whole row up or down past its neighbour.</summary>
    public static DocumentDesign MoveRow(DocumentDesign design, string rowId, int by)
    {
        var rows = design.Rows.ToList();
        var at = rows.FindIndex(r => r.Id == rowId);
        var to = at + by;
        if (at < 0 || to < 0 || to >= rows.Count)
            return design;
        (rows[at], rows[to]) = (rows[to], rows[at]);
        return design with { Rows = rows };
    }

    /// <summary>
    /// Drags the edge between a column and the next one: <paramref name="share"/> is how much of the two the first
    /// takes, from 0 to 1. The other columns stay as they are.
    /// </summary>
    public static DocumentDesign Resize(DocumentDesign design, string rowId, int cell, double share) =>
        ChangeRow(design, rowId, row =>
        {
            if (cell < 0 || cell + 1 >= row.Cells.Count)
                return row;
            var (first, second) = Split([.. row.Cells.Select(c => c.Share)], cell, share);
            return row with { Cells = [.. row.Cells.Select((c, i) => i == cell ? c with { Share = first } : i == cell + 1 ? c with { Share = second } : c)] };
        });

    /// <summary>The same for two columns of the table of lines.</summary>
    public static DocumentDesign ResizeColumn(DocumentDesign design, int column, double share)
    {
        var columns = design.Table.Columns;
        if (column < 0 || column + 1 >= columns.Count)
            return design;
        var (first, second) = Split([.. columns.Select(c => c.Share)], column, share);
        return design with { Table = design.Table with { Columns = [.. columns.Select((c, i) => i == column ? c with { Share = first } : i == column + 1 ? c with { Share = second } : c)] } };
    }

    /// <summary>Shows or hides a column of the table. A shown one goes to its usual place; the last with words in it stays.</summary>
    public static DocumentDesign ShowColumn(DocumentDesign design, DesignColumnKind kind, bool show)
    {
        var columns = design.Table.Columns.ToList();
        var at = columns.FindIndex(c => c.Kind == kind);
        if (show == at >= 0)
            return design;
        if (show)
        {
            var before = columns.FindIndex(c => c.Kind > kind);
            var average = columns.Sum(c => c.Share) / 499;
            var width = kind switch { DesignColumnKind.Index => 28, DesignColumnKind.Item => 110, DesignColumnKind.Description => 220, DesignColumnKind.Quantity or DesignColumnKind.Discount => 56, _ => 88 };
            columns.Insert(before < 0 ? columns.Count : before, new DesignColumn { Kind = kind, Share = width * average });
        }
        else
        {
            if (IsWords(kind) && columns.Count(c => IsWords(c.Kind)) == 1)
                return design;
            columns.RemoveAt(at);
        }
        return design with { Table = design.Table with { Columns = columns } };
    }

    public static bool IsWords(DesignColumnKind kind) => kind is DesignColumnKind.Item or DesignColumnKind.Description;

    public static DocumentDesign MoveColumn(DocumentDesign design, DesignColumnKind kind, int by)
    {
        var columns = design.Table.Columns.ToList();
        var at = columns.FindIndex(c => c.Kind == kind);
        var to = at + by;
        if (at < 0 || to < 0 || to >= columns.Count)
            return design;
        (columns[at], columns[to]) = (columns[to], columns[at]);
        return design with { Table = design.Table with { Columns = columns } };
    }

    public static DocumentDesign ChangeColumn(DocumentDesign design, DesignColumnKind kind, Func<DesignColumn, DesignColumn> change) =>
        design with { Table = design.Table with { Columns = [.. design.Table.Columns.Select(c => c.Kind == kind ? change(c) : c)] } };

    /// <summary>
    /// A design that can always be drawn, whatever was read: what a page can't do without is put back, sizes are kept
    /// within reason, a colour that isn't one falls back, and no two things share an id.
    /// </summary>
    public static DocumentDesign Tidy(DocumentDesign design, DocumentKind kind)
    {
        var usual = new DocumentDesign { Rows = [] };
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var once = new HashSet<DesignBlockKind>();
        string Unique(string? id)
        {
            var name = string.IsNullOrWhiteSpace(id) ? "block" : id;
            for (var n = 2; !ids.Add(name); n++)
                name = id + "-" + n;
            return name;
        }
        var rows = new List<DesignRow>();
        foreach (var row in design.Rows ?? [])
        {
            var cells = (row.Cells ?? []).Take(MostColumns).Select(c => c with
            {
                Share = c.Share is > 0 and < 100_000 ? c.Share : 1,
                Blocks = [.. (c.Blocks ?? []).Where(b => CanRepeat(b.Kind) || once.Add(b.Kind)).Select(b => b with
                {
                    Id = Unique(b.Id),
                    Size = b.Size is { } size ? Math.Clamp(size, 5, 72) : null,
                    Height = b.Height is { } height ? Math.Clamp(height, 2, 300) : null,
                    Colour = Colour(b.Colour),
                })],
            }).ToList();
            if (!cells.Any(c => c.Blocks.Count > 0))
                continue;
            rows.Add(row with { Id = Unique(row.Id), Cells = cells, Fill = Colour(row.Fill), Gap = Math.Clamp(row.Gap, 0, 200) });
        }
        // The lines run over pages, so they never share a row.
        var at = rows.FindIndex(r => r.Cells.Any(c => c.Blocks.Any(b => b.Kind == DesignBlockKind.Lines)));
        if (at >= 0 && rows[at].Cells.Sum(c => c.Blocks.Count) > 1)
        {
            var lines = rows[at].Cells.SelectMany(c => c.Blocks).First(b => b.Kind == DesignBlockKind.Lines);
            rows[at] = rows[at] with { Cells = [.. rows[at].Cells.Select(c => c with { Blocks = [.. c.Blocks.Where(b => b.Id != lines.Id)] })] };
            rows.Insert(at + 1, new DesignRow { Id = Unique("linesrow"), Cells = [new DesignCell { Blocks = [lines] }] });
        }
        var table = design.Table ?? new DesignTable();
        var columns = (table.Columns ?? []).DistinctBy(c => c.Kind).Select(c => c with { Share = c.Share is > 0 and < 100_000 ? c.Share : 1 }).ToList();
        if (!columns.Any(c => IsWords(c.Kind)))
            columns = columns.Count == 0 ? [.. new DesignTable().Columns] : [new DesignColumn { Kind = DesignColumnKind.Description, Share = columns.Sum(c => c.Share) }, .. columns];
        var tidy = design with
        {
            Rows = rows,
            Table = table with { Columns = columns, HeadFill = Colour(table.HeadFill), HeadInk = Colour(table.HeadInk), Stripe = Colour(table.Stripe) },
            Accent = Colour(design.Accent) ?? usual.Accent,
            Ink = Colour(design.Ink) ?? usual.Ink,
            Muted = Colour(design.Muted) ?? usual.Muted,
            Rule = Colour(design.Rule) ?? usual.Rule,
            TotalFill = Colour(design.TotalFill),
            TextSize = Math.Clamp(design.TextSize, 6, 14),
            Margin = Math.Clamp(design.Margin, 18, 90),
        };
        foreach (var block in DesignPresets.Classic(kind).Blocks.Where(b => IsNeeded(b.Kind) && !tidy.Has(b.Kind)))
            tidy = Put(tidy, block with { Id = Unique(block.Id) }, DesignSpot.OwnRow(block.Kind == DesignBlockKind.Number ? 0 : tidy.Rows.Count));
        return tidy;
    }

    /// <summary>
    /// A quote's design made ready for invoices, or the other way round: how to pay comes off for a quote, and goes under
    /// the totals for an invoice.
    /// </summary>
    public static DocumentDesign TurnedInto(DocumentDesign design, DocumentKind kind)
    {
        // A title typed for the other kind ("TAX INVOICE") would name this one wrong, so it says the usual word again.
        string[] others = kind == DocumentKind.Quote ? ["invoice"] : ["quot", "estimate", "proposal"];
        foreach (var title in design.Blocks.Where(b => b.Kind == DesignBlockKind.Title && b.Text is { } text && others.Any(o => text.Contains(o, StringComparison.OrdinalIgnoreCase))).ToList())
            design = Change(design, title.Id, b => b with { Text = null });
        if (kind == DocumentKind.Quote)
        {
            foreach (var block in design.Blocks.Where(b => b.Kind is DesignBlockKind.PayButton or DesignBlockKind.Bank).ToList())
            {
                var row = design.RowOf(block.Id)!.Id;
                design = Take(design, block.Id);
                // What held it in place goes with it.
                if (design.Rows.FirstOrDefault(r => r.Id == row) is { } left && left.Cells.All(c => c.Blocks.All(b => b.Kind == DesignBlockKind.Space)))
                    design = design with { Rows = [.. design.Rows.Where(r => r.Id != row)] };
            }
            return Tidy(design, kind);
        }
        design = Tidy(design, kind);
        int RowWith(DesignBlockKind wanted) => design.Rows.ToList().FindIndex(r => r.Cells.Any(c => c.Blocks.Any(b => b.Kind == wanted)));
        if (!design.Has(DesignBlockKind.Bank))
            design = Add(design, DesignBlockKind.Bank, DesignSpot.OwnRow(RowWith(DesignBlockKind.Totals) + 1), "how-to-pay");
        if (!design.Has(DesignBlockKind.PayButton))
        {
            var row = RowWith(DesignBlockKind.Bank);
            var cells = design.Rows[row].Cells.Count;
            design = Add(design, DesignBlockKind.PayButton, cells < MostColumns ? DesignSpot.OwnColumn(row, cells) : DesignSpot.OwnRow(row + 1), "pay-now");
            design = Change(design, "pay-now", b => b with { Align = DesignAlign.Right });
        }
        return Tidy(design, kind);
    }

    private static string? Colour(string? code) => Colours.Parse(code) is null ? null : code;

    // A block dropped where it already is: its own row with nothing else in it, its own column, or beside itself.
    private static bool StaysPut(DocumentDesign design, string id, DesignSpot spot)
    {
        var row = design.Rows.ToList().FindIndex(r => r.Cells.Any(c => c.Blocks.Any(b => b.Id == id)));
        var cells = design.Rows[row].Cells.ToList();
        var cell = cells.FindIndex(c => c.Blocks.Any(b => b.Id == id));
        var at = cells[cell].Blocks.ToList().FindIndex(b => b.Id == id);
        var aloneInCell = cells[cell].Blocks.Count == 1;
        if (spot.NewRow)
            return aloneInCell && cells.Count == 1 && (spot.Row == row || spot.Row == row + 1);
        if (spot.NewCell)
            return spot.Row == row && aloneInCell && (spot.Cell == cell || spot.Cell == cell + 1);
        return spot.Row == row && spot.Cell == cell && (spot.Block == at || spot.Block == at + 1);
    }

    private static DocumentDesign Put(DocumentDesign design, DesignBlock block, DesignSpot spot)
    {
        var rows = design.Rows.ToList();
        var row = Math.Clamp(spot.Row, 0, rows.Count);
        var alone = block.Kind == DesignBlockKind.Lines || row < rows.Count && !spot.NewRow && rows[row].Cells.Any(c => c.Blocks.Any(b => b.Kind == DesignBlockKind.Lines));
        if (spot.NewRow || alone || row == rows.Count)
        {
            var id = "row-" + block.Id;
            for (var n = 2; rows.Any(r => r.Id == id); n++)
                id = $"row-{block.Id}-{n}";
            rows.Insert(row, new DesignRow { Id = id, Cells = [new DesignCell { Blocks = [block] }] });
            return design with { Rows = rows };
        }
        var cells = rows[row].Cells.ToList();
        if (spot.NewCell)
        {
            if (cells.Count >= MostColumns)
                return design;
            cells.Insert(Math.Clamp(spot.Cell, 0, cells.Count), new DesignCell { Share = cells.Average(c => c.Share), Blocks = [block] });
        }
        else
        {
            var cell = Math.Clamp(spot.Cell, 0, cells.Count - 1);
            var blocks = cells[cell].Blocks.ToList();
            blocks.Insert(Math.Clamp(spot.Block, 0, blocks.Count), block);
            cells[cell] = cells[cell] with { Blocks = blocks };
        }
        rows[row] = rows[row] with { Cells = cells };
        return design with { Rows = rows };
    }

    private static DocumentDesign Take(DocumentDesign design, string id)
    {
        var rows = new List<DesignRow>();
        foreach (var row in design.Rows)
        {
            if (!row.Cells.Any(c => c.Blocks.Any(b => b.Id == id)))
            {
                rows.Add(row);
                continue;
            }
            var cells = new List<DesignCell>();
            foreach (var cell in row.Cells)
            {
                var left = cell.Blocks.Where(b => b.Id != id).ToList();
                // An empty column that was there on purpose, such as the room beside the totals, stays.
                if (left.Count > 0 || cell.Blocks.Count == 0)
                    cells.Add(cell with { Blocks = left });
            }
            if (cells.Any(c => c.Blocks.Count > 0))
                rows.Add(row with { Cells = cells });
        }
        return design with { Rows = rows };
    }

    private static (double First, double Second) Split(double[] shares, int at, double share)
    {
        var both = shares[at] + shares[at + 1];
        var least = Math.Min(both / 2, shares.Sum() * LeastShare);
        var first = Math.Clamp(both * share, least, both - least);
        return (first, both - first);
    }
}

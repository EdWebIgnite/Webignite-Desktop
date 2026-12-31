namespace Webignite.Core.Documents;

/// <summary>A box on a drawn page, in points from the top left of that page.</summary>
public readonly record struct DesignBox(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool Has(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;
}

/// <summary>Where a block was drawn. One that runs over pages has a place on each.</summary>
public sealed record BlockPlace(string Id, int Page, DesignBox Box);

/// <summary>Where a row was drawn, with the left edge and width of each of its columns.</summary>
public sealed record RowPlace(int Row, string Id, int Page, DesignBox Box, IReadOnlyList<(double X, double Width)> Cells);

/// <summary>Where everything was drawn, so the design tool knows what is under the pointer.</summary>
public sealed record DesignPlaces(IReadOnlyList<BlockPlace> Blocks, IReadOnlyList<RowPlace> Rows, IReadOnlyList<(int Page, DesignBox Box)> Tables)
{
    public static DesignPlaces None { get; } = new([], [], []);

    public BlockPlace? BlockAt(int page, double x, double y) => Blocks.LastOrDefault(b => b.Page == page && b.Box.Has(x, y));

    /// <summary>
    /// The edge between two columns under the pointer, of a row or (<c>Row</c> null) of the table of lines, or null.
    /// </summary>
    public (int? Row, int Cell)? EdgeAt(DocumentDesign design, int page, double x, double y, double reach = 4)
    {
        foreach (var (_, table) in Tables.Where(t => t.Page == page && t.Box.Has(x, y)))
        {
            var edges = ColumnEdges(design, table);
            for (var i = 0; i < edges.Count; i++)
                if (Math.Abs(edges[i] - x) <= reach)
                    return (null, i);
        }
        foreach (var row in Rows.Where(r => r.Page == page && r.Box.Has(x, y)))
            for (var i = 0; i + 1 < row.Cells.Count; i++)
                if (Math.Abs(Middle(row, i) - x) <= Math.Max(reach, 6))
                    return (row.Row, i);
        return null;
    }

    /// <summary>Halfway between a column and the next one.</summary>
    public static double Middle(RowPlace row, int cell) => (row.Cells[cell].X + row.Cells[cell].Width + row.Cells[cell + 1].X) / 2;

    /// <summary>The edges between the table's columns, from the left.</summary>
    public static IReadOnlyList<double> ColumnEdges(DocumentDesign design, DesignBox table)
    {
        var all = design.Table.Columns.Sum(c => c.Share);
        var x = table.X;
        var edges = new List<double>();
        foreach (var column in design.Table.Columns.SkipLast(1))
            edges.Add(x += table.Width * column.Share / all);
        return edges;
    }

    /// <summary>
    /// Where a block let go here would land: near a row's top or bottom, or between rows, a row of its own; near the side
    /// of a column, a column of its own; otherwise in the column, above or below what is nearest.
    /// </summary>
    /// <param name="moving">The block being moved, when it is one already on the page.</param>
    public DesignSpot SpotAt(DocumentDesign design, DesignBlockKind dragged, int page, double x, double y, string? moving = null)
    {
        var rows = Rows.Where(r => r.Page == page).OrderBy(r => r.Row).ToList();
        if (rows.Count == 0)
            return DesignSpot.OwnRow(design.Rows.Count);
        var row = rows.FirstOrDefault(r => y >= r.Box.Y && y <= r.Box.Bottom);
        if (row is null)
            return DesignSpot.OwnRow(rows.Where(r => r.Box.Bottom < y).Select(r => r.Row + 1).DefaultIfEmpty(rows[0].Row).Max());
        var isLines = design.Rows[row.Row].Cells.Any(c => c.Blocks.Any(b => b.Kind == DesignBlockKind.Lines));
        if (isLines || dragged == DesignBlockKind.Lines)
            return DesignSpot.OwnRow(y < row.Box.Y + row.Box.Height / 2 ? row.Row : row.Row + 1);
        var edge = Math.Min(7, row.Box.Height / 4);
        if (y < row.Box.Y + edge)
            return DesignSpot.OwnRow(row.Row);
        if (y > row.Box.Bottom - edge)
            return DesignSpot.OwnRow(row.Row + 1);
        var cell = 0;
        while (cell + 1 < row.Cells.Count && x > Middle(row, cell))
            cell++;
        var (left, width) = row.Cells[cell];
        var side = Math.Min(16, width / 5);
        // A full row still has room for a column of its own that only moves along.
        if (row.Cells.Count < DesignEditing.MostColumns || moving is not null && design.Rows[row.Row].Cells.Any(c => c.Blocks.Count == 1 && c.Blocks[0].Id == moving))
        {
            if (x < left + side)
                return DesignSpot.OwnColumn(row.Row, cell);
            if (x > left + width - side)
                return DesignSpot.OwnColumn(row.Row, cell + 1);
        }
        var blocks = design.Rows[row.Row].Cells[cell].Blocks;
        var at = blocks.Count;
        for (var i = 0; i < blocks.Count; i++)
            if (Blocks.FirstOrDefault(b => b.Page == page && b.Id == blocks[i].Id) is { } place && y < place.Box.Y + place.Box.Height / 2)
            {
                at = i;
                break;
            }
        return new DesignSpot(row.Row, cell, at);
    }

    /// <summary>The line to show where a block would land, thin one way or the other.</summary>
    public (int Page, DesignBox Box)? LineFor(DocumentDesign design, DesignSpot spot, int page)
    {
        var rows = Rows.Where(r => r.Page == page).OrderBy(r => r.Row).ToList();
        if (rows.Count == 0)
            return null;
        if (spot.NewRow)
        {
            var below = rows.FirstOrDefault(r => r.Row == spot.Row);
            var above = rows.LastOrDefault(r => r.Row == spot.Row - 1);
            var at = above is not null && below is not null ? (above.Box.Bottom + below.Box.Y) / 2 : below is not null ? below.Box.Y - 4 : (above ?? rows[^1]).Box.Bottom + 4;
            return (page, new DesignBox(rows[0].Box.X, at, rows[0].Box.Width, 0));
        }
        if (rows.FirstOrDefault(r => r.Row == spot.Row) is not { } row)
            return null;
        if (spot.NewCell)
        {
            var x = spot.Cell == 0 ? row.Cells[0].X - 4 : spot.Cell >= row.Cells.Count ? row.Cells[^1].X + row.Cells[^1].Width + 4 : Middle(row, spot.Cell - 1);
            return (page, new DesignBox(x, row.Box.Y, 0, row.Box.Height));
        }
        var (left, width) = row.Cells[spot.Cell];
        var blocks = design.Rows[row.Row].Cells[spot.Cell].Blocks;
        BlockPlace? Of(int i) => i >= 0 && i < blocks.Count ? Blocks.FirstOrDefault(b => b.Page == page && b.Id == blocks[i].Id) : null;
        var line = Of(spot.Block) is { } next ? next.Box.Y - 1 : Of(spot.Block - 1) is { } last ? last.Box.Bottom + 1 : row.Box.Y + 2;
        return (page, new DesignBox(left, line, width, 0));
    }
}

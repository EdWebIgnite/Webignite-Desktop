using System.Globalization;

namespace Webignite.Core.Layout;

/// <summary>
/// One column of a table: a width in pixels, or a share of what the fixed columns leave (a star, as a grid's
/// <c>*</c>), the least it may be dragged to, and whether its heading's divider can be dragged at all.
/// </summary>
public readonly record struct TableColumn(double Size, bool IsStar, double Least, bool CanResize);

/// <summary>
/// How a table's columns share its width, and what dragging a divider in its heading does to them. A table
/// says its columns in a short spec, as a grid's: <c>"150,*,130,=28"</c>. A number is pixels, <c>*</c> or
/// <c>2*</c> a share of the rest, <c>=</c> in front a column that keeps its width (a chevron, a tick), and
/// <c>&gt;90</c> after it the least it may be dragged to. The widths the person drags are saved per table as the
/// same kind of list (<see cref="Save"/>), always in <see cref="CultureInfo.InvariantCulture"/>.
/// </summary>
public static class TableColumns
{
    /// <summary>A share column is never squeezed below this, unless it says otherwise.</summary>
    public const double LeastShare = 120;

    /// <summary>A pixel column can be dragged down to this, or its own width if that is less.</summary>
    public const double LeastFixed = 56;

    public static IReadOnlyList<TableColumn> Parse(string spec)
    {
        var columns = new List<TableColumn>();
        foreach (var raw in spec.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw;
            var canResize = !part.StartsWith('=');
            if (!canResize)
                part = part[1..];
            double? least = null;
            var cut = part.IndexOf('>', StringComparison.Ordinal);
            if (cut >= 0)
            {
                least = Number(part[(cut + 1)..], 0);
                part = part[..cut];
            }
            if (part.EndsWith('*'))
            {
                var weight = part.Length == 1 ? 1 : Number(part[..^1], 1);
                columns.Add(new TableColumn(Math.Max(weight, 0.01), true, least ?? LeastShare, canResize));
            }
            else
            {
                var size = Math.Max(0, Number(part, LeastFixed));
                columns.Add(new TableColumn(size, false, least ?? Math.Min(size, LeastFixed), canResize));
            }
        }
        return columns;
    }

    /// <summary>The narrowest the table can be: each pixel column at its width, each share at its least.</summary>
    public static double LeastWidth(IReadOnlyList<TableColumn> columns) =>
        columns.Sum(c => c.IsStar ? c.Least : Math.Max(c.Size, c.Least));

    /// <summary>
    /// The width of each column in a table <paramref name="room"/> wide. Pixel columns take their width; the
    /// shares split what is left by weight, none below its least (so a narrow table runs past its room rather
    /// than crush a column). With no width to go on (infinite), each share takes its least.
    /// </summary>
    public static double[] Widths(IReadOnlyList<TableColumn> columns, double room)
    {
        var widths = new double[columns.Count];
        var left = room;
        for (var i = 0; i < columns.Count; i++)
            if (!columns[i].IsStar)
            {
                widths[i] = Math.Max(columns[i].Size, columns[i].Least);
                left -= widths[i];
            }
        var open = Enumerable.Range(0, columns.Count).Where(i => columns[i].IsStar).ToList();
        if (double.IsInfinity(room) || double.IsNaN(room))
        {
            foreach (var i in open)
                widths[i] = columns[i].Least;
            return widths;
        }
        // Shares that would come out under their least take it, and the rest is split again among the others.
        while (open.Count > 0)
        {
            var weight = open.Sum(i => columns[i].Size);
            var pinched = open.Where(i => Math.Max(0, left) * columns[i].Size / weight < columns[i].Least).ToList();
            if (pinched.Count == 0)
            {
                foreach (var i in open)
                    widths[i] = Math.Max(0, left) * columns[i].Size / weight;
                break;
            }
            foreach (var i in pinched)
            {
                widths[i] = columns[i].Least;
                left -= widths[i];
                open.Remove(i);
            }
        }
        return widths;
    }

    /// <summary>
    /// The divider at the right of column <paramref name="index"/> dragged so that column is
    /// <paramref name="width"/> wide. A pixel column takes the width and the shares give or take the difference,
    /// never below their least. A share column grows at the expense of the other shares; if it is the only one,
    /// the next pixel column on its right that can change gives way instead, so the divider moves where it was dragged.
    /// </summary>
    public static IReadOnlyList<TableColumn> Resize(IReadOnlyList<TableColumn> columns, int index, double width, double room)
    {
        if (index < 0 || index >= columns.Count || !columns[index].CanResize || double.IsNaN(width))
            return columns;
        var column = columns[index];
        var now = Widths(columns, room);
        width = Math.Max(width, column.Least);
        var result = columns.ToArray();
        var shares = Enumerable.Range(0, columns.Count).Where(i => columns[i].IsStar && i != index).ToList();
        var finite = !double.IsInfinity(room) && !double.IsNaN(room);
        if (!column.IsStar)
        {
            // The shares can give up only what they have above their least.
            if (finite && shares.Count > 0)
                width = Math.Min(width, now[index] + shares.Sum(i => Math.Max(0, now[i] - columns[i].Least)));
            result[index] = column with { Size = Math.Max(width, column.Least) };
            return result;
        }
        if (!finite)
            return columns;
        if (shares.Count > 0)
        {
            var others = shares.Sum(i => now[i]);
            var most = now[index] + others - shares.Sum(i => columns[i].Least);
            width = Math.Min(width, Math.Max(most, column.Least));
            var rest = now[index] + others - width;
            result[index] = column with { Size = Math.Max(width, 0.01) };
            foreach (var i in shares)
                result[i] = columns[i] with { Size = Math.Max(others <= 0 ? 1 : now[i] * rest / others, 0.01) };
            return result;
        }
        // The next column on the right that can change width, past any that keep theirs (a receipt clip, a tick).
        var next = index + 1;
        while (next < columns.Count && !columns[next].IsStar && !columns[next].CanResize)
            next++;
        if (next >= columns.Count || columns[next].IsStar)
            return columns;
        var give = Math.Min(width - now[index], now[next] - columns[next].Least);
        result[next] = columns[next] with { Size = Math.Max(columns[next].Least, now[next] - give) };
        return result;
    }

    /// <summary>
    /// A double-click on the divider: column <paramref name="index"/> made as wide as what is in it
    /// (<paramref name="content"/>, the widest heading or cell, padding included), as far as the rest allows.
    /// </summary>
    public static IReadOnlyList<TableColumn> Fit(IReadOnlyList<TableColumn> columns, int index, double content, double room) =>
        content <= 0 ? columns : Resize(columns, index, Math.Ceiling(content), room);

    /// <summary>The widths as saved: pixels for pixel columns, a weight with <c>*</c> for shares.</summary>
    public static string Save(IReadOnlyList<TableColumn> columns) =>
        string.Join(",", columns.Select(c => c.IsStar
            ? Math.Round(c.Size, 2).ToString("0.##", CultureInfo.InvariantCulture) + "*"
            : Math.Round(c.Size).ToString("0", CultureInfo.InvariantCulture)));

    /// <summary>
    /// The table's columns as its spec says, with the widths the person saved laid over them. Saved widths from
    /// a table with other columns (the page changed since) are let go, so a new column never lands on an old width.
    /// </summary>
    public static IReadOnlyList<TableColumn> Restore(string spec, string? saved)
    {
        var columns = Parse(spec);
        if (string.IsNullOrWhiteSpace(saved))
            return columns;
        var parts = saved.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != columns.Count)
            return columns;
        var result = columns.ToArray();
        for (var i = 0; i < parts.Length; i++)
        {
            var star = parts[i].EndsWith('*');
            if (star != columns[i].IsStar)
                return columns;
            if (!columns[i].CanResize)
                continue;
            var value = Number(star ? parts[i][..^1] : parts[i], double.NaN);
            if (double.IsNaN(value) || value <= 0)
                return columns;
            result[i] = columns[i] with { Size = star ? value : Math.Max(value, columns[i].Least) };
        }
        return result;
    }

    private static double Number(string text, double fallback) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : fallback;
}

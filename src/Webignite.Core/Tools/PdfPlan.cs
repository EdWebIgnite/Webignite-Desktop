using System.Globalization;

namespace Webignite.Core.Tools;

/// <summary>One page of the PDF being put together: which file it comes from, which page, and how far turned.</summary>
/// <param name="Source">The file, as its place in the list of files opened.</param>
/// <param name="Page">The page in that file, from 0.</param>
/// <param name="Turns">Quarter turns to the right on top of how the page already sits, 0 to 3.</param>
public sealed record PdfPage(int Source, int Page, int Turns = 0);

/// <summary>Words or a picture put on a page: filled-in form text, a date, or a signature.</summary>
/// <param name="Page">The page in the finished PDF, from 0.</param>
/// <param name="X">Left edge, as a share of the page's width as shown (0 to 1).</param>
/// <param name="Y">Top edge, as a share of the page's height as shown (0 to 1).</param>
/// <param name="Width">As a share of the width shown; for text, ignored.</param>
/// <param name="Height">As a share of the height shown; for text, the size of the letters.</param>
public sealed record PdfStamp(int Page, double X, double Y, double Width, double Height)
{
    public string? Text { get; init; }

    /// <summary>A picture (the signature): BGRA, four bytes a pixel, top row first.</summary>
    public byte[]? Picture { get; init; }

    public int PictureWidth { get; init; }
    public int PictureHeight { get; init; }

    /// <summary>A black box: what is under it is taken out of the file when it is saved, not only covered.</summary>
    public bool Black { get; init; }
}

/// <summary>Rules for the PDF tools: moving, turning and removing pages, page ranges, and placing on a turned page.</summary>
public static class PdfPlan
{
    public static IReadOnlyList<PdfPage> Move(IReadOnlyList<PdfPage> pages, int from, int to)
    {
        if (from < 0 || from >= pages.Count)
            return pages;
        var list = pages.ToList();
        var page = list[from];
        list.RemoveAt(from);
        list.Insert(Math.Clamp(to, 0, list.Count), page);
        return list;
    }

    /// <summary>Moves several pages (in the order they sit) to land before the page that was at <paramref name="before"/>.</summary>
    public static IReadOnlyList<PdfPage> MoveMany(IReadOnlyList<PdfPage> pages, IReadOnlyCollection<int> picked, int before)
    {
        var moving = pages.Where((_, i) => picked.Contains(i)).ToList();
        var staying = pages.Where((_, i) => !picked.Contains(i)).ToList();
        var at = Math.Clamp(before - picked.Count(i => i < before), 0, staying.Count);
        staying.InsertRange(at, moving);
        return staying;
    }

    public static IReadOnlyList<PdfPage> Turn(IReadOnlyList<PdfPage> pages, IReadOnlyCollection<int> picked, int quarterTurns) =>
        [.. pages.Select((p, i) => picked.Contains(i) ? p with { Turns = ((p.Turns + quarterTurns) % 4 + 4) % 4 } : p)];

    public static IReadOnlyList<PdfPage> Remove(IReadOnlyList<PdfPage> pages, IReadOnlyCollection<int> picked) =>
        [.. pages.Where((_, i) => !picked.Contains(i))];

    /// <summary>
    /// What was put on the pages, once the pages are these (each a page's place before): words and signatures stay with
    /// their own page wherever it goes, and leave with a page that is left out.
    /// </summary>
    public static IReadOnlyList<PdfStamp> Follow(IReadOnlyList<PdfStamp> stamps, IReadOnlyList<int> pages) =>
        [.. pages.SelectMany((was, now) => stamps.Where(s => s.Page == was).Select(s => s with { Page = now }))];

    /// <summary>
    /// The black boxes on pages turned by so many quarters turn with them, so they stay over what they hide. Words and
    /// signatures keep their place on the page as shown.
    /// </summary>
    public static IReadOnlyList<PdfStamp> TurnBlack(IReadOnlyList<PdfStamp> stamps, IReadOnlyCollection<int> turned, int quarterTurns)
    {
        var turns = ((quarterTurns % 4) + 4) % 4;
        return [.. stamps.Select(stamp =>
        {
            for (var i = 0; stamp.Black && turned.Contains(stamp.Page) && i < turns; i++)
                stamp = stamp with { X = 1 - stamp.Y - stamp.Height, Y = stamp.X, Width = stamp.Height, Height = stamp.Width };
            return stamp;
        })];
    }

    /// <summary>
    /// Page numbers as people write them, "1-3, 5, 8-", into pages from 0, in the order written. Null with why
    /// when it can't be read or runs past the end. "5-3" is pages 5, 4 and 3, and the longer dashes other programs put
    /// in are read as well.
    /// </summary>
    public static (IReadOnlyList<int>? Pages, string? Problem) Range(string? text, int count)
    {
        var pages = new List<int>();
        foreach (var part in (text ?? "").Replace('\u2013', '-').Replace('\u2014', '-').Replace('\u2212', '-').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !int.TryParse(ends[0].Length == 0 ? "1" : ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first))
                return (null, $"\"{part}\" isn't a page or a range like 2-5.");
            var last = first;
            if (ends.Length == 2 && !int.TryParse(ends[1].Length == 0 ? count.ToString(CultureInfo.InvariantCulture) : ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out last))
                return (null, $"\"{part}\" isn't a page or a range like 2-5.");
            if (first < 1 || last < 1 || first > count || last > count)
                return (null, count == 1 ? "There's only 1 page." : $"Pick pages from 1 to {count}.");
            for (var p = first; p != last; p += Math.Sign(last - first))
                pages.Add(p - 1);
            pages.Add(last - 1);
        }
        return pages.Count == 0 ? (null, "Type the pages, e.g. 1-3, 5.") : (pages, null);
    }

    /// <summary>Pages in groups of so many, e.g. every 2 pages of 5 gives 1-2, 3-4, 5.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> Every(int count, int size) =>
        [.. Enumerable.Range(0, count).Chunk(Math.Max(1, size)).Select(chunk => (IReadOnlyList<int>)chunk)];

    /// <summary>
    /// A point on a page as shown (shares of its shown width and height, from the top left) in PDF points from the
    /// bottom left of the page as stored, for a page that sits turned by <paramref name="turns"/> quarters to the right.
    /// </summary>
    public static (double X, double Y) ToPdf(double shownX, double shownY, double storedWidth, double storedHeight, int turns) =>
        (((turns % 4) + 4) % 4) switch
        {
            1 => (shownY * storedWidth, shownX * storedHeight),
            2 => ((1 - shownX) * storedWidth, shownY * storedHeight),
            3 => ((1 - shownY) * storedWidth, (1 - shownX) * storedHeight),
            _ => (shownX * storedWidth, (1 - shownY) * storedHeight),
        };

    /// <summary>
    /// The page for a picture, in points: its shape, as big as it shows on a screen, and no bigger than an A4 page upright
    /// or on its side.
    /// </summary>
    public static (double Width, double Height) PageFor(int pixelsWide, int pixelsHigh)
    {
        const double shorter = 210 / 25.4 * 72, longer = 297 / 25.4 * 72, screen = 72 / 96.0;
        var (mostWide, mostHigh) = pixelsWide > pixelsHigh ? (longer, shorter) : (shorter, longer);
        var scale = Math.Min(screen, Math.Min(mostWide / pixelsWide, mostHigh / pixelsHigh));
        return (pixelsWide * scale, pixelsHigh * scale);
    }

    /// <summary>How many pixels wide to draw a page at so many to the inch, with its longer side at most <paramref name="most"/>, as some pages are metres long.</summary>
    public static int DrawnWidth(double width, double height, int dotsPerInch, int most) =>
        Math.Max(1, (int)(width * Math.Min(dotsPerInch / 72.0, most / Math.Max(width, height))));

    /// <summary>Whether these are all <paramref name="count"/> pages of one file, in the order it has them (turned or not).</summary>
    public static bool IsWhole(IReadOnlyList<PdfPage> pages, int count) =>
        pages.Count == count && pages.Select((p, i) => p.Source == pages[0].Source && p.Page == i).All(same => same);

    /// <summary>What to say, after the file was saved, about what a new PDF of some pages leaves behind. Empty for nothing.</summary>
    public static string LeftBehind(bool form, bool bookmarks) => (form, bookmarks) switch
    {
        (true, true) => " What was typed in the form is part of the page now, so its boxes can't be filled in again, and the bookmarks were left out.",
        (true, false) => " What was typed in the form is part of the page now, so its boxes can't be filled in again.",
        (false, true) => " The bookmarks were left out.",
        _ => "",
    };

    /// <summary>"Quote (pages 1-3).pdf", "Quote (page 2).pdf": the name for pages taken out of a PDF.</summary>
    public static string PartName(string name, IReadOnlyList<int> pages)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        if (pages.Count == 1)
            return $"{stem} (page {pages[0] + 1}).pdf";
        // Pages that follow on are one run, "1-3, 7"; past a few runs only how many there are, as Windows takes names only so long.
        var runs = new List<(int From, int To)>();
        foreach (var page in pages)
        {
            if (runs.Count > 0 && runs[^1].To + 1 == page)
                runs[^1] = (runs[^1].From, page);
            else
                runs.Add((page, page));
        }
        return runs.Count > 6
            ? $"{stem} ({pages.Count} pages).pdf"
            : $"{stem} (pages {string.Join(", ", runs.Select(r => r.From == r.To ? $"{r.From + 1}" : $"{r.From + 1}-{r.To + 1}"))}).pdf";
    }
}

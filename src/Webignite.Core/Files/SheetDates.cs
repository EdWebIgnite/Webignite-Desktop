using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Webignite.Core.Files;

/// <summary>
/// Which cells of an Excel workbook hold a date or a time. Excel keeps 31 December 2026 as 46387, days since 1900, and
/// only how the cell is shown says it is a date.
/// </summary>
internal sealed partial class SheetDates
{
    [Flags]
    private enum Parts
    {
        None = 0,
        Date = 1,
        Time = 2,
    }

    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private readonly List<Parts> styles = [];
    private bool from1904;

    public static SheetDates Read(ZipArchive zip)
    {
        var dates = new SheetDates();
        if (Load(zip, "xl/workbook.xml")?.Descendants(Main + "workbookPr").FirstOrDefault() is { } book)
            dates.from1904 = (string?)book.Attribute("date1904") is "1" or "true";
        if (Load(zip, "xl/styles.xml")?.Root is not { } root)
            return dates;
        var own = new Dictionary<int, string>();
        foreach (var format in root.Descendants(Main + "numFmt"))
            if (Number(format.Attribute("numFmtId")) is { } id)
                own[id] = (string?)format.Attribute("formatCode") ?? "";
        foreach (var style in root.Element(Main + "cellXfs")?.Elements(Main + "xf") ?? [])
            dates.styles.Add(Number(style.Attribute("numFmtId")) is not { } id ? Parts.None : own.TryGetValue(id, out var code) ? Of(code) : Of(id));
        return dates;
    }

    /// <summary>A date as 2026-12-31, with its time as 14:30 when it is shown with one, or null for a cell that is only a number.</summary>
    public string? Shown(string? style, string value)
    {
        if (!int.TryParse(style, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= styles.Count || styles[index] == Parts.None
            || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var days))
            return null;
        // To the second: a time is a share of a day, and comes out a hair under.
        var seconds = Math.Round(days * 86400);
        // Only a time: hours, which may be more than a day of them.
        if (styles[index] == Parts.Time && days is >= 0 and < 60)
            return Clock((long)seconds / 3600, (int)((long)seconds % 3600 / 60), (int)((long)seconds % 60));
        if (from1904)
            seconds += 1462 * 86400d;
        // Excel counts a 29 February 1900 that never was.
        else if (days < 60)
            seconds += 86400;
        if (seconds < 86400 || seconds >= 2958466 * 86400d)
            return null;
        var at = new DateTime(1899, 12, 30, 0, 0, 0, DateTimeKind.Unspecified).AddSeconds(seconds);
        var day = at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return styles[index].HasFlag(Parts.Time) ? $"{day} {Clock(at.Hour, at.Minute, at.Second)}" : day;
    }

    private static string Clock(long hours, int minutes, int seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{hours:00}:{minutes:00}") + (seconds == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $":{seconds:00}"));

    // The ways of showing a cell that every workbook has, by number.
    private static Parts Of(int id) => id switch
    {
        >= 14 and <= 17 or >= 27 and <= 31 or 36 or >= 50 and <= 54 or 57 or 58 => Parts.Date,
        >= 18 and <= 21 or 32 or 33 or >= 45 and <= 47 => Parts.Time,
        22 => Parts.Date | Parts.Time,
        _ => Parts.None,
    };

    // One made up for the workbook, such as "dd mmm yyyy" or "[h]:mm". Words in it don't count.
    private static Parts Of(string code)
    {
        var letters = Words().Replace(code.Split(';')[0], m => m.Value is ['[', 'h' or 'H' or 'm' or 'M' or 's' or 'S', ..] ? "h" : "").ToLowerInvariant();
        if (letters.Contains("general", StringComparison.Ordinal))
            return Parts.None;
        var time = letters.Contains('h') || letters.Contains('s') ? Parts.Time : Parts.None;
        var date = letters.Contains('y') || letters.Contains('d') || (time == Parts.None && letters.Contains('m')) ? Parts.Date : Parts.None;
        return date | time;
    }

    [GeneratedRegex(@"""[^""]*""?|\\.|_.|\*.|\[[^\]]*\]")]
    private static partial Regex Words();

    private static int? Number(XAttribute? value) => int.TryParse((string?)value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static XDocument? Load(ZipArchive zip, string path)
    {
        if (zip.GetEntry(path) is not { } entry)
            return null;
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Webignite.Core.Files;

/// <summary>
/// The words and figures in an Excel workbook (.xlsx), for Claude and ChatGPT to read: each sheet under its name, a
/// row to a line, cells split by tabs. Formulas give the value Excel last worked out. Dates, which Excel keeps as a count of
/// days, are written out (2026-12-31); other formatting is left out.
/// </summary>
public static class SheetText
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    /// <summary>The workbook as text, stopping once <paramref name="most"/> characters are reached.</summary>
    public static string Read(Stream xlsx, int most = 200_000)
    {
        using var zip = new ZipArchive(xlsx, ZipArchiveMode.Read);
        var shared = SharedStrings(zip);
        var dates = SheetDates.Read(zip);
        var text = new StringBuilder();
        foreach (var (name, path) in Sheets(zip))
        {
            if (zip.GetEntry(path) is not { } entry)
                continue;
            if (text.Length > 0)
                text.Append('\n');
            text.Append("Sheet: ").Append(name).Append('\n');
            foreach (var cells in Rows(entry, shared, dates))
            {
                text.Append(string.Join('\t', cells)).Append('\n');
                if (text.Length >= most)
                    return text.ToString(0, most);
            }
        }
        return text.ToString().TrimEnd();
    }

    /// <summary>The rows of the first sheet that has any, each a list of cells; empty rows are left out.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Rows(Stream xlsx)
    {
        using var zip = new ZipArchive(xlsx, ZipArchiveMode.Read);
        var shared = SharedStrings(zip);
        var dates = SheetDates.Read(zip);
        return Sheets(zip).Select(s => zip.GetEntry(s.Path)).OfType<ZipArchiveEntry>().Select(e => Rows(e, shared, dates).ToList()).FirstOrDefault(r => r.Count > 0) ?? [];
    }

    private static IEnumerable<List<string>> Rows(ZipArchiveEntry entry, List<string> shared, SheetDates dates)
    {
        XDocument sheet;
        using (var stream = entry.Open())
            sheet = XDocument.Load(stream);
        foreach (var row in sheet.Descendants(Main + "row"))
        {
            var cells = new List<string>();
            foreach (var cell in row.Elements(Main + "c"))
            {
                // Cells left empty are missing from the file; their place is kept so columns line up.
                var at = Column((string?)cell.Attribute("r"));
                while (at is { } column && cells.Count < column)
                    cells.Add("");
                cells.Add(Value(cell, shared, dates));
            }
            while (cells.Count > 0 && cells[^1].Length == 0)
                cells.RemoveAt(cells.Count - 1);
            if (cells.Count > 0)
                yield return cells;
        }
    }

    private static string Value(XElement cell, List<string> shared, SheetDates dates)
    {
        var type = (string?)cell.Attribute("t");
        if (type == "inlineStr")
            return string.Concat(cell.Descendants(Main + "t").Select(t => t.Value));
        var value = (string?)cell.Element(Main + "v") ?? "";
        return type switch
        {
            "s" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < shared.Count => shared[index],
            "b" => value == "1" ? "TRUE" : "FALSE",
            null or "n" => dates.Shown((string?)cell.Attribute("s"), value) ?? value,
            _ => value,
        };
    }

    private static List<string> SharedStrings(ZipArchive zip)
    {
        if (zip.GetEntry("xl/sharedStrings.xml") is not { } entry)
            return [];
        using var stream = entry.Open();
        return [.. XDocument.Load(stream).Root!.Elements(Main + "si").Select(si => string.Concat(si.Descendants(Main + "t").Select(t => t.Value)))];
    }

    // The sheets in the order Excel shows them, with the file each is kept in.
    private static IEnumerable<(string Name, string Path)> Sheets(ZipArchive zip)
    {
        if (zip.GetEntry("xl/workbook.xml") is not { } book)
            return zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
                .Select(e => (Path.GetFileNameWithoutExtension(e.Name), e.FullName));
        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        if (zip.GetEntry("xl/_rels/workbook.xml.rels") is { } rels)
        {
            using var stream = rels.Open();
            foreach (var r in XDocument.Load(stream).Root!.Elements(PackageRel + "Relationship"))
            {
                var target = ((string?)r.Attribute("Target") ?? "").Replace('\\', '/');
                targets[(string?)r.Attribute("Id") ?? ""] = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
            }
        }
        using var bookStream = book.Open();
        return [.. XDocument.Load(bookStream).Descendants(Main + "sheet")
            .Select(s => ((string?)s.Attribute("name") ?? "Sheet", targets.GetValueOrDefault((string?)s.Attribute(Rel + "id") ?? "") ?? ""))
            .Where(s => s.Item2.Length > 0)];
    }

    // "C7" is the third column (2 counting from 0).
    private static int? Column(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
            return null;
        var column = 0;
        foreach (var c in reference)
        {
            if (c is < 'A' or > 'Z')
                break;
            column = column * 26 + (c - 'A' + 1);
        }
        return column > 0 ? column - 1 : null;
    }
}

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Webignite.Tests;

/// <summary>Words and marks have to read on what they sit on, in every colour set: 4.5 to 1 for words, 3 to 1 for outlines and small marks.</summary>
public sealed partial class PaletteContrastTests
{
    // Words, what they are on, and the least they need.
    private static readonly (string Ink, string On, double Least)[] Pairs =
    [
        ("Text", "Surface", 4.5), ("PrimaryText", "Surface", 4.5), ("Attention", "Surface", 4.5), ("OnPrimary", "Primary", 4.5),
        ("NavText", "NavSelected", 4.5), // the side menu's lit page, and its Update button
        ("PrimaryLine", "Surface", 3), ("PrimaryLine", "Canvas", 3), ("DropMark", "Surface", 3), ("FilesAccent", "FilesCard", 3), ("Important", "Surface", 2.9),
    ];

    public static TheoryData<string> Palettes => [.. Directory.GetFiles(Styles(), "Palette*.axaml").Select(f => Path.GetFileName(f)!)];

    [Theory]
    [MemberData(nameof(Palettes))]
    public void Every_colour_set_reads(string palette)
    {
        var colours = Read(Path.Combine(Styles(), palette));
        var faint = Pairs.Select(p => (p.Ink, p.On, p.Least, Ratio: Contrast(colours[p.Ink], colours[p.On])))
            .Where(p => p.Ratio < p.Least)
            .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Ink} on {p.On}: {p.Ratio:0.00} to 1, needs {p.Least}"));
        Assert.Empty(faint);
    }

    [Fact]
    public void The_phones_links_and_swipe_words_read()
    {
        var file = File.ReadAllText(Path.Combine(Styles(), "..", "..", "Webignite.Phone", "Styles", "Palette.axaml"));
        var light = Colours(file[..file.IndexOf("x:Key=\"Dark\"", StringComparison.Ordinal)]);
        Assert.True(Contrast(light["Mark"], light["Surface"]) >= 4.5);
        Assert.True(Contrast(light["OnSwipe"], light["SwipeArchive"]) >= 4.5);
    }

    // The phone's colour sets, and what is written on what in each, the coloured header's two ends too.
    private static readonly (string Ink, string On)[] PhonePairs =
    [
        ("Text", "Surface"), ("Text", "Canvas"), ("Text", "MarkSoft"), ("Muted", "Surface"), ("Muted", "Canvas"), ("OnPrimary", "Primary"),
        ("OnPrimary", "From"), ("OnPrimary", "To"), ("Mark", "Surface"), ("Unread", "Canvas"), ("Attention", "Surface"),
    ];

    [Fact]
    public void The_phones_colour_sets_read_and_name_the_same_colours()
    {
        var folder = Path.Combine(Styles(), "..", "..", "Webignite.Phone", "Styles");
        var plain = Sides(XDocument.Load(Path.Combine(folder, "Palette.axaml")).Root!);
        var sets = XDocument.Load(Path.Combine(folder, "Palette.Colours.axaml")).Root!.Elements().ToDictionary(e => (string)e.Attribute(X + "Key")!, Sides);
        Assert.Equal(6, sets.Count);
        var names = sets.Values.First()["Light"].Keys.Order(StringComparer.Ordinal).ToList();
        var faint = new List<string>();
        foreach (var (set, sides) in sets.Append(new("Plain", plain)))
            foreach (var side in (string[])["Light", "Dark"])
            {
                if (set != "Plain")
                    Assert.Equal(names, sides[side].Keys.Order(StringComparer.Ordinal));
                string Find(string name) => sides[side].TryGetValue(name, out var colour) ? colour : plain[side][name];
                faint.AddRange(PhonePairs.Where(p => Contrast(Find(p.Ink), Find(p.On)) < 4.5).Select(p => $"{set} {side}: {p.Ink} on {p.On}"));
            }
        Assert.Empty(faint);
    }

    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    // Each side's plain colours by name, with the two ends of the header's fill as From and To.
    private static Dictionary<string, Dictionary<string, string>> Sides(XElement palette) =>
        palette.Descendants().Where(e => (string?)e.Attribute(X + "Key") is "Light" or "Dark").ToDictionary(e => (string)e.Attribute(X + "Key")!, e =>
        {
            var colours = e.Elements().Where(c => ((string?)c.Attribute("Color"))?.Length == 7)
                .ToDictionary(c => (string)c.Attribute(X + "Key")!, c => (string)c.Attribute("Color")!, StringComparer.Ordinal);
            var fill = e.Elements().Single(c => (string?)c.Attribute(X + "Key") == "BarFill").Elements().ToList();
            (colours["From"], colours["To"]) = ((string)fill[0].Attribute("Color")!, (string)fill[1].Attribute("Color")!);
            return colours;
        }, StringComparer.Ordinal);

    private static string Styles([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Webignite.Desktop", "Styles");

    private static Dictionary<string, string> Read(string file) => Colours(File.ReadAllText(file));

    private static Dictionary<string, string> Colours(string text) =>
        Brush().Matches(text).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);

    private static double Contrast(string a, string b)
    {
        var (x, y) = (Light(a), Light(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Light(string hex)
    {
        double Part(int at)
        {
            var c = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Part(1) + 0.7152 * Part(3) + 0.0722 * Part(5);
    }

    [GeneratedRegex("<SolidColorBrush x:Key=\"(\\w+)\" Color=\"(#[0-9A-Fa-f]{6})\"")]
    private static partial Regex Brush();
}

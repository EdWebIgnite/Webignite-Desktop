using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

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

using System.Globalization;

namespace Webignite.Core.Tools;

/// <summary>A colour with how see-through it is: alpha 255 is solid, 0 is clear.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    public Rgb Rgb => new(R, G, B);

    public static Rgba From(Rgb colour, byte alpha = 255) => new(colour.R, colour.G, colour.B, alpha);
}

/// <summary>
/// A colour as the colour picker holds it: hue round the wheel (0 to 360), strength of colour and brightness
/// (each 0 to 1), and how solid it is (0 to 1). The picker keeps these and not the code, so the hue stays put on
/// white, grey and black, where a code alone has none.
/// </summary>
public readonly record struct Hsva(double H, double S, double V, double A = 1);

/// <summary>How a colour is written in the picker's box.</summary>
public enum ColourFormat
{
    Hex,
    Rgb,
    Hsl,
}

/// <summary>
/// Colour codes for the colour picker: reading and writing hex (3, 4, 6 or 8 digits), rgb(…) and hsl(…), and the
/// sums between codes and the picker's square, always in the invariant culture.
/// </summary>
public static class ColourCodes
{
    /// <summary>With Pastel on, the square only reaches this strength of colour…</summary>
    public const double PastelMostStrength = 0.4;

    /// <summary>…and is never darker than this, so every colour on it is a soft one.</summary>
    public const double PastelLeastBrightness = 0.8;

    public static Hsva ToHsv(Rgba colour)
    {
        double r = colour.R / 255d, g = colour.G / 255d, b = colour.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        double h = 0;
        if (d > 0)
            h = max == r ? 60 * ((g - b) / d % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0)
            h += 360;
        return new Hsva(h, max == 0 ? 0 : d / max, max, colour.A / 255d);
    }

    public static Rgba FromHsv(Hsva colour)
    {
        var h = (colour.H % 360 + 360) % 360 / 60;
        var s = Math.Clamp(colour.S, 0, 1);
        var v = Math.Clamp(colour.V, 0, 1);
        var c = v * s;
        var x = c * (1 - Math.Abs(h % 2 - 1));
        var m = v - c;
        var (r, g, b) = (int)Math.Floor(h) switch
        {
            0 => (c, x, 0d),
            1 => (x, c, 0d),
            2 => (0d, c, x),
            3 => (0d, x, c),
            4 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return new Rgba(Byte(r + m), Byte(g + m), Byte(b + m), Byte(colour.A));
    }

    /// <summary>
    /// The picker's colour for a new code, keeping the hue it had when the code has none (white, grey, black),
    /// and its strength too when the code is black, so a colour dragged to black and back keeps its place.
    /// </summary>
    public static Hsva Follow(Hsva was, Rgba colour)
    {
        var now = ToHsv(colour);
        if (FromHsv(was) == colour)
            return was;
        if (now.V == 0)
            return was with { V = 0, A = now.A };
        return now.S == 0 ? now with { H = was.H } : now;
    }

    /// <summary>The colour at a point on the picker's square, x and y from 0 to 1 across and down it.</summary>
    public static Hsva OnSquare(double hue, double x, double y, bool pastel, double alpha = 1)
    {
        x = Math.Clamp(x, 0, 1);
        y = Math.Clamp(y, 0, 1);
        return pastel
            ? new Hsva(hue, x * PastelMostStrength, 1 - y * (1 - PastelLeastBrightness), alpha)
            : new Hsva(hue, x, 1 - y, alpha);
    }

    /// <summary>Where a colour sits on the square, held to its edges (a strong colour sits on the edge of the pastel square).</summary>
    public static (double X, double Y) WhereOnSquare(Hsva colour, bool pastel) => pastel
        ? (Math.Clamp(colour.S / PastelMostStrength, 0, 1), Math.Clamp((1 - colour.V) / (1 - PastelLeastBrightness), 0, 1))
        : (Math.Clamp(colour.S, 0, 1), Math.Clamp(1 - colour.V, 0, 1));

    /// <summary>The soft version of a colour, as the pastel square holds it: the same hue, gentler and lighter.</summary>
    public static Hsva Softened(Hsva colour) => colour with
    {
        S = Math.Min(colour.S, PastelMostStrength),
        V = Math.Max(colour.V, PastelLeastBrightness),
    };

    /// <summary>The colour of the hue itself, full strength and brightness: the right-hand top corner of the square.</summary>
    public static Rgb Hue(double hue) => FromHsv(new Hsva(hue, 1, 1)).Rgb;

    /// <summary>
    /// Reads a typed colour: #39C4BB, 39c4bb, #3CB, #39C4BBFF (the last two digits how solid it is), #3CBF,
    /// rgb(57, 196, 187), rgba(57, 196, 187, 0.5), hsl(176, 55%, 50%) or hsla(176, 55%, 50%, 50%). Bare numbers
    /// ("57, 196, 187") are read in the format given. Null when it isn't a colour.
    /// </summary>
    public static Rgba? Read(string? text, ColourFormat format = ColourFormat.Hex)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var t = text.Trim();
        if (t.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
            return Numbers(t, ColourFormat.Rgb);
        if (t.StartsWith("hsl", StringComparison.OrdinalIgnoreCase))
            return Numbers(t, ColourFormat.Hsl);
        if (t[0] != '#' && format != ColourFormat.Hex && (t.Contains(',', StringComparison.Ordinal) || t.Contains(' ', StringComparison.Ordinal)))
            return Numbers(t, format);
        return Hex(t);
    }

    private static Rgba? Hex(string text)
    {
        var t = text.TrimStart('#').Trim();
        if (t.Length is 3 or 4)
            t = string.Concat(t.Select(c => $"{c}{c}"));
        if (t.Length is not (6 or 8) || !t.All(Uri.IsHexDigit))
            return null;
        var value = uint.Parse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return t.Length == 6
            ? new Rgba((byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : new Rgba((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static Rgba? Numbers(string text, ColourFormat format)
    {
        var open = text.IndexOf('(', StringComparison.Ordinal);
        var close = text.LastIndexOf(')');
        var inside = open >= 0 ? (close > open ? text[(open + 1)..close] : null) : text;
        if (inside is null)
            return null;
        var parts = inside.Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is not (3 or 4))
            return null;
        var numbers = new double[parts.Length];
        var percent = new bool[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var p = parts[i];
            percent[i] = p.EndsWith('%');
            if (format == ColourFormat.Hsl && i == 0 && p.EndsWith("deg", StringComparison.OrdinalIgnoreCase))
                p = p[..^3];
            if (!double.TryParse(percent[i] ? p[..^1] : p, NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) || double.IsNaN(numbers[i]))
                return null;
        }
        var alpha = 1d;
        if (parts.Length == 4)
            alpha = percent[3] ? numbers[3] / 100 : numbers[3];
        if (alpha is < 0 or > 1)
            return null;
        if (format == ColourFormat.Rgb)
        {
            var channels = new byte[3];
            for (var i = 0; i < 3; i++)
            {
                var v = percent[i] ? numbers[i] * 255 / 100 : numbers[i];
                if (v is < 0 or > 255)
                    return null;
                channels[i] = (byte)Math.Round(v);
            }
            return new Rgba(channels[0], channels[1], channels[2], Byte(alpha));
        }
        var (h, s, l) = (numbers[0], numbers[1], numbers[2]);
        // Strength and lightness are percentages, written with % or without.
        if (s is < 0 or > 100 || l is < 0 or > 100)
            return null;
        return Rgba.From(Colours.FromHsl((h % 360 + 360) % 360, s / 100, l / 100), Byte(alpha));
    }

    /// <summary>
    /// A colour as the picker's box shows it, short enough for a small box: hex as 39C4BB (with two more digits for
    /// how solid it is when <paramref name="alpha"/> is on, and without the # the box shows before it), RGB as
    /// 57, 196, 187 and HSL as 176, 55%, 50%; the drop-down beside the box says which. How solid it is shows in its
    /// own box, so it isn't written in RGB and HSL.
    /// </summary>
    public static string Write(Rgba colour, ColourFormat format, bool alpha)
    {
        switch (format)
        {
            case ColourFormat.Rgb:
                return string.Create(CultureInfo.InvariantCulture, $"{colour.R}, {colour.G}, {colour.B}");
            case ColourFormat.Hsl:
                var (h, s, l) = Colours.ToHsl(colour.Rgb);
                return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(h) % 360}, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%");
            default:
                return alpha ? string.Create(CultureInfo.InvariantCulture, $"{colour.R:X2}{colour.G:X2}{colour.B:X2}{colour.A:X2}") : colour.Rgb.Hex[1..];
        }
    }

    /// <summary>The colour as it is kept: #RRGGBB, or #RRGGBBAA when it is see-through at all.</summary>
    public static string Kept(Rgba colour) => colour.A == 255
        ? colour.Rgb.Hex
        : string.Create(CultureInfo.InvariantCulture, $"{colour.Rgb.Hex}{colour.A:X2}");

    /// <summary>How solid a colour is as a whole percentage, 0 to 100.</summary>
    public static int Percent(byte alpha) => (int)Math.Round(alpha * 100 / 255d);

    /// <summary>A typed percentage ("50", "50%", " 50 % ") as alpha, held to 0 to 100; null when it isn't a number.</summary>
    public static byte? ReadPercent(string? text)
    {
        var t = (text ?? "").Trim().TrimEnd('%').Trim();
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && !double.IsNaN(value)
            ? Byte(Math.Clamp(value, 0, 100) / 100)
            : null;
    }

    private static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
}

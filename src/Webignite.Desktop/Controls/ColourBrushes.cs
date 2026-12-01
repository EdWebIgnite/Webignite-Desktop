using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Webignite.Core.Layout;

namespace Webignite.Desktop.Controls;

/// <summary>
/// Brushes for colours a person picked for their own things (people, diaries, labels, kinds), shared per colour so a
/// week of chips holds one brush per colour, not one per chip. A colour is kept as #RRGGBB, or as a category colour's
/// name ("blue"), which is looked up in the palette in use. The writing on a colour is black or white by contrast
/// (<see cref="ColourInk"/>); the soft tint behind a calendar chip is the colour a fifth strong, which reads under the
/// usual text in light and dark alike.
/// </summary>
public static class ColourBrushes
{
    private static readonly ConcurrentDictionary<uint, IImmutableSolidColorBrush> Made = new();

    /// <summary>How strong a chip's tint is, out of 255.</summary>
    public const byte SoftAlpha = 0x40;

    /// <summary>The colour for a kept code or a category colour's name; null when it is neither.</summary>
    public static Color? ColourOf(string? colour)
    {
        if (string.IsNullOrWhiteSpace(colour))
            return null;
        if (colour.TrimStart().StartsWith('#') && ColourLibrary.Hex(colour) is { } hex && Webignite.Core.Tools.Colours.Parse(hex) is { } rgb)
            return Color.FromRgb(rgb.R, rgb.G, rgb.B);
        return Application.Current is { } app && app.TryFindResource(CategoryDot.ResourceKey(colour), app.ActualThemeVariant, out var found) && found is ISolidColorBrush brush
            ? brush.Color
            : null;
    }

    /// <summary>The colour as kept, #RRGGBB, a category name turned into the palette's colour for it.</summary>
    public static string? HexOf(string? colour) => ColourOf(colour) is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : null;

    public static IBrush? Of(string? colour) => ColourOf(colour) is { } c ? Shared(c) : null;

    /// <summary>The colour faint, for the background of a chip whose writing stays the usual text colour.</summary>
    public static IBrush? Soft(string? colour) => ColourOf(colour) is { } c ? Shared(Color.FromArgb(SoftAlpha, c.R, c.G, c.B)) : null;

    /// <summary>Black or white writing for text on the colour itself.</summary>
    public static IBrush Ink(string? colour)
    {
        var ink = ColourInk.On(HexOf(colour));
        return Shared(ink == ColourInk.Light ? Colors.White : Color.FromRgb(0x1B, 0x1D, 0x22));
    }

    public static IImmutableSolidColorBrush Shared(Color colour) => Made.GetOrAdd(colour.ToUInt32(), _ => new ImmutableSolidColorBrush(colour));

    /// <summary>For a binding: a kept colour as its brush.</summary>
    public static readonly IValueConverter Brush = new FuncValueConverter<string?, IBrush?>(Of);

    /// <summary>For a binding: black or white writing on a kept colour.</summary>
    public static readonly IValueConverter InkOn = new FuncValueConverter<string?, IBrush?>(Ink);
}

using System.Globalization;
using Webignite.Core.Tools;

namespace Webignite.Core.Mac;

/// <summary>
/// Keys on a Mac: which ones pressed in a web page belong to the window round it or to editing, and what the Mac calls
/// the keys of a shortcut that works from any program.
/// </summary>
public static class MacKeys
{
    /// <summary>What an Edit menu would do for a key held with Command (and Shift), as the Mac names it, or null.</summary>
    public static string? Edit(string key, bool command, bool commandShift) => key switch
    {
        "C" when command => "copy:",
        "X" when command => "cut:",
        "V" when command => "paste:",
        "A" when command => "selectAll:",
        "Z" when command => "undo:",
        "Z" when commandShift => "redo:",
        _ => null,
    };

    /// <summary>The browser's shortcut for a key, named as on Windows, or null. Tab goes with Control, as it does in Safari.</summary>
    public static string? Window(string key, bool command, bool commandShift, bool control, bool controlShift) => key switch
    {
        "T" or "W" or "D" or "L" when command => "Ctrl+" + key,
        "T" when commandShift => "Ctrl+Shift+T",
        "Tab" when control => "Ctrl+Tab",
        "Tab" when controlShift => "Ctrl+Shift+Tab",
        _ => null,
    };

    /// <summary>The keys held, as the Mac counts them. What a PC calls Alt is Option, and the Windows key is Cmd.</summary>
    public static uint Held(Hotkey keys) =>
        (keys.Win ? 0x100u : 0) | (keys.Shift ? 0x200u : 0) | (keys.Alt ? 0x800u : 0) | (keys.Ctrl ? 0x1000u : 0);

    /// <summary>A key's number on a Mac keyboard, or null for one a Mac doesn't have.</summary>
    public static uint? Code(string key)
    {
        if (key.Length > 1 && key[0] == 'F' && int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            return number is >= 1 and <= 20 ? Functions[number - 1] : null;
        return key.Length == 1 && Letters.TryGetValue(key[0], out var code) ? code : null;
    }

    // By where a key sits on the keyboard, which is how the Mac numbers them.
    private static readonly Dictionary<char, uint> Letters = new()
    {
        ['A'] = 0, ['S'] = 1, ['D'] = 2, ['F'] = 3, ['H'] = 4, ['G'] = 5, ['Z'] = 6, ['X'] = 7, ['C'] = 8, ['V'] = 9, ['B'] = 11,
        ['Q'] = 12, ['W'] = 13, ['E'] = 14, ['R'] = 15, ['Y'] = 16, ['T'] = 17, ['O'] = 31, ['U'] = 32, ['I'] = 34, ['P'] = 35,
        ['L'] = 37, ['J'] = 38, ['K'] = 40, ['N'] = 45, ['M'] = 46,
        ['1'] = 18, ['2'] = 19, ['3'] = 20, ['4'] = 21, ['6'] = 22, ['5'] = 23, ['9'] = 25, ['7'] = 26, ['8'] = 28, ['0'] = 29,
    };

    private static readonly uint[] Functions = [122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111, 105, 107, 113, 106, 64, 79, 80, 90];
}

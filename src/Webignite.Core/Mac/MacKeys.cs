namespace Webignite.Core.Mac;

/// <summary>Which keys pressed in a web page on a Mac belong to the window round it, or to editing.</summary>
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
}

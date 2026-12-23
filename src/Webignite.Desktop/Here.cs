using Avalonia.Input;
using Webignite.Core.Mac;
using Webignite.Core.Tools;

namespace Webignite.Desktop;

/// <summary>
/// What kind of computer the app is on, for what is shown and which keys do what. Calls into the system itself still
/// ask OperatingSystem, as the compiler checks those.
/// </summary>
public static class Here
{
    /// <summary>On a Mac. The screenshot tool sets it to draw the app as a Mac shows it.</summary>
    public static bool IsMac { get; set; } = OperatingSystem.IsMacOS();

    /// <summary>
    /// The tools that work on the whole screen or from any program (screenshots, recording, the ruler, picking a
    /// colour, text off the screen, keys that work everywhere) are only on Windows.
    /// </summary>
    public static bool HasScreenTools => !IsMac;

    /// <summary>
    /// The shortcuts that work from any program here, and where they are picked. Those of the screen tools are only on
    /// Windows, so on a Mac the two that are left sit together in Settings, Notes.
    /// </summary>
    public static IReadOnlyList<GlobalShortcutInfo> Shortcuts => HasScreenTools ? GlobalShortcuts.All
        : [.. GlobalShortcuts.All.Where(s => s.Shortcut is GlobalShortcut.QuickNote or GlobalShortcut.Snippets).Select(s => s with { Section = "notes", Place = "Notes" })];

    /// <summary>A shortcut's saved keys as this computer names them: a Mac says Option and Cmd for Alt and Win.</summary>
    public static string KeyNames(string keys) => IsMac ? MacWords.Keys(keys) : keys;

    /// <summary>The key held for a shortcut: Ctrl, or Command on a Mac.</summary>
    public static KeyModifiers MainKey => IsMac ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>A shortcut from its words, for a menu. A Mac's words say Option for the key that is called Alt here.</summary>
    public static KeyGesture Keys(string words) => KeyGesture.Parse(words.Replace("Option+", "Alt+", StringComparison.Ordinal));
}

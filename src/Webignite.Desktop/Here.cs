using Avalonia.Input;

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

    /// <summary>The key held for a shortcut: Ctrl, or Command on a Mac.</summary>
    public static KeyModifiers MainKey => IsMac ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>A shortcut from its words, for a menu. A Mac's words say Option for the key that is called Alt here.</summary>
    public static KeyGesture Keys(string words) => KeyGesture.Parse(words.Replace("Option+", "Alt+", StringComparison.Ordinal));
}

using System.Text.RegularExpressions;

namespace Webignite.Core.Mac;

/// <summary>
/// The app's words as a Mac says them: Cmd for Ctrl, the Bin, Finder, the Keychain. The words in the code are the
/// Windows ones; tools/MacWords puts these in their place when the Mac app is built, so nobody has to write
/// anything twice.
/// </summary>
public static partial class MacWords
{
    // In order: a longer phrase comes before a shorter one inside it.
    private static readonly (string Windows, string Mac)[] Phrases =
    [
        ("Windows Credential Manager", "the Mac's Keychain"),
        ("Windows clipboard history", "clipboard history"),
        ("Windows' clipboard", "The clipboard"),
        ("Windows' notification list", "Notification Centre"),
        ("Also show Windows notifications", "Also show Mac notifications"),
        ("as a Windows notification", "as a Mac notification"),
        ("when Windows does", "when the Mac does"),
        ("Same as Windows", "Same as the Mac"),
        ("Windows has no program", "The Mac has no program"),
        ("the newest Ignis for Windows", "the newest Ignis for Windows PCs"),
        ("from the tray or the menu bar", "from the menu bar"),
        ("(also from the tray by the clock)", "(Cmd+Q)"),
        ("(and a Windows notification when it is behind)", "(and a Mac notification when it is behind)"),
        ("Windows' Do not disturb holds", "The Mac's Focus holds"),
        ("The taskbar button flashes", "The Dock icon bounces"),
        ("Ctrl, Alt, Shift or Win", "Ctrl, Option, Shift or Cmd"),
        ("Add Ctrl, Alt or Win", "Add Ctrl, Option or Cmd"),
        ("F1 to F24 or Print Screen", "or F1 to F20"),
        ("Change the quick note shortcut", "Change the quick note and text snippets shortcuts"),
        ("a word Windows doesn't know", "a word the Mac doesn't know"),
        ("Windows can't open the key", "The Mac can't open the key"),
        ("after a Windows password was reset", "when Ignis's key in the Keychain was replaced"),
        ("Nothing else on the PC", "Nothing else on the Mac"),
        ("without using the PC", "without using the Mac"),
        ("so a broken PC doesn't", "so a broken Mac doesn't"),
        ("Pick a colour from the screen and get its codes", "Get a colour's codes"),
        ("Each PC has its own tunnel", "Each computer has its own tunnel"),
        ("Unzip the whole folder, not just Webignite.exe", "Install Ignis again"),
        ("next to Webignite.exe", "inside Ignis"),
        ("Windows Explorer", "Finder"),
        ("to and from Explorer", "to and from Finder"),
        ("as in Explorer", "as in Finder"),
        ("Show in Explorer", "Show in Finder"),
        ("Couldn't open Explorer", "Couldn't open Finder"),
        ("Recycle Bin", "Bin"),
        ("Alt+Left and Alt+Right and the mouse's side buttons do the same", "The mouse's side buttons do the same"),
        ("a new PC", "a new computer"),
        ("this PC", "this Mac"),
        ("This PC", "This Mac"),
        ("your PC", "your Mac"),
        ("Your PC", "Your Mac"),
    ];

    // Left as Ctrl: moving between tabs (as in Safari), and keys the Mac itself has with Cmd: Spotlight, its own
    // screenshots (Cmd+Shift+3 to 5) and mirroring the screen (Cmd+F1). Ctrl+Alt is for keys that work from any
    // program, which a Mac doesn't have here.
    [GeneratedRegex(@"\bCtrl\+(?!Tab|Shift\+Tab|Space|F1\b|Alt|Shift\+D?[1-4]\b)")]
    private static partial Regex Ctrl();

    [GeneratedRegex(@"(?<!Ctrl\+)\bAlt\+(?=Left|Right|Enter|Up|Down)|(?<=\bCtrl\+)Alt\+(?=[A-Z]\b)")]
    private static partial Regex Alt();

    // A key the app listens for or shows on a menu is read by name, and the name there is Alt on every computer.
    [GeneratedRegex("""((?:Gesture|HotKey)=")Option\+""")]
    private static partial Regex Listened();

    /// <summary>A shortcut's keys as they are kept, "Ctrl+Alt+N", in the Mac's names for them.</summary>
    public static string Keys(string keys) =>
        keys.Replace("Alt+", "Option+", StringComparison.Ordinal).Replace("Win+", "Cmd+", StringComparison.Ordinal);

    public static string Say(string words)
    {
        foreach (var (windows, mac) in Phrases)
            words = words.Replace(windows, mac, StringComparison.Ordinal);
        return Listened().Replace(Alt().Replace(Ctrl().Replace(words, "Cmd+"), "Option+"), "$1Alt+");
    }
}

using Webignite.Core.Tools;
using Webignite.Desktop.Files;

namespace Webignite.Desktop.Views;

/// <summary>
/// The shortcuts that work from any program, all held in one place. Each part of the window says what its
/// shortcut does with <see cref="OnShortcut"/>; this takes the keys from the computer when the window opens, again
/// when Settings changes them, and gives them back when it closes. What differs between shortcuts (the number
/// Windows knows each by, its name, where in Settings it is picked) is in <see cref="GlobalShortcuts.All"/>;
/// which of them this computer has is in <see cref="Here.Shortcuts"/>.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<GlobalShortcut, Action> shortcutActions = [];
    private readonly Dictionary<GlobalShortcut, IShortcutKeys> shortcutKeys = [];

    // Keys are being picked in Settings: none of the shortcuts is held, so pressing one only sets it.
    private bool shortcutsHeld;

    /// <summary>What pressing a shortcut does. Called while the window is being wired, before it opens.</summary>
    private void OnShortcut(GlobalShortcut which, Action pressed) => shortcutActions[which] = pressed;

    private void WireShortcuts(AppServices services)
    {
        services.ApplyShortcut = which => ApplyShortcut(services, which);
        services.HoldShortcuts = hold => HoldShortcuts(services, hold);
        // Another program in front: they have to work there again, whatever has the cursor here.
        Deactivated += (_, _) => HoldShortcuts(services, false);
        Opened += (_, _) =>
        {
            // The walkthrough runs beside the real copy, which holds these keys already.
            if (services.IsDemo)
                return;
            foreach (var info in Here.Shortcuts)
            {
                if (!shortcutActions.TryGetValue(info.Shortcut, out var pressed))
                    continue;
                if (OperatingSystem.IsWindows())
                    shortcutKeys[info.Shortcut] = new GlobalHotkey(this, info.HotkeyId, pressed, info.Place);
                else if (OperatingSystem.IsMacOS())
                    shortcutKeys[info.Shortcut] = new MacShortcutKeys(info.HotkeyId, pressed, info.Place);
                if (ApplyShortcut(services, info.Shortcut) is { } problem)
                    ShowNote(info.Title, problem, () => services.Go.Settings(info.Section));
            }
        };
        Closed += (_, _) =>
        {
            foreach (var key in shortcutKeys.Values)
                key.Release();
            shortcutKeys.Clear();
        };
    }

    private string? ApplyShortcut(AppServices services, GlobalShortcut which)
    {
        if (!shortcutKeys.TryGetValue(which, out var key))
            return null;
        var saved = GlobalShortcuts.Keys(which, services.Settings.Screenshots, services.Settings.Notes.QuickShortcut);
        if (string.IsNullOrWhiteSpace(saved))
            return key.Set(null);
        var (keys, problem) = Hotkey.Parse(saved);
        var taken = problem ?? key.Set(keys);
        // Tried, so what Windows says is known; then let go again until the box is left.
        if (shortcutsHeld)
            key.Set(null);
        return taken;
    }

    private void HoldShortcuts(AppServices services, bool hold)
    {
        if (hold == shortcutsHeld)
            return;
        shortcutsHeld = hold;
        foreach (var (which, key) in shortcutKeys)
        {
            if (hold)
                key.Set(null);
            else
                ApplyShortcut(services, which);
        }
    }
}

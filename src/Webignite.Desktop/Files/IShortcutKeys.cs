using System.Runtime.Versioning;
using Webignite.Core.Mac;
using Webignite.Core.Tools;

namespace Webignite.Desktop.Files;

/// <summary>The keys of one shortcut that works from any program, taken from the computer while the app runs.</summary>
public interface IShortcutKeys
{
    /// <summary>Takes the keys, or gives them back when null. Returns why not when they can't be had.</summary>
    string? Set(Hotkey? keys);

    /// <summary>Gives the keys back; called when the main window closes.</summary>
    void Release();
}

/// <summary>On a Mac (see <see cref="MacHotkey"/>); Windows' is <see cref="GlobalHotkey"/>.</summary>
[SupportedOSPlatform("macos")]
public sealed class MacShortcutKeys(int id, Action pressed, string place) : IShortcutKeys
{
    private readonly MacHotkey key = new(id, pressed);

    public string? Set(Hotkey? keys) =>
        key.Set(keys) ? null : $"The Mac won't give Ignis {Here.KeyNames(keys!.ToString())}. Pick other keys in Settings, {place}.";

    public void Release() => key.Release();
}

using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;

namespace Webignite.Desktop;

/// <summary>
/// Brings a window to the front. Asking a minimised one to come forward leaves it minimised, so it is opened up first,
/// at the size it had: a window that filled the screen fills it again.
/// </summary>
public static class Front
{
    private static readonly ConditionalWeakTable<Window, StrongBox<WindowState>> Before = [];

    /// <summary>Starts keeping what each window was before it was minimised. Called once, as the app starts.</summary>
    public static void Watch() => Window.WindowStateProperty.Changed.AddClassHandler<Window>((window, change) =>
    {
        if (change.GetNewValue<WindowState>() == WindowState.Minimized)
            Before.AddOrUpdate(window, new StrongBox<WindowState>(change.GetOldValue<WindowState>()));
    });

    public static void Bring(Window window)
    {
        OpenUp(window);
        window.Activate();
    }

    /// <summary>Out of the taskbar, when it is there, without taking the keyboard.</summary>
    public static void OpenUp(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = Before.TryGetValue(window, out var was) && was.Value != WindowState.Minimized ? was.Value : WindowState.Normal;
    }
}

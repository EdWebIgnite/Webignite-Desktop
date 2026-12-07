using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Webignite.Desktop;

/// <summary>
/// When this person last used Ignis itself: a key, a click or a scroll in any of its windows. Other programs don't
/// count, and nor does the mouse only moving over it. Only the time is kept, never what was done; it goes to the sync
/// server with the full sync, where only the workspace's owner can see it.
/// </summary>
public static class AppUse
{
    private static long lastUsedTicks;

    /// <summary>Null until Ignis is used after it starts.</summary>
    public static DateTimeOffset? LastUsed => Interlocked.Read(ref lastUsedTicks) is var ticks and > 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    public static void Touch() => Interlocked.Exchange(ref lastUsedTicks, DateTimeOffset.UtcNow.UtcTicks);

    /// <summary>Listens to every window of the app, once at start, before any control can mark the input as handled.</summary>
    public static void Watch()
    {
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>((_, _) => Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>((_, _) => Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerWheelChangedEvent.AddClassHandler<TopLevel>((_, _) => Touch(), RoutingStrategies.Tunnel, handledEventsToo: true);
    }
}

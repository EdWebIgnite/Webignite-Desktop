using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Webignite.Core.Mac;

namespace Webignite.Desktop.Files;

/// <summary>The Mac round the app: its Dock icon, and a box to say something when there is no window to say it in.</summary>
[SupportedOSPlatform("macos")]
public static class MacDesk
{
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int Informational = 10; // NSInformationalRequest: one bounce. Nothing happens while the app is in front.
    private const nuint StopAlert = 0;

    public static void Bounce() => ObjC.Send(ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication"), "requestUserAttention:", Informational);

    /// <summary>A box of the Mac's own, for when the app can't show one. Waits until it is closed.</summary>
    public static void Alert(string title, string text) =>
        _ = CFUserNotificationDisplayAlert(0, StopAlert, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ObjC.Text(title), ObjC.Text(text), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out _);

    /// <summary>The same box with a question. Enter means no, and so does a box that couldn't be shown.</summary>
    public static bool Ask(string title, string text, string yes, string no)
    {
        const nuint whichButton = 3, second = 1; // the first button is 0, the second kCFUserNotificationAlternateResponse
        return CFUserNotificationDisplayAlert(0, StopAlert, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ObjC.Text(title), ObjC.Text(text),
            ObjC.Text(no), ObjC.Text(yes), IntPtr.Zero, out var answer) == 0 && (answer & whichButton) == second;
    }

    [DllImport(CoreFoundation)]
    private static extern int CFUserNotificationDisplayAlert(double timeout, nuint flags, IntPtr icon, IntPtr sound, IntPtr words,
        IntPtr header, IntPtr message, IntPtr button, IntPtr second, IntPtr third, out nuint answer);
}

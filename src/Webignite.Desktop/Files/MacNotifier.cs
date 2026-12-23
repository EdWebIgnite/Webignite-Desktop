using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Threading;
using Webignite.Core.Mac;

namespace Webignite.Desktop.Files;

/// <summary>
/// The Mac's own notifications, for when Ignis is behind other windows, as <see cref="WindowsNotifier"/> is on
/// Windows. The Mac asks the person once whether Ignis may send them; after that it is their choice in System
/// Settings, Notifications.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacNotifier
{
    private const int BannerAndSound = 2 | 4; // UNAuthorizationOptionSound, UNAuthorizationOptionAlert
    private const int Kept = 50;
    private static MacNotifier? listening;

    private readonly Action bringForward;
    private readonly IntPtr centre;
    private readonly Dictionary<string, Action?> clicks = [];

    /// <summary>Only an app in a proper bundle may send notifications; asking from a loose program would end it.</summary>
    public static bool IsAvailable => ObjC.Send(ObjC.Send(ObjC.Class("NSBundle"), "mainBundle"), "bundleIdentifier") != IntPtr.Zero;

    public MacNotifier(Action bringForward)
    {
        this.bringForward = bringForward;
        listening = this;
        ObjC.Load("UserNotifications");
        centre = ObjC.Send(ObjC.Class("UNUserNotificationCenter"), "currentNotificationCenter");
        ObjC.Send(centre, "setDelegate:", MakeListener());
    }

    /// <summary>Shows a notification. The action runs if it is clicked.</summary>
    public void Show(string title, string text, Action? clicked)
    {
        // Asked each time: the Mac puts the question only once, and answers for itself from then on.
        ObjC.Send(centre, "requestAuthorizationWithOptions:completionHandler:", BannerAndSound, Asked());
        var id = Guid.NewGuid().ToString("N");
        if (clicks.Count >= Kept)
            clicks.Clear();
        clicks[id] = clicked;
        var note = ObjC.New("UNMutableNotificationContent");
        ObjC.Send(note, "setTitle:", ObjC.Text(title));
        ObjC.Send(note, "setBody:", ObjC.Text(text));
        ObjC.Send(centre, "addNotificationRequest:withCompletionHandler:",
            ObjC.Send(ObjC.Class("UNNotificationRequest"), "requestWithIdentifier:content:trigger:", ObjC.Text(id), note, IntPtr.Zero), IntPtr.Zero);
        ObjC.Release(note);
    }

    private static IntPtr asked;

    private static unsafe IntPtr Asked() =>
        asked != IntPtr.Zero ? asked : asked = MacBlock.Take((IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte, IntPtr, void>)&OnAsked);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnAsked(IntPtr block, byte allowed, IntPtr error)
    {
        // A no is the person's own answer: the note is under the bell in Ignis all the same.
    }

    private static unsafe IntPtr MakeListener()
    {
        var type = ObjC.Class("IgnisNoteListener");
        if (type == IntPtr.Zero)
        {
            type = ObjC.NewClass("IgnisNoteListener");
            ObjC.AddMethod(type, "userNotificationCenter:didReceiveNotificationResponse:withCompletionHandler:",
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&OnClicked, "v@:@@@?");
            ObjC.FinishClass(type);
        }
        return ObjC.Send(type, "new");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnClicked(IntPtr self, IntPtr selector, IntPtr centre, IntPtr response, IntPtr done)
    {
        var id = ObjC.Words(ObjC.Send(ObjC.Send(ObjC.Send(response, "notification"), "request"), "identifier")) ?? "";
        Dispatcher.UIThread.Post(() => listening?.Clicked(id));
        ((delegate* unmanaged[Cdecl]<IntPtr, void>)MacBlock.Function(done))(done);
    }

    private void Clicked(string id)
    {
        bringForward();
        if (clicks.Remove(id, out var action))
            action?.Invoke();
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Webignite.Core.Mac;

namespace Webignite.Desktop.Files;

/// <summary>
/// Pasting into another program on a Mac, as <see cref="PasteElsewhere"/> does on Windows: remember which program was
/// in front, and later bring it forward and press Cmd+V there. The Mac lets a program press keys only once the
/// person allows it under Accessibility; until then what was picked stays on the clipboard.
/// </summary>
[SupportedOSPlatform("macos")]
public static class MacPaste
{
    private const string Services = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const ushort V = 9;
    private const ulong Command = 0x100000;
    private static bool asked;

    /// <summary>The program in front right now, by its number, or zero when it is Ignis itself.</summary>
    public static int ProgramInFront()
    {
        var front = ObjC.Send(ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "frontmostApplication");
        var number = front == IntPtr.Zero ? 0 : (int)ObjC.Send(front, "processIdentifier");
        return number == Environment.ProcessId ? 0 : number;
    }

    /// <summary>Whether the person has let Ignis press keys. The first time not, the Mac's own question is shown.</summary>
    public static bool MayPressKeys()
    {
        if (AXIsProcessTrusted() != 0)
            return true;
        if (!asked)
        {
            asked = true;
            var yes = ObjC.Send(ObjC.Class("NSNumber"), "numberWithInt:", 1);
            _ = AXIsProcessTrustedWithOptions(ObjC.Send(ObjC.Class("NSDictionary"), "dictionaryWithObject:forKey:", yes, ObjC.Text("AXTrustedCheckOptionPrompt")));
        }
        return false;
    }

    /// <summary>Brings that program forward. False when it has gone or won't come.</summary>
    public static async Task<bool> BringForwardAsync(int program)
    {
        var app = ObjC.Send(ObjC.Class("NSRunningApplication"), "runningApplicationWithProcessIdentifier:", program);
        if (app == IntPtr.Zero)
            return false;
        // From macOS 14 the program in front has to hand over its place.
        var us = ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication");
        if (ObjC.Knows(us, "yieldActivationToApplication:"))
            ObjC.Send(us, "yieldActivationToApplication:", app);
        const int evenIfBusy = 2; // NSApplicationActivateIgnoringOtherApps
        ObjC.Ask(app, "activateWithOptions:", evenIfBusy);
        for (var waited = Stopwatch.StartNew(); waited.Elapsed < TimeSpan.FromSeconds(1);)
        {
            await Task.Delay(40);
            if (ProgramInFront() == program)
                return true;
        }
        return false;
    }

    /// <summary>Presses Cmd+V in the program in front.</summary>
    public static void PressPaste()
    {
        foreach (var down in new byte[] { 1, 0 })
        {
            var key = CGEventCreateKeyboardEvent(IntPtr.Zero, V, down);
            if (key == IntPtr.Zero)
                return;
            CGEventSetFlags(key, Command);
            CGEventPost(0, key);
            CFRelease(key);
        }
    }

    [DllImport(Services)] private static extern byte AXIsProcessTrusted();
    [DllImport(Services)] private static extern byte AXIsProcessTrustedWithOptions(IntPtr options);
    [DllImport(Services)] private static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort key, byte down);
    [DllImport(Services)] private static extern void CGEventSetFlags(IntPtr pressed, ulong flags);
    [DllImport(Services)] private static extern void CGEventPost(uint where, IntPtr pressed);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static extern void CFRelease(IntPtr thing);
}

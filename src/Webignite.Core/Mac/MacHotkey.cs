using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Webignite.Core.Tools;

namespace Webignite.Core.Mac;

/// <summary>
/// A shortcut that works from any program on a Mac. The Mac hands over just these keys, so it asks the person for no
/// permission. Taken and given back on the screen's thread, where <c>pressed</c> is called too.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacHotkey(int id, Action pressed)
{
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const uint Ours = 0x49474E53, Keyboard = 0x6B657962, Pressed = 5, Direct = 0x2D2D2D2D, KeyId = 0x686B6964; // IGNS, keyb, ----, hkid
    private static readonly ConcurrentDictionary<uint, MacHotkey> Taken = [];
    private static bool listening;
    private readonly Action pressed = pressed;
    private IntPtr registered;

    /// <summary>Takes the keys. False when the Mac won't give them; null keys only give back what was taken.</summary>
    public bool Set(Hotkey? keys)
    {
        Release();
        if (keys is null)
            return true;
        if (MacKeys.Code(keys.Key) is not { } code)
            return false;
        Listen();
        if (RegisterEventHotKey(code, MacKeys.Held(keys), new Id(Ours, (uint)id), GetApplicationEventTarget(), 0, out registered) != 0)
        {
            registered = IntPtr.Zero;
            return false;
        }
        Taken[(uint)id] = this;
        return true;
    }

    public void Release()
    {
        if (registered == IntPtr.Zero)
            return;
        _ = UnregisterEventHotKey(registered);
        registered = IntPtr.Zero;
        Taken.TryRemove((uint)id, out _);
    }

    private static unsafe void Listen()
    {
        if (listening)
            return;
        listening = true;
        var what = new EventType(Keyboard, Pressed);
        _ = InstallEventHandler(GetApplicationEventTarget(), (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int>)&OnPressed, 1, in what, IntPtr.Zero, IntPtr.Zero);
    }

    // Nothing may be thrown back into the Mac's own code, which would end the app.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnPressed(IntPtr next, IntPtr pressed, IntPtr data)
    {
        const int notOurs = -9874; // eventNotHandledErr
        try
        {
            if (GetEventParameter(pressed, Direct, KeyId, IntPtr.Zero, 8, IntPtr.Zero, out var which) != 0
                || which.Owner != Ours || !Taken.TryGetValue(which.Number, out var key))
                return notOurs;
            key.pressed();
            return 0;
        }
#pragma warning disable CA1031 // See above.
        catch (Exception e)
#pragma warning restore CA1031
        {
            System.Diagnostics.Trace.WriteLine(e);
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Id(uint Owner, uint Number);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct EventType(uint Class, uint Kind);

    [DllImport(Carbon)] private static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] private static extern int InstallEventHandler(IntPtr target, IntPtr handler, nuint count, in EventType types, IntPtr data, IntPtr reference);
    [DllImport(Carbon)] private static extern int RegisterEventHotKey(uint key, uint modifiers, Id id, IntPtr target, uint options, out IntPtr reference);
    [DllImport(Carbon)] private static extern int UnregisterEventHotKey(IntPtr reference);
    [DllImport(Carbon)] private static extern int GetEventParameter(IntPtr pressed, uint name, uint type, IntPtr actualType, nuint size, IntPtr actualSize, out Id value);
}

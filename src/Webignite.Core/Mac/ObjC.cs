using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Webignite.Core.Mac;

/// <summary>
/// The Mac's own objects, called the way every Mac program calls them: find a class, send it a message. It is what
/// user32 and shell32 are on Windows. Only ever used behind <c>OperatingSystem.IsMacOS()</c>, on the screen's thread
/// unless Apple says a call may come from any.
/// </summary>
[SupportedOSPlatform("macos")]
public static class ObjC
{
    private const string Library = "/usr/lib/libobjc.A.dylib";

    /// <summary>A rectangle as the Mac measures it, in points.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public readonly record struct Rect(double X, double Y, double Width, double Height);

    /// <summary>Makes a framework's classes findable, e.g. "WebKit". AppKit and Foundation are loaded with the window.</summary>
    public static void Load(string framework) => NativeLibrary.Load($"/System/Library/Frameworks/{framework}.framework/{framework}");

    [DllImport(Library, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern IntPtr objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Library, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Library, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern IntPtr objc_allocateClassPair(IntPtr parent, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr extra);

    [DllImport(Library, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool class_addMethod(IntPtr type, IntPtr selector, IntPtr function, [MarshalAs(UnmanagedType.LPUTF8Str)] string types);

    [DllImport(Library)]
    private static extern void objc_registerClassPair(IntPtr type);

    /// <summary>A class by name. Zero when this Mac doesn't have it.</summary>
    public static IntPtr Class(string name) => objc_getClass(name);

    public static IntPtr Selector(string name) => sel_registerName(name);

    /// <summary>Starts a class of our own, for the Mac to call. Give it methods, then <see cref="FinishClass"/>.</summary>
    public static IntPtr NewClass(string name) => objc_allocateClassPair(Class("NSObject"), name, IntPtr.Zero);

    /// <summary>Gives a class of ours a method. The types are Apple's letters: "v@:@" returns nothing and takes an object.</summary>
    public static bool AddMethod(IntPtr type, string selector, IntPtr function, string types) => class_addMethod(type, Selector(selector), function, types);

    public static void FinishClass(IntPtr type) => objc_registerClassPair(type);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Message(IntPtr to, IntPtr selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Message(IntPtr to, IntPtr selector, IntPtr one);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Message(IntPtr to, IntPtr selector, IntPtr one, IntPtr two);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Message(IntPtr to, IntPtr selector, IntPtr one, IntPtr two, IntPtr three);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Message(IntPtr to, IntPtr selector, IntPtr one, IntPtr two, IntPtr three, IntPtr four);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Message(IntPtr to, IntPtr selector, Rect one, IntPtr two);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern void Message(IntPtr to, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool one);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    private static extern void Message(IntPtr to, IntPtr selector, double one);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool Asks(IntPtr to, IntPtr selector);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool Asks(IntPtr to, IntPtr selector, IntPtr one);

    [DllImport(Library, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool Tries(IntPtr to, IntPtr selector, IntPtr one, IntPtr two, out IntPtr problem);

    /// <summary>Sends a message. Nothing happens, and zero comes back, when there is no object to send it to.</summary>
    public static IntPtr Send(IntPtr to, string selector) => Message(to, Selector(selector));

    public static IntPtr Send(IntPtr to, string selector, IntPtr one) => Message(to, Selector(selector), one);

    public static IntPtr Send(IntPtr to, string selector, IntPtr one, IntPtr two) => Message(to, Selector(selector), one, two);

    public static IntPtr Send(IntPtr to, string selector, IntPtr one, IntPtr two, IntPtr three) => Message(to, Selector(selector), one, two, three);

    public static IntPtr Send(IntPtr to, string selector, IntPtr one, IntPtr two, IntPtr three, IntPtr four) => Message(to, Selector(selector), one, two, three, four);

    public static IntPtr Send(IntPtr to, string selector, Rect one, IntPtr two) => Message(to, Selector(selector), one, two);

    public static void Send(IntPtr to, string selector, bool one) => Message(to, Selector(selector), one);

    public static void Send(IntPtr to, string selector, double one) => Message(to, Selector(selector), one);

    public static bool Ask(IntPtr to, string selector) => Asks(to, Selector(selector));

    public static bool Ask(IntPtr to, string selector, IntPtr one) => Asks(to, Selector(selector), one);

    /// <summary>For messages that can fail and say why: false, with the Mac's own error object.</summary>
    public static bool Try(IntPtr to, string selector, IntPtr one, IntPtr two, out IntPtr problem) => Tries(to, Selector(selector), one, two, out problem);

    /// <summary>Whether an object knows a message, for ones only newer Macs have.</summary>
    public static bool Knows(IntPtr to, string selector) => to != IntPtr.Zero && Asks(to, Selector("respondsToSelector:"), Selector(selector));

    /// <summary>A new object of a class, ours to <see cref="Release"/>.</summary>
    public static IntPtr New(string type) => Send(Class(type), "new");

    public static IntPtr Alloc(string type) => Send(Class(type), "alloc");

    public static void Release(IntPtr thing) => Send(thing, "release");

    /// <summary>Words as the Mac's own text object, cleaned up by the Mac later.</summary>
    public static IntPtr Text(string words)
    {
        var bytes = Marshal.StringToCoTaskMemUTF8(words);
        try
        {
            return Send(Class("NSString"), "stringWithUTF8String:", bytes);
        }
        finally
        {
            Marshal.FreeCoTaskMem(bytes);
        }
    }

    /// <summary>The words in one of the Mac's text objects, or null when there is none.</summary>
    public static string? Words(IntPtr text) => text == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(text, "UTF8String"));

    /// <summary>A web address as the Mac's own, or zero when it can't be one.</summary>
    public static IntPtr Address(string address) => Send(Class("NSURL"), "URLWithString:", Text(address));
}

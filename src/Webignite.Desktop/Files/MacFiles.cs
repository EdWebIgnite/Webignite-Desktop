using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Webignite.Core.Mac;

namespace Webignite.Desktop.Files;

/// <summary>What only a Mac itself can do with a file, as <see cref="WindowsShell"/> is for Windows.</summary>
[SupportedOSPlatform("macos")]
public static class MacFiles
{
    /// <summary>Moves a file or folder to the Bin, from where Finder can put it back.</summary>
    public static void Bin(string path)
    {
        var manager = ObjC.Send(ObjC.Class("NSFileManager"), "defaultManager");
        var file = ObjC.Send(ObjC.Class("NSURL"), "fileURLWithPath:", ObjC.Text(path));
        if (!ObjC.Try(manager, "trashItemAtURL:resultingItemURL:error:", file, IntPtr.Zero, out var problem))
            throw new IOException(ObjC.Words(ObjC.Send(problem, "localizedDescription")) ?? $"{Path.GetFileName(path)} couldn't be moved to the Bin.");
    }

    /// <summary>Opens Finder with the file picked.</summary>
    public static void ShowInFinder(string path) => Run("-R", path);

    public static void OpenTerminal(string folder) => Run("-a", "Terminal", folder);

    private static void Run(params string[] arguments)
    {
        using var open = Process.Start("/usr/bin/open", arguments);
    }

    /// <summary>
    /// Marks a file as from the internet, as Safari and Mail do, so the Mac checks a program before it runs.
    /// </summary>
    public static bool MarkFromInternet(string path, DateTimeOffset now)
    {
        var mark = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"0081;{now.ToUnixTimeSeconds():x8};Ignis;"));
        return setxattr(path, "com.apple.quarantine", mark, (nuint)mark.Length, 0, 0) == 0;
    }

    [DllImport("/usr/lib/libSystem.B.dylib", BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int setxattr([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        byte[] value, nuint size, uint position, int options);
}

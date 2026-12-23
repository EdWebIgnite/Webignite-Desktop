using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Webignite.Desktop.Files;

/// <summary>
/// Windows' own delete, with the questions Explorer asks: none on the way to the Recycle Bin, but always one before
/// something goes for good, whether the place has no bin or the file is too big for it. .NET's own way in
/// (FileSystem.DeleteFile) can only switch every question off or every question on.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsDelete
{
    private const uint Delete = 3;
    private const ushort Silent = 0x0004, NoConfirmation = 0x0010, AllowUndo = 0x0040, WarnWhenForGood = 0x4000;

    // Answered No or Cancel, on the newer and the older versions of Windows.
    private const int Cancelled = 1223, CancelledOld = 0x75;

    /// <summary>True when they were deleted, false when the person said no. Throws when Windows couldn't.</summary>
    public static bool Run(IReadOnlyList<string> paths, bool askFirst)
    {
        var operation = new Operation
        {
            Function = Delete,
            // Each path ends in a null, and the list in one more.
            From = string.Join('\0', paths.Select(Path.GetFullPath)) + "\0\0",
            Flags = (ushort)(AllowUndo | Silent | WarnWhenForGood | (askFirst ? 0 : NoConfirmation)),
        };
        var result = SHFileOperation(ref operation);
        if (operation.Aborted || result is Cancelled or CancelledOld)
            return false;
        if (result != 0)
            throw new IOException($"Windows couldn't delete {(paths.Count == 1 ? Path.GetFileName(paths[0]) : "all of them")}. It may be open in another program, or you may not have permission.");
        return true;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Operation
    {
        public IntPtr Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref Operation operation);
}

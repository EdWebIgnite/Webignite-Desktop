using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using Webignite.Data;

namespace Webignite.Desktop;

/// <summary>
/// After an update: Ignis pinned to the taskbar keeps showing the icon it had when it was pinned. Windows keeps icons
/// by the exe's path, which an update doesn't change, and the installer only renews its own shortcuts (Start menu,
/// desktop), not the one Windows made for the pin. So the pin is pointed at the updated exe's icon again and Windows
/// is told to drop the icons it kept. Runs in the updater's short step, never at start-up.
/// </summary>
internal static class TaskbarPin
{
    /// <summary>Renews the icon on Ignis's taskbar pins. Never throws: a pin left as it was is only a picture.</summary>
    [SupportedOSPlatform("windows")]
    public static void Refresh(string installRoot, string exe)
    {
        try
        {
            var pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
            if (Directory.Exists(pins))
            {
                foreach (var shortcut in Directory.EnumerateFiles(pins, "*.lnk"))
                {
                    try
                    {
                        if (Repoint(shortcut, installRoot, exe))
                            SHChangeNotify(ShcneUpdateItem, ShcnfPathW, shortcut, null);
                    }
                    catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException)
                    {
                        AppLog.Write($"Renewing the icon on the taskbar pin {Path.GetFileName(shortcut)}", e);
                    }
                }
            }
            // What "ie4uinit -show" does: Windows forgets the icons it kept and reads them afresh.
            SHChangeNotify(ShcneAssocChanged, ShcnfIdList, null, null);
        }
        catch (Exception e)
        {
            AppLog.Write("Renewing the taskbar icon after an update", e);
        }
    }

    /// <summary>
    /// Whether a shortcut points at Ignis: its exe, in this install (the folder Velopack installs into, or the
    /// version folder under it). Another app's pin, or a copy of Ignis somewhere else, is left alone.
    /// </summary>
    internal static bool IsOurs(string? target, string installRoot, string exeName)
    {
        if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(installRoot))
            return false;
        // Windows paths, read the same wherever this runs.
        var path = target.Replace('/', '\\');
        if (!string.Equals(path[(path.LastIndexOf('\\') + 1)..], exeName, StringComparison.OrdinalIgnoreCase))
            return false;
        var root = installRoot.Replace('/', '\\').TrimEnd('\\') + "\\";
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    [SupportedOSPlatform("windows")]
    private static bool Repoint(string shortcut, string installRoot, string exe)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            var file = (IPersistFile)link;
            file.Load(shortcut, 2 /* STGM_READWRITE */);
            var buffer = Marshal.AllocHGlobal(MaxPath * 2);
            string? target;
            try
            {
                link.GetPath(buffer, MaxPath, IntPtr.Zero, 0x4 /* SLGP_RAWPATH */);
                target = Marshal.PtrToStringUni(buffer);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            if (!IsOurs(Environment.ExpandEnvironmentVariables(target ?? ""), installRoot, Path.GetFileName(exe)))
                return false;
            link.SetIconLocation(exe, 0);
            file.Save(shortcut, true);
            return true;
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    private const int MaxPath = 1024;
    private const int ShcneUpdateItem = 0x00002000;
    private const int ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;
    private const uint ShcnfPathW = 0x0005;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string? item1, [MarshalAs(UnmanagedType.LPWStr)] string? item2);

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    // IShellLinkW, in vtable order; only GetPath and SetIconLocation are called.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(IntPtr file, int size, IntPtr findData, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription(IntPtr name, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(IntPtr dir, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(IntPtr args, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(IntPtr path, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}

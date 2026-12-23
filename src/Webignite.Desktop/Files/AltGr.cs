using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Webignite.Desktop.Files;

/// <summary>
/// Windows sends AltGr as Ctrl+Alt, so a shortcut like Ctrl+Alt+S would swallow the ß that AltGr+S types on a
/// US-International keyboard. When the shortcut's keys were pressed with AltGr and the keyboard has a letter there,
/// the letter is typed into the program in front and the shortcut doesn't run. Left Ctrl with left Alt always runs it.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class AltGr
{
    private const int Shift = 0x10, Control = 0x11, Menu = 0x12, LeftControl = 0xA2, RightMenu = 0xA5;
    private const uint Keyboard = 1, KeyUp = 0x2, Extended = 0x1, Unicode = 0x4;

    /// <summary>True when the keys were AltGr and a letter, which has been typed.</summary>
    public static bool Typed(uint key, bool shift)
    {
        if (GetAsyncKeyState(RightMenu) >= 0 || Letter(key, shift) is not { } letter)
            return false;
        // AltGr is let go for the letter and pressed again after it, as the person is still holding it.
        var inputs = new List<Input> { Press(RightMenu, KeyUp | Extended), Press(LeftControl, KeyUp) };
        foreach (var unit in letter)
        {
            inputs.Add(Character(unit, 0));
            inputs.Add(Character(unit, KeyUp));
        }
        inputs.Add(Press(LeftControl, 0));
        inputs.Add(Press(RightMenu, Extended));
        return SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<Input>()) > 0;
    }

    // What AltGr with this key types on the keyboard of the program in front, or null for nothing.
    private static string? Letter(uint key, bool shift)
    {
        var held = new byte[256];
        held[Control] = held[LeftControl] = held[Menu] = held[RightMenu] = 0x80;
        if (shift)
            held[Shift] = 0x80;
        var layout = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero));
        var made = new char[8];
        const uint leaveKeyboardAlone = 4;
        var count = ToUnicodeEx(key, 0, held, made, made.Length, leaveKeyboardAlone, layout);
        return count > 0 && !char.IsControl(made[0]) ? new string(made, 0, count) : null;
    }

    private static Input Press(int key, uint flags) => new() { Type = Keyboard, Data = new() { Key = new() { VirtualKey = (ushort)key, Flags = flags } } };

    private static Input Character(char unit, uint flags) => new() { Type = Keyboard, Data = new() { Key = new() { Scan = unit, Flags = Unicode | flags } } };

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    // Windows wants the size of its biggest kind, the mouse's, whichever is sent.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public MouseData Mouse;
        [FieldOffset(0)] public KeyData Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public IntPtr Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyData
    {
        public ushort VirtualKey, Scan;
        public uint Flags, Time;
        public IntPtr Extra;
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ToUnicodeEx(uint key, uint scan, byte[] held, [Out] char[] made, int size, uint flags, IntPtr layout);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
}

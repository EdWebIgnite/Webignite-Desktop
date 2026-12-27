using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;

namespace WinCheck;

/// <summary>The real mouse, keys and screen, through Windows itself.</summary>
internal static partial class Screen
{
    private const uint LeftDown = 0x0002, LeftUp = 0x0004, Wheel = 0x0800, Unicode = 0x0004, KeyUp = 0x0002;
    private const uint CopyPixels = 0x00CC0020, WithLayered = 0x40000000;
    private const int HeaderSize = 40, FileHeaderSize = 14;

    public static void PointAt(int x, int y) => SetCursorPos(x, y);

    public static void WheelDown() => mouse_event(Wheel, 0, 0, -120, 0);

    public static void Click()
    {
        mouse_event(LeftDown, 0, 0, 0, 0);
        mouse_event(LeftUp, 0, 0, 0, 0);
    }

    public static void Type(char letter)
    {
        Input[] keys = [new() { Kind = 1, Scan = letter, Flags = Unicode }, new() { Kind = 1, Scan = letter, Flags = Unicode | KeyUp }];
        if (SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>()) != keys.Length)
            throw new InvalidOperationException("Windows didn't take the key press.");
    }

    /// <summary>What the screen shows in an area, as pixels; also written to a PNG.</summary>
    public static byte[] Shot(PixelRect area, string file)
    {
        int width = area.Width, height = area.Height;
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var before = SelectObject(memory, bitmap);
        var copied = BitBlt(memory, 0, 0, width, height, screen, area.X, area.Y, CopyPixels | WithLayered);
        SelectObject(memory, before);

        // A Windows bitmap file, top row first, 32 bits a pixel.
        var pixels = new byte[width * height * 4];
        var header = new byte[HeaderSize];
        BitConverter.TryWriteBytes(header.AsSpan(0), HeaderSize);
        BitConverter.TryWriteBytes(header.AsSpan(4), width);
        BitConverter.TryWriteBytes(header.AsSpan(8), -height);
        header[12] = 1;
        header[14] = 32;
        var rows = GetDIBits(memory, bitmap, 0, (uint)height, pixels, header, 0);
        DeleteObject(bitmap);
        DeleteDC(memory);
        _ = ReleaseDC(0, screen);
        if (!copied || rows == 0)
            throw new InvalidOperationException("The screen couldn't be read.");

        var bmp = new byte[FileHeaderSize + HeaderSize + pixels.Length];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.TryWriteBytes(bmp.AsSpan(2), bmp.Length);
        bmp[10] = FileHeaderSize + HeaderSize;
        header.CopyTo(bmp, FileHeaderSize);
        pixels.CopyTo(bmp, FileHeaderSize + HeaderSize);
        using var picture = new Bitmap(new MemoryStream(bmp));
        using var to = File.Create(file);
        picture.Save(to, PngBitmapEncoderOptions.Default);
        return pixels;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Kind;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, int data, nint extra);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, byte[] info, uint use);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(nint dc);
}

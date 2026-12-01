using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Webignite.Desktop.Files;

/// <summary>
/// Windows' own icon for a file or folder, or its thumbnail (a PDF's first page, a video's frame), as File Explorer
/// and the Files app show them, through the shell's IShellItemImageFactory. The work is done on one STA thread of its
/// own, started when the first icon is asked for and ended once nothing has been asked for a little while, so
/// nothing of it is running at start-up or after Files is closed. Any failure gives null and the caller keeps its
/// line icon.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ShellIcons
{
    private static readonly Queue<(string Path, int Pixels, bool Thumbnail, TaskCompletionSource<WriteableBitmap?> Done)> Waiting = new();
    private static readonly object Gate = new();
    private static bool running;

    /// <summary>The picture, square and at most this many pixels across; a thumbnail if Windows has one and it is asked for.</summary>
    public static Task<WriteableBitmap?> GetAsync(string path, int pixels, bool thumbnail)
    {
        var done = new TaskCompletionSource<WriteableBitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Gate)
        {
            Waiting.Enqueue((path, Math.Clamp(pixels, 16, 512), thumbnail, done));
            if (!running)
            {
                running = true;
                var thread = new Thread(Work) { IsBackground = true, Name = "Windows icons" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            else
            {
                Monitor.Pulse(Gate);
            }
        }
        return done.Task;
    }

    private static void Work()
    {
        while (true)
        {
            (string Path, int Pixels, bool Thumbnail, TaskCompletionSource<WriteableBitmap?> Done) next;
            lock (Gate)
            {
                // Ten seconds with nothing to do and the thread ends; the next icon starts a new one.
                if (Waiting.Count == 0 && !Monitor.Wait(Gate, TimeSpan.FromSeconds(10)) && Waiting.Count == 0)
                {
                    running = false;
                    return;
                }
                if (Waiting.Count == 0)
                    continue;
                next = Waiting.Dequeue();
            }
            try
            {
                next.Done.TrySetResult(Draw(next.Path, next.Pixels, next.Thumbnail));
            }
            catch (Exception e) when (e is COMException or ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                next.Done.TrySetResult(null);
            }
            catch (Exception e)
            {
                // Anything else is written down, and the file keeps its line icon; the thread carries on.
                Webignite.Data.AppLog.Write("Getting Windows' icon for a file", e);
                next.Done.TrySetResult(null);
            }
        }
    }

    private static WriteableBitmap? Draw(string path, int pixels, bool thumbnail)
    {
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var factory) != 0 || factory is null)
            return null;
        var bitmap = IntPtr.Zero;
        try
        {
            // An icon only, unless a thumbnail is wanted; either way shrunk to fit the size asked for.
            var flags = thumbnail ? 0 : IconOnly;
            if (factory.GetImage(new NativeSize { Width = pixels, Height = pixels }, flags, out bitmap) != 0 || bitmap == IntPtr.Zero)
                return null;
            return Copy(bitmap);
        }
        finally
        {
            if (bitmap != IntPtr.Zero)
                DeleteObject(bitmap);
            Marshal.ReleaseComObject(factory);
        }
    }

    // The shell's picture is a 32-bit bitmap with its colours already weighted by their see-through part.
    private static WriteableBitmap? Copy(IntPtr bitmap)
    {
        if (GetObject(bitmap, Marshal.SizeOf<NativeBitmap>(), out var info) == 0 || info.Width <= 0 || info.Height <= 0)
            return null;
        var header = new BitmapInfo
        {
            Size = Marshal.SizeOf<BitmapInfo>() - sizeof(int),
            Width = info.Width,
            Height = -info.Height, // top row first
            Planes = 1,
            BitCount = 32,
        };
        var screen = GetDC(IntPtr.Zero);
        try
        {
            var picture = new WriteableBitmap(new PixelSize(info.Width, info.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            bool copied;
            using (var buffer = picture.Lock())
            {
                copied = GetDIBits(screen, bitmap, 0, (uint)info.Height, buffer.Address, ref header, 0) != 0;
                if (copied)
                    MakeOpaqueIfNoAlpha(buffer.Address, info.Width * info.Height);
            }
            if (copied)
                return picture;
            picture.Dispose();
            return null;
        }
        finally
        {
            if (ReleaseDC(IntPtr.Zero, screen) == 0)
                Webignite.Data.AppLog.Write("Getting Windows' icon for a file", new IOException("Windows didn't take the screen back."));
        }
    }

    // A photo's thumbnail can come with no see-through part at all (every alpha 0): that means solid, not invisible.
    private static void MakeOpaqueIfNoAlpha(IntPtr pixels, int count)
    {
        var bytes = new byte[count * 4];
        Marshal.Copy(pixels, bytes, 0, bytes.Length);
        for (var i = 3; i < bytes.Length; i += 4)
            if (bytes[i] != 0)
                return;
        for (var i = 3; i < bytes.Length; i += 4)
            bytes[i] = 255;
        Marshal.Copy(bytes, 0, pixels, bytes.Length);
    }

    private const int IconOnly = 0x4; // SIIGBF_ICONONLY

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out IntPtr bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public short Planes;
        public short BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
        public int Colours; // room for one colour entry, unused at 32 bits
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindingContext, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static extern int GetObject(IntPtr thing, int size, out NativeBitmap bitmap);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, IntPtr bits, ref BitmapInfo info, uint usage);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr thing);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);
}

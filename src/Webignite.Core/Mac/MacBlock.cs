using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Webignite.Core.Mac;

/// <summary>A "block", the Mac's way of handing over a function to call later: a small piece of memory with the function in it.</summary>
[SupportedOSPlatform("macos")]
public static class MacBlock
{
    // How Apple lays one out: its kind, flags, the function, and a note of its size, which follows it here.
    private const int FlagsAt = 8, FunctionAt = 16, AboutAt = 24, SizeAt = 40, Whole = 48, ItsSize = 32;
    private const int IsGlobal = 1 << 28; // Never copied or freed by the Mac: it stays ours.

    // Kept for the next use rather than freed: the Mac may still look at one just after calling it.
    private static readonly ConcurrentBag<IntPtr> Spare = [];

    /// <summary>A block round a function of ours, whose first argument is the block itself. Hand it back with <see cref="GiveBack"/>, or keep it for good.</summary>
    public static IntPtr Take(IntPtr function)
    {
        if (!Spare.TryTake(out var block))
        {
            block = Marshal.AllocHGlobal(Whole);
            Marshal.Copy(new byte[Whole], 0, block, Whole);
            Marshal.WriteIntPtr(block, NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"));
            Marshal.WriteInt32(block, FlagsAt, IsGlobal);
            Marshal.WriteIntPtr(block, AboutAt, block + ItsSize);
            Marshal.WriteInt64(block, SizeAt, ItsSize);
        }
        Marshal.WriteIntPtr(block, FunctionAt, function);
        return block;
    }

    public static void GiveBack(IntPtr block) => Spare.Add(block);

    /// <summary>The function in a block the Mac handed us, to call with the block as its first argument.</summary>
    public static IntPtr Function(IntPtr block) => Marshal.ReadIntPtr(block, FunctionAt);
}

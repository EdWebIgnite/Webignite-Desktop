using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace Webignite.Desktop.Files;

/// <summary>
/// Files on the clipboard with whether they were cut or copied, the way Windows marks it, so files cut in Files are moved
/// when pasted in Explorer, and the other way round.
/// </summary>
public static class FileCut
{
    // Windows' own name for it. Four bytes: 2 is move; 5 is copy, or a link.
    private static readonly DataFormat<byte[]> Effect = DataFormat.CreateBytesPlatformFormat("Preferred DropEffect");

    public static DataTransfer Put(IReadOnlyList<IStorageItem> items, bool cut)
    {
        var data = new DataTransfer();
        foreach (var item in items)
            data.Add(DataTransferItem.CreateFile(item));
        if (OperatingSystem.IsWindows())
            data.Add(DataTransferItem.Create(Effect, [cut ? (byte)2 : (byte)5, 0, 0, 0]));
        return data;
    }

    /// <summary>Whether the files on the clipboard were cut, so pasting them moves them.</summary>
    public static async Task<bool> WasCut(IClipboard clipboard) =>
        OperatingSystem.IsWindows() && await clipboard.TryGetValueAsync(Effect) is [var how, ..] && (how & 3) == 2;
}

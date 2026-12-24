using System.Buffers.Binary;

namespace Webignite.Tools;

/// <summary>
/// What a camera wrote in a JPEG besides the picture: when and where it was taken, with what, and the colours it
/// means (the colour profile). Skia leaves them out when it saves, so they are carried over from the file as it was.
/// </summary>
public static class JpegDetails
{
    private static ReadOnlySpan<byte> Exif => "Exif\0\0"u8;
    private static ReadOnlySpan<byte> Profile => "ICC_PROFILE\0"u8;

    /// <summary>
    /// The newly saved JPEG with the old one's camera details and colour profile. The picture itself is the right way
    /// up now, so the details say so, and the small preview kept in them, which shows the old picture, is left out.
    /// </summary>
    public static byte[] Carry(ReadOnlySpan<byte> old, byte[] saved)
    {
        var kept = new List<byte[]>();
        foreach (var (marker, start, length) in Parts(old))
        {
            var body = old.Slice(start + 4, length - 4);
            if (marker == 0xE1 && body.StartsWith(Exif))
            {
                var details = old.Slice(start, length).ToArray();
                if (Upright(details.AsSpan(4 + Exif.Length)))
                    kept.Add(details);
            }
            else if (marker == 0xE2 && body.StartsWith(Profile))
            {
                kept.Add(old.Slice(start, length).ToArray());
            }
        }
        if (kept.Count == 0 || saved.Length < 4 || saved[0] != 0xFF || saved[1] != 0xD8)
            return saved;
        var hasProfile = kept.Exists(p => p[1] == 0xE2);
        using var whole = new MemoryStream(saved.Length + kept.Sum(p => p.Length));
        whole.Write(saved, 0, 2);
        foreach (var part in kept)
            whole.Write(part);
        // Everything Skia wrote, but its own profile when the camera's is there: the colours are as the camera's says.
        var at = 2;
        if (hasProfile)
            foreach (var (marker, start, length) in Parts(saved))
                if (marker == 0xE2 && saved.AsSpan(start + 4, length - 4).StartsWith(Profile))
                {
                    whole.Write(saved, at, start - at);
                    at = start + length;
                }
        whole.Write(saved, at, saved.Length - at);
        return whole.ToArray();
    }

    // The parts before the picture itself: each one's marker, where it starts and how long it is, marker included.
    private static List<(byte Marker, int Start, int Length)> Parts(ReadOnlySpan<byte> jpeg)
    {
        var parts = new List<(byte, int, int)>();
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
            return parts;
        var at = 2;
        while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF && jpeg[at + 1] is not (0xDA or 0xD9))
        {
            var length = 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg[(at + 2)..]);
            if (length < 4 || at + length > jpeg.Length)
                break;
            parts.Add((jpeg[at + 1], at, length));
            at += length;
        }
        return parts;
    }

    // Marks the details as the right way up and drops the preview. False when they can't be read, so they are left out.
    private static bool Upright(Span<byte> tiff)
    {
        if (tiff.Length < 14 || (tiff[0], tiff[1]) is not ((0x49, 0x49) or (0x4D, 0x4D)))
            return false;
        var little = tiff[0] == 0x49;
        var first = Read32(tiff[4..], little);
        if (first > tiff.Length - 2)
            return false;
        var at = (int)first;
        var count = Read16(tiff[at..], little);
        if (at + 2 + count * 12 + 4 > tiff.Length)
            return false;
        for (var i = 0; i < count; i++)
        {
            var entry = tiff.Slice(at + 2 + i * 12, 12);
            if (Read16(entry, little) != 0x0112)
                continue;
            entry[8..].Clear();
            entry[little ? 8 : 9] = 1;
        }
        tiff.Slice(at + 2 + count * 12, 4).Clear(); // where the preview would be found
        return true;
    }

    private static int Read16(ReadOnlySpan<byte> at, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(at) : BinaryPrimitives.ReadUInt16BigEndian(at);

    private static uint Read32(ReadOnlySpan<byte> at, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(at) : BinaryPrimitives.ReadUInt32BigEndian(at);
}

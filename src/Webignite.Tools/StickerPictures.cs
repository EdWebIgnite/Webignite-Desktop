using System.Runtime.InteropServices;
using SkiaSharp;
using Webignite.Core.Chat;

namespace Webignite.Tools;

/// <summary>
/// Reading a picture for chat stickers and writing each sticker as a PNG, straight with Skia. Avalonia's own bitmaps
/// were used before, but on Windows they refused to be made smaller ("Invalid source bitmap type"), which Skia does
/// the same on every PC.
/// </summary>
public static class StickerPictures
{
    /// <summary>The picture's pixels as blue, green, red and alpha, not premultiplied; null when it can't be read.</summary>
    public static StickerPixels? Read(byte[] data)
    {
        using var skData = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(skData);
        if (codec is null)
            return null;
        using var decoded = SKBitmap.Decode(codec);
        if (decoded is null || decoded.Width == 0 || decoded.Height == 0)
            return null;
        var info = new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var pixels = new byte[info.BytesSize];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var image = SKImage.FromBitmap(decoded);
            return image.ReadPixels(info, handle.AddrOfPinnedObject(), info.RowBytes, 0, 0)
                ? new StickerPixels(info.Width, info.Height, pixels)
                : null;
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>
    /// The sticker as a PNG at most <paramref name="largest"/> pixels across, made smaller step by step if it would be
    /// over <paramref name="mostBytes"/>; null when even 64 pixels is too big.
    /// </summary>
    public static byte[]? Png(StickerPixels pixels, int largest, int mostBytes)
    {
        var info = new SKImageInfo(pixels.Width, pixels.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var full = new SKBitmap(info);
        Marshal.Copy(pixels.Data, 0, full.GetPixels(), pixels.Data.Length);
        for (var most = largest; most >= 64; most -= 64)
        {
            var scale = Math.Min(1, (double)most / Math.Max(pixels.Width, pixels.Height));
            var size = new SKImageInfo(Math.Max(1, (int)Math.Round(pixels.Width * scale)), Math.Max(1, (int)Math.Round(pixels.Height * scale)),
                SKColorType.Bgra8888, SKAlphaType.Unpremul);
            using var scaled = size.Width == info.Width && size.Height == info.Height
                ? full.Copy()
                : full.Resize(size, new SKSamplingOptions(SKCubicResampler.Mitchell));
            if (scaled is null)
                return null;
            using var image = SKImage.FromBitmap(scaled);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            if (png is not null && png.Size <= mostBytes)
                return png.ToArray();
        }
        return null;
    }
}

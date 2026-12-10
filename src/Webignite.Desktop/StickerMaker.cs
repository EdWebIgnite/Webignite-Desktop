using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Webignite.Core.Chat;

namespace Webignite.Desktop;

/// <summary>
/// Pictures made into chat stickers: a sheet of several is cut into one each (<see cref="StickerCutting"/>), the white
/// around each is cleared, and each is made at most <see cref="StickerRules.Largest"/> pixels across, as a PNG.
/// </summary>
public static class StickerMaker
{
    /// <summary>The stickers in a picture file, named after it; none when it isn't a picture this PC can read.</summary>
    public static IReadOnlyList<(string Name, byte[] Png)> Make(string fileName, byte[] data)
    {
        if (!ChatRules.LooksLikePicture(data))
            return [];
        StickerPixels sheet;
        try
        {
            using var stream = new MemoryStream(data);
            using var picture = new Bitmap(stream);
            sheet = Pixels(picture);
        }
#pragma warning disable CA1031 // Whatever is wrong with the picture, it simply gives no stickers.
        catch (Exception)
#pragma warning restore CA1031
        {
            return [];
        }
        var areas = StickerCutting.Cut(sheet);
        var made = new List<(string, byte[])>();
        for (var i = 0; i < areas.Count; i++)
        {
            var cleared = StickerCutting.ClearBackground(sheet.Crop(areas[i]));
            if (Png(cleared) is { } png)
                made.Add((StickerRules.NameFor(fileName, i, areas.Count), png));
        }
        return made;
    }

    // The picture's pixels as blue, green, red and alpha, not premultiplied.
    private static StickerPixels Pixels(Bitmap picture)
    {
        var size = picture.PixelSize;
        using var plain = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        var data = new byte[size.Width * size.Height * 4];
        using (var buffer = plain.Lock())
        {
            picture.CopyPixels(buffer);
            for (var row = 0; row < size.Height; row++)
                Marshal.Copy(buffer.Address + row * buffer.RowBytes, data, row * size.Width * 4, size.Width * 4);
        }
        return new StickerPixels(size.Width, size.Height, data);
    }

    // As a PNG no bigger than a sticker is drawn, made smaller still if it would be too big to send.
    private static byte[]? Png(StickerPixels pixels)
    {
        using var full = new WriteableBitmap(new PixelSize(pixels.Width, pixels.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var buffer = full.Lock())
            for (var row = 0; row < pixels.Height; row++)
                Marshal.Copy(pixels.Data, row * pixels.Width * 4, buffer.Address + row * buffer.RowBytes, pixels.Width * 4);
        for (var largest = StickerRules.Largest; largest >= 64; largest -= 64)
        {
            var scale = Math.Min(1, (double)largest / Math.Max(pixels.Width, pixels.Height));
            var size = new PixelSize(Math.Max(1, (int)Math.Round(pixels.Width * scale)), Math.Max(1, (int)Math.Round(pixels.Height * scale)));
            using var stream = new MemoryStream();
            if (size == full.PixelSize)
                full.Save(stream, new PngBitmapEncoderOptions());
            else
            {
                using var scaled = full.CreateScaledBitmap(size, BitmapInterpolationMode.HighQuality);
                scaled.Save(stream, new PngBitmapEncoderOptions());
            }
            if (stream.Length <= StickerRules.MostBytes)
                return stream.ToArray();
        }
        return null;
    }
}

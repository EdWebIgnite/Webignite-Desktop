using SkiaSharp;

namespace Webignite.Tools;

/// <summary>Turning pictures and reading their size, with Skia, which the app already uses to draw.</summary>
public static class PictureTools
{
    /// <summary>The picture's size in pixels as it shows (a phone photo turned the right way), or null when it can't be read.</summary>
    public static (int Width, int Height)? Size(string path)
    {
        using var codec = SKCodec.Create(path);
        if (codec is null)
            return null;
        var (w, h) = (codec.Info.Width, codec.Info.Height);
        return codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom
            ? (h, w) : (w, h);
    }

    /// <summary>Whether a camera kept the picture on its side (or mirrored) and wrote in the file which way is up.</summary>
    public static bool IsTurned(string path)
    {
        using var codec = SKCodec.Create(path);
        return codec is not null && codec.EncodedOrigin != SKEncodedOrigin.TopLeft;
    }

    public static bool IsTurned(byte[] data)
    {
        using var stream = new SKMemoryStream(data);
        using var codec = SKCodec.Create(stream);
        return codec is not null && codec.EncodedOrigin != SKEncodedOrigin.TopLeft;
    }

    /// <summary>The picture the right way up as BGRA pixels, this wide (its own size when no width is given).</summary>
    public static (byte[] Pixels, int Width, int Height) UprightPixels(string path, int? width)
    {
        using var codec = SKCodec.Create(path) ?? throw new IOException($"{Path.GetFileName(path)} isn't a picture Ignis can read.");
        return UprightPixels(codec, width);
    }

    public static (byte[] Pixels, int Width, int Height) UprightPixels(byte[] data, int? width)
    {
        using var stream = new SKMemoryStream(data);
        using var codec = SKCodec.Create(stream) ?? throw new IOException("It isn't a picture Ignis can read.");
        return UprightPixels(codec, width);
    }

    private static (byte[] Pixels, int Width, int Height) UprightPixels(SKCodec codec, int? width)
    {
        var onSide = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var (shownWidth, shownHeight) = onSide ? (codec.Info.Height, codec.Info.Width) : (codec.Info.Width, codec.Info.Height);
        var scale = width is { } wanted ? wanted / (double)shownWidth : 1;
        // A photo is read near the size it is wanted, so a small copy of a big one doesn't take the memory of all of it.
        var read = scale < 1 ? codec.GetScaledDimensions((float)scale) : new SKSizeI(codec.Info.Width, codec.Info.Height);
        using var decoded = Decoded(codec, read) ?? throw new IOException("Couldn't read the picture.");
        using var upright = ImageShrinker.Upright(decoded, codec.EncodedOrigin);
        var size = new SKImageInfo(width ?? shownWidth, Math.Max(1, (int)Math.Round(shownHeight * scale)), SKColorType.Bgra8888, SKAlphaType.Premul);
        using var sized = Sized(upright, size) ?? throw new IOException("Couldn't read the picture.");
        return (sized.Bytes, sized.Width, sized.Height);
    }

    /// <summary>A PNG's pixels as BGRA (four bytes a pixel, top row first), for putting on a PDF page.</summary>
    public static (byte[] Pixels, int Width, int Height) Bgra(byte[] png)
    {
        using var decoded = SKBitmap.Decode(png) ?? throw new IOException("The picture couldn't be read.");
        using var bgra = decoded.Copy(SKColorType.Bgra8888);
        return (bgra.Bytes, bgra.Width, bgra.Height);
    }

    /// <summary>Turns a picture a quarter to the right (90) or left (-90), saving it in place in the same format.</summary>
    public static void Rotate(string path, int degrees)
    {
        using var upright = Upright(path, asWritten: true);
        using var turned = new SKBitmap(upright.Height, upright.Width, upright.ColorType, upright.AlphaType);
        using (var canvas = new SKCanvas(turned))
        {
            canvas.Translate(degrees > 0 ? turned.Width : 0, degrees > 0 ? 0 : turned.Height);
            canvas.RotateDegrees(degrees > 0 ? 90 : -90);
            canvas.DrawBitmap(upright, 0, 0);
        }
        SaveInPlace(turned, path);
    }

    /// <summary>Flips a picture left to right (or top to bottom), saving it in place.</summary>
    public static void Flip(string path, bool topToBottom)
    {
        using var upright = Upright(path, asWritten: true);
        using var flipped = new SKBitmap(upright.Width, upright.Height, upright.ColorType, upright.AlphaType);
        using (var canvas = new SKCanvas(flipped))
        {
            canvas.Scale(topToBottom ? 1 : -1, topToBottom ? -1 : 1, upright.Width / 2f, upright.Height / 2f);
            canvas.DrawBitmap(upright, 0, 0);
        }
        SaveInPlace(flipped, path);
    }

    /// <summary>Keeps only this part of the picture, in its own pixels (as it shows, the right way up), saved in place.</summary>
    public static void Crop(string path, int x, int y, int width, int height)
    {
        using var upright = Upright(path, asWritten: true);
        var area = SKRectI.Intersect(new SKRectI(x, y, x + width, y + height), new SKRectI(0, 0, upright.Width, upright.Height));
        if (area.Width < 1 || area.Height < 1)
            throw new ArgumentException("Pick a part of the picture to keep.");
        using var cropped = new SKBitmap(area.Width, area.Height, upright.ColorType, upright.AlphaType);
        if (!upright.ExtractSubset(cropped, area))
            throw new IOException("Couldn't cut that part out.");
        using var copy = cropped.Copy();
        SaveInPlace(copy, path);
    }

    /// <summary>Makes the picture this many pixels across and down, saved in place.</summary>
    public static void Resize(string path, int width, int height)
    {
        using var upright = Upright(path, asWritten: true);
        using var resized = Sized(upright, new SKImageInfo(width, height, upright.ColorType, upright.AlphaType))
            ?? throw new IOException("Couldn't resize it.");
        SaveInPlace(resized, path);
    }

    // Saved in the file's own format, through a temporary file so a failed save never leaves half a picture.
    private static void SaveInPlace(SKBitmap bitmap, string path)
    {
        var format = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => SKEncodedImageFormat.Jpeg,
            ".webp" => SKEncodedImageFormat.Webp,
            ".bmp" => SKEncodedImageFormat.Bmp,
            _ => SKEncodedImageFormat.Png,
        };
        // PNG and WebP: marked with the colours the file was saved in, which goes in the new one.
        SKColorSpace? colours = null;
        if (format is SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp)
            using (var codec = SKCodec.Create(path))
                colours = codec?.Info.ColorSpace;
        using var pixels = bitmap.PeekPixels();
        using var image = colours is { IsSrgb: false } ? SKImage.FromPixels(pixels.WithColorSpace(colours)) : SKImage.FromBitmap(bitmap);
        colours?.Dispose();
        using var data = image.Encode(format, 95) ?? throw new IOException($"Couldn't save {Path.GetFileName(path)} in its format.");
        var bytes = data.ToArray();
        if (format == SKEncodedImageFormat.Jpeg)
            bytes = JpegDetails.Carry(File.ReadAllBytes(path), bytes);
        var temporary = path + ".saving";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Locked, or marked read-only: nothing is left beside it.
            try
            {
                File.Delete(temporary);
            }
            catch (Exception left) when (left is IOException or UnauthorizedAccessException)
            {
            }
            throw;
        }
    }

    /// <summary>The picture with its see-through parts white, for a format that has none, where they would turn black.</summary>
    internal static SKBitmap OnWhite(SKBitmap picture)
    {
        var solid = new SKBitmap(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(solid);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(picture, 0, 0);
        return solid;
    }

    /// <summary>
    /// A picture to look at: turned the way the camera meant it and shrunk so its longest side is at most
    /// <paramref name="largest"/>, as BGRA pixels. Also its full size, to show.
    /// </summary>
    public static (byte[] Pixels, int Width, int Height, int FullWidth, int FullHeight) ForViewing(string path, int largest)
    {
        using var upright = Upright(path);
        var (fullWidth, fullHeight) = (upright.Width, upright.Height);
        var scale = Math.Min(1.0, (double)largest / Math.Max(fullWidth, fullHeight));
        var info = new SKImageInfo(Math.Max(1, (int)(fullWidth * scale)), Math.Max(1, (int)(fullHeight * scale)), SKColorType.Bgra8888, SKAlphaType.Premul);
        // Resized even at full size, so the pixels always come out as premultiplied BGRA, as the screen wants them.
        using var shown = Sized(upright, info);
        if (shown is null)
            throw new IOException($"Couldn't show the picture in {Path.GetFileName(path)}.");
        return (shown.Bytes, shown.Width, shown.Height, fullWidth, fullHeight);
    }

    /// <summary>
    /// A picture made fit for Claude or ChatGPT to look at: turned the right way, at most <paramref name="longest"/>
    /// pixels on its longer side, as a JPEG (a PNG when it has see-through parts and isn't too big as one). One already small enough in a format
    /// they read comes back as it is. Null when it isn't a picture Skia can read.
    /// </summary>
    public static (byte[] Data, string ContentType)? FitForReading(byte[] data, int longest = 1568, long mostBytes = 3_500_000)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        if (codec is null)
            return null;
        var (w, h) = (codec.Info.Width, codec.Info.Height);
        var kept = codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Png => "image/png",
            SKEncodedImageFormat.Gif => "image/gif",
            SKEncodedImageFormat.Webp => "image/webp",
            _ => null,
        };
        if (kept is not null && Math.Max(w, h) <= longest && data.LongLength <= mostBytes && codec.EncodedOrigin == SKEncodedOrigin.TopLeft)
            return (data, kept);
        using var decoded = Decoded(codec);
        if (decoded is null)
            return null;
        using var upright = ImageShrinker.Upright(decoded, codec.EncodedOrigin);
        var scale = Math.Min(1.0, longest / (double)Math.Max(upright.Width, upright.Height));
        using var sized = scale < 1
            ? Sized(upright, new SKImageInfo(Math.Max(1, (int)(upright.Width * scale)), Math.Max(1, (int)(upright.Height * scale)), upright.ColorType, upright.AlphaType)) ?? throw new IOException("Couldn't make the picture smaller.")
            : upright.Copy();
        if (codec.Info.AlphaType != SKAlphaType.Opaque)
        {
            using var clear = SKImage.FromBitmap(sized);
            using var png = clear.Encode(SKEncodedImageFormat.Png, 100);
            if (png is not null && png.Size <= mostBytes)
                return (png.ToArray(), "image/png");
        }
        using var solid = OnWhite(sized);
        using var image = SKImage.FromBitmap(solid);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        return jpeg is null ? null : (jpeg.ToArray(), "image/jpeg");
    }

    /// <summary>
    /// The picture in the colours screens and websites take for granted (sRGB). Phones save photos in a wider range and
    /// say so in the file; read without a thought for that, their reds and greens come out dull.
    /// </summary>
    internal static SKBitmap? Decoded(SKCodec codec, SKSizeI? size = null)
    {
        var (width, height) = size is { } wanted ? (wanted.Width, wanted.Height) : (codec.Info.Width, codec.Info.Height);
        using var usual = SKColorSpace.CreateSrgb();
        var alpha = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        return SKBitmap.Decode(codec, new SKImageInfo(width, height, SKColorType.Bgra8888, alpha, usual))
            ?? (size is null ? SKBitmap.Decode(codec) : SKBitmap.Decode(codec, new SKImageInfo(width, height, SKColorType.Bgra8888, alpha)));
    }

    /// <summary>
    /// The picture halved until it is less than twice the size it will be drawn at, or null when it is that already.
    /// Drawn much smaller in one go only a few of its dots are looked at, and fine lines turn jagged.
    /// </summary>
    internal static SKBitmap? Stepped(SKBitmap picture, double scale)
    {
        SKBitmap? now = null;
        while (scale <= 0.5)
        {
            var from = now ?? picture;
            if (from.Width < 2 || from.Height < 2)
                break;
            var half = from.Resize(from.Info.WithSize(from.Width / 2, from.Height / 2), new SKSamplingOptions(SKFilterMode.Linear));
            if (half is null)
                break;
            now?.Dispose();
            now = half;
            scale *= 2;
        }
        return now;
    }

    /// <summary>The picture at another size, smooth however much smaller that is.</summary>
    internal static SKBitmap? Sized(SKBitmap picture, SKImageInfo size)
    {
        using var nearer = Stepped(picture, Math.Max(size.Width / (double)picture.Width, size.Height / (double)picture.Height));
        return (nearer ?? picture).Resize(size, new SKSamplingOptions(SKCubicResampler.Mitchell));
    }

    /// <summary>
    /// The picture decoded and turned the way the camera meant it. <paramref name="asWritten"/> leaves the colours as the
    /// file has them, for one saved back with its own colour profile.
    /// </summary>
    internal static SKBitmap Upright(string path, bool asWritten = false)
    {
        using var codec = SKCodec.Create(path) ?? throw new IOException($"{Path.GetFileName(path)} isn't a picture Ignis can read.");
        using var decoded = (asWritten ? SKBitmap.Decode(codec) : Decoded(codec)) ?? throw new IOException($"Couldn't read the picture in {Path.GetFileName(path)}.");
        return ImageShrinker.Upright(decoded, codec.EncodedOrigin);
    }
}

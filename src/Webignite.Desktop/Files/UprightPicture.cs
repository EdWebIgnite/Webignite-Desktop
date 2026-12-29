using Avalonia.Media.Imaging;
using Webignite.Desktop.ViewModels;
using Webignite.Tools;

namespace Webignite.Desktop.Files;

/// <summary>
/// Reads pictures the right way up. A phone keeps a photo as its sensor saw it, often on its side, and writes in the
/// file which way is up; the plain reading leaves that out, so every picture somebody else took is read through here.
/// </summary>
public static class UprightPicture
{
    public static Bitmap Read(string path)
    {
        if (PictureTools.IsTurned(path))
            return Of(PictureTools.UprightPixels(path, null));
        return new Bitmap(path);
    }

    public static Bitmap Read(byte[] data)
    {
        if (PictureTools.IsTurned(data))
            return Of(PictureTools.UprightPixels(data, null));
        using var stream = new MemoryStream(data);
        return new Bitmap(stream);
    }

    /// <summary>A small copy, this wide as it shows.</summary>
    public static Bitmap ToWidth(string path, int width)
    {
        if (PictureTools.IsTurned(path))
            return Of(PictureTools.UprightPixels(path, width));
        using var stream = File.OpenRead(path);
        return Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.MediumQuality);
    }

    public static Bitmap ToWidth(byte[] data, int width)
    {
        if (PictureTools.IsTurned(data))
            return Of(PictureTools.UprightPixels(data, width));
        using var stream = new MemoryStream(data);
        return Bitmap.DecodeToWidth(stream, width);
    }

    private static WriteableBitmap Of((byte[] Pixels, int Width, int Height) picture) => PictureViewModel.ToBitmap(picture.Pixels, picture.Width, picture.Height);
}

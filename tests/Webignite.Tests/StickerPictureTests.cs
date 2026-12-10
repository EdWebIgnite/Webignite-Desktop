using SkiaSharp;
using Webignite.Core.Chat;
using Webignite.Tools;

namespace Webignite.Tests;

public sealed class StickerPictureTests
{
    // A sheet of two big round stickers on white, as a phone photo or a downloaded sheet is: each far wider than a
    // sticker is drawn, so making them smaller is part of it.
    private static byte[] BigSheet()
    {
        using var surface = SKSurface.Create(new SKImageInfo(1600, 800));
        surface.Canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = new SKColor(230, 120, 40), IsAntialias = true };
        surface.Canvas.DrawCircle(400, 400, 330, paint);
        surface.Canvas.DrawCircle(1200, 400, 330, paint);
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    [Fact]
    public void A_big_sheet_is_read_cut_and_each_sticker_made_small_enough_to_send()
    {
        var sheet = StickerPictures.Read(BigSheet());
        Assert.NotNull(sheet);
        Assert.Equal((1600, 800), (sheet.Width, sheet.Height));

        var areas = StickerCutting.Cut(sheet);
        Assert.Equal(2, areas.Count);
        foreach (var area in areas)
        {
            var png = StickerPictures.Png(StickerCutting.ClearBackground(sheet.Crop(area)), StickerRules.Largest, StickerRules.MostBytes);
            Assert.NotNull(png);
            Assert.True(png.Length <= StickerRules.MostBytes);
            using var made = SKBitmap.Decode(png);
            Assert.True(Math.Max(made.Width, made.Height) <= StickerRules.Largest);
            Assert.True(made.Width > 200);
            Assert.Equal(0, made.GetPixel(0, 0).Alpha);
            Assert.Equal(255, made.GetPixel(made.Width / 2, made.Height / 2).Alpha);
        }
    }

    [Fact]
    public void What_isnt_a_picture_gives_nothing()
    {
        Assert.Null(StickerPictures.Read([1, 2, 3, 4]));
    }
}

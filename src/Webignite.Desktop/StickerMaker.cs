using Webignite.Core.Chat;
using Webignite.Tools;

namespace Webignite.Desktop;

/// <summary>
/// Pictures made into chat stickers: a sheet of several is cut into one each (<see cref="StickerCutting"/>), the white
/// around each is cleared, and each is made at most <see cref="StickerRules.Largest"/> pixels across, as a PNG
/// (<see cref="StickerPictures"/>, with Skia).
/// </summary>
public static class StickerMaker
{
    /// <summary>The stickers in a picture file, named after it; none when it isn't a picture this PC can read.</summary>
    public static IReadOnlyList<(string Name, byte[] Png)> Make(string fileName, byte[] data)
    {
        if (!ChatRules.LooksLikePicture(data) || StickerPictures.Read(data) is not { } sheet)
            return [];
        var areas = StickerCutting.Cut(sheet);
        var made = new List<(string, byte[])>();
        for (var i = 0; i < areas.Count; i++)
        {
            var cleared = StickerCutting.ClearBackground(sheet.Crop(areas[i]));
            if (StickerPictures.Png(cleared, StickerRules.Largest, StickerRules.MostBytes) is { } png)
                made.Add((StickerRules.NameFor(fileName, i, areas.Count), png));
        }
        return made;
    }
}

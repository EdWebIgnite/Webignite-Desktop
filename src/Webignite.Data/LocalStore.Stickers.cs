using Webignite.Core.Chat;

namespace Webignite.Data;

/// <summary>The chat's stickers, shared with the team. A removed one is kept marked removed, so the other PC hears of it.</summary>
public sealed partial class LocalStore
{
    private const string StickerContext = "sticker:";

    public Sticker SaveSticker(Sticker sticker)
    {
        Run("INSERT INTO stickers (id, payload) VALUES ($id, $payload) ON CONFLICT (id) DO UPDATE SET payload = excluded.payload",
            ("$id", sticker.Id), ("$payload", Seal(StickerContext + sticker.Id, sticker)));
        return sticker;
    }

    /// <summary>Every sticker, removed ones too.</summary>
    public IReadOnlyList<Sticker> ListStickers() => ReadAll<Sticker>(StickerContext, "SELECT id, payload FROM stickers");

    public Sticker? GetSticker(string id) => Find<Sticker>("stickers", StickerContext, id);
}

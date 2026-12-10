using System.Text.Json;
using Webignite.Core.Chat;
using Webignite.Core.Sync;
using Webignite.Data;

namespace Webignite.Services;

// The chat's stickers, shared by both of you: one added or removed on either PC reaches the other, and the later change
// wins. Each is made into a record once per change (they carry their pictures), not on every sync.
public sealed partial class SyncService
{
    private readonly Dictionary<(string Id, DateTimeOffset Updated), Out> stickersMade = [];

    private List<Out> OutgoingStickers()
    {
        var all = new List<Out>();
        foreach (var sticker in store.ListStickers())
        {
            if (!stickersMade.TryGetValue((sticker.Id, sticker.Updated), out var made))
                stickersMade[(sticker.Id, sticker.Updated)] = made = MakeStored(SyncKinds.Sticker, sticker.Id, sticker);
            all.Add(made);
        }
        return all;
    }

    private Taken TakeInSticker(string id, string json, string fingerprint, List<(string, string, string)> sent)
    {
        if (JsonSerializer.Deserialize<Sticker>(json, StoredJson.Options) is not { } arriving || arriving.Id != id)
            return Taken.Unreadable;
        sent.Add((SyncKinds.Sticker, id, fingerprint));
        if (!StickerRules.TakeArriving(store.GetSticker(id), arriving))
            return Taken.Same;
        store.SaveSticker(arriving);
        return Taken.Changed;
    }
}

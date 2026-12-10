using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Chat;
using Webignite.Core.Writing;

namespace Webignite.Desktop.ViewModels;

// Emoji and stickers in the chat. Emoji go into the words being typed, with the ones used lately first (this PC).
// Stickers are pictures the two of you added, shared through the sync server; a click sends one straight away. A sheet
// of several stickers is cut into one each as it's added (StickerMaker). Their pictures are read only while the
// sticker list is open.
public sealed partial class ChatViewModel
{
    private const string RecentEmojiName = "chat-emoji-recent";

    /// <summary>The emoji used lately on this PC, newest first; the everyday ones before any have been used.</summary>
    public IReadOnlyList<string> RecentEmoji =>
        services.Store.GetSetting<List<string>>(RecentEmojiName) is { Count: > 0 } recent ? recent : EmojiList.Starters;

    /// <summary>An emoji was put in the message: it goes first under Lately.</summary>
    public void UsedEmoji(string emoji) =>
        services.Store.SetSetting(RecentEmojiName, EmojiList.Used(services.Store.GetSetting<List<string>>(RecentEmojiName), emoji).ToList());

    public ObservableCollection<StickerTile> Stickers { get; } = [];

    public bool HasStickers => Stickers.Count > 0;

    public bool NoStickers => Stickers.Count == 0;

    /// <summary>Busy cutting a sheet into stickers.</summary>
    [ObservableProperty] public partial bool AddingStickers { get; set; }

    /// <summary>Removed just now, for Undo.</summary>
    private readonly List<Sticker> removedStickers = [];

    [ObservableProperty] public partial bool CanUndoRemove { get; set; }

    /// <summary>Reads the stickers when the list opens, keeping pictures already read.</summary>
    public void ShowStickers()
    {
        var kept = Stickers.ToDictionary(s => s.Id);
        var now = services.Chat.Stickers();
        foreach (var gone in kept.Values.Where(t => now.All(s => s.Id != t.Id)))
            gone.Dispose();
        Stickers.Clear();
        foreach (var sticker in now)
            Stickers.Add(kept.TryGetValue(sticker.Id, out var tile) ? tile : new StickerTile(sticker, this));
        OnPropertyChanged(nameof(HasStickers));
        OnPropertyChanged(nameof(NoStickers));
    }

    /// <summary>The sticker list closed: its pictures are let go.</summary>
    public void HideStickers()
    {
        foreach (var tile in Stickers)
            tile.Dispose();
        Stickers.Clear();
    }

    /// <summary>Pictures picked to be stickers: each sheet cut into one sticker per picture on it.</summary>
    public async Task AddStickersAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return;
        AddingStickers = true;
        try
        {
            var made = await Task.Run(() =>
            {
                var all = new List<(string Name, byte[] Png)>();
                foreach (var path in paths)
                {
                    try
                    {
                        all.AddRange(StickerMaker.Make(Path.GetFileName(path), File.ReadAllBytes(path)));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Webignite.Data.AppLog.Write("Reading a picture for stickers", e);
                    }
                }
                return all;
            });
            var added = services.Chat.AddStickers(made);
            ShowStickers();
            Say(added.Count switch
            {
                0 => paths.Count == 1 ? "That file has no picture that can be a sticker." : "Those files have no pictures that can be stickers.",
                1 => "Added a sticker. Your partner gets it too.",
                _ => $"Added {added.Count} stickers. Your partner gets them too.",
            }, problem: added.Count == 0);
            if (added.Count > 0)
                services.SyncNowAsync().Forget("Sharing new stickers");
        }
        finally
        {
            AddingStickers = false;
        }
    }

    internal void SendSticker(StickerTile tile)
    {
        if (!CanChat)
        {
            Refresh();
            return;
        }
        if (services.Chat.SendSticker(tile.Id) is null)
            return;
        Say("", problem: false);
        Refresh();
        services.SendChatNowAsync().Forget("Sending a sticker");
        StickerSent?.Invoke();
    }

    /// <summary>A sticker went, so the view can close the list and show it.</summary>
    public event Action? StickerSent;

    internal void RemoveSticker(StickerTile tile)
    {
        if (services.Chat.StickerById(tile.Id) is not { Removed: false } sticker)
            return;
        services.Chat.RemoveSticker(tile.Id);
        removedStickers.Add(sticker);
        CanUndoRemove = true;
        ShowStickers();
        Say($"Removed {(sticker.Name.Length > 0 ? sticker.Name : "the sticker")} for both of you. Messages already sent keep it.", problem: false);
        services.SyncNowAsync().Forget("Sharing a removed sticker");
    }

    [RelayCommand]
    private void UndoRemoveSticker()
    {
        if (removedStickers.Count == 0)
            return;
        services.Chat.RestoreStickers(removedStickers);
        removedStickers.Clear();
        CanUndoRemove = false;
        ShowStickers();
        Say("Put the sticker back.", problem: false);
        services.SyncNowAsync().Forget("Sharing a sticker put back");
    }
}

/// <summary>A sticker in the list: its picture, a click sends it, right-click removes it.</summary>
public sealed partial class StickerTile : IDisposable
{
    private readonly ChatViewModel owner;

    public StickerTile(Sticker sticker, ChatViewModel owner)
    {
        this.owner = owner;
        Id = sticker.Id;
        Name = sticker.Name;
        Picture = ChatBubble.Decode(sticker.Picture, 144);
    }

    public string Id { get; }
    public string Name { get; }
    public Bitmap? Picture { get; }
    public string Tip => Name.Length > 0 ? $"{Name}: click to send" : "Click to send";

    [RelayCommand]
    private void Send() => owner.SendSticker(this);

    [RelayCommand]
    private void Remove() => owner.RemoveSticker(this);

    public void Dispose() => Picture?.Dispose();
}

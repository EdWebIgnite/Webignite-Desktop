using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Stickers in the chat: a sheet picked from the PC is cut into one each, sent with a click, and removed with Undo.</summary>
public sealed class StickerTests
{
    // A sheet of three coloured stickers on white, saved as a PNG.
    private static string SheetFile(string folder)
    {
        const int width = 300, height = 100;
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, (byte)255);
        foreach (var left in new[] { 10, 110, 210 })
            for (var y = 20; y < 80; y++)
                for (var x = left; x < left + 80; x++)
                {
                    var i = (y * width + x) * 4;
                    pixels[i] = 40;
                    pixels[i + 1] = 120;
                    pixels[i + 2] = 230;
                }
        using var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var buffer = bitmap.Lock())
            for (var row = 0; row < height; row++)
                System.Runtime.InteropServices.Marshal.Copy(pixels, row * width * 4, buffer.Address + row * buffer.RowBytes, width * 4);
        var path = Path.Combine(folder, "Eddie.png");
        bitmap.Save(path, new PngBitmapEncoderOptions());
        return path;
    }

    [Fact]
    public Task A_sheet_becomes_stickers_that_send_and_can_be_removed_and_put_back() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Services.Store.SetSetting("team", new TeamSettings
        {
            Me = new Teammate { Id = "eddie", Name = "Eddie" }, Partner = new Teammate { Id = "jaco", Name = "Jaco" },
        });
        var folder = Directory.CreateTempSubdirectory("webignite-stickers-").FullName;
        try
        {
            using var chat = new ChatViewModel(app.Services);
            await chat.AddStickersAsync([SheetFile(folder)]);
            chat.ShowStickers();
            Assert.Equal(3, chat.Stickers.Count);
            Assert.Equal(["Eddie 1", "Eddie 2", "Eddie 3"], chat.Stickers.Select(s => s.Name));
            Assert.All(chat.Stickers, s => Assert.NotNull(s.Picture));
            Assert.Contains("Added 3 stickers", chat.Note, StringComparison.Ordinal);

            // Sent on its own, it shows as a sticker rather than a picture in a bubble.
            var sent = app.Services.Chat.SendSticker(chat.Stickers[0].Id);
            Assert.NotNull(sent);
            chat.Refresh();
            var bubble = Assert.Single(chat.Messages);
            Assert.True(bubble.IsSticker);
            Assert.NotNull(bubble.StickerPicture);
            Assert.Empty(bubble.Files);

            // Removed for both of you, the message already sent keeps it; Undo brings it back.
            chat.Stickers[0].RemoveCommand.Execute(null);
            Assert.Equal(2, chat.Stickers.Count);
            Assert.True(chat.CanUndoRemove);
            chat.Refresh();
            Assert.NotNull(chat.Messages[0].StickerPicture);
            chat.UndoRemoveStickerCommand.Execute(null);
            Assert.Equal(3, chat.Stickers.Count);

            chat.HideStickers();
            Assert.Empty(chat.Stickers);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public Task A_file_with_no_picture_adds_nothing_and_says_so() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var folder = Directory.CreateTempSubdirectory("webignite-stickers-").FullName;
        try
        {
            var path = Path.Combine(folder, "notes.png");
            await File.WriteAllTextAsync(path, "not a picture");
            using var chat = new ChatViewModel(app.Services);
            await chat.AddStickersAsync([path]);
            Assert.True(chat.NoteIsProblem);
            Assert.Empty(app.Services.Chat.Stickers());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public Task Emoji_used_go_first_under_Lately() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var chat = new ChatViewModel(app.Services);
        Assert.Contains("😂", chat.RecentEmoji);
        chat.UsedEmoji("🇿🇦");
        chat.UsedEmoji("🔥");
        Assert.Equal(["🔥", "🇿🇦"], chat.RecentEmoji);
    });
}

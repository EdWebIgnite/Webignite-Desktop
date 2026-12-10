using Webignite.Core.Chat;
using Webignite.Core.Writing;

namespace Webignite.Tests;

public sealed class StickerTests
{
    // A white sheet with coloured blocks drawn on it.
    private static StickerPixels Sheet(int width, int height, params (int X, int Y, int W, int H)[] blocks)
    {
        var data = new byte[width * height * 4];
        Array.Fill(data, (byte)255);
        var sheet = new StickerPixels(width, height, data);
        foreach (var (x0, y0, w, h) in blocks)
            for (var y = y0; y < y0 + h; y++)
                for (var x = x0; x < x0 + w; x++)
                {
                    var i = sheet.At(x, y);
                    data[i] = 30;
                    data[i + 1] = 180;
                    data[i + 2] = 240;
                }
        return sheet;
    }

    [Fact]
    public void A_sheet_is_cut_into_one_sticker_each_by_rows_and_columns()
    {
        var sheet = Sheet(300, 200, (10, 10, 60, 60), (120, 12, 60, 60), (220, 10, 60, 60), (10, 120, 60, 60), (120, 120, 60, 60));
        var cut = StickerCutting.Cut(sheet);
        Assert.Equal(5, cut.Count);
        Assert.Contains(new StickerArea(120, 12, 60, 60), cut);
        Assert.Contains(new StickerArea(10, 120, 60, 60), cut);
    }

    [Fact]
    public void A_small_piece_on_its_own_joins_the_sticker_nearest_it()
    {
        // Confetti above and beside the second sticker, with white between.
        var sheet = Sheet(300, 120, (10, 30, 60, 60), (150, 30, 60, 60), (130, 5, 6, 6), (220, 20, 5, 5));
        var cut = StickerCutting.Cut(sheet);
        Assert.Equal(2, cut.Count);
        Assert.Contains(cut, a => a.Left == 130 && a.Top == 5 && a.Right == 225);
    }

    [Fact]
    public void A_single_picture_gives_one_sticker_trimmed_to_what_is_drawn()
    {
        var cut = StickerCutting.Cut(Sheet(100, 100, (20, 25, 50, 40)));
        Assert.Equal([new StickerArea(20, 25, 50, 40)], cut);
        Assert.Empty(StickerCutting.Cut(Sheet(50, 50)));
    }

    [Fact]
    public void The_white_around_is_cleared_and_the_white_inside_stays()
    {
        // A blue block with a white "eye" in the middle.
        var picture = Sheet(30, 30, (0, 0, 30, 10), (0, 20, 30, 10), (0, 10, 10, 10), (20, 10, 10, 10));
        var cleared = StickerCutting.ClearBackground(picture, margin: 4);
        Assert.Equal(38, cleared.Width);
        Assert.Equal(0, cleared.Data[cleared.At(1, 1) + 3]); // the margin is clear
        Assert.Equal(255, cleared.Data[cleared.At(19, 19) + 3]); // the eye stays white
        Assert.Equal(255, cleared.Data[cleared.At(19, 19)]);
        Assert.Equal(255, cleared.Data[cleared.At(6, 6) + 3]); // the drawing stays solid
    }

    [Fact]
    public void Removed_stickers_are_left_out_and_the_later_change_wins()
    {
        var at = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        var a = new Sticker { Id = "a", Picture = [1], Added = at, Updated = at };
        var b = new Sticker { Id = "b", Picture = [1], Added = at.AddMinutes(1), Updated = at };
        var gone = StickerRules.Remove(b, at.AddHours(1));
        Assert.Empty(gone.Picture);
        Assert.Equal(["a"], StickerRules.Kept([gone, a]).Select(s => s.Id));
        Assert.True(StickerRules.TakeArriving(b, gone));
        Assert.False(StickerRules.TakeArriving(gone, b));
        Assert.True(StickerRules.TakeArriving(null, b));
        Assert.Equal("Eddie 3", StickerRules.NameFor(@"C:\Downloads\Eddie.png", 2, 9));
        Assert.Equal("Eddie", StickerRules.NameFor("Eddie.png", 0, 1));
    }

    [Fact]
    public void A_sticker_message_says_so_in_its_note()
    {
        var message = new ChatMessage { Id = "m", From = "p", StickerId = "a", Files = [new ChatFile("f", StickerRules.FileName, 10, 1)], Sent = DateTimeOffset.UtcNow };
        Assert.True(StickerRules.IsSticker(message));
        Assert.Equal("Sent a sticker.", ChatRules.Preview(message));
    }

    [Fact]
    public void The_emoji_list_has_the_standard_ones_in_groups_with_names()
    {
        Assert.True(EmojiList.All.Count > 1500);
        Assert.Equal("😀", EmojiList.InGroup(0)[0].Text);
        Assert.All(EmojiList.Groups, g => Assert.NotEmpty(EmojiList.InGroup(g.Id)));
        Assert.Contains(EmojiList.All, e => e.Text == "🇿🇦");
    }

    [Fact]
    public void Emoji_are_found_by_the_start_of_their_words()
    {
        Assert.Equal("👍", EmojiList.Find("thumbs up")[0].Text);
        Assert.Contains(EmojiList.Find("lol"), e => e.Text == "😂");
        Assert.Contains(EmojiList.Find("south af"), e => e.Text == "🇿🇦");
        Assert.Empty(EmojiList.Find("   "));
    }

    [Fact]
    public void A_used_emoji_goes_first_and_only_a_few_are_kept()
    {
        var recent = EmojiList.Used(["😂", "👍"], "👍");
        Assert.Equal(["👍", "😂"], recent);
        var many = Enumerable.Range(0, 40).Aggregate((IReadOnlyList<string>)[], (list, i) => EmojiList.Used(list, i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(24, many.Count);
        Assert.Equal("39", many[0]);
    }
}

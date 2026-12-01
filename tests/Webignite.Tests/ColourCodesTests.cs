using System.Globalization;
using Webignite.Core.Files;
using Webignite.Core.Mail;
using Webignite.Core.Tools;

namespace Webignite.Tests;

/// <summary>The colour picker's sums: codes read and written, and the square's colours.</summary>
public sealed class ColourCodesTests
{
    private static readonly Rgba Teal = new(0x39, 0xC4, 0xBB);

    [Theory]
    [InlineData("#39C4BB")]
    [InlineData("39c4bb")]
    [InlineData(" #39C4BB ")]
    [InlineData("#39C4BBFF")]
    [InlineData("rgb(57, 196, 187)")]
    [InlineData("rgb(57 196 187)")]
    [InlineData("RGBA(57, 196, 187, 1)")]
    public void Every_way_of_writing_the_same_colour_reads_the_same(string text) => Assert.Equal(Teal, ColourCodes.Read(text));

    [Fact]
    public void Short_codes_double_each_digit_and_the_last_digits_say_how_solid_it_is()
    {
        Assert.Equal(new Rgba(0x33, 0xCC, 0xBB), ColourCodes.Read("#3CB"));
        Assert.Equal(new Rgba(0x33, 0xCC, 0xBB, 0x88), ColourCodes.Read("#3CB8"));
        Assert.Equal(new Rgba(0x39, 0xC4, 0xBB, 0x80), ColourCodes.Read("#39C4BB80"));
        Assert.Equal(new Rgba(57, 196, 187, 128), ColourCodes.Read("rgba(57, 196, 187, 0.5)"));
        Assert.Equal(new Rgba(57, 196, 187, 128), ColourCodes.Read("rgb(57 196 187 / 50%)"));
    }

    [Fact]
    public void Hsl_is_read_with_or_without_percent_signs()
    {
        var red = new Rgba(255, 0, 0);
        Assert.Equal(red, ColourCodes.Read("hsl(0, 100%, 50%)"));
        Assert.Equal(red, ColourCodes.Read("hsl(360, 100, 50)"));
        Assert.Equal(red, ColourCodes.Read("hsl(0deg 100% 50%)"));
        Assert.Equal(new Rgba(255, 0, 0, 64), ColourCodes.Read("hsla(0, 100%, 50%, 25%)"));
    }

    [Fact]
    public void Bare_numbers_are_read_in_the_format_picked()
    {
        Assert.Equal(Teal, ColourCodes.Read("57, 196, 187", ColourFormat.Rgb));
        Assert.Equal(new Rgba(255, 0, 0), ColourCodes.Read("0, 100, 50", ColourFormat.Hsl));
        Assert.Null(ColourCodes.Read("57, 196, 187", ColourFormat.Hex));
        // A code is a code whatever the format, as people paste them from anywhere.
        Assert.Equal(Teal, ColourCodes.Read("#39C4BB", ColourFormat.Hsl));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("teal")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("rgb(300, 0, 0)")]
    [InlineData("rgb(1, 2)")]
    [InlineData("rgb(1, 2, 3")]
    [InlineData("rgba(1, 2, 3, 2)")]
    [InlineData("hsl(10, 120%, 50%)")]
    public void Anything_else_isnt_a_colour(string? text) => Assert.Null(ColourCodes.Read(text));

    [Fact]
    public void The_box_writes_each_format_in_the_invariant_culture()
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            // A region that writes 0,5 for a half, so nothing slips in from the PC's settings.
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var c = Teal with { A = 0x80 };
            Assert.Equal("39C4BB80", ColourCodes.Write(c, ColourFormat.Hex, alpha: true));
            Assert.Equal("39C4BB", ColourCodes.Write(c, ColourFormat.Hex, alpha: false));
            Assert.Equal("57, 196, 187", ColourCodes.Write(c, ColourFormat.Rgb, alpha: true));
            Assert.Equal("176, 55%, 50%", ColourCodes.Write(c, ColourFormat.Hsl, alpha: true));
            Assert.Equal("#39C4BB", ColourCodes.Kept(Teal));
            Assert.Equal("#39C4BB80", ColourCodes.Kept(c));
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
    }

    [Fact]
    public void What_the_box_writes_it_reads_back()
    {
        Assert.Equal(Teal, ColourCodes.Read(ColourCodes.Write(Teal, ColourFormat.Hex, alpha: false), ColourFormat.Hex));
        Assert.Equal(Teal, ColourCodes.Read(ColourCodes.Write(Teal, ColourFormat.Rgb, alpha: false), ColourFormat.Rgb));
        // HSL is written in whole numbers, so it comes back as a near neighbour (the box keeps the colour unless it is typed over).
        var near = ColourCodes.Read(ColourCodes.Write(Teal, ColourFormat.Hsl, alpha: false), ColourFormat.Hsl)!.Value;
        Assert.InRange(Math.Abs(near.R - Teal.R) + Math.Abs(near.G - Teal.G) + Math.Abs(near.B - Teal.B), 0, 6);
    }

    [Fact]
    public void Opacity_is_a_whole_percentage_and_typed_ones_are_held_to_0_to_100()
    {
        Assert.Equal(100, ColourCodes.Percent(255));
        Assert.Equal(50, ColourCodes.Percent(128));
        Assert.Equal((byte)128, ColourCodes.ReadPercent("50"));
        Assert.Equal((byte)128, ColourCodes.ReadPercent(" 50 % "));
        Assert.Equal((byte)255, ColourCodes.ReadPercent("140"));
        Assert.Equal((byte)0, ColourCodes.ReadPercent("-3"));
        Assert.Null(ColourCodes.ReadPercent("half"));
    }

    [Fact]
    public void Hsv_goes_there_and_back()
    {
        foreach (var c in new[] { Teal, new Rgba(255, 0, 0), new Rgba(0, 0, 0), new Rgba(255, 255, 255), new Rgba(12, 34, 56, 78), new Rgba(250, 10, 200) })
            Assert.Equal(c, ColourCodes.FromHsv(ColourCodes.ToHsv(c)));
        var hsv = ColourCodes.ToHsv(new Rgba(0, 0, 255));
        Assert.Equal(240, hsv.H, 3);
        Assert.Equal(1, hsv.S, 3);
        Assert.Equal(1, hsv.V, 3);
    }

    [Fact]
    public void The_square_is_white_top_left_the_hue_top_right_and_black_along_the_bottom()
    {
        Assert.Equal(new Rgba(255, 255, 255), ColourCodes.FromHsv(ColourCodes.OnSquare(120, 0, 0, pastel: false)));
        Assert.Equal(new Rgba(0, 255, 0), ColourCodes.FromHsv(ColourCodes.OnSquare(120, 1, 0, pastel: false)));
        Assert.Equal(new Rgba(0, 0, 0), ColourCodes.FromHsv(ColourCodes.OnSquare(120, 0.3, 1, pastel: false)));
        Assert.Equal((0.25, 0.5), ColourCodes.WhereOnSquare(new Hsva(10, 0.25, 0.5), pastel: false));
    }

    [Fact]
    public void The_pastel_square_holds_only_soft_light_colours_of_the_same_hue()
    {
        var strongest = ColourCodes.FromHsv(ColourCodes.OnSquare(0, 1, 1, pastel: true)).Rgb;
        var (h, _, l) = Colours.ToHsl(strongest);
        Assert.InRange(h, 0, 1);
        Assert.True(l > 0.55);
        Assert.True(MarkColour.WantsDarkText(ColourCodes.FromHsv(ColourCodes.OnSquare(200, 1, 0, pastel: true)).Rgb));
        // A strong colour sits on the pastel square's edge, and softening it brings it onto the square.
        Assert.Equal((1, 1), ColourCodes.WhereOnSquare(new Hsva(0, 1, 0.2), pastel: true));
        var soft = ColourCodes.Softened(new Hsva(30, 1, 0.2));
        Assert.Equal(new Hsva(30, ColourCodes.PastelMostStrength, ColourCodes.PastelLeastBrightness), soft);
        var (x, y) = ColourCodes.WhereOnSquare(soft, pastel: true);
        Assert.Equal(1, x, 6);
        Assert.Equal(1, y, 6);
    }

    [Fact]
    public void The_hue_stays_put_on_white_grey_and_black()
    {
        var teal = ColourCodes.ToHsv(Teal);
        Assert.Equal(teal.H, ColourCodes.Follow(teal, new Rgba(255, 255, 255)).H);
        Assert.Equal(teal.H, ColourCodes.Follow(teal, new Rgba(128, 128, 128)).H);
        var black = ColourCodes.Follow(teal, new Rgba(0, 0, 0));
        Assert.Equal((teal.H, teal.S, 0d), (black.H, black.S, black.V));
        // The same colour handed back keeps exactly where it was.
        var dragged = new Hsva(200.4, 0.333, 0.777);
        Assert.Equal(dragged, ColourCodes.Follow(dragged, ColourCodes.FromHsv(dragged)));
        Assert.Equal(0, ColourCodes.Follow(teal, new Rgba(255, 0, 0)).H, 3);
    }

    [Fact]
    public void Categories_and_tags_take_a_colour_of_your_own_as_a_code()
    {
        Assert.Equal("teal", MailCategories.Usable("teal"));
        Assert.Equal("#39C4BB", MailCategories.Usable("39c4bb"));
        Assert.Equal("#33CCBB", MailCategories.Usable("#3cb"));
        Assert.Null(MailCategories.Usable("rgb(1, 2, 3)"));
        Assert.Null(MailCategories.Usable("not a colour"));

        var categories = MailCategories.Add([], "Waiting", "#39C4BB");
        Assert.Equal("#39C4BB", categories[0].Colour);
        Assert.Equal("#112233", MailCategories.Change(categories, categories[0].Keyword, "Waiting", "#112233")[0].Colour);
        Assert.Equal("#39C4BB", MailCategories.Change(categories, categories[0].Keyword, "Waiting", "nope")[0].Colour);

        var tags = FileTags.Add([], "Final", "#39C4BB");
        Assert.Equal("#39C4BB", tags[0].Colour);
        Assert.Equal("#AABBCC", FileTags.Change(tags, tags[0].Id, "Final", "#aabbcc")[0].Colour);
    }
}

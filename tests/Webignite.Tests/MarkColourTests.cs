using Webignite.Core.Tools;

namespace Webignite.Tests;

public sealed class MarkColourTests
{
    [Fact]
    public void A_pin_on_a_light_colour_gets_a_dark_number()
    {
        Assert.True(MarkColour.WantsDarkText(MarkColour.Yellow));
        Assert.False(MarkColour.WantsDarkText(MarkColour.Red));
        Assert.False(MarkColour.WantsDarkText(MarkColour.Blue));
    }

    [Fact]
    public void Picked_colours_go_to_the_front_of_the_recent_ones_once()
    {
        var recent = MarkColour.Remember(MarkColour.Starting, MarkColour.Blue);

        Assert.Equal([MarkColour.Blue.Hex, MarkColour.Red.Hex, MarkColour.Yellow.Hex], recent);
        Assert.Equal(new Rgb(0x2A, 0x9D, 0x8F).Hex, MarkColour.Remember(recent, new Rgb(0x2A, 0x9D, 0x8F))[0]);
    }
}

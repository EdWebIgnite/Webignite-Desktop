using Webignite.Phone.Controls;

namespace Webignite.Phone.Tests;

public sealed class ScreenChangeTests
{
    [Fact]
    public void The_screen_before_is_out_of_sight_before_the_next_one_shows()
    {
        for (var done = 0.0; done <= 1.0; done += 0.01)
            Assert.True(ScreenChange.Leaving(done) == 0 || ScreenChange.Arriving(done) == 0, $"Both in sight at {done:0.00}");
    }

    [Fact]
    public void It_starts_on_the_old_screen_and_ends_on_the_new_one_in_its_place()
    {
        Assert.Equal((1, 0, 0), (ScreenChange.Leaving(0), ScreenChange.Arriving(0), ScreenChange.Slid(0)));
        Assert.Equal((0, 1, 1), (ScreenChange.Leaving(1), ScreenChange.Arriving(1), ScreenChange.Slid(1)));
    }

    [Fact]
    public void Neither_fade_nor_slide_ever_goes_back_on_itself()
    {
        for (var done = 0.01; done <= 1.0; done += 0.01)
        {
            Assert.True(ScreenChange.Leaving(done) <= ScreenChange.Leaving(done - 0.01));
            Assert.True(ScreenChange.Arriving(done) >= ScreenChange.Arriving(done - 0.01));
            Assert.True(ScreenChange.Slid(done) >= ScreenChange.Slid(done - 0.01) - 1e-9);
        }
    }
}

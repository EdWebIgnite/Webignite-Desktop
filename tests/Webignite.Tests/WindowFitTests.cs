using Webignite.Core.Layout;

namespace Webignite.Tests;

/// <summary>Where a mail window opens: wholly on the main window's screen, no bigger than it, as it was last left when that fits.</summary>
public sealed class WindowFitTests
{
    // A 1920 x 1080 screen with a 40-pixel taskbar, and a laptop at 1366 x 768 shown at 125%.
    private static readonly ScreenBox Desk = new(0, 0, 1920, 1040);
    private static readonly ScreenBox Laptop = new(0, 0, 1366, 728);

    [Fact]
    public void A_first_mail_window_opens_a_step_in_from_the_main_window_at_its_usual_size()
    {
        var (x, y, width, height) = WindowFit.Place(Desk, new ScreenBox(100, 50, 1400, 900), 1, null);

        Assert.Equal((160, 110), (x, y));
        Assert.Equal((WindowFit.StartWidth, WindowFit.StartHeight), (width, height));
    }

    [Fact]
    public void On_a_small_screen_it_is_made_to_fit_with_its_title_bar_and_Send_in_view()
    {
        var (x, y, width, height) = WindowFit.Place(Laptop, new ScreenBox(0, 0, 1366, 728), 1.25, null);

        Assert.True(height <= 728 / 1.25 - WindowFit.FrameHeight);
        Assert.Equal(WindowFit.StartWidth, width);
        Assert.True(y >= 0);
        Assert.True(y + (height + WindowFit.FrameHeight) * 1.25 <= Laptop.Bottom + 1);
        Assert.True(x + (width + WindowFit.FrameWidth) * 1.25 <= Laptop.Right + 1);
    }

    [Fact]
    public void A_main_window_near_the_bottom_corner_still_gets_the_mail_window_wholly_on_screen()
    {
        var (x, y, width, height) = WindowFit.Place(Desk, new ScreenBox(1500, 700, 400, 300), 1, null);

        Assert.True(x + width + WindowFit.FrameWidth <= Desk.Right);
        Assert.True(y + height + WindowFit.FrameHeight <= Desk.Bottom);
    }

    [Fact]
    public void It_opens_where_and_how_big_it_was_left()
    {
        var last = new ComposePlace(900, 120, 900, 800);

        Assert.Equal((900, 120, 900d, 800d), WindowFit.Place(Desk, new ScreenBox(0, 0, 1920, 1040), 1, last));
    }

    [Fact]
    public void A_place_left_on_another_screen_moves_to_the_main_window_s_screen_and_a_size_too_big_shrinks()
    {
        // Left on a big second screen to the right; the main window is now on the laptop.
        var last = new ComposePlace(2400, 100, 1600, 1200);
        var (x, y, width, height) = WindowFit.Place(Laptop, new ScreenBox(0, 0, 1366, 728), 1, last);

        Assert.True(Laptop.Holds(x, y));
        Assert.True(width <= Laptop.Width - WindowFit.FrameWidth);
        Assert.True(height <= Laptop.Height - WindowFit.FrameHeight);
    }

    [Fact]
    public void It_is_never_made_smaller_than_it_can_be_used_unless_the_screen_itself_is()
    {
        var (_, _, width, height) = WindowFit.Place(Desk, new ScreenBox(0, 0, 800, 600), 1, new ComposePlace(10, 10, 100, 100));

        Assert.Equal((WindowFit.MinWidth, WindowFit.MinHeight), (width, height));
    }
}

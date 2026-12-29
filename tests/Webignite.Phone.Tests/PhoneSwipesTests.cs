namespace Webignite.Phone.Tests;

public sealed class PhoneSwipesTests
{
    private const double Wide = 400;

    [Fact]
    public void A_mail_dragged_slowly_acts_once_it_is_a_good_third_of_the_way()
    {
        Assert.False(PhoneSwipes.Acts(100, Wide, 0));
        Assert.True(PhoneSwipes.Acts(Wide * PhoneSwipes.Far, Wide, 0));
        Assert.True(PhoneSwipes.Acts(-200, Wide, 0));
    }

    [Fact]
    public void A_flick_acts_without_going_far_as_in_gmail()
    {
        Assert.True(PhoneSwipes.Acts(60, Wide, 900));
        Assert.True(PhoneSwipes.Acts(-60, Wide, -900));
        // A twitch of the finger, however quick, does nothing.
        Assert.False(PhoneSwipes.Acts(20, Wide, 2000));
        // Nor does a slow nudge.
        Assert.False(PhoneSwipes.Acts(60, Wide, 100));
    }

    [Fact]
    public void A_thumb_that_hooks_sideways_and_then_goes_down_scrolls_after_all()
    {
        // Taken for a swipe as it landed, then down.
        Assert.True(PhoneSwipes.IsSwipe(12, 3));
        Assert.True(PhoneSwipes.IsScrollAfterAll(14, 20));
        // Still going across, or drifting a little: a swipe.
        Assert.False(PhoneSwipes.IsScrollAfterAll(20, 9));
        Assert.False(PhoneSwipes.IsScrollAfterAll(12, 11));
        // Well on its way, the mail stays the swipe's.
        Assert.False(PhoneSwipes.IsScrollAfterAll(80, 90));
    }

    [Fact]
    public void A_mail_that_locks_its_page_can_still_be_scrolled()
    {
        var page = PhoneMailPage.For("<html><head><style>html,body{height:100%!important;overflow:hidden!important}</style></head><body>Hi</body></html>");
        // Weighed above the mail's own rules, though those come later.
        Assert.Contains("html:root:not(#ignis) body:not(#ignis){overflow:visible!important;height:auto!important;", page, StringComparison.Ordinal);
        Assert.Contains("touch-action:auto!important", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Flicked_back_the_other_way_before_letting_go_it_does_nothing()
    {
        Assert.False(PhoneSwipes.Acts(60, Wide, -900));
        Assert.False(PhoneSwipes.Acts(-60, Wide, 900));
    }

    [Fact]
    public void A_thumbs_arc_is_a_swipe_and_more_down_than_across_is_a_scroll()
    {
        // Too little to say yet.
        Assert.Null(PhoneSwipes.IsSwipe(6, 3));
        // Across, drifting down as a thumb does.
        Assert.True(PhoneSwipes.IsSwipe(30, 18));
        Assert.True(PhoneSwipes.IsSwipe(-14, 4));
        // Down, or as much down as across: the list scrolls.
        Assert.False(PhoneSwipes.IsSwipe(8, 20));
        Assert.False(PhoneSwipes.IsSwipe(15, 15));
        // Straight down, the list scrolls after a few dots, without waiting as long as a swipe has to.
        Assert.False(PhoneSwipes.IsSwipe(1, 6));
        Assert.Null(PhoneSwipes.IsSwipe(1, 5));
        // Nearly as much down as across is not decided until one of them wins.
        Assert.Null(PhoneSwipes.IsSwipe(11, 9.5));
    }
}

using Webignite.Core.Layout;

namespace Webignite.Tests;

public sealed class BackTrailTests
{
    [Fact]
    public void Back_goes_to_each_place_in_turn_and_not_forward_again()
    {
        var trail = new BackTrail<string>();
        trail.Moved("general", "mail");
        trail.Moved("mail", "assistants");

        Assert.True(trail.TryBack(out var first));
        Assert.Equal("mail", first);
        Assert.True(trail.TryBack(out var second));
        Assert.Equal("general", second);
        Assert.False(trail.CanGoBack);
        Assert.False(trail.TryBack(out _));
    }

    [Fact]
    public void Staying_put_is_not_remembered()
    {
        var trail = new BackTrail<string>();
        trail.Moved("mail", "mail");
        Assert.False(trail.CanGoBack);
    }

    [Fact]
    public void Only_the_last_thirty_are_kept()
    {
        var trail = new BackTrail<int>();
        for (var i = 0; i < 40; i++)
            trail.Moved(i, i + 1);

        var count = 0;
        var last = -1;
        while (trail.TryBack(out var place))
        {
            count++;
            last = place;
        }
        Assert.Equal(BackTrail<int>.Most, count);
        Assert.Equal(10, last);
    }
}

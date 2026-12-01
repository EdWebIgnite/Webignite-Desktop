using Webignite.Core.People;

namespace Webignite.Tests;

public sealed class WhoForTests
{
    [Fact]
    public void Filters_let_everything_through_when_off_and_keep_only_the_match_or_the_ones_with_none()
    {
        Assert.True(WhoFor.Passes("sam", "homes", null, null));
        Assert.True(WhoFor.Passes("sam", "homes", "sam", "homes"));
        Assert.False(WhoFor.Passes("alex", "homes", "sam", null));
        Assert.True(WhoFor.Passes(null, null, WhoFor.Nobody, WhoFor.Nobody));
        Assert.False(WhoFor.Passes("sam", null, WhoFor.Nobody, null));
    }

    [Fact]
    public void New_ids_and_colours_are_free_ones()
    {
        Assert.Equal("sam2", WhoFor.FreeId("Sam", ["sam"]));
        Assert.Equal("mercerstudioltd", WhoFor.FreeId("Mercer Studio Ltd", []));
        Assert.Equal("green", WhoFor.NextColour(["blue"]));
    }
}

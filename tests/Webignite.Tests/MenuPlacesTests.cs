using Webignite.Core.Layout;

namespace Webignite.Tests;

public sealed class MenuPlacesTests
{
    [Theory]
    [InlineData(MenuPlaces.Top, true, false)]
    [InlineData(MenuPlaces.Dock, false, true)]
    [InlineData(MenuPlaces.Both, true, true)]
    public void Each_choice_shows_the_tabs_the_dock_or_both(MenuPlaces places, bool tabs, bool dock)
    {
        Assert.Equal(tabs, MenuPlacesRules.ShowsTabs(places));
        Assert.Equal(dock, MenuPlacesRules.ShowsDock(places));
    }
}

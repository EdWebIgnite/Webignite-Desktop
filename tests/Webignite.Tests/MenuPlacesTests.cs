using Webignite.Core.Layout;

namespace Webignite.Tests;

/// <summary>Where the way round the app sits: the side menu, the tabs across the top, the dock, or the tabs and the dock.</summary>
public class MenuPlacesTests
{
    [Fact]
    public void Each_place_shows_its_own_way_round()
    {
        Assert.True(MenuPlacesRules.ShowsSide(MenuPlaces.Side));
        Assert.False(MenuPlacesRules.ShowsTabs(MenuPlaces.Side));
        Assert.False(MenuPlacesRules.ShowsDock(MenuPlaces.Side));
        Assert.True(MenuPlacesRules.ShowsTabs(MenuPlaces.Top));
        Assert.False(MenuPlacesRules.ShowsDock(MenuPlaces.Top));
        Assert.True(MenuPlacesRules.ShowsDock(MenuPlaces.Dock));
        Assert.False(MenuPlacesRules.ShowsTabs(MenuPlaces.Dock));
        Assert.True(MenuPlacesRules.ShowsTabs(MenuPlaces.Both) && MenuPlacesRules.ShowsDock(MenuPlaces.Both));
    }

    [Fact]
    public void A_pc_that_had_the_sidebar_or_the_dock_keeps_it()
    {
        Assert.Equal(MenuPlaces.Side, MenuPlacesRules.Moved(MenuKind.Sidebar, MenuPlaces.Top));
        Assert.Equal(MenuPlaces.Dock, MenuPlacesRules.Moved(MenuKind.Dock, MenuPlaces.Top));
        // A place picked already stays.
        Assert.Equal(MenuPlaces.Both, MenuPlacesRules.Moved(MenuKind.Sidebar, MenuPlaces.Both));
    }
}

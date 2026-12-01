using Webignite.Core.Files;

namespace Webignite.Tests;

public sealed class FolderTabsTests
{
    private static string[] Places(FolderTabs tabs) => [.. tabs.All.Select(t => t.Location)];

    [Fact]
    public void A_new_tab_opens_just_right_of_the_one_on_screen_and_is_shown()
    {
        var tabs = new FolderTabs("A");
        tabs.Add("B");
        tabs.Show(0);
        tabs.Add("C");

        Assert.Equal(["A", "C", "B"], Places(tabs));
        Assert.Equal("C", tabs.Shown.Location);
    }

    [Fact]
    public void A_middle_click_opens_a_tab_behind_without_leaving_the_one_on_screen()
    {
        var tabs = new FolderTabs("A");
        tabs.Add("B", show: false);

        Assert.Equal(["A", "B"], Places(tabs));
        Assert.Equal("A", tabs.Shown.Location);
    }

    [Fact]
    public void Closing_the_tab_on_screen_shows_the_one_that_took_its_place_and_the_last_tab_stays()
    {
        var tabs = new FolderTabs("A");
        tabs.Add("B");
        tabs.Add("C");
        tabs.Show(1);

        Assert.True(tabs.Close(1));
        Assert.Equal("C", tabs.Shown.Location);
        Assert.True(tabs.Close(1));
        Assert.Equal("A", tabs.Shown.Location);
        Assert.False(tabs.Close(0));
        Assert.Equal(["A"], Places(tabs));
    }

    [Fact]
    public void Closing_a_tab_left_of_the_one_on_screen_keeps_it_on_screen()
    {
        var tabs = new FolderTabs("A");
        tabs.Add("B");
        tabs.Add("C");

        tabs.Close(0);
        Assert.Equal("C", tabs.Shown.Location);
    }

    [Fact]
    public void A_duplicate_keeps_its_own_back_and_forward()
    {
        var tabs = new FolderTabs("B");
        tabs.Shown.Back.Push("A");
        var copy = tabs.Duplicate(0)!;

        Assert.Equal("B", copy.Location);
        Assert.Equal(["A"], copy.Back);
        copy.Back.Push("Z");
        Assert.Equal(["A"], tabs.All[0].Back);
        Assert.Same(copy, tabs.Shown);
    }

    [Fact]
    public void Ctrl_tab_goes_round_both_ways()
    {
        var tabs = new FolderTabs("A");
        tabs.Add("B");
        tabs.Add("C");

        tabs.Step(backwards: false);
        Assert.Equal("A", tabs.Shown.Location);
        tabs.Step(backwards: true);
        Assert.Equal("C", tabs.Shown.Location);
    }

    [Fact]
    public void Close_others_and_close_to_the_right()
    {
        var tabs = new FolderTabs("A");
        tabs.Add("B");
        tabs.Add("C");
        tabs.Add("D");

        tabs.CloseToTheRight(1);
        Assert.Equal(["A", "B"], Places(tabs));
        Assert.Equal("B", tabs.Shown.Location);
        tabs.CloseOthers(0);
        Assert.Equal(["A"], Places(tabs));
        Assert.Equal("A", tabs.Shown.Location);
    }

    [Fact]
    public void Moving_a_tab_keeps_the_same_one_on_screen()
    {
        var tabs = new FolderTabs("A");
        tabs.Add("B");
        tabs.Add("C");
        tabs.Show(1);

        tabs.Move(2, 0);
        Assert.Equal(["C", "A", "B"], Places(tabs));
        Assert.Equal("B", tabs.Shown.Location);
    }

    [Fact]
    public void There_is_a_most()
    {
        var tabs = new FolderTabs("A");
        while (tabs.CanAdd)
            tabs.Add("X");

        Assert.Null(tabs.Add("Y"));
        Assert.Equal(FolderTabs.Most, tabs.All.Count);
    }
}

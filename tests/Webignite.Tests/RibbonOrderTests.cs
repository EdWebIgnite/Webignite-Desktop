using Webignite.Core.Layout;

namespace Webignite.Tests;

public class RibbonOrderTests
{
    private static readonly string[] Usual = ["Files", "Notes", "PdfTools", "tool:Calculator", "tool:Ruler"];

    [Fact]
    public void Until_something_is_moved_the_order_is_the_apps_own() =>
        Assert.Equal(Usual, RibbonOrder.Shown(null, Usual));

    [Fact]
    public void One_drops_before_or_after_another()
    {
        Assert.Equal(["tool:Ruler", "Files", "Notes", "PdfTools", "tool:Calculator"], RibbonOrder.Move(null, Usual, "tool:Ruler", "Files", after: false)!);
        Assert.Equal(["Notes", "PdfTools", "Files", "tool:Calculator", "tool:Ruler"], RibbonOrder.Move(null, Usual, "Files", "PdfTools", after: true)!);
    }

    [Theory]
    [InlineData("Files", "Files", true)]
    [InlineData("Files", "Notes", false)]
    [InlineData("Notes", "Files", true)]
    [InlineData("Files", "Gone", true)]
    [InlineData("Gone", "Files", true)]
    public void A_drop_that_changes_nothing_is_no_move(string item, string beside, bool after) =>
        Assert.Null(RibbonOrder.Move(null, Usual, item, beside, after));

    [Fact]
    public void What_an_update_adds_comes_after_what_it_follows_in_the_apps_own_order()
    {
        string[] saved = ["tool:Ruler", "Notes", "Files"];
        Assert.Equal(["tool:Ruler", "Notes", "PdfTools", "tool:Calculator", "Files"], RibbonOrder.Shown(saved, Usual));
        Assert.Equal(["Files", "Notes"], RibbonOrder.Shown(["Notes"], ["Files", "Notes"]));
    }

    [Fact]
    public void A_page_switched_off_keeps_its_place_for_when_it_is_back()
    {
        string[] saved = ["tool:Ruler", "Notes", "Files", "PdfTools", "tool:Calculator"];
        string[] without = ["Files", "PdfTools", "tool:Calculator", "tool:Ruler"];
        Assert.Equal(["tool:Ruler", "Files", "PdfTools", "tool:Calculator"], RibbonOrder.Shown(saved, without));
        var moved = RibbonOrder.Move(saved, without, "tool:Calculator", "Files", after: false)!;
        Assert.Equal(["tool:Ruler", "Notes", "tool:Calculator", "Files", "PdfTools"], RibbonOrder.Shown(moved, Usual));
    }
}

using Webignite.Core.Layout;

namespace Webignite.Tests;

/// <summary>When menus and flyouts ask Windows for frosted glass, and when they keep the solid surface.</summary>
public sealed class PopupGlassTests
{
    [Theory]
    [InlineData(true, 22631, true, false, false, true)]
    [InlineData(true, 22000, true, false, false, true)]
    [InlineData(false, 0, true, false, false, false)]
    [InlineData(true, 19045, true, false, false, false)]
    [InlineData(true, 22631, false, false, false, false)]
    [InlineData(true, 22631, true, true, false, false)]
    [InlineData(true, 22631, true, false, true, false)]
    public void Glass_only_on_Windows_11_with_transparency_on_and_no_saver_or_high_contrast(bool windows, int build, bool transparency, bool saver, bool contrast, bool ask) =>
        Assert.Equal(ask, PopupGlass.Ask(new GlassConditions(windows, build, transparency, saver, contrast)));
}

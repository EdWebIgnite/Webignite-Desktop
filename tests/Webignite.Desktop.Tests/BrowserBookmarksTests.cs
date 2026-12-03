using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The Browser's bookmarks, its tabs put away, and its tab shortcuts.</summary>
public sealed class BrowserBookmarksTests
{
    [Fact]
    public Task The_star_keeps_the_page_in_the_bookmarks_and_takes_it_out_again() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var browser = new BrowserToolViewModel(app.Services);
        browser.Page.CaptureAddress = "https://karoocoffee.co.za/";

        Assert.False(browser.IsBookmarked);
        browser.ToggleBookmarkCommand.Execute(null);

        Assert.True(browser.IsBookmarked);
        Assert.Equal("karoocoffee.co.za", browser.Bookmarks.Single().Title);
        Assert.Equal("https://karoocoffee.co.za/", app.Services.Settings.Browser.Bookmarks.Single().Address);

        // A new window shows the same bookmarks; renamed there, the name is kept.
        using var again = new BrowserToolViewModel(app.Services);
        again.Bookmarks.Single().RenameCommand.Execute("Karoo Coffee");
        Assert.Equal("Karoo Coffee", app.Services.Settings.Browser.Bookmarks.Single().Title);

        again.Bookmarks.Single().RemoveCommand.Execute(null);
        Assert.Empty(app.Services.Settings.Browser.Bookmarks);
        Assert.False(again.HasBookmarks);
    });

    [Fact]
    public Task The_tabs_down_the_side_stay_put_away_in_the_next_window() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using (var browser = new BrowserToolViewModel(app.Services))
        {
            Assert.True(browser.TabsShown);
            browser.ToggleTabsCommand.Execute(null);
            Assert.True(browser.TabsHidden);
        }
        using var next = new BrowserToolViewModel(app.Services);
        Assert.True(next.TabsHidden);
        Assert.Equal("Show the tabs down the side", next.TabsTip);
    });

    [Fact]
    public Task Ctrl_Tab_goes_round_the_tabs_and_a_closed_tab_comes_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        using var browser = new BrowserToolViewModel(app.Services);
        browser.Page.CaptureAddress = "https://one.example/";
        browser.NewTabCommand.Execute(null);
        browser.Page.CaptureAddress = "https://two.example/";
        var second = browser.Current;

        browser.NextTabCommand.Execute(null);
        Assert.Same(browser.Tabs[0], browser.Current);
        browser.NextTabCommand.Execute("back");
        Assert.Same(second, browser.Current);

        browser.CloseCurrentCommand.Execute(null);
        Assert.Single(browser.Tabs);
        browser.ReopenTabCommand.Execute(null);
        Assert.Equal(2, browser.Tabs.Count);
        Assert.Equal("https://two.example/", browser.Page.CaptureAddress);
    });
}

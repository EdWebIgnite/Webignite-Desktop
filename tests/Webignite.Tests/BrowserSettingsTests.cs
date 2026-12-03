using Webignite.Core.Web;

namespace Webignite.Tests;

/// <summary>The Browser's bookmarks: kept once each, named by the page, renamed and taken out.</summary>
public sealed class BrowserSettingsTests
{
    [Fact]
    public void A_page_is_kept_once_at_the_end_and_found_whatever_its_case_or_last_slash()
    {
        var kept = new BrowserSettings().Keep("Karoo Coffee", "https://karoocoffee.co.za/").Keep("", "https://www.bramley.co.za/about");

        Assert.Equal(["Karoo Coffee", "bramley.co.za"], kept.Bookmarks.Select(b => b.Title));
        Assert.True(kept.Has("https://KarooCoffee.co.za"));
        Assert.False(kept.Has("https://karoocoffee.co.za/shop"));

        var again = kept.Keep("Karoo Coffee Roasters", "https://karoocoffee.co.za");
        Assert.Equal(["Karoo Coffee Roasters", "bramley.co.za"], again.Bookmarks.Select(b => b.Title));
    }

    [Fact]
    public void Only_web_pages_are_kept_and_one_can_be_renamed_or_taken_out()
    {
        var kept = new BrowserSettings().Keep("Settings", "edge://settings").Keep("Notes", "file:///c:/notes.txt");
        Assert.Empty(kept.Bookmarks);

        kept = kept.Keep("Bramley", "https://www.bramley.co.za/");
        Assert.Equal("Bramley Builders", kept.Rename("https://www.bramley.co.za", "Bramley Builders").Bookmarks.Single().Title);
        Assert.Equal("bramley.co.za", kept.Rename("https://www.bramley.co.za/", " ").Bookmarks.Single().Title);
        Assert.Empty(kept.Drop("https://WWW.bramley.co.za").Bookmarks);
    }
}

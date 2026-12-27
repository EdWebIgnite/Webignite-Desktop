using Webignite.Core.Writing;

namespace Webignite.Tests;

public sealed class WordPickTests
{
    [Theory]
    [InlineData("Quote QU-1022 for Bosveld", 8, "QU-1022")]
    [InlineData("Quote QU-1022 for Bosveld", 0, "Quote")]
    [InlineData("Mail thandi@bosveld.co.za, please", 9, "thandi@bosveld.co.za")]
    [InlineData("Mail thandi@bosveld.co.za.", 25, ".")]
    [InlineData("It's Ronél's", 6, "Ronél's")]
    [InlineData("one  two", 3, "  ")]
    [InlineData("end", 3, "end")]
    [InlineData("a, b", 1, ",")]
    [InlineData("", 0, "")]
    public void A_double_click_picks_the_whole_word(string text, int at, string word)
    {
        var (start, end) = WordPick.At(text, at);
        Assert.Equal(word, text[start..end]);
    }
}

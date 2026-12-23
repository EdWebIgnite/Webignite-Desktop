using Webignite.Core.Files;
using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>One folder on a Mac has one name, so the block on Ignis's own data can't be walked around.</summary>
public sealed class PathRulesTests
{
    [Theory]
    [InlineData("/Users/eddie/Library", "/Users/eddie/Library")]
    [InlineData("/System/Volumes/Data/Users/eddie/Library", "/Users/eddie/Library")]
    [InlineData("/system/volumes/data/Users/eddie", "/Users/eddie")]
    [InlineData("/System/Volumes/Data", "/")]
    [InlineData("/System/Volumes/Database/x", "/System/Volumes/Database/x")]
    [InlineData("/Users/rene\u0301/x", "/Users/ren\u00e9/x")]
    public void A_mac_path_is_written_one_way(string path, string expected) => Assert.Equal(expected, PathRules.OneNameOnMac(path));

    [Fact]
    public void Capitals_dont_matter_where_the_disk_ignores_them()
    {
        Assert.Equal(StringComparison.OrdinalIgnoreCase, PathRules.CaseOn(ignoresCase: true));
        Assert.Equal(StringComparison.Ordinal, PathRules.CaseOn(ignoresCase: false));
    }

    [Theory]
    [InlineData("Invoice.app")]
    [InlineData("run me.command")]
    [InlineData("Setup.DMG")]
    [InlineData("setup.pkg")]
    public void Mac_programs_are_never_saved_or_attached_by_an_assistant(string name) => Assert.True(AssistantFiles.IsRisky(name));
}

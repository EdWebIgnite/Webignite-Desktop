using Webignite.Core.Files;

namespace Webignite.Tests;

public sealed class FileLookTests
{
    [Theory]
    [InlineData("Projects", true, "Folder", IconTone.Folder)]
    [InlineData("Site visit.JPG", false, "Picture", IconTone.Picture)]
    [InlineData("Brief.pdf", false, "PdfFile", IconTone.Pdf)]
    [InlineData("Sitemap.docx", false, "Quotes", IconTone.Document)]
    [InlineData("Budget.xlsx", false, "Table", IconTone.Sheet)]
    [InlineData("Pitch.pptx", false, "Reports", IconTone.Slides)]
    [InlineData("Walkround.mp4", false, "Camera", IconTone.Media)]
    [InlineData("Photos.zip", false, "Archive", IconTone.Archive)]
    [InlineData("Copy.txt", false, "Notes", IconTone.Plain)]
    [InlineData("backup.xyz", false, "Quotes", IconTone.Plain)]
    public void Each_kind_of_file_has_its_icon_and_colour(string name, bool folder, string icon, IconTone tone) =>
        Assert.Equal((icon, tone), FileIcons.For(name, folder));

    [Fact]
    public void Icon_colours_are_never_red_or_green_and_come_from_the_palette()
    {
        foreach (var tone in Enum.GetValues<IconTone>())
        {
            var brush = FileIcons.Brush(tone);
            Assert.DoesNotContain("Red", brush, StringComparison.Ordinal);
            Assert.DoesNotContain("Green", brush, StringComparison.Ordinal);
            Assert.DoesNotContain("Attention", brush, StringComparison.Ordinal);
            Assert.DoesNotContain("Ok", brush, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Files_of_one_kind_share_an_icon_but_programs_and_folders_keep_their_own()
    {
        Assert.Equal(FileIcons.ShellKey(@"C:\a\One.pdf", false, 16), FileIcons.ShellKey(@"D:\b\two.PDF", false, 16));
        Assert.NotEqual(FileIcons.ShellKey(@"C:\a\One.pdf", false, 16), FileIcons.ShellKey(@"C:\a\One.pdf", false, 32));
        Assert.NotEqual(FileIcons.ShellKey(@"C:\a\Setup.exe", false, 16), FileIcons.ShellKey(@"C:\b\Other.exe", false, 16));
        Assert.NotEqual(FileIcons.ShellKey(@"C:\Users\sam\Downloads", true, 16), FileIcons.ShellKey(@"C:\Users\sam\Documents", true, 16));
        Assert.Equal(FileIcons.ShellKey(@"C:\Users\sam\Downloads\", true, 16), FileIcons.ShellKey(@"c:\users\sam\downloads", true, 16));
    }

    [Fact]
    public void A_thumbnail_is_drawn_again_when_the_file_changes()
    {
        var day = new DateTime(2026, 11, 30, 9, 0, 0);
        Assert.NotEqual(FileIcons.ThumbnailKey(@"C:\a.png", day, 96), FileIcons.ThumbnailKey(@"C:\a.png", day.AddMinutes(1), 96));
    }

    [Fact]
    public void The_cache_keeps_only_so_many_and_lets_go_of_the_oldest()
    {
        var dropped = new List<string>();
        var cache = new BoundedCache<string, string>(2, dropped.Add);
        cache.Add("a", "A");
        cache.Add("b", "B");
        Assert.True(cache.TryGet("a", out _)); // a is now the newest
        cache.Add("c", "C");
        Assert.Equal(2, cache.Count);
        Assert.False(cache.TryGet("b", out _));
        Assert.Equal(["B"], dropped);
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.Equal(["B", "C", "A"], dropped);
    }

    [Fact]
    public void Putting_a_new_picture_under_a_key_lets_the_old_one_go()
    {
        var dropped = new List<string>();
        var cache = new BoundedCache<string, string>(4, dropped.Add);
        cache.Add("a", "A1");
        cache.Add("a", "A2");
        Assert.True(cache.TryGet("a", out var now));
        Assert.Equal("A2", now);
        Assert.Equal(["A1"], dropped);
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundedCache<string, string>(0));
    }

    [Fact]
    public void Folded_headings_are_kept_once_each()
    {
        IReadOnlyList<string> folded = [];
        folded = PlaceFolding.Set(folded, "Tags", fold: true);
        folded = PlaceFolding.Set(folded, "tags", fold: true);
        Assert.Equal(["tags"], folded);
        Assert.True(PlaceFolding.IsFolded(folded, "Tags"));
        folded = PlaceFolding.Set(folded, "TAGS", fold: false);
        Assert.Empty(folded);
        Assert.False(PlaceFolding.IsFolded(new FileSettings().FoldedPlaces, "Folders"));
    }
}

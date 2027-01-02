using Webignite.Core.Files;

namespace Webignite.Tests;

/// <summary>The folder tidy-up: where a loose file belongs, by the person's rules and by what its name says.</summary>
public sealed class FolderTidyTests
{
    private const string Downloads = "/home/me/Downloads";
    private static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0);

    private static FileEntry File(string name) => new(Downloads + "/" + name, name, false, 100, Now.AddDays(-3));

    private static readonly TidyPlace Trimax = new("/work/Trimax", "Trimax", ["Trimax (Pty) Ltd", "Lindiwe Dube"], ["INV-0042"]);
    private static readonly TidyPlace Karoo = new("/work/Karoo Coffee", "Karoo Coffee", ["Karoo Coffee"]);
    private static readonly TidyPlace Website = new("/work/Trimax/Website", "Website", ["Website"], With: ["Trimax (Pty) Ltd"]);
    private static readonly TidyPlace[] Places = [Trimax, Karoo, Website];

    private static string? Where(string name, params TidyRule[] rules) => FolderTidy.Suggest(File(name), rules, Places)?.Folder;

    [Theory]
    [InlineData("Trimax logo.png", "/work/Trimax")]
    [InlineData("logo_TRIMAX-final.svg", "/work/Trimax")]
    [InlineData("KarooCoffee menu.pdf", "/work/Karoo Coffee")]
    [InlineData("karoo-coffee-menu (1).pdf", "/work/Karoo Coffee")]
    [InlineData("INV-0042.pdf", "/work/Trimax")]
    [InlineData("Payment for inv-0042 karoo coffee.pdf", "/work/Trimax")]
    [InlineData("Trimax website mock-up.png", "/work/Trimax/Website")]
    // Anybody's website, part of another word, another number: nothing is suggested.
    [InlineData("Website.pdf", null)]
    [InlineData("trimaxed.pdf", null)]
    [InlineData("INV-00421.pdf", null)]
    [InlineData("holiday.jpg", null)]
    public void A_name_says_where_a_file_belongs(string name, string? folder) => Assert.Equal(folder, Where(name));

    [Fact]
    public void Two_clients_named_alike_strongly_get_no_guess()
    {
        TidyPlace[] places = [new("/work/Alpha", "Alpha", ["Alpha"]), new("/work/Omega", "Omega", ["Omega"])];
        Assert.Null(FolderTidy.Suggest(File("Alpha and Omega.pdf"), [], places));
    }

    [Fact]
    public void The_persons_own_rule_comes_first_and_says_so()
    {
        var rule = new TidyRule { Id = "1", Words = "logo", Kind = KindFilter.Pictures, Folder = "/work/Logos" };
        var found = FolderTidy.Suggest(File("Trimax logo.png"), [rule], Places);
        Assert.Equal(new TidySuggestion("/work/Logos", "Your rule: Pictures with \"logo\" in the name"), found);
        Assert.Equal("/work/Trimax", Where("Trimax logo.pdf", rule));
        // Already there: nothing to do, and no other guess either.
        Assert.Null(Where("Trimax logo.png", rule with { Folder = Downloads }));
    }

    [Fact]
    public void Files_still_busy_are_left_out()
    {
        Assert.True(FolderTidy.LeftOut(File("film.mp4.crdownload"), Now));
        Assert.True(FolderTidy.LeftOut(File("~$Letter.docx"), Now));
        Assert.True(FolderTidy.LeftOut(File("desktop.ini"), Now));
        Assert.True(FolderTidy.LeftOut(File("fresh.pdf") with { Modified = Now.AddSeconds(-20) }, Now));
        Assert.True(FolderTidy.LeftOut(new FileEntry(Downloads + "/old", "old", true, null, Now.AddDays(-3)), Now));
        Assert.False(FolderTidy.LeftOut(File("Letter.docx"), Now));
    }

    [Theory]
    [InlineData("FNB Statement 2026-11 (1).pdf", "FNB Statement", KindFilter.Pdfs)]
    [InlineData("statement_nov_2026.csv", "statement", KindFilter.Documents)]
    [InlineData("setup.exe", "setup", KindFilter.All)]
    public void A_file_makes_a_rule_for_others_like_it(string name, string words, KindFilter kind)
    {
        var rule = FolderTidy.Like(File(name), "/work/Bank", "1");
        Assert.Equal(new TidyRule { Id = "1", Words = words, Kind = kind, Folder = "/work/Bank" }, rule);
        Assert.True(FolderTidy.Fits(File(name), rule!));
    }

    [Fact]
    public void A_name_with_nothing_to_go_by_makes_no_rule() => Assert.Null(FolderTidy.Like(File("IMG_20261201.jpg"), "/work", "1"));

    [Fact]
    public void Rules_are_checked_replaced_and_follow_their_folder()
    {
        var settings = new TidySettings();
        Assert.Equal("Pick the folder they go to.", FolderTidy.Add(settings, new TidyRule { Id = "1", Words = "x" }).Problem);
        Assert.Equal("Type a word from the name, or pick a kind of file.", FolderTidy.Add(settings, new TidyRule { Id = "1", Folder = "/work" }).Problem);
        settings = FolderTidy.Add(settings, new TidyRule { Id = "1", Words = " statement ", Folder = "/work/Bank" }).Changed!;
        settings = FolderTidy.Add(settings, new TidyRule { Id = "2", Words = "Statement", Folder = "/work/Money" }).Changed!;
        Assert.Equal("/work/Money", Assert.Single(settings.Rules).Folder);
        Assert.Equal("/clients/Money", FolderTidy.Moved(settings, "/work", "/clients").Rules[0].Folder);
        Assert.Empty(FolderTidy.Remove(settings, "2").Rules);
    }
}

using System.Text.Json;
using Webignite.Core.Files;
using Webignite.Core.Tools;
using Webignite.Core.Web;
using Webignite.Services;
using Webignite.Tools;

namespace Webignite.Tests;

/// <summary>The Low findings for Computer and Tools from docs/bug-review.md, where the rule lives in Core, Services or Tools.</summary>
public sealed class ComputerLowFixesTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-computer-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_folder_with_a_full_stop_in_its_name_has_no_ending_to_keep()
    {
        var plan = BulkRename.Plan(["2024.03 Shoot", "2024.04 Shoot", "notes.txt"], new() { NumberedName = "New" }, [], new HashSet<string> { "2024.03 Shoot", "2024.04 Shoot" });
        Assert.Equal(["New 01", "New 02", "New 03.txt"], plan.Select(c => c.To));
        // Find and replace works on the whole of a folder's name.
        Assert.Equal("2024.03 Website", BulkRename.Plan(["2024.03 Shoot"], new() { Find = "Shoot", Replace = "Website" }, [], new HashSet<string> { "2024.03 Shoot" })[0].To);
    }

    [Fact]
    public void A_read_only_file_that_was_moved_goes_from_the_old_place()
    {
        var path = Path.Combine(root, "contract.pdf");
        File.WriteAllText(path, "signed");
        var written = File.GetLastWriteTimeUtc(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.True(FileMoves.RemoveMoved(path, new Dictionary<string, CopiedFile> { [path] = new(path, 6, written) }));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(200, true, true, true, null)]
    [InlineData(503, true, true, false, "The site answered with a server error (503).")]
    [InlineData(404, true, true, false, "The site answered, but its home page isn't there (404).")]
    [InlineData(403, true, true, true, "The site answered, but didn't let this check in (403).")]
    [InlineData(200, false, true, true, "The site only answers without https, so browsers call it not secure.")]
    [InlineData(200, true, false, true, "Browsers don't trust the certificate.")]
    public void What_a_home_page_answers_says_whether_the_site_is_up(int status, bool secure, bool trusted, bool up, string? problem) =>
        Assert.Equal((up, problem), Uptime.Read(status, secure, trusted));

    [Fact]
    public void A_speed_test_google_couldnt_finish_is_not_a_score_of_0() =>
        Assert.Throws<JsonException>(() => SpeedReport.Parse("""{"lighthouseResult":{"categories":{"performance":{"score":null}},"audits":{}}}"""));

    [Fact]
    public void Old_temporary_files_go_and_everything_else_stays()
    {
        var now = DateTime.UtcNow;
        string Folder(string name, double daysAgo)
        {
            var path = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            File.WriteAllText(Path.Combine(path, "photo.jpg"), "x");
            Directory.SetLastWriteTimeUtc(path, now.AddDays(-daysAgo));
            return path;
        }
        var old = Folder(TemporaryFiles.Pictures + "a", 2);
        var fresh = Folder(TemporaryFiles.Pictures + "b", 0.5);
        var someoneElses = Folder("other program", 30);
        var halfBackup = Folder(Webignite.Data.Backups.WorkFolder + "c", 2); // Ignis was closed part way
        var recordings = Directory.CreateDirectory(Path.Combine(root, TemporaryFiles.Recordings)).FullName;
        var (oldVideo, freshVideo) = (Path.Combine(recordings, "a.mp4"), Path.Combine(recordings, "b.mp4"));
        File.WriteAllText(oldVideo, "x");
        File.WriteAllText(freshVideo, "x");
        File.SetLastWriteTimeUtc(oldVideo, now.AddDays(-2));

        Assert.Equal(3, TemporaryFiles.Clear(root, now));
        Assert.False(Directory.Exists(old) || Directory.Exists(halfBackup));
        Assert.False(File.Exists(oldVideo));
        Assert.True(Directory.Exists(fresh) && Directory.Exists(someoneElses) && File.Exists(freshVideo));
        Assert.Equal(0, TemporaryFiles.Clear(Path.Combine(root, "not there"), now));
    }

    private string Picture()
    {
        var path = Path.Combine(root, "photo.png");
        using var picture = new SkiaSharp.SKBitmap(40, 40);
        picture.Erase(SkiaSharp.SKColors.SteelBlue);
        using var png = picture.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, png.ToArray());
        return path;
    }

    [Fact]
    public void Social_pictures_never_replace_those_of_an_earlier_run()
    {
        var into = Path.Combine(root, "social");
        var size = SocialSizes.All[0];
        var first = SocialImages.Save(Picture(), "Karoo", [size], SocialFocus.Centre, "png", into).Last;
        var second = SocialImages.Save(Picture(), "Karoo", [size], SocialFocus.Centre, "png", into).Last;
        Assert.NotEqual(first, second);
        Assert.Equal(2, Directory.GetFiles(into).Length);
    }

    [Fact]
    public void A_favicon_set_goes_into_a_folder_of_its_own_where_there_is_one_already()
    {
        Assert.Equal(root, LogoMaker.FaviconFolder(root));
        Assert.Equal(Path.Combine(root, "new"), LogoMaker.FaviconFolder(Path.Combine(root, "new")));
        File.WriteAllText(Path.Combine(root, "favicon.ico"), "the old one");
        Assert.Equal(Path.Combine(root, "Favicons"), LogoMaker.FaviconFolder(root));
        Directory.CreateDirectory(Path.Combine(root, "Favicons"));
        Assert.Equal(Path.Combine(root, "Favicons (2)"), LogoMaker.FaviconFolder(root));
    }
}

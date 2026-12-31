using System.IO.Compression;
using System.Text;
using SkiaSharp;
using Webignite.Core.Files;
using Webignite.Core.Tools;
using Webignite.Services;
using Webignite.Tools;

namespace Webignite.Tests;

/// <summary>The rules and tools behind the third pass over Computer in docs/bug-review.md; each test names its finding.</summary>
public sealed class ComputerThirdPassTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-computer3-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Put(string name, byte[] data)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
        return path;
    }

    private string Put(string name, string words) => Put(name, Encoding.UTF8.GetBytes(words));

    // A picture see-through but for a red square in its middle.
    private static byte[] Clear(int width, int height, SKEncodedImageFormat format, SKColorSpace? colours = null)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul, colours));
        bitmap.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(bitmap))
        using (var red = new SKPaint { Color = new SKColor(220, 30, 30) })
            canvas.DrawRect(width / 4f, height / 4f, width / 2f, height / 2f, red);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 100);
        return data.ToArray();
    }

    [Fact] // C64
    public void A_see_through_picture_in_a_PDF_is_on_white()
    {
        var pdf = PdfMaker.PictureAsPdf(Put("logo.png", Clear(200, 100, SKEncodedImageFormat.Png)));
        using var page = SKBitmap.Decode(PdfEdit.Pictures(pdf)[0]);
        var (corner, middle) = (page.GetPixel(4, 4), page.GetPixel(page.Width / 2, page.Height / 2));
        Assert.True(corner.Red > 245 && corner.Green > 245 && corner.Blue > 245, $"The corner should be white, was {corner}");
        Assert.True(middle.Red > 190 && middle.Green < 70, $"The middle should be red, was {middle}");
    }

    [Theory] // C64
    [InlineData(3_500_000, "image/png", 0)]
    [InlineData(10, "image/jpeg", 255)]
    public void A_big_see_through_WebP_is_never_black_behind(long most, string kind, int alpha)
    {
        var fit = PictureTools.FitForReading(Clear(2000, 1000, SKEncodedImageFormat.Webp), mostBytes: most)!.Value;
        Assert.Equal(kind, fit.ContentType);
        using var read = SKBitmap.Decode(fit.Data);
        var corner = read.GetPixel(4, 4);
        Assert.Equal((1568, alpha), (read.Width, (int)corner.Alpha));
        Assert.True(alpha == 0 || corner.Red > 245, $"The corner should be white, was {corner}");
    }

    [Theory] // C65
    [InlineData(4032, 3024, 793.7, 595.3)]
    [InlineData(3024, 4032, 595.3, 793.7)]
    [InlineData(1000, 9000, 93.5, 841.9)]
    [InlineData(400, 200, 300, 150)]
    public void A_pictures_page_is_at_most_an_A4(int wide, int high, double width, double height)
    {
        var page = PdfPlan.PageFor(wide, high);
        Assert.Equal((width, height), (Math.Round(page.Width, 1), Math.Round(page.Height, 1)));
    }

    [Fact] // C65
    public void Make_smaller_never_draws_a_photo_bigger_than_it_was()
    {
        Assert.Equal(1286, PdfPlan.DrawnWidth(842, 595, 110, 3500));
        Assert.Equal(3500, PdfPlan.DrawnWidth(4032, 3024, 110, 3500));
        var random = new Random(4);
        using var photo = new SKBitmap(2400, 1800, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(photo))
        using (var paint = new SKPaint())
            for (var i = 0; i < 4000; i++)
            {
                paint.Color = new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                canvas.DrawRect(random.Next(2400), random.Next(1800), 60, 60, paint);
            }
        using var image = SKImage.FromBitmap(photo);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var pdf = PdfMaker.PictureAsPdf(Put("photo.jpg", jpeg.ToArray()));
        Assert.True(PdfEdit.Smaller(pdf).Length < pdf.Length / 2);
    }

    [Fact] // C67
    public void A_link_that_leads_back_up_isnt_gone_round()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows lets only some people make links.");
        var site = Path.Combine(root, "site");
        Put("site/a.txt", "one");
        Put("site/pages/b.txt", "two");
        Put("shared/logo.txt", "three");
        Directory.CreateSymbolicLink(Path.Combine(site, "pages", "up"), site);
        Directory.CreateSymbolicLink(Path.Combine(site, "shared"), Path.Combine(root, "shared"));
        Directory.CreateSymbolicLink(Path.Combine(root, "shared", "site"), site);
        Directory.CreateSymbolicLink(Path.Combine(site, "gone"), Path.Combine(root, "nowhere"));

        var below = FolderWalk.Below(site).Select(f => Path.GetRelativePath(site, f.FullName).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["a.txt", "gone", "pages", "pages/b.txt", "pages/up", "shared"], below);

        // A copy has what the link to the other folder holds, once.
        var (folders, files, lost) = FolderWalk.ToCopy(site);
        Assert.Equal(["a.txt", "pages/b.txt", "shared/logo.txt"], files.Select(f => Path.GetRelativePath(site, f).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Equal(["pages", "shared"], folders.Select(f => Path.GetRelativePath(site, f)).Order(StringComparer.Ordinal));
        Assert.Equal([Path.Combine(site, "gone")], lost);
    }

    [Theory] // C68
    [InlineData("one\ntwo\n", "one\r\ntwo\r\n", false, "The words are the same. The files differ only in how they were saved")]
    [InlineData("one\ntwo\n", "one\ntwo\n\n\n", false, "The words are the same. The files differ only in how they were saved")]
    [InlineData("one\ntwo\n", "one  \ntwo\n", true, "The words are the same but for spaces")]
    [InlineData("one\ntwo\n", "one\ntwo\n", false, "The two files are the same.")]
    public void Compare_says_the_same_only_of_files_that_are(string left, string right, bool ignoreSpaces, string said)
    {
        var found = FileComparer.Files(Put("left.txt", left), Put("right.txt", right), ignoreSpaces);
        Assert.StartsWith(said, found.Summary, StringComparison.Ordinal);
        Assert.Equal(left == right, found.Same);
    }

    [Fact] // C68
    public void Compare_sees_an_accent_that_differs_in_Windows_own_letters()
    {
        var found = FileComparer.Files(Put("left.csv", [.. "Ren"u8, 0xE9, .. ";1\n"u8]), Put("right.csv", [.. "Ren"u8, 0xE8, .. ";1\n"u8]), ignoreSpaces: false);
        Assert.Equal("1 line differs: 1 changed.", found.Summary);
        Assert.Equal(("René;1", "Renè;1"), (found.Rows![0].Left, found.Rows[0].Right));
    }

    private static string Sheet(string cells, string book = "")
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Entry(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(xml);
            }
            const string main = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
            Entry("xl/workbook.xml", $"<workbook {main} xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">{book}<sheets><sheet name=\"Due\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Entry("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            Entry("xl/styles.xml", $"<styleSheet {main}><numFmts count=\"4\"><numFmt numFmtId=\"164\" formatCode=\"dd\\ mmm\\ yyyy\"/><numFmt numFmtId=\"165\" formatCode=\"yyyy-mm-dd hh:mm\"/>"
                + "<numFmt numFmtId=\"166\" formatCode=\"[h]:mm\"/><numFmt numFmtId=\"167\" formatCode=\"&quot;days &quot;#,##0.00;[Red]-0\"/></numFmts>"
                + "<cellXfs count=\"7\"><xf numFmtId=\"0\"/><xf numFmtId=\"14\"/><xf numFmtId=\"164\"/><xf numFmtId=\"165\"/><xf numFmtId=\"166\"/><xf numFmtId=\"167\"/><xf numFmtId=\"20\"/></cellXfs></styleSheet>");
            Entry("xl/worksheets/sheet1.xml", $"<worksheet {main}><sheetData><row r=\"1\">{cells}</row></sheetData></worksheet>");
        }
        file.Position = 0;
        return SheetText.Read(file)["Sheet: Due\n".Length..];
    }

    [Theory] // C69
    [InlineData("0", "46387", "46387")]
    [InlineData("1", "46387", "2026-12-31")]
    [InlineData("2", "46387", "2026-12-31")]
    [InlineData("3", "46387.604166666664", "2026-12-31 14:30")]
    [InlineData("4", "1.1041666666666667", "26:30")]
    [InlineData("5", "46387", "46387")]
    [InlineData("6", "0.60416666666666663", "14:30")]
    [InlineData("1", "1", "1900-01-01")]
    [InlineData("1", "-5", "-5")]
    public void A_date_in_a_workbook_is_read_as_a_date(string style, string value, string read) =>
        Assert.Equal(read, Sheet($"<c r=\"A1\" s=\"{style}\"><v>{value}</v></c>"));

    [Fact] // C69
    public void A_workbook_from_an_old_Mac_counts_from_1904() =>
        Assert.Equal("2026-12-31", Sheet("<c r=\"A1\" s=\"1\"><v>44925</v></c>", "<workbookPr date1904=\"1\"/>"));

    [Theory] // C73
    [InlineData(SKEncodedImageFormat.Png, "shot.png")]
    [InlineData(SKEncodedImageFormat.Webp, "shot.webp")]
    public void A_turned_picture_keeps_the_colours_it_was_saved_in(SKEncodedImageFormat format, string name)
    {
        using var wide = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);
        var path = Put(name, Clear(40, 20, format, wide));
        SKColor Middle()
        {
            using var codec = SKCodec.Create(path);
            Assert.False(codec.Info.ColorSpace.IsSrgb);
            var (pixels, width, height) = PictureTools.UprightPixels(path, null);
            var at = (height / 2 * width + width / 2) * 4;
            return new SKColor(pixels[at + 2], pixels[at + 1], pixels[at]);
        }
        var before = Middle();
        PictureTools.Rotate(path, 90);
        PictureTools.Flip(path, topToBottom: false);
        var after = Middle();
        Assert.True(Math.Abs(before.Red - after.Red) < 6 && Math.Abs(before.Green - after.Green) < 6 && Math.Abs(before.Blue - after.Blue) < 6, $"{before} became {after}");
    }

    [Fact] // C76
    public void Renaming_several_warns_when_nothing_is_left_of_a_name()
    {
        var plan = BulkRename.Plan(["Draft.jpg", "Draft 2.jpg", ".gitignore"], new BulkRename.Options { Find = "draft" }, []);
        Assert.Equal(["Nothing would be left of this name.", null, null], plan.Select(c => c.Problem));
        Assert.False(BulkRename.CanApply(plan));
    }

    [Fact] // C77
    public void Small_words_and_ranges()
    {
        string? Left(double minutes) => CopyProgress.TimeLeft(1000, 1000 + (long)(minutes * 6000), TimeSpan.FromSeconds(10));
        Assert.Equal(("About 59 minutes left", "About an hour left", "About an hour left"), (Left(59.2), Left(59.8), Left(61)));
        Assert.StartsWith("About 2 hours", Left(120), StringComparison.Ordinal);

        Assert.Equal([0, 1, 2], PdfPlan.Range("1\u20133", 9).Pages);
        Assert.Equal([4, 3, 2, 8], PdfPlan.Range("5-3, 9", 9).Pages);
        Assert.Equal("Pick pages from 1 to 9.", PdfPlan.Range("12-3", 9).Problem);

        FileEntry File(string name, DateTime when) => new(name, name, false, 1, when);
        var groups = FileLists.Group([File("a", new DateTime(2026, 12, 20)), File("b", new DateTime(2026, 11, 20))], FileGrouping.Date, new DateOnly(2027, 1, 20));
        Assert.Equal(["Last month", "Older"], groups.Select(g => g.Heading));
    }
}

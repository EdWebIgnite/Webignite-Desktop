using System.Globalization;
using System.Text;
using SkiaSharp;
using Webignite.Core.Clients;
using Webignite.Core.Files;
using Webignite.Core.Tools;
using Webignite.Services;
using Webignite.Tools;

namespace Webignite.Tests;

/// <summary>The rules behind the Computer finds of the second pass in docs/bug-review.md (C24 to C63).</summary>
public sealed class ComputerSecondPassTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("webignite-computer2-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Put(string name, string words = "words")
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, words);
        return path;
    }

    // A PDF of some pages, 600 by 800, each saying its number, with a bookmark and a box filled in on the first page.
    // The box has no drawing of its own in the file, as many programs leave it, so whoever shows it has to draw it.
    private static byte[] Form(string typed, int pages = 2)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /Outlines 5 0 R /AcroForm << /Fields [4 0 R] /DR << /Font << /Helv 3 0 R >> >> /DA (/Helv 0 Tf 0 g) >> >>",
            $"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(0, pages).Select(i => $"{7 + i * 2} 0 R"))}] /Count {pages} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Type /Annot /Subtype /Widget /FT /Tx /T (Name) /V ({typed}) /DA (/Helv 24 Tf 0 g) /F 4 /Rect [60 380 500 420] /P 7 0 R >>",
            "<< /Type /Outlines /First 6 0 R /Last 6 0 R /Count 1 >>",
            "<< /Title (Start) /Parent 5 0 R /Dest [7 0 R /Fit] >>",
        };
        for (var i = 0; i < pages; i++)
        {
            var text = $"BT /F1 24 Tf 60 700 Td (Page number {i + 1}) Tj ET";
            objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents " + (8 + i * 2) + " 0 R /Resources << /Font << /F1 3 0 R >> >>"
                + (i == 0 ? " /Annots [4 0 R]" : "") + " >>");
            objects.Add($"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
        }
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    // Whether anything dark is drawn where the box is.
    private static bool BoxIsDrawn(byte[] pdf, int page = 0)
    {
        using var drawn = SKBitmap.Decode(PdfEdit.Pictures(pdf, 72)[page]);
        for (var y = drawn.Height * 380 / 800; y < drawn.Height * 420 / 800; y++)
        {
            for (var x = drawn.Width / 10; x < drawn.Width / 2; x++)
            {
                if (drawn.GetPixel(x, y).Red < 100)
                    return true;
            }
        }
        return false;
    }

    private static bool Has(byte[] pdf, string words) => Encoding.Latin1.GetString(pdf).Contains(words, StringComparison.Ordinal);

    [Fact]
    public void What_was_typed_in_a_form_is_drawn_and_read()
    {
        Assert.True(BoxIsDrawn(Form("Thandi Nkosi")));
        Assert.Contains("Thandi Nkosi", PdfText.Read(Form("Thandi Nkosi")), StringComparison.Ordinal);
    }

    [Fact]
    public void Turning_a_page_keeps_the_form_and_the_bookmarks()
    {
        var file = Form("Thandi Nkosi");
        IReadOnlyList<PdfPage> plan = [new(0, 0), new(0, 1, Turns: 1)];
        var built = PdfEdit.Build([file], plan, []);
        Assert.True(Has(built, "/AcroForm"));
        Assert.True(Has(built, "/Outlines"));
        Assert.True(BoxIsDrawn(built));
        Assert.True(PdfEdit.PageSizes(built)[1].Width > PdfEdit.PageSizes(built)[1].Height);
        Assert.Equal((false, false), PdfEdit.LeavesBehind([file], plan));
    }

    [Fact]
    public void Pages_taken_out_of_a_form_keep_what_was_typed_and_say_what_goes()
    {
        var file = Form("Thandi Nkosi");
        IReadOnlyList<PdfPage> plan = [new(0, 1), new(0, 0)];
        var built = PdfEdit.Build([file], plan, []);
        Assert.True(BoxIsDrawn(built, page: 1));
        Assert.Equal((true, true), PdfEdit.LeavesBehind([file], plan));
        Assert.Contains("can't be filled in again, and the bookmarks were left out", PdfPlan.LeftBehind(true, true), StringComparison.Ordinal);
        Assert.Equal("", PdfPlan.LeftBehind(false, false));

        var (one, both) = (Path.Combine(root, "one.pdf"), Path.Combine(root, "both.pdf"));
        File.WriteAllBytes(one, file);
        PdfMaker.Combine([one, one], both);
        Assert.True(BoxIsDrawn(File.ReadAllBytes(both), page: 2));
    }

    [Fact]
    public void Words_put_on_a_form_page_dont_hide_what_was_typed()
    {
        var stamp = new PdfStamp(0, 0.1, 0.8, 0.3, 0.02) { Text = "Signed in Pretoria" };
        var built = PdfEdit.Build([Form("Thandi Nkosi")], [new(0, 0), new(0, 1)], [stamp]);
        Assert.True(BoxIsDrawn(built));
        Assert.Contains("Signed in Pretoria", PdfText.Read(built), StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_split_gets_a_name_windows_can_keep()
    {
        Assert.Equal("Quote (pages 1-3, 7).pdf", PdfPlan.PartName("Quote.pdf", [0, 1, 2, 6]));
        Assert.Equal("Quote (100 pages).pdf", PdfPlan.PartName("Quote.pdf", [.. Enumerable.Range(0, 100).Select(i => i * 2)]));
    }

    // A photo 40 by 20 as the sensor saw it, red on its left, marked by the camera as standing on its side.
    private static byte[] SidewaysPhoto()
    {
        using var photo = new SKBitmap(40, 20);
        using (var canvas = new SKCanvas(photo))
        {
            canvas.Clear(SKColors.Blue);
            canvas.DrawRect(0, 0, 20, 20, new SKPaint { Color = SKColors.Red });
        }
        using var image = SKImage.FromBitmap(photo);
        var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 95).ToArray();
        // The mark: an Exif block with only which way is up in it, 6 for "turn it right".
        byte[] exif = [0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "MM"u8, 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }

    [Fact]
    public void A_phones_photo_is_read_the_right_way_up()
    {
        var photo = SidewaysPhoto();
        Assert.True(PictureTools.IsTurned(photo));
        var (pixels, width, height) = PictureTools.UprightPixels(photo, null);
        Assert.Equal((20, 40), (width, height));
        Assert.True(pixels[2] > 200, "Red is on top once it stands up.");
        Assert.True(pixels[^4] > 200, "Blue is at the bottom.");
        var small = PictureTools.UprightPixels(photo, 10);
        Assert.Equal((10, 20), (small.Width, small.Height));
    }

    [Fact]
    public void A_moving_picture_isnt_shrunk_to_one_that_stands_still()
    {
        // Two frames of one dot each.
        byte[] gif =
        [
            .. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 0, 0, 0, 255, 255, 255,
            0x21, 0xF9, 4, 0, 10, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0,
            0x21, 0xF9, 4, 0, 10, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x4C, 1, 0, 0x3B,
        ];
        var path = Path.Combine(root, "wave.gif");
        File.WriteAllBytes(path, gif);
        var result = ImageShrinker.Shrink(path, new ImageJob());
        Assert.Contains("moving picture", result.Problem, StringComparison.Ordinal);
        Assert.Equal([path], Directory.GetFiles(root));
    }

    [Fact]
    public void Duplicates_keep_a_copy_that_is_really_still_there()
    {
        var (one, two, three) = (Put("a.txt", "same"), Put("b.txt", "same"), Put("c.txt", "same"));
        var set = new DuplicateSet(4, [one, two, three]);
        Assert.Equal([two, three], FileComparer.SafeToRemove(set, [two, three]));
        // The one meant to stay was changed, to something as long: one of the ticked stays.
        File.WriteAllText(one, "diff");
        Assert.Single(FileComparer.SafeToRemove(set, [two, three]));
        File.Delete(one);
        Assert.Single(FileComparer.SafeToRemove(set, [two, three]));
        File.Delete(two);
        Assert.Empty(FileComparer.SafeToRemove(set, [two, three]));
    }

    [Fact]
    public void What_a_duplicate_search_left_out_is_said()
    {
        Assert.Equal("", Duplicates.LeftOut(12, 12, null, 0));
        var words = Duplicates.LeftOut(900, 500, 200_000, 3);
        Assert.Contains("free the most", words, StringComparison.Ordinal);
        Assert.Contains("3 files kept only online were left out.", words.Replace(' ', ' '), StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_cant_be_read_isnt_called_different()
    {
        var then = new DateTime(2026, 1, 5, 8, 0, 0, DateTimeKind.Utc);
        FolderItem[] left = [new("a.docx", 10, then), new("b.docx", 10, then)];
        FolderItem[] right = [new("a.docx", 10, then.AddHours(1)), new("b.docx", 10, then)];
        var rows = FolderCompare.Rows(left, right, _ => null);
        Assert.Equal(FolderDiff.NotRead, rows.Single(r => r.Path == "a.docx").Kind);
        Assert.Equal("Nothing differs in what could be read. 1 file couldn't be read, so it wasn't compared.", FolderCompare.Summary(rows));
        Assert.Null(FileComparer.Same(Path.Combine(root, "gone"), Path.Combine(root, "gone too")));
    }

    [Theory]
    [InlineData("Ctrl+C", true)]
    [InlineData("Win+V", true)]
    [InlineData("Alt+F4", true)]
    [InlineData("Ctrl+Shift+C", false)]
    [InlineData("Ctrl+Alt+C", false)]
    [InlineData("Ctrl+1", false)]
    [InlineData("PrintScreen", false)]
    public void Keys_every_program_uses_cant_be_taken(string keys, bool taken)
    {
        var hotkey = Hotkey.Parse(keys).Hotkey!;
        Assert.Equal(taken, hotkey.Everyday() is not null);
    }

    [Fact]
    public void A_moved_folder_takes_what_is_kept_about_it_along()
    {
        var sep = Path.DirectorySeparatorChar;
        var (from, to) = ($"{root}{sep}Work", $"{root}{sep}Jobs");
        Assert.Equal($"{to}{sep}logo.png", FilePaths.Follow($"{from}{sep}logo.png", from, to));
        Assert.Equal($"{from} old{sep}logo.png", FilePaths.Follow($"{from} old{sep}logo.png", from, to));
        Assert.True(FilePaths.IsIn($"{from}{sep}logo.png", from));

        // Each goes where it went itself, not on along the next one's move.
        TaggedFile[] tagged = [new() { Id = "1", Path = $"{from}{sep}scan 1.pdf", Tags = ["a"] }, new() { Id = "2", Path = $"{from}{sep}scan 2.pdf", Tags = ["b"] }];
        var moved = FileTags.Moved(tagged, [($"{from}{sep}scan 1.pdf", $"{from}{sep}scan 2.pdf"), ($"{from}{sep}scan 2.pdf", $"{from}{sep}scan 3.pdf")]);
        Assert.Equal([("scan 2.pdf", "a"), ("scan 3.pdf", "b")], moved.Select(f => (Path.GetFileName(f.Path), f.Tags[0])).Order());
    }

    [Fact]
    public void Rich_text_is_read_as_its_words()
    {
        const string rtf = @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}}\f0\b Dear Thandi\b0\par Caf\'e9 at 10\u8364?.\par}";
        Assert.True(RtfText.Is(rtf));
        var words = RtfText.Read(rtf);
        Assert.Contains("Dear Thandi", words, StringComparison.Ordinal);
        Assert.Contains("Café at 10€.", words, StringComparison.Ordinal);
        Assert.DoesNotContain("Arial", words, StringComparison.Ordinal);
    }

    [Fact]
    public void A_zip_is_named_after_what_is_in_it()
    {
        Assert.Equal("Logo v1.2.zip", QuickActions.ZipName(["Logo v1.2"], "Work", isFolder: true));
        Assert.Equal("Quote.zip", QuickActions.ZipName(["Quote.pdf"], "Work"));
    }
}

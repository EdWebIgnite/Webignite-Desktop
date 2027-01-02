using System.Globalization;
using System.Text;
using SkiaSharp;
using Webignite.Core.Tools;
using Webignite.Tools;

namespace Webignite.Tests;

/// <summary>Blacking out: what is found on a page, and that what is under the black is really gone from the file.</summary>
public sealed class PdfBlackoutTests
{
    // A PDF of pages 600 by 800, each with its lines of text, all sharing one list of letters and pictures as many programs
    // write it. Page n shows picture n, a grey box whose bytes spell "picture-n", written as hex so PDFium passes them on as they are.
    internal static byte[] Sample(bool inherited, string more, params string[][] pages)
    {
        var objects = new List<string> { "<< /Type /Catalog /Pages 2 0 R " + more + " >>", "" };
        var resources = $"{3 + pages.Length * 3} 0 R";
        var kids = new List<string>();
        for (var i = 0; i < pages.Length; i++)
        {
            var words = string.Concat(pages[i].Select((line, n) => $"BT /F1 20 Tf 60 {700 - n * 40} Td ({line}) Tj ET\n"));
            var content = $"q 90 0 0 10 60 300 cm /P{i} Do Q\n{words}";
            kids.Add($"{objects.Count + 1} 0 R");
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents {objects.Count + 2} 0 R{(inherited ? "" : $" /Resources {resources}")} >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
            objects.Add($"<< /Type /XObject /Subtype /Image /Width 9 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceGray /Filter /ASCIIHexDecode /Length 19 >>\nstream\n{Picture(i)}>\nendstream");
        }
        objects[1] = $"<< /Type /Pages /Kids [{string.Join(" ", kids)}] /Count {pages.Length}{(inherited ? $" /Resources {resources}" : "")} >>";
        objects.Add($"<< /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> /XObject << {string.Join(" ", pages.Select((_, i) => $"/P{i} {5 + i * 3} 0 R"))} >> >>");
        objects.Add("<< /Title (Secret title) >>");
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
        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info {objects.Count} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static string Picture(int page) => Convert.ToHexString(Encoding.ASCII.GetBytes($"picture-{page}"));

    private static string Raw(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    private static byte[] ColourAt(byte[] pdf, int page, double x, double y)
    {
        using var drawn = SKBitmap.Decode(PdfEdit.Pictures(pdf, 72)[page]);
        var colour = drawn.GetPixel((int)(x * drawn.Width), (int)(y * drawn.Height));
        return [colour.Red, colour.Green, colour.Blue];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_is_under_the_black_is_gone_and_the_other_pages_bring_nothing_of_it(bool inherited)
    {
        var pdf = Sample(inherited, "", ["ID 8001015009087", "Keep this line"], ["Second page"]);
        var (boxes, wordless) = PdfEdit.FindToBlackOut(pdf, "8001015009087");
        var box = Assert.Single(boxes);
        Assert.Equal(0, wordless);

        var built = PdfEdit.Build([pdf], [new(0, 0), new(0, 1)], boxes);
        Assert.Equal(2, PdfText.Pages(built));
        Assert.DoesNotContain("8001015009087", PdfText.Read(built));
        Assert.Contains("Second page", PdfText.Read(built));
        // The first page's own picture doesn't come along with the second, which shared its list, and the second keeps its own.
        Assert.DoesNotContain(Picture(0), Raw(built));
        Assert.Contains(Picture(1), Raw(built));
        Assert.DoesNotContain("Secret title", Raw(built));
        // Black where the number was, and the rest of the page as it looked.
        Assert.Equal([0, 0, 0], ColourAt(built, 0, box.X + box.Width / 2, box.Y + box.Height / 2));
        Assert.True(ColourAt(built, 0, 0.9, 0.9)[0] > 250);
        Assert.Equal(PdfEdit.PageSizes(pdf), PdfEdit.PageSizes(built));
    }

    [Fact]
    public void A_page_turned_after_it_was_blacked_out_keeps_the_black_over_the_number()
    {
        var pdf = Sample(false, "", ["ID 8001015009087"]);
        var (boxes, _) = PdfEdit.FindToBlackOut(pdf, null);
        for (var turns = 1; turns < 4; turns++)
        {
            var turned = PdfEdit.Build([pdf], [new(0, 0, turns)], []);
            var (there, _) = PdfEdit.FindToBlackOut(turned, null);
            var followed = Assert.Single(PdfPlan.TurnBlack(boxes, [0], turns));
            Assert.Equal(there[0].X, followed.X, 0.005);
            Assert.Equal(there[0].Y, followed.Y, 0.005);
            Assert.Equal(there[0].Width, followed.Width, 0.005);
            Assert.Equal(there[0].Height, followed.Height, 0.005);
            Assert.DoesNotContain("8001015009087", PdfText.Read(PdfEdit.Build([pdf], [new(0, 0, turns)], [followed])));
        }
    }

    [Fact]
    public void Words_are_found_whatever_their_capitals_and_over_two_lines()
    {
        var pdf = Sample(false, "", ["Dear Lucy", "Dawson, lucy  DAWSON"]);
        var (boxes, _) = PdfEdit.FindToBlackOut(pdf, "lucy dawson");
        // "Lucy" at the end of a line and "Dawson" on the next is one place with two boxes; the other is one box.
        Assert.Equal(3, boxes.Count);
        Assert.Empty(PdfBlackout.NotYet(boxes, boxes));
    }

    [Fact]
    public void Id_bank_and_card_numbers_are_found_and_other_numbers_left()
    {
        var pdf = Sample(false, "",
            ["Invoice INV-20481 of 12 December 2026", "ID 800101 5009 08 7", "Account number: 62 1234 56789", "Card 4111 1111 1111 1111", "IBAN GB82 WEST 1234 5698 7654 32", "Phone 031 555 0123", "Total R 1 234 567.00"]);
        var (boxes, _) = PdfEdit.FindToBlackOut(pdf, null);
        Assert.Equal(4, boxes.Count);
        Assert.Equal([1, 2, 3, 4], boxes.Select(b => (int)Math.Round((b.Y * 800 - 85) / 40)));
    }

    [Theory]
    [InlineData("8001015009087", true)]
    [InlineData("8001015009088", false)]
    [InlineData("8013015009087", false)]
    public void An_id_number_is_known_by_its_date_and_check_digit(string digits, bool isOne) => Assert.Equal(isOne, PdfBlackout.IsIdNumber(digits));
}

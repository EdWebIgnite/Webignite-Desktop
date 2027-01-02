using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Letters;
using Webignite.Core.Writing;
using Webignite.Tools;

namespace Webignite.Tests;

public sealed class LetterTests
{
    private static readonly Client Karoo = new() { Id = "c", Name = "Karoo Lodge", ContactPerson = "Anna Botha", Address = "12 Main Road\nPrince Albert\n6930" };

    private static LetterSheet Sheet(RichDocument body, LetterPaper? paper = null, MailBrand? brand = null) =>
        LetterSheet.Of(new Letter { Id = "l", To = "Karoo Lodge\n12 Main Road", Date = new DateOnly(2027, 1, 2), Subject = "Our prices" }, body,
            paper ?? new LetterPaper(), brand ?? new MailBrand { CompanyName = "Trading Co", Address = "1 Long Street\nCape Town", Phone = "021 000 0000" }, DesignPresets.Classic(DocumentKind.Invoice));

    [Fact]
    public void The_address_has_the_business_then_who_it_is_for()
    {
        Assert.Equal("Karoo Lodge\nAttention: Anna Botha\n12 Main Road\nPrince Albert\n6930", LetterRules.AddressOf(Karoo));
        Assert.Equal("G3\nAttention: Lindiwe Dube", LetterRules.AddressOf(new Client { Id = "g", Name = "Lindiwe Dube", Company = "G3" }));
        Assert.Equal("Sam Nel", LetterRules.AddressOf(new Client { Id = "s", Name = "Sam Nel", ContactPerson = "Sam Nel" }));
    }

    [Fact]
    public void Starting_a_letter_fills_in_the_names()
    {
        var text = RichText.ToText(LetterRules.Fill(LetterRules.BuiltIn.Single(t => t.Id == "price").Html, new LetterNames("Anna Botha", "Karoo Lodge", "Eddie", "Smith & Sons")));
        Assert.StartsWith("Dear Anna,", text, StringComparison.Ordinal);
        Assert.Contains("Smith & Sons", text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", text, StringComparison.Ordinal);

        Assert.StartsWith("Dear Sir or Madam,", RichText.ToText(LetterRules.Fill(LetterRules.BuiltIn[0].Html, new LetterNames(null, null, "Eddie", null))), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_built_in_letter_says_what_is_still_to_fill_in()
    {
        foreach (var template in LetterRules.BuiltIn)
        {
            var gaps = LetterRules.Gaps(template.Subject, LetterRules.Fill(template.Html, new LetterNames("Anna", "Karoo", "Eddie", "Us")));
            Assert.Equal(template.Id == "blank", gaps.Count == 0);
            Assert.DoesNotContain("\u2014", template.Html, StringComparison.Ordinal);
        }
        Assert.Equal("Still to fill in: [a] and [b]", LetterRules.GapsText(["[a]", "[b]"]));
        Assert.Equal("Still to fill in: [a], [b] and 2 more", LetterRules.GapsText(["[a]", "[b]", "[c]", "[d]"]));
    }

    [Fact]
    public void Kept_as_a_start_it_greets_the_next_client()
    {
        var names = new LetterNames("Anna Botha", "Karoo Lodge", "Eddie", "Us");
        var html = LetterRules.AsTemplate(RichText.FromText("Dear Anna,\n\nWelcome to all at Karoo Lodge."), names);
        Assert.Equal("Dear Ben,\n\nWelcome to all at Cape Deli.", RichText.ToText(LetterRules.Fill(html, new LetterNames("Ben Louw", "Cape Deli", "Eddie", "Us"))).ReplaceLineEndings("\n").Trim());
    }

    [Fact]
    public void The_file_is_named_by_date_subject_and_who()
    {
        var letter = new Letter { Id = "l", To = "\nKaroo Lodge\nStreet", Date = new DateOnly(2027, 1, 2), Subject = "Prices: from [date]?" };
        Assert.Equal("2027-01-02 Prices from date - Karoo Lodge.pdf", LetterRules.FileName(letter));
        Assert.Equal("2027-01-02 Letter.pdf", LetterRules.FileName(letter with { To = "", Subject = "" }));
    }

    [Fact]
    public void A_company_without_its_own_letterhead_never_gets_anothers_picture()
    {
        var settings = new LetterSettings().WithPaper(null, new LetterPaper { Style = LetterheadStyle.Centred, Picture = "abc", PictureName = "ours.pdf" });
        Assert.Equal("abc", settings.PaperFor(null).Picture);
        Assert.Null(settings.PaperFor("other").Picture);
        Assert.Equal(LetterheadStyle.Centred, settings.PaperFor("other").Style);
        Assert.Equal("mine", settings.WithPaper("other", new LetterPaper { Picture = "mine" }).PaperFor("other").Picture);
    }

    [Fact]
    public void The_pdf_has_the_letterhead_the_address_and_the_words()
    {
        var words = PdfText.Read(LetterPdfMaker.Make(Sheet(RichText.FromText("Dear Anna,\n\nOur prices change. " + string.Concat(Enumerable.Repeat("The rest of the letter says why, and when it starts. ", 12))))));
        foreach (var expected in (string[])["Trading Co", "1 Long Street", "2 January 2027", "Karoo Lodge", "Our prices", "Dear Anna,", "Our prices change."])
            Assert.Contains(expected, words, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 1", words, StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_letter_runs_over_pages_with_nothing_lost()
    {
        var body = new RichDocument();
        for (var i = 1; i <= 70; i++)
            body.Blocks.Add(new TextBlock($"Point number {i} of the letter, with enough words after it to run onto a second line of the page so the pages fill up.") { List = ListKind.Number });
        var table = TableBlock.Empty(3, 2);
        table.Rows[2][1] = new TextBlock("last cell");
        body.Blocks.Add(table);
        var sheet = Sheet(body);
        var pages = LetterPdfMaker.Count(sheet);
        Assert.InRange(pages, 3, 5);
        var pdf = LetterPdfMaker.Make(sheet);
        var all = PdfText.Read(pdf);
        for (var i = 1; i <= 70; i++)
            Assert.Contains($"Point number {i} of", all, StringComparison.Ordinal);
        Assert.Contains("last cell", all, StringComparison.Ordinal);
        Assert.Contains($"Page {pages} of {pages}", all, StringComparison.Ordinal);
        Assert.Equal(2, LetterPdfMaker.Draw(sheet, 0.5, 2).Count);
    }

    [Fact]
    public void A_cell_taller_than_a_page_and_a_very_long_word_still_come_out()
    {
        var table = TableBlock.Empty(1, 2);
        table.Rows[0][0] = new TextBlock(string.Join(" ", Enumerable.Repeat("words", 1500)) + " end");
        var body = new RichDocument();
        body.Blocks.Add(table);
        body.Blocks.Add(new TextBlock(new string('w', 400)));
        var sheet = Sheet(body);
        var pages = LetterPdfMaker.Count(sheet);
        Assert.InRange(pages, 2, 8);
        Assert.Contains("end", PdfText.Read(LetterPdfMaker.Make(sheet)), StringComparison.Ordinal);
    }

    [Fact]
    public void Their_own_letterhead_goes_behind_the_words()
    {
        // A page with something on it, as a PDF and as a picture, both come back as an A4 picture.
        var page = LetterPdfMaker.Paper(LetterPdfMaker.Make(Sheet(RichText.FromText("x"))));
        Assert.NotNull(page);
        Assert.True(page.Length <= LetterPaper.LargestPicture);
        Assert.NotNull(LetterPdfMaker.Paper(page));
        Assert.Null(LetterPdfMaker.Paper([1, 2, 3, 4]));

        var words = PdfText.Read(LetterPdfMaker.Make(Sheet(RichText.FromText("Dear Anna,"), new LetterPaper { Picture = Convert.ToBase64String(page) })));
        Assert.Contains("Dear Anna,", words, StringComparison.Ordinal);
        Assert.DoesNotContain("Trading Co", words, StringComparison.Ordinal);
    }

    [Fact]
    public void Letters_are_found_by_who_subject_and_reference()
    {
        var old = new Letter { Id = "a", To = "Karoo Lodge", Subject = "Prices", Changed = DateTimeOffset.UnixEpoch };
        var late = new Letter { Id = "b", To = "Karoo Lodge", Subject = "Thank you", Reference = "K12", Changed = DateTimeOffset.UnixEpoch.AddDays(1) };
        Assert.Equal(["b", "a"], LetterRules.Find([old, late], "").Select(l => l.Id));
        Assert.Equal(["a"], LetterRules.Find([old, late], "karoo price").Select(l => l.Id));
        Assert.Equal(["b"], LetterRules.Find([old, late], "k12").Select(l => l.Id));
    }
}

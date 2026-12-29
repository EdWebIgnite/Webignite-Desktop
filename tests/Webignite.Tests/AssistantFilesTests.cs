using System.IO.Compression;
using System.Text;
using Webignite.Core.Documents;
using Webignite.Core.Files;
using Webignite.Core.Mail;

namespace Webignite.Tests;

public sealed class AssistantFilesTests
{
    [Theory]
    [InlineData("Quote.PDF", null, AssistantFiles.Kind.Pdf)]
    [InlineData("photo.JPG", null, AssistantFiles.Kind.Picture)]
    [InlineData("brief.docx", null, AssistantFiles.Kind.Word)]
    [InlineData("figures.xlsx", null, AssistantFiles.Kind.Sheet)]
    [InlineData("export.csv", null, AssistantFiles.Kind.Text)]
    [InlineData("invite", "text/calendar", AssistantFiles.Kind.Text)]
    [InlineData("attachment-1", "image/png", AssistantFiles.Kind.Picture)]
    [InlineData("site.zip", "application/zip", AssistantFiles.Kind.None)]
    [InlineData("old.doc", null, AssistantFiles.Kind.None)]
    public void Attachments_are_read_by_what_they_are(string name, string? type, AssistantFiles.Kind kind) =>
        Assert.Equal(kind, AssistantFiles.KindOf(name, type));

    [Theory]
    [InlineData("setup.exe", true)]
    [InlineData("Invoice.pdf.exe", true)]
    [InlineData("run.BAT", true)]
    [InlineData("Shortcut.lnk", true)]
    [InlineData("Budget.xlsm", true)]
    [InlineData("trailing.exe. ", true)]
    [InlineData("Invoice.pdf", false)]
    [InlineData("Budget.xlsx", false)]
    [InlineData("notes", false)]
    public void Programs_scripts_shortcuts_and_macros_are_risky(string name, bool risky) =>
        Assert.Equal(risky, AssistantFiles.IsRisky(name));

    [Fact]
    public void Only_files_inside_a_chosen_folder_count()
    {
        var root = Path.Combine(Path.GetTempPath(), "ignis-roots", "Work");
        string[] roots = [root];

        Assert.True(AssistantFiles.IsInside(Path.Combine(root, "Karoo", "Proposal.pdf"), roots));
        Assert.True(AssistantFiles.IsInside(root, roots));
        Assert.True(AssistantFiles.IsInside(root + Path.DirectorySeparatorChar, roots));
        // A folder only counts whole, and ".." can't climb out.
        Assert.False(AssistantFiles.IsInside(root + "ings" + Path.DirectorySeparatorChar + "a.pdf", roots));
        Assert.False(AssistantFiles.IsInside(Path.Combine(root, "..", "Private", "bank.pdf"), roots));
        Assert.False(AssistantFiles.IsInside("Work/Proposal.pdf", roots));
        Assert.False(AssistantFiles.IsInside("", roots));
        Assert.False(AssistantFiles.IsInside(Path.Combine(root, "a.pdf"), []));
    }

    [Fact]
    public void The_client_folder_counts_beside_the_chosen_ones_without_repeats()
    {
        var work = Path.Combine(Path.GetTempPath(), "ignis-roots", "Work");
        var clients = Path.Combine(Path.GetTempPath(), "ignis-roots", "Clients");
        var roots = AssistantFiles.Roots(new AssistantFolders { Folders = [work, work + Path.DirectorySeparatorChar, "relative", ""] }, clients);

        Assert.Equal([work, clients], roots);
        Assert.Equal([work], AssistantFiles.Roots(new AssistantFolders { Folders = [work] }, null));
    }

    [Fact]
    public void A_whole_drive_the_user_folder_or_Ignis_data_is_never_offered()
    {
        var temp = Path.GetTempPath();
        var home = Path.Combine(temp, "ignis-home");
        var data = Path.Combine(home, "AppData", "Local", "Webignite");

        Assert.Contains("whole drive", AssistantFiles.WhyNotFolder(Path.GetPathRoot(temp)!, home, data));
        Assert.Contains("user folder", AssistantFiles.WhyNotFolder(home, home, data));
        Assert.Contains("own data", AssistantFiles.WhyNotFolder(data, home, data));
        Assert.Contains("own data", AssistantFiles.WhyNotFolder(Path.Combine(data, "Demo"), home, data));
        Assert.Contains("own data", AssistantFiles.WhyNotFolder(Path.Combine(home, "AppData"), home, data));
        Assert.NotNull(AssistantFiles.WhyNotFolder("Documents", home, data));
        Assert.Null(AssistantFiles.WhyNotFolder(Path.Combine(home, "Documents", "Webignite"), home, data));
    }

    [Fact]
    public void A_saved_attachment_never_writes_over_a_file()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Quote.pdf", "Quote (2).pdf" };
        Assert.Equal("Quote (3).pdf", AssistantFiles.FreeName("Quote.pdf", taken.Contains));
        Assert.Equal("Brief.docx", AssistantFiles.FreeName("Brief.docx", taken.Contains));
    }

    [Fact]
    public void One_mail_carries_at_most_what_Ignis_sends()
    {
        Assert.Null(AssistantFiles.TooBig([10L * 1024 * 1024, 8L * 1024 * 1024]));
        Assert.Contains("18", AssistantFiles.TooBig([13L * 1024 * 1024, 6L * 1024 * 1024]));
    }

    [Fact]
    public void Only_a_quote_or_invoice_already_sent_can_be_attached()
    {
        var draft = Samples.Stored(Samples.Completed(Samples.NewInvoice()));
        Assert.Contains("still a draft", AssistantFiles.WhyNotAttach(draft));
        Assert.Contains("still a draft", AssistantFiles.WhyNotAttach(draft with { Status = DocumentStatus.InXero }));

        Assert.Null(AssistantFiles.WhyNotAttach(draft with { Status = DocumentStatus.Issued, Own = new OwnIssue { Number = "INV-0001" } }));
        Assert.Null(AssistantFiles.WhyNotAttach(draft.WithDelivery(d => d with { Emailed = DateTimeOffset.UtcNow })));
        Assert.Null(AssistantFiles.WhyNotAttach(Samples.InXero("x").WithXero(x => x with { Status = "AUTHORISED" })));
        Assert.Null(AssistantFiles.WhyNotAttach(Samples.InXero("q", kind: DocumentKind.Quote).WithXero(x => x with { Status = "SENT" })));

        var voided = draft with { Status = DocumentStatus.Issued, Settled = new SettledState { On = DateTimeOffset.UtcNow, As = Settlement.Voided } };
        Assert.Contains("voided", AssistantFiles.WhyNotAttach(voided));
    }

    [Fact]
    public void An_attachment_is_picked_by_number_or_name()
    {
        MailAttachment[] files =
        [
            new("Quote QU-0042.pdf", "application/pdf", 10, 0),
            new("Logo.png", "image/png", 10, 1),
            new("Logo dark.png", "image/png", 10, 2),
        ];
        Assert.Equal(1, AssistantFiles.Pick(files, "2")!.Index);
        Assert.Equal(1, AssistantFiles.Pick(files, "logo.PNG")!.Index);
        Assert.Equal(0, AssistantFiles.Pick(files, "QU-0042")!.Index);
        Assert.Null(AssistantFiles.Pick(files, "Logo"));
        Assert.Null(AssistantFiles.Pick(files, "4"));
        Assert.Null(AssistantFiles.Pick(files, null));
        Assert.Equal(0, AssistantFiles.Pick([files[0]], null)!.Index);
    }

    [Fact]
    public void A_name_from_an_assistant_is_made_safe()
    {
        Assert.Equal("passwd", AssistantFiles.SafeName("../../etc/passwd"));
        Assert.Equal("evil.txt", AssistantFiles.SafeName(@"C:\Windows\evil.txt"));
        Assert.Equal("a_b.csv", AssistantFiles.SafeName("a?b.csv"));
        Assert.Equal("attachment", AssistantFiles.SafeName("  ..  "));
    }

    [Fact]
    public void A_workbook_reads_as_sheets_of_rows()
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(zip, "xl/workbook.xml", """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="Hours" sheetId="1" r:id="rId1"/><sheet name="Notes" sheetId="2" r:id="rId2"/></sheets>
                </workbook>
                """);
            Put(zip, "xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="worksheet" Target="/xl/worksheets/sheet2.xml"/>
                </Relationships>
                """);
            Put(zip, "xl/sharedStrings.xml", """
                <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><t>Task</t></si><si><r><t>Home</t></r><r><t> page</t></r></si></sst>
                """);
            Put(zip, "xl/worksheets/sheet1.xml", """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
                  <row r="1"><c r="A1" t="s"><v>0</v></c><c r="C1" t="inlineStr"><is><t>Hours</t></is></c></row>
                  <row r="2"><c r="A2" t="s"><v>1</v></c><c r="C2"><v>4.5</v></c><c r="D2" t="b"><v>1</v></c></row>
                </sheetData></worksheet>
                """);
            Put(zip, "xl/worksheets/sheet2.xml", """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="3"><c r="B3" t="inlineStr"><is><t>Call Lerato</t></is></c></row></sheetData></worksheet>
                """);
        }
        file.Position = 0;

        Assert.Equal("Sheet: Hours\nTask\t\tHours\nHome page\t\t4.5\tTRUE\n\nSheet: Notes\n\tCall Lerato", SheetText.Read(file));
    }

    private static void Put(ZipArchive zip, string name, string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
        writer.Write(xml);
    }
}

public sealed class PictureFittingTests
{
    private static byte[] Picture(int width, int height, SkiaSharp.SKEncodedImageFormat format)
    {
        using var bitmap = new SkiaSharp.SKBitmap(width, height);
        bitmap.Erase(SkiaSharp.SKColors.Orange);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    [Fact]
    public void A_big_photo_is_made_small_enough_for_an_assistant_to_look_at()
    {
        var fit = Webignite.Tools.PictureTools.FitForReading(Picture(4000, 3000, SkiaSharp.SKEncodedImageFormat.Jpeg));

        Assert.NotNull(fit);
        Assert.Equal("image/jpeg", fit.Value.ContentType);
        using var codec = SkiaSharp.SKCodec.Create(new SkiaSharp.SKMemoryStream(fit.Value.Data));
        Assert.Equal(1568, codec.Info.Width);
        Assert.Equal(1176, codec.Info.Height);
    }

    [Fact]
    public void A_small_picture_comes_back_as_it_is_and_one_that_is_not_a_picture_gives_nothing()
    {
        var small = Picture(300, 200, SkiaSharp.SKEncodedImageFormat.Png);
        var fit = Webignite.Tools.PictureTools.FitForReading(small);

        Assert.Same(small, fit!.Value.Data);
        Assert.Equal("image/png", fit.Value.ContentType);
        Assert.Null(Webignite.Tools.PictureTools.FitForReading([1, 2, 3, 4]));
    }
}

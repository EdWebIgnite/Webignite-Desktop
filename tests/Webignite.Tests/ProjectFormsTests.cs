using System.IO.Compression;
using System.Text;
using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Tests;

/// <summary>Forms and surveys run in another tool: where each stands, and its results file read into a summary.</summary>
public sealed class ProjectFormsTests
{
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static ProjectTask Form(string title, FormStatus status = FormStatus.Draft, int? closesIn = null, int responses = 0) => ProjectForms.With(new()
    {
        Id = title, ProjectId = "p", Title = title, IsForm = true, FormFor = "staff", FormResponses = responses, Start = Today.AddDays(-5), Due = closesIn is { } d ? Today.AddDays(d) : null,
    }, status);

    private static FormSummary Read(string csv) => FormResults.Read("results.csv", Encoding.UTF8.GetBytes(csv))!;

    private static string Counts(FormQuestion question) => string.Join(" | ", question.Answers.Select(a => $"{a.Text} {a.Times}"));

    [Fact]
    public void Open_forms_come_first_and_one_past_its_closing_date_says_so()
    {
        ProjectTask[] tasks = [Form("Draft"), Form("Done", FormStatus.Closed, -9, 14), Form("Late", FormStatus.Open, -1), Form("Soon", FormStatus.Open, 3, 1), new() { Id = "x", ProjectId = "p", Title = "A task" }];
        Assert.Equal(["Late", "Soon", "Draft", "Done"], ProjectForms.Listed(tasks).Select(t => t.Title));
        Assert.Equal("2 open, 1 draft", ProjectForms.Count(tasks));
        Assert.Equal("All closed", ProjectForms.Count([tasks[1]]));
        Assert.True(ProjectForms.IsPast(tasks[2], Today));
        Assert.Equal("For staff. Opened 7 Jan, was to close 11 Jan. No responses yet", ProjectForms.Line(tasks[2], Today));
        Assert.Equal("For staff. Opened 7 Jan, closed 3 Jan. 14 responses", ProjectForms.Line(tasks[1], Today));
        Assert.Equal(FormStatus.Open, ProjectForms.Status(ProjectForms.With(tasks[1], FormStatus.Open)));
        Assert.Equal(" by 15 January 2027", ProjectForms.MailBy(tasks[3]));
    }

    [Theory]
    [InlineData("forms.gle/abc", "https://forms.gle/abc")]
    [InlineData(" https://forms.office.com/r/x1 ", "https://forms.office.com/r/x1")]
    [InlineData("", "")]
    [InlineData("staff survey", null)]
    [InlineData("file:///c:/x.exe", null)]
    public void A_link_is_tidied_and_has_to_be_a_web_address(string typed, string? kept) => Assert.Equal(kept, ProjectForms.TidyLink(typed).Link);

    [Fact]
    public void A_Google_Forms_export_is_counted_per_answer_and_open_answers_are_listed()
    {
        var summary = Read("""
            Timestamp,Email Address,How was it?,Would you come again?,Which days suit you?,What could be better?
            2027/01/10 09:12:00,a@example.com,5,"Yes, mostly","Mon, Tue",More parking
            2027/01/10 09:20:00,b@example.com,4,"Yes, mostly",Mon,"Nothing, it was good"
            2027/01/10 10:00:00,c@example.com,5,No,"Tue, Wed",
            2027/01/11 08:00:00,d@example.com,2,No,Tue,More parking please
            2027/01/11 08:30:00,e@example.com,,No,"Mon, Wed",
            """);
        Assert.Equal(5, summary.Responses);
        Assert.Equal(["How was it?", "Would you come again?", "Which days suit you?", "What could be better?"], summary.Questions.Select(q => q.Title));
        var (rating, again, days, open) = (summary.Questions[0], summary.Questions[1], summary.Questions[2], summary.Questions[3]);
        Assert.Equal(("2 1 | 4 1 | 5 2", 4, 4.0), (Counts(rating), rating.Answered, rating.Average!.Value));
        Assert.Equal(("No 3 | Yes, mostly 2", false), (Counts(again), again.Several));
        Assert.Equal(("Mon 3 | Tue 3 | Wed 2", true, 0.6), (Counts(days), days.Several, days.Answers[0].Share));
        Assert.False(open.HasSetAnswers);
        Assert.Equal(["More parking", "Nothing, it was good", "More parking please"], open.Texts);
    }

    [Fact]
    public void Picks_split_with_semicolons_as_Microsoft_does_are_counted_apart()
    {
        // A semicolon between the columns too, as Excel saves here, so the picks are in quotes.
        var summary = Read("ID;Completion time;Name;Tools used;Comment\n1;x;Ann;\"Word;Excel;\";Fine\n2;x;Ben;\"Excel;\";Slow at times\n3;x;Cat;\"Excel;Outlook;Word;\";\n4;x;Dan;\"Outlook;\";Fine\n");
        Assert.Equal(["Tools used", "Comment"], summary.Questions.Select(q => q.Title));
        var tools = summary.Questions[0];
        Assert.Equal(("Excel 3 | Word 2 | Outlook 2", true), (Counts(tools), tools.Several));
    }

    [Fact]
    public void An_Excel_export_reads_the_same_and_a_file_without_answers_gives_nothing()
    {
        static string Row(int n, params string[] cells) => $"<row r=\"{n}\">{string.Concat(cells.Select((c, i) => $"<c r=\"{(char)('A' + i)}{n}\" t=\"inlineStr\"><is><t>{c}</t></is></c>"))}</row>";
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open()))
            writer.Write("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"
                + Row(1, "ID", "Happy?", "Why?") + Row(2, "1", "Yes", "Two\nlines") + Row(3, "2", "No", "") + Row(4, "3", "Yes", "Quick") + "</sheetData></worksheet>");
        var summary = FormResults.Read("Survey.XLSX", file.ToArray())!;
        Assert.Equal((3, "Yes 2 | No 1"), (summary.Responses, Counts(summary.Questions[0])));
        Assert.Equal(["Two\nlines", "Quick"], summary.Questions[1].Texts);

        Assert.Null(FormResults.Read("broken.xlsx", [1, 2, 3]));
        Assert.Null(FormResults.Read("empty.csv", []));
        Assert.False(FormResults.CanRead("results.pdf"));
    }

    [Fact]
    public void Two_PCs_changing_different_things_on_a_form_both_keep_theirs_and_a_template_keeps_the_form_without_its_link()
    {
        var at = new DateTimeOffset(2027, 1, 12, 8, 0, 0, TimeSpan.Zero);
        var made = ProjectRules.Stamped(null, Form("Staff survey") with { FormLink = "https://forms.gle/abc" }, new("eddie", at));
        var here = ProjectRules.Stamped(made, made with { FormResponses = 12 }, new("eddie", at.AddMinutes(1)));
        var there = ProjectRules.Stamped(made, ProjectForms.With(made, FormStatus.Open), new("partner", at.AddMinutes(2)));
        var merged = RecordMerge.Merge(here, there);
        Assert.Equal((12, FormStatus.Open), (merged.FormResponses, ProjectForms.Status(merged)));

        var template = ProjectRules.TemplateOf("T", [], [merged]);
        var task = Assert.Single(ProjectRules.FromTemplate(template, "New", Today, 1).Tasks);
        Assert.Equal((true, "staff", "", 0), (task.IsForm, task.FormFor, task.FormLink, task.FormResponses));
    }
}

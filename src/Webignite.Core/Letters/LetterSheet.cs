using Webignite.Core.Documents;
using Webignite.Core.Writing;

namespace Webignite.Core.Letters;

/// <summary>
/// Everything that goes on a letter's pages, ready to draw: the paper, the business's details, who it is to, the
/// heading and the words. Also used for other things on the business's letterhead, such as a client report.
/// </summary>
public sealed record LetterSheet
{
    public LetterPaper Paper { get; init; } = new();
    public string? Logo { get; init; }

    /// <summary>The business's name, first on the letterhead.</summary>
    public string Business { get; init; } = "";

    /// <summary>The address and how to reach them, a line each.</summary>
    public IReadOnlyList<string> Details { get; init; } = [];

    public string? Date { get; init; }
    public IReadOnlyList<string> To { get; init; } = [];
    public string? Reference { get; init; }
    public string? Subject { get; init; }
    public required RichDocument Body { get; init; }

    /// <summary>A table's columns are all as wide, as the editor shows them; otherwise as wide as their words ask for.</summary>
    public bool EvenColumns { get; init; } = true;

    public string? Font { get; init; }
    public string Accent { get; init; } = "#1C1D21";
    public string Ink { get; init; } = "#1C1D21";
    public string Muted { get; init; } = "#6E727A";
    public string Rule { get; init; } = "#DEE1E5";

    /// <summary>The title the PDF carries.</summary>
    public string Title => string.IsNullOrWhiteSpace(Subject) ? "Letter" : Subject.Trim();

    /// <summary>A letter on the business's paper, in the letters and colours its invoices have.</summary>
    public static LetterSheet Of(Letter letter, RichDocument body, LetterPaper paper, MailBrand brand, DocumentDesign design) =>
        On(paper, brand, design, body) with
        {
            Date = LetterRules.Day(letter.Date),
            To = Lines(letter.To),
            Reference = letter.Reference.Trim() is { Length: > 0 } reference ? reference : null,
            Subject = letter.Subject.Trim() is { Length: > 0 } subject ? subject : null,
        };

    /// <summary>Words on the business's paper, with no address or date of their own.</summary>
    public static LetterSheet On(LetterPaper paper, MailBrand brand, DocumentDesign design, RichDocument body) => new()
    {
        Paper = paper,
        Logo = brand.Logo,
        Business = brand.CompanyName.Trim(),
        Details = [.. Lines(brand.Address), .. Lines(brand.Phone), .. Lines(brand.Email), .. Lines(brand.Website)],
        Body = body,
        Font = design.Font,
        Accent = design.Accent,
        Ink = design.Ink,
        Muted = design.Muted,
        Rule = design.Rule,
    };

    private static IReadOnlyList<string> Lines(string? text) =>
        [.. (text ?? "").ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];
}

namespace Webignite.Core.Letters;

/// <summary>A letter kept on this PC: who it goes to, its date and subject. Its words are a row of their own, read when it is opened.</summary>
public sealed record Letter
{
    public required string Id { get; init; }

    /// <summary>The client it is to, when it is to one.</summary>
    public string? ClientId { get; init; }

    /// <summary>Which of the person's companies it is from; none for the usual one.</summary>
    public string? CompanyId { get; init; }

    /// <summary>The name and address as they stand on the letter, a line each.</summary>
    public string To { get; init; } = "";
    public DateOnly Date { get; init; }
    public string Reference { get; init; } = "";
    public string Subject { get; init; } = "";
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset Changed { get; init; }
}

/// <summary>A letter to start from: one that comes with Ignis or one the person saved.</summary>
public sealed record LetterTemplate(string Id, string Name, string Subject, string Html);

/// <summary>Where the logo and the business's details sit at the top.</summary>
public enum LetterheadStyle
{
    /// <summary>The logo on the left, the details on the right.</summary>
    Across,

    /// <summary>The logo over the details, both in the middle.</summary>
    Centred,

    /// <summary>Nothing at the top, for paper that is already printed.</summary>
    Plain,
}

/// <summary>The paper a company's letters are on: made from its logo and details, or a picture of its own letterhead.</summary>
public sealed record LetterPaper
{
    public LetterheadStyle Style { get; init; }

    /// <summary>A picture of the whole page, as Base64, drawn behind the words in place of the logo and details.</summary>
    public string? Picture { get; init; }

    /// <summary>What the picture was called, to show which one is in use.</summary>
    public string PictureName { get; init; } = "";

    /// <summary>How far down the first page the words start, in millimetres, for a picture or printed paper.</summary>
    public double Top { get; init; } = 50;

    /// <summary>The room kept free at the foot, in millimetres.</summary>
    public double Bottom { get; init; } = 25;

    /// <summary>The picture is behind every page, not only the first.</summary>
    public bool EveryPage { get; init; } = true;

    /// <summary>The most a page's picture may weigh, so it travels to the other PC.</summary>
    public const int LargestPicture = 900 * 1024;

    public const double LeastSpace = 5, MostSpace = 150;

    /// <summary>The room at the top or the foot, kept within a page.</summary>
    public static double Space(double millimetres) => Math.Clamp(millimetres, LeastSpace, MostSpace);
}

/// <summary>The letterheads and the person's own letters to start from, shared with the other PC.</summary>
public sealed record LetterSettings
{
    public const string SettingName = "letters";

    /// <summary>By company id; the usual company's is under <see cref="Usual"/>.</summary>
    public IReadOnlyDictionary<string, LetterPaper> Papers { get; init; } = new Dictionary<string, LetterPaper>();
    public IReadOnlyList<LetterTemplate> Templates { get; init; } = [];

    public const string Usual = "usual";

    /// <summary>A company's own paper, else the usual one's look without its picture, as that has another business's name on it.</summary>
    public LetterPaper PaperFor(string? companyId)
    {
        if (Papers.GetValueOrDefault(Key(companyId)) is { } own)
            return own;
        return (Papers.GetValueOrDefault(Usual) ?? new LetterPaper()) with { Picture = null, PictureName = "" };
    }

    public LetterSettings WithPaper(string? companyId, LetterPaper paper) =>
        this with { Papers = new Dictionary<string, LetterPaper>(Papers, StringComparer.Ordinal) { [Key(companyId)] = paper } };

    /// <summary>Saved under its name; one already called that is replaced.</summary>
    public LetterSettings WithTemplate(LetterTemplate template) =>
        this with { Templates = [.. Templates.Where(t => t.Id != template.Id && !string.Equals(t.Name, template.Name, StringComparison.OrdinalIgnoreCase)), template] };

    public LetterSettings WithoutTemplate(string id) => this with { Templates = [.. Templates.Where(t => t.Id != id)] };

    private static string Key(string? companyId) => companyId is { Length: > 0 } id ? id : Usual;
}

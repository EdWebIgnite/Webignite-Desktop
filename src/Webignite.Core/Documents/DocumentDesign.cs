using System.Text.Json.Serialization;

namespace Webignite.Core.Documents;

/// <summary>What a block on a quote or invoice shows.</summary>
public enum DesignBlockKind
{
    Logo,
    Title,
    Number,
    From,
    To,
    Facts,
    Lines,
    Totals,
    Bank,
    PayButton,
    Notes,
    Terms,
    Text,
    Divider,
    Space,
}

public enum DesignAlign
{
    Left,
    Centre,
    Right,
}

/// <summary>Where the shorter columns of a row sit beside the tallest one.</summary>
public enum DesignPlace
{
    Top,
    Middle,
    Bottom,
}

/// <summary>A column of the table of lines.</summary>
public enum DesignColumnKind
{
    Index,
    Item,
    Description,
    Quantity,
    Price,
    Discount,
    Amount,
}

/// <summary>One thing on the page: the logo, who it's to, a line of the person's own words.</summary>
public sealed record DesignBlock
{
    public required string Id { get; init; }
    public required DesignBlockKind Kind { get; init; }
    public DesignAlign Align { get; init; }

    /// <summary>The size of its words in points; none for the design's own.</summary>
    public double? Size { get; init; }

    public bool Bold { get; init; }

    /// <summary>The colour of its words (#RRGGBB); none for the design's own.</summary>
    public string? Colour { get; init; }

    /// <summary>The small heading above it. None for the usual one ("FROM"), empty for no heading.</summary>
    public string? Heading { get; init; }

    /// <summary>The words of a text block, or other words for the title ("TAX INVOICE").</summary>
    public string? Text { get; init; }

    /// <summary>How tall the logo may be, or how much room a space leaves, in points.</summary>
    public double? Height { get; init; }

    /// <summary>Dates and reference side by side rather than one under the other.</summary>
    public bool Across { get; init; }
}

/// <summary>A column of a row: its share of the width, and the blocks in it, one under the other.</summary>
public sealed record DesignCell
{
    public double Share { get; init; } = 1;
    public IReadOnlyList<DesignBlock> Blocks { get; init; } = [];
}

/// <summary>A strip across the page, split into columns.</summary>
public sealed record DesignRow
{
    public required string Id { get; init; }
    public required IReadOnlyList<DesignCell> Cells { get; init; }

    /// <summary>The colour behind it (#RRGGBB), or none.</summary>
    public string? Fill { get; init; }

    /// <summary>The colour behind it runs to the edges of the page.</summary>
    public bool EdgeToEdge { get; init; }

    public DesignPlace Place { get; init; }

    /// <summary>The room under it, in points.</summary>
    public double Gap { get; init; } = 16;
}

public sealed record DesignColumn
{
    public required DesignColumnKind Kind { get; init; }
    public double Share { get; init; } = 1;

    /// <summary>Its heading; none for the usual one ("QTY").</summary>
    public string? Heading { get; init; }
}

/// <summary>How the table of lines looks.</summary>
public sealed record DesignTable
{
    public IReadOnlyList<DesignColumn> Columns { get; init; } =
    [
        new() { Kind = DesignColumnKind.Description, Share = 271 },
        new() { Kind = DesignColumnKind.Quantity, Share = 50 },
        new() { Kind = DesignColumnKind.Price, Share = 86 },
        new() { Kind = DesignColumnKind.Amount, Share = 92 },
    ];

    /// <summary>Behind the headings; none for no colour.</summary>
    public string? HeadFill { get; init; }

    /// <summary>The headings' words; none for one that reads well on the colour behind them.</summary>
    public string? HeadInk { get; init; }

    /// <summary>Behind every second line; none for plain.</summary>
    public string? Stripe { get; init; }

    public bool Rules { get; init; } = true;
}

/// <summary>
/// How a quote or invoice PDF is laid out: rows down the page, each split into columns holding blocks, with the colours,
/// the letters and the table of lines. Sizes are points on an A4 page (595 by 842). It holds no figures or names, only
/// where they go; <see cref="DocumentSheet"/> holds those. A colour that can be none has none as its default: none
/// isn't written when the design is kept, so any other default would come back in its place.
/// </summary>
public sealed record DocumentDesign
{
    public const string SoftGrey = "#F5F6F8";

    public required IReadOnlyList<DesignRow> Rows { get; init; }
    public DesignTable Table { get; init; } = new();

    /// <summary>The title, and the Pay now button.</summary>
    public string Accent { get; init; } = "#1C1D21";
    public string Ink { get; init; } = "#1C1D21";

    /// <summary>Small headings and the quieter words.</summary>
    public string Muted { get; init; } = "#6E727A";
    public string Rule { get; init; } = "#DEE1E5";

    /// <summary>Behind the total to pay; none for no colour.</summary>
    public string? TotalFill { get; init; }

    /// <summary>The letters' name, as the PC has it; none for the usual ones.</summary>
    public string? Font { get; init; }
    public double TextSize { get; init; } = 9.5;
    public double Margin { get; init; } = 48;

    public bool ShowFooter { get; init; } = true;

    /// <summary>The words at the foot of each page; none for the usual thank you.</summary>
    public string? Footer { get; init; }

    [JsonIgnore]
    public IEnumerable<DesignBlock> Blocks => Rows.SelectMany(r => r.Cells).SelectMany(c => c.Blocks);

    public bool Has(DesignBlockKind kind) => Blocks.Any(b => b.Kind == kind);

    public DesignBlock? Block(string? id) => Blocks.FirstOrDefault(b => b.Id == id);

    public DesignRow? RowOf(string? blockId) => Rows.FirstOrDefault(r => r.Cells.Any(c => c.Blocks.Any(b => b.Id == blockId)));
}

/// <summary>
/// The designs the business uses, shared with the other PC: one for quotes and one for invoices, and each company's own
/// where it has them. Until one is saved, <see cref="DesignPresets.Classic"/> is used.
/// </summary>
public sealed record DocumentDesigns
{
    /// <summary>By <see cref="Key"/>.</summary>
    public IReadOnlyDictionary<string, DocumentDesign> Saved { get; init; } = new Dictionary<string, DocumentDesign>();

    /// <summary>Quotes and invoices in Xero go out with this design's PDF rather than Xero's own.</summary>
    public bool InsteadOfXero { get; init; }

    public static string Key(DocumentKind kind, string? companyId) =>
        (kind == DocumentKind.Quote ? "quote" : "invoice") + (companyId is { Length: > 0 } id ? ":" + id : "");

    /// <summary>The design to draw with: the company's own, else the shared one, else the one Ignis comes with.</summary>
    public DocumentDesign For(DocumentKind kind, string? companyId = null) =>
        DesignEditing.Tidy(Saved.GetValueOrDefault(Key(kind, companyId)) ?? Saved.GetValueOrDefault(Key(kind, null)) ?? DesignPresets.Classic(kind), kind);

    public bool HasOwn(DocumentKind kind, string? companyId) => Saved.ContainsKey(Key(kind, companyId));

    public DocumentDesigns With(DocumentKind kind, string? companyId, DocumentDesign design) =>
        this with { Saved = new Dictionary<string, DocumentDesign>(Saved, StringComparer.Ordinal) { [Key(kind, companyId)] = design } };

    /// <summary>Without the company's own design, so it uses the shared one again.</summary>
    public DocumentDesigns Without(DocumentKind kind, string companyId) =>
        this with { Saved = Saved.Where(p => p.Key != Key(kind, companyId)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal) };
}

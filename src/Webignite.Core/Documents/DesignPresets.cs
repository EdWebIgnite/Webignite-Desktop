namespace Webignite.Core.Documents;

/// <summary>A design to start from, by name.</summary>
public sealed record DesignPreset(string Name, string About, Func<DocumentKind, DocumentDesign> Make);

/// <summary>The designs Ignis comes with. Classic is how quotes and invoices looked before they could be changed.</summary>
public static class DesignPresets
{
    public static IReadOnlyList<DesignPreset> All { get; } =
    [
        new("Classic", "Logo left, title right, grey table headings.", Classic),
        new("Banner", "A dark band across the top with the title in it.", Banner),
        new("Centred", "Logo and title in the middle, thin lines, no boxes.", Centred),
        new("Bold", "A big title in colour with coloured table headings.", Bold),
        new("Compact", "Small margins and letters, for long lists of lines.", Compact),
    ];

    public static DocumentDesign Classic(DocumentKind kind) => new()
    {
        TotalFill = DocumentDesign.SoftGrey,
        Table = new DesignTable { HeadFill = DocumentDesign.SoftGrey },
        Rows =
        [
            Row("head", 22, Cell(1, Block("logo", DesignBlockKind.Logo)),
                Cell(1, Block("title", DesignBlockKind.Title, DesignAlign.Right), Block("number", DesignBlockKind.Number, DesignAlign.Right))),
            Row("people", 18, Cell(216, Block("from", DesignBlockKind.From)), Cell(135, Block("to", DesignBlockKind.To)), Cell(116, Block("facts", DesignBlockKind.Facts))),
            Lines(12),
            Row("sums", 10, Cell(305), Cell(178, Block("totals", DesignBlockKind.Totals))),
            .. Pay(kind, Row("pay", 14, Cell(333, Block("bank", DesignBlockKind.Bank)),
                Cell(150, Block("paygap", DesignBlockKind.Space) with { Height = 10 }, Block("paybutton", DesignBlockKind.PayButton, DesignAlign.Right)))),
            Row("notesrow", 12, Cell(1, Block("notes", DesignBlockKind.Notes))),
            Row("termsrow", 12, Cell(1, Block("terms", DesignBlockKind.Terms))),
        ],
    };

    private static DocumentDesign Banner(DocumentKind kind) => new()
    {
        Accent = "#1F3A5F",
        TotalFill = "#E8EDF4",
        Rows =
        [
            Row("head", 26, Cell(1, Block("title", DesignBlockKind.Title) with { Size = 28 }, Block("number", DesignBlockKind.Number)),
                Cell(1, Block("logo", DesignBlockKind.Logo, DesignAlign.Right))) with { Fill = "#1F3A5F", EdgeToEdge = true, Place = DesignPlace.Middle },
            Row("people", 20, Cell(1, Block("to", DesignBlockKind.To)), Cell(1, Block("from", DesignBlockKind.From)), Cell(0.8, Block("facts", DesignBlockKind.Facts))),
            Lines(14),
            .. Closing(kind),
        ],
        Table = new DesignTable { HeadFill = "#E8EDF4", HeadInk = "#1F3A5F" },
    };

    private static DocumentDesign Centred(DocumentKind kind) => new()
    {
        Margin = 56,
        Rows =
        [
            Row("head", 8, Cell(1, Block("logo", DesignBlockKind.Logo, DesignAlign.Centre) with { Height = 64 })),
            Row("name", 12, Cell(1, Block("title", DesignBlockKind.Title, DesignAlign.Centre) with { Size = 18 }, Block("number", DesignBlockKind.Number, DesignAlign.Centre))),
            Row("rule", 14, Cell(1, Block("line", DesignBlockKind.Divider))),
            Row("people", 18, Cell(1, Block("to", DesignBlockKind.To)), Cell(1, Block("facts", DesignBlockKind.Facts)), Cell(1, Block("from", DesignBlockKind.From, DesignAlign.Right))),
            Lines(12),
            .. Closing(kind),
        ],
    };

    private static DocumentDesign Bold(DocumentKind kind) => new()
    {
        Accent = "#5B2A86",
        TotalFill = "#5B2A86",
        TextSize = 10,
        Rows =
        [
            Row("head", 26, Cell(1.4, Block("title", DesignBlockKind.Title) with { Size = 40 }, Block("number", DesignBlockKind.Number) with { Size = 13 }),
                Cell(1, Block("logo", DesignBlockKind.Logo, DesignAlign.Right) with { Height = 64 })),
            Row("people", 20, Cell(1, Block("from", DesignBlockKind.From)), Cell(1, Block("to", DesignBlockKind.To)), Cell(0.8, Block("facts", DesignBlockKind.Facts))),
            Lines(14),
            .. Closing(kind),
        ],
        Table = new DesignTable { HeadFill = "#5B2A86", Stripe = "#F6F1FA", Rules = false },
    };

    private static DocumentDesign Compact(DocumentKind kind) => new()
    {
        Margin = 34,
        TextSize = 8.5,
        TotalFill = DocumentDesign.SoftGrey,
        Table = new DesignTable { HeadFill = DocumentDesign.SoftGrey },
        Rows =
        [
            Row("head", 10, Cell(1, Block("logo", DesignBlockKind.Logo) with { Height = 40 }), Cell(1, Block("from", DesignBlockKind.From) with { Heading = "" }),
                Cell(1, Block("title", DesignBlockKind.Title, DesignAlign.Right) with { Size = 18 }, Block("number", DesignBlockKind.Number, DesignAlign.Right))),
            Row("rule", 8, Cell(1, Block("line", DesignBlockKind.Divider))),
            Row("people", 12, Cell(1.6, Block("to", DesignBlockKind.To)), Cell(1, Block("facts", DesignBlockKind.Facts))),
            Lines(10),
            .. Closing(kind),
        ],
    };

    // The end most designs share: how to pay beside the totals, then the button, notes and terms.
    private static IEnumerable<DesignRow> Closing(DocumentKind kind) =>
    [
        kind == DocumentKind.Quote
            ? Row("sums", 16, Cell(1.4, Block("notes", DesignBlockKind.Notes)), Cell(1, Block("totals", DesignBlockKind.Totals)))
            : Row("sums", 16, Cell(1.4, Block("bank", DesignBlockKind.Bank)), Cell(1, Block("totals", DesignBlockKind.Totals), Block("paybutton", DesignBlockKind.PayButton, DesignAlign.Right))),
        .. Pay(kind, Row("notesrow", 12, Cell(1, Block("notes", DesignBlockKind.Notes)))),
        Row("termsrow", 12, Cell(1, Block("terms", DesignBlockKind.Terms))),
    ];

    // Only on invoices.
    private static IEnumerable<DesignRow> Pay(DocumentKind kind, DesignRow row) => kind == DocumentKind.Quote ? [] : [row];

    private static DesignRow Lines(double gap) => Row("linesrow", gap, Cell(1, Block("lines", DesignBlockKind.Lines)));

    private static DesignRow Row(string id, double gap, params DesignCell[] cells) => new() { Id = id, Gap = gap, Cells = cells };

    private static DesignCell Cell(double share, params DesignBlock[] blocks) => new() { Share = share, Blocks = blocks };

    private static DesignBlock Block(string id, DesignBlockKind kind, DesignAlign align = DesignAlign.Left) => new() { Id = id, Kind = kind, Align = align };
}

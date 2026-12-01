namespace Webignite.Tools;

/// <summary>
/// The month-end pack's one-page summary as an A4 PDF: the company and month, then totals per card and category,
/// receipts missing, personal spends, bills and statements. Drawn the same plain way as the travel document.
/// </summary>
public static class MonthEndPdfMaker
{
    public static byte[] Make(string title, string subtitle, IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)> sections) =>
        TravelPdfMaker.Make(title, subtitle, sections);
}

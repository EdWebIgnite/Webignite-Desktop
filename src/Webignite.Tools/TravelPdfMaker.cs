using SkiaSharp;

namespace Webignite.Tools;

/// <summary>
/// The travel document as a PDF on A4: the trip's name and who is travelling, then each day with its legs in order,
/// then anything still to sort. Plain and printable, so it reads the same on a phone, on paper or forwarded on.
/// </summary>
public static class TravelPdfMaker
{
    private const float Width = 595, Height = 842, Margin = 48;
    private static readonly SKColor Ink = new(46, 47, 51);
    private static readonly SKColor Muted = new(112, 114, 120);
    private static readonly SKColor Rule = new(222, 225, 229);

    public static byte[] Make(string title, string subtitle, IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)> days)
    {
        using var plain = SKTypeface.FromFamilyName(null) ?? SKTypeface.Default;
        using var bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold) ?? SKTypeface.Default;
        using var memory = new MemoryStream();
        using (var document = SKDocument.CreatePdf(memory, new SKDocumentPdfMetadata { Title = title, Creation = DateTime.Now }))
        {
            var canvas = document.BeginPage(Width, Height);
            var y = Margin;
            void NewPageIfNeeded(float needed)
            {
                if (y + needed <= Height - Margin)
                    return;
                document.EndPage();
                canvas = document.BeginPage(Width, Height);
                y = Margin;
            }
            void Write(string text, SKTypeface face, float size, SKColor colour, float indent = 0)
            {
                using var font = new SKFont(face, size);
                using var paint = new SKPaint { Color = colour, IsAntialias = true };
                foreach (var line in Wrap(text, font, Width - Margin * 2 - indent))
                {
                    NewPageIfNeeded(size * 1.5f);
                    y += size * 1.35f;
                    canvas.DrawText(line, Margin + indent, y, font, paint);
                }
            }

            Write(title, bold, 20, Ink);
            Write(subtitle, plain, 11, Muted);
            y += 10;
            foreach (var (heading, lines) in days)
            {
                NewPageIfNeeded(50);
                y += 12;
                using (var rule = new SKPaint { Color = Rule, StrokeWidth = 1 })
                    canvas.DrawLine(Margin, y, Width - Margin, y, rule);
                y += 4;
                Write(heading, bold, 13, Ink);
                foreach (var line in lines)
                    Write("•  " + line, plain, 10.5f, Ink, 6);
            }
            document.EndPage();
            document.Close();
        }
        return memory.ToArray();
    }

    // Words onto lines that fit the width.
    private static IEnumerable<string> Wrap(string text, SKFont font, float width)
    {
        var line = "";
        foreach (var word in text.Split(' '))
        {
            var next = line.Length == 0 ? word : line + " " + word;
            if (font.MeasureText(next) > width && line.Length > 0)
            {
                yield return line;
                line = word;
            }
            else
                line = next;
        }
        if (line.Length > 0)
            yield return line;
    }
}

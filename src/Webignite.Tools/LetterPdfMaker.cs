using System.Globalization;
using SkiaSharp;
using Webignite.Core.Letters;
using Webignite.Core.Writing;

namespace Webignite.Tools;

/// <summary>
/// Lays formatted writing out on the business's letterhead, over as many A4 pages as it takes, as a PDF with real
/// text or as pictures to show on screen. Letters use it, and anything else on the letterhead.
/// </summary>
public static class LetterPdfMaker
{
    public const int PageWidth = DocumentPdfMaker.PageWidth, PageHeight = DocumentPdfMaker.PageHeight;

    public static byte[] Make(LetterSheet sheet)
    {
        var pages = Count(sheet);
        using var memory = new MemoryStream();
        using (var document = SKDocument.CreatePdf(memory, new SKDocumentPdfMetadata { Title = sheet.Title, Author = sheet.Business, Creation = DateTime.Now }))
        {
            using (var painter = new Painter(sheet, pages, () => document.BeginPage(PageWidth, PageHeight), document.EndPage))
                painter.All();
            document.Close();
        }
        return memory.ToArray();
    }

    /// <summary>The pages as pictures, <paramref name="scale"/> pixels to the point.</summary>
    public static IReadOnlyList<DrawnPage> Draw(LetterSheet sheet, double scale, int most = int.MaxValue)
    {
        var drawn = new List<DrawnPage>();
        var info = new SKImageInfo((int)Math.Round(PageWidth * scale), (int)Math.Round(PageHeight * scale), SKColorType.Bgra8888, SKAlphaType.Premul);
        using var picture = new SKBitmap(info);
        using var canvas = new SKCanvas(picture);
        using var painter = new Painter(sheet, Count(sheet), () =>
        {
            canvas.ResetMatrix();
            canvas.Clear(SKColors.White);
            canvas.Scale((float)scale);
            return canvas;
        }, () =>
        {
            canvas.Flush();
            if (drawn.Count < most)
                drawn.Add(new DrawnPage(picture.Bytes, info.Width, info.Height));
        });
        painter.All();
        return drawn;
    }

    /// <summary>How many pages it takes.</summary>
    public static int Count(LetterSheet sheet)
    {
        using var nowhere = new SKNoDrawCanvas(PageWidth, PageHeight);
        using var painter = new Painter(sheet, 1, () => nowhere, () => { });
        return painter.All();
    }

    /// <summary>
    /// A picture or the first page of a PDF made into the picture behind the letters: A4, as JPEG, light enough to
    /// keep. Null when the file is neither.
    /// </summary>
    public static byte[]? Paper(byte[] file)
    {
        const int width = 1654, height = 2339;
        using var page = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(page))
        {
            canvas.Clear(SKColors.White);
            if (file.AsSpan().StartsWith("%PDF"u8))
            {
                try
                {
                    using var pdf = Pdfium.Open(file);
                    var (pixels, w, h) = Pdfium.Draw(pdf, 0, width, height);
                    using var drawn = Pixels(pixels, w, h);
                    canvas.DrawBitmap(drawn, SKRect.Create((width - w) / 2f, 0, w, h));
                }
                catch (InvalidDataException)
                {
                    return null;
                }
            }
            else
            {
                using var picture = Decoded(file);
                if (picture is null)
                    return null;
                // As wide as the page, from the top, so a picture of only the top strip works as well.
                using var image = SKImage.FromBitmap(picture);
                canvas.DrawImage(image, SKRect.Create(0, 0, width, picture.Height * (float)width / picture.Width), new SKSamplingOptions(SKCubicResampler.Mitchell));
            }
        }
        foreach (var quality in (int[])[90, 80, 65, 50, 35])
        {
            using var data = page.Encode(SKEncodedImageFormat.Jpeg, quality);
            if (data.Size <= LetterPaper.LargestPicture)
                return data.ToArray();
        }
        return null;
    }

    // Null for a file that isn't a picture.
    private static SKBitmap? Decoded(byte[] file)
    {
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        return codec is null ? null : SKBitmap.Decode(codec) is { Width: > 0, Height: > 0 } picture ? picture : null;
    }

    private static SKBitmap Pixels(byte[] bgra, int width, int height)
    {
        var picture = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        System.Runtime.InteropServices.Marshal.Copy(bgra, 0, picture.GetPixels(), Math.Min(bgra.Length, picture.ByteCount));
        return picture;
    }

    // Words that stay together on a line: a word can be part bold and part not.
    private sealed record Piece(string Text, RunFormat Format, float Size, SKTypeface Face, float Width);

    private sealed record Row(IReadOnlyList<Piece> Pieces, float Width, float Height, float Size);

    private sealed class Painter : IDisposable
    {
        private const float Body = 10.5f, Small = 8.5f, Millimetre = 72 / 25.4f, Step = 18;
        private const string Blue = "#1A5FB4";

        private readonly LetterSheet sheet;
        private readonly int total;
        private readonly Func<SKCanvas> begin;
        private readonly Action end;
        private readonly SKTypeface plain, bold, italic, both, code;
        private readonly SKImage? logo, paper;
        private readonly SKColor ink, muted, accent, rule;
        private readonly float margin = 62, width, bottom;
        private SKCanvas canvas;
        private float y;
        private int page;
        private bool fresh;

        public Painter(LetterSheet sheet, int total, Func<SKCanvas> begin, Action end)
        {
            this.sheet = sheet;
            this.total = total;
            this.begin = begin;
            this.end = end;
            var font = string.IsNullOrWhiteSpace(sheet.Font) ? null : sheet.Font;
            plain = Face(font, SKFontStyle.Normal);
            bold = Face(font, SKFontStyle.Bold);
            italic = Face(font, SKFontStyle.Italic);
            both = Face(font, SKFontStyle.BoldItalic);
            code = Face("Consolas", SKFontStyle.Normal);
            paper = Picture(sheet.Paper.Picture);
            logo = paper is null && sheet.Paper.Style != LetterheadStyle.Plain ? Picture(sheet.Logo) : null;
            ink = Colour(sheet.Ink) ?? SKColors.Black;
            muted = Colour(sheet.Muted) ?? SKColors.Gray;
            accent = Colour(sheet.Accent) ?? SKColors.Black;
            rule = Colour(sheet.Rule) ?? SKColors.LightGray;
            width = PageWidth - 2 * margin;
            bottom = PageHeight - (paper is not null || sheet.Paper.Style == LetterheadStyle.Plain ? (float)LetterPaper.Space(sheet.Paper.Bottom) * Millimetre : 54);
            canvas = begin();
            Head();
        }

        public void Dispose()
        {
            logo?.Dispose();
            paper?.Dispose();
            foreach (var face in (SKTypeface[])[plain, bold, italic, both, code])
                face.Dispose();
        }

        public int All()
        {
            Opening();
            var numbers = new ListNumbers();
            var blocks = sheet.Body.Blocks;
            for (var i = 0; i < blocks.Count; i++)
            {
                var number = numbers.Next(blocks[i]);
                switch (blocks[i])
                {
                    case TextBlock text: Paragraph(text, number); break;
                    case PictureBlock picture: Show(picture); break;
                    case RuleBlock:
                        Room(14);
                        Line(margin, margin + width, y + 7);
                        y += 14;
                        break;
                    case TableBlock table: Table(table); break;
                }
            }
            Foot();
            end();
            return page + 1;
        }

        // The letterhead on the first page, and on the others when the paper's picture is on every page.
        private void Head()
        {
            fresh = true;
            if (paper is not null)
            {
                if (page == 0 || sheet.Paper.EveryPage)
                {
                    canvas.DrawImage(paper, SKRect.Create(0, 0, PageWidth, PageHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    y = (float)LetterPaper.Space(sheet.Paper.Top) * Millimetre;
                }
                else
                {
                    y = 54;
                }
                return;
            }
            if (page > 0)
            {
                y = 54;
                return;
            }
            switch (sheet.Paper.Style)
            {
                case LetterheadStyle.Plain: y = (float)LetterPaper.Space(sheet.Paper.Top) * Millimetre; break;
                case LetterheadStyle.Centred: Centred(); break;
                default: Across(); break;
            }
        }

        private void Across()
        {
            const float top = 46;
            var left = top;
            if (logo is not null)
            {
                var (w, h) = LogoSize(190, 62);
                canvas.DrawImage(logo, SKRect.Create(margin, top, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
                left += h;
            }
            else if (sheet.Business.Length > 0)
            {
                foreach (var line in Plain(sheet.Business, bold, 17, width * 0.5f))
                {
                    left += 21;
                    Put(line, bold, 17, accent, margin, left - 4);
                }
            }
            var right = top + 2;
            if (logo is not null && sheet.Business.Length > 0)
            {
                right += 10;
                Right(sheet.Business, bold, 9.5f, accent, right);
                right += 3;
            }
            foreach (var line in sheet.Details)
            {
                right += 11;
                Right(line, plain, Small, muted, right);
            }
            y = Math.Max(left, right) + 14;
            if (left > top || right > top + 2)
                Line(margin, margin + width, y);
            y += 30;
        }

        private void Centred()
        {
            y = 42;
            if (logo is not null)
            {
                var (w, h) = LogoSize(240, 70);
                canvas.DrawImage(logo, SKRect.Create((PageWidth - w) / 2, y, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
                y += h + 8;
            }
            if (sheet.Business.Length > 0)
            {
                var size = logo is null ? 18 : 10.5f;
                y += size * 1.3f;
                Put(sheet.Business, bold, size, accent, (PageWidth - Measure(sheet.Business, bold, size)) / 2, y - 3);
            }
            foreach (var line in Plain(string.Join("  |  ", sheet.Details), plain, Small, width))
            {
                y += 12;
                Put(line, plain, Small, muted, (PageWidth - Measure(line, plain, Small)) / 2, y);
            }
            y += 14;
            Line(margin, margin + width, y);
            y += 30;
        }

        private (float W, float H) LogoSize(float most, float tall)
        {
            var fits = Math.Min(Math.Min(most / logo!.Width, tall / logo.Height), 1.5f);
            return (logo.Width * fits, logo.Height * fits);
        }

        // The date, who it's to, the reference and the subject.
        private void Opening()
        {
            void Say(string words, SKTypeface face, float size)
            {
                foreach (var line in Plain(words, face, size, width))
                {
                    Room(size * 1.4f);
                    Put(line, face, size, ink, margin, y + size);
                    y += size * 1.4f;
                }
            }
            if (sheet.Date is { } date)
            {
                Say(date, plain, Body);
                y += 14;
            }
            foreach (var line in sheet.To)
                Say(line, plain, Body);
            if (sheet.To.Count > 0)
                y += 14;
            if (sheet.Reference is { } reference)
            {
                Say("Reference: " + reference, plain, Body);
                y += 10;
            }
            if (sheet.Subject is { } subject)
            {
                Say(subject, bold, 12);
                y += 12;
            }
        }

        private void Paragraph(TextBlock text, int? number)
        {
            var size = text.Style switch { BlockStyle.Heading1 => 17f, BlockStyle.Heading2 => 14f, BlockStyle.Heading3 => 11.5f, BlockStyle.Code => 9.5f, _ => Body };
            var heading = text.Style is BlockStyle.Heading1 or BlockStyle.Heading2 or BlockStyle.Heading3;
            var left = margin + text.Indent * Step + (text.List == ListKind.None ? 0 : Step) + (text.Style == BlockStyle.Quote ? 12 : 0);
            var rows = Rows(text, size, margin + width - left);
            if (heading && !fresh)
            {
                // A heading never sits alone at the foot of a page.
                Room(rows.Sum(r => r.Height) + 8 + Body * 3);
                if (!fresh)
                    y += size * 0.5f;
            }
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                Room(row.Height);
                var baseline = y + row.Height * 0.76f;
                if (text.Style == BlockStyle.Quote)
                {
                    using var bar = new SKPaint { Color = rule };
                    canvas.DrawRect(SKRect.Create(left - 12, y, 2, row.Height), bar);
                }
                if (i == 0 && text.List != ListKind.None)
                    Mark(text, number, left, baseline);
                Put(row, left + Shift(text.Align, margin + width - left - row.Width), baseline, heading ? accent : text.Style == BlockStyle.Quote ? muted : ink);
                y += row.Height;
            }
            if (heading)
                y += 3;
            else if (text.List != ListKind.None)
                y += 2;
        }

        private void Mark(TextBlock text, int? number, float left, float baseline)
        {
            switch (text.List)
            {
                case ListKind.Number:
                    var words = (number ?? 1).ToString(CultureInfo.InvariantCulture) + ".";
                    Put(words, plain, Body, ink, left - 5 - Measure(words, plain, Body), baseline);
                    break;
                case ListKind.Check:
                    using (var box = new SKPaint { Color = ink, IsStroke = true, StrokeWidth = 0.8f, IsAntialias = true })
                    {
                        canvas.DrawRect(SKRect.Create(left - 14, baseline - 8, 8, 8), box);
                        if (text.Checked)
                        {
                            canvas.DrawLine(left - 12.4f, baseline - 4, left - 10.6f, baseline - 2, box);
                            canvas.DrawLine(left - 10.6f, baseline - 2, left - 7.4f, baseline - 6.4f, box);
                        }
                    }
                    break;
                default:
                    using (var dot = new SKPaint { Color = ink, IsAntialias = true })
                        canvas.DrawCircle(left - 9, baseline - 3.4f, 1.6f, dot);
                    break;
            }
        }

        private void Show(PictureBlock picture)
        {
            using var decoded = Decoded(picture.Data);
            if (decoded is null)
                return;
            // Widths are in screen pixels, 96 to the inch.
            var fits = Math.Min(Math.Min(picture.Width * 0.75f, width) / decoded.Width, (bottom - 60) / decoded.Height);
            var (w, h) = (decoded.Width * fits, decoded.Height * fits);
            Room(h + 6);
            using var image = SKImage.FromBitmap(decoded);
            canvas.DrawImage(image, SKRect.Create(margin + Shift(picture.Align, width - w), y + 3, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
            y += h + 6;
        }

        private void Table(TableBlock table)
        {
            if (table.Columns == 0)
                return;
            const float pad = 6;
            var wide = Widths(table, pad);
            y += 4;
            foreach (var cells in table.Rows)
            {
                var laid = cells.Select((c, i) => (Cell: c, Rows: Rows(c, Body - 0.5f, wide[i] - 2 * pad))).ToList();
                var most = laid.Max(c => c.Rows.Count);
                // A row taller than what is left goes to the next page whole; one taller than a page runs on.
                var tall = laid.Max(c => c.Rows.Sum(r => r.Height)) + 2 * pad - 2;
                if (!fresh && tall <= bottom - 60)
                    Room(tall);
                for (var from = 0; from < most;)
                {
                    var (now, height) = (0, 0f);
                    while (from + now < most)
                    {
                        var next = laid.Max(c => from + now < c.Rows.Count ? c.Rows[from + now].Height : 0);
                        if (now > 0 && y + height + next + 2 * pad - 2 > bottom)
                            break;
                        height += next;
                        now++;
                    }
                    var left = margin;
                    for (var i = 0; i < laid.Count; i++)
                    {
                        var down = y + pad - 1;
                        foreach (var row in laid[i].Rows.Skip(from).Take(now))
                        {
                            Put(row, left + pad + Shift(laid[i].Cell.Align, wide[i] - 2 * pad - row.Width), down + row.Height * 0.76f, ink);
                            down += row.Height;
                        }
                        Box(left, y, wide[i], height + 2 * pad - 2);
                        left += wide[i];
                    }
                    y += height + 2 * pad - 2;
                    fresh = false;
                    from += now;
                    if (from < most)
                        Turn();
                }
            }
            y += 6;
        }

        // Each column as wide as its longest words ask for, squeezed or stretched to the page.
        private float[] Widths(TableBlock table, float pad)
        {
            var wants = new float[table.Columns];
            if (sheet.EvenColumns)
                return [.. wants.Select(_ => width / wants.Length)];
            foreach (var row in table.Rows)
                for (var i = 0; i < row.Count; i++)
                    wants[i] = Math.Max(wants[i], Math.Min(Measure(row[i].Text.Split('\n').MaxBy(l => l.Length) ?? "", bold, Body) + 2 * pad, width * 0.6f));
            for (var i = 0; i < wants.Length; i++)
                wants[i] = Math.Max(wants[i], 36);
            var sum = wants.Sum();
            return [.. wants.Select(w => w * width / sum)];
        }

        private void Box(float left, float top, float w, float h)
        {
            using var line = new SKPaint { Color = rule, IsStroke = true, StrokeWidth = 0.75f };
            canvas.DrawRect(SKRect.Create(left, top, w, h), line);
        }

        // Turns the page when this much won't fit any more.
        private void Room(float height)
        {
            if (!fresh && y + height > bottom)
                Turn();
            fresh = false;
        }

        private void Turn()
        {
            Foot();
            end();
            canvas = begin();
            page++;
            Head();
        }

        private void Foot()
        {
            if (total < 2)
                return;
            var words = $"Page {page + 1} of {total}";
            Right(words, plain, Small, muted, Math.Min(bottom + 20, PageHeight - 12));
        }

        // The words broken into lines that fit, each piece with its own look.
        private List<Row> Rows(TextBlock text, float size, float wide)
        {
            var rows = new List<Row>();
            var line = new List<Piece>();
            var word = new List<Piece>();
            float across = 0, pending = 0;
            void Done(bool always)
            {
                if (line.Count == 0 && !always)
                    return;
                var tallest = line.Count == 0 ? size : line.Max(p => p.Size);
                // Spaces at the end don't count when a line is centred or to the right.
                var used = across;
                for (var i = line.Count - 1; i >= 0 && string.IsNullOrWhiteSpace(line[i].Text); i--)
                    used -= line[i].Width;
                rows.Add(new Row([.. line], used, tallest * 1.42f, tallest));
                line.Clear();
                across = 0;
            }
            void Place()
            {
                if (word.Count == 0)
                    return;
                if (across > 0 && across + pending > wide)
                    Done(always: false);
                foreach (var piece in word)
                {
                    // A word wider than the line on its own (a web address) is broken where it must be.
                    var left = piece;
                    while (across + left.Width > wide && left.Text.Length > 1)
                    {
                        using var font = new SKFont(left.Face, left.Size) { Subpixel = true };
                        var fits = Math.Max(across > 0 ? 0 : 1, (int)font.BreakText(left.Text, Math.Max(wide - across, 1)));
                        if (fits >= left.Text.Length)
                            break;
                        if (fits > 1 && char.IsHighSurrogate(left.Text[fits - 1]))
                            fits--;
                        if (fits > 0)
                        {
                            line.Add(Sized(left.Text[..fits], left.Format, size, text.Style));
                            across += line[^1].Width;
                            left = Sized(left.Text[fits..], left.Format, size, text.Style);
                        }
                        Done(always: false);
                    }
                    line.Add(left);
                    across += left.Width;
                }
                word.Clear();
                pending = 0;
            }
            foreach (var run in text.Runs)
            {
                foreach (var part in Split(run.Text))
                {
                    if (part == "\n")
                    {
                        Place();
                        Done(always: true);
                    }
                    else if (part[0] == ' ')
                    {
                        Place();
                        if (line.Count > 0 || rows.Count == 0)
                        {
                            line.Add(Sized(part, run.Format, size, text.Style));
                            across += line[^1].Width;
                        }
                    }
                    else
                    {
                        word.Add(Sized(part, run.Format, size, text.Style));
                        pending += word[^1].Width;
                    }
                }
            }
            Place();
            Done(always: rows.Count == 0);
            return rows;
        }

        // Words, spaces and line breaks, each on its own.
        private static IEnumerable<string> Split(string text)
        {
            var words = text.ReplaceLineEndings("\n").Replace('\t', ' ');
            var from = 0;
            for (var i = 0; i < words.Length; i++)
            {
                if (words[i] == '\n')
                {
                    if (i > from)
                        yield return words[from..i];
                    yield return "\n";
                    from = i + 1;
                }
                else if (i > from && (words[i] == ' ') != (words[from] == ' '))
                {
                    yield return words[from..i];
                    from = i;
                }
            }
            if (from < words.Length)
                yield return words[from..];
        }

        private Piece Sized(string words, RunFormat format, float size, BlockStyle style)
        {
            var heavy = format.Bold || style is BlockStyle.Heading1 or BlockStyle.Heading2 or BlockStyle.Heading3;
            var face = format.Fixed || style == BlockStyle.Code ? code : heavy ? format.Italic ? both : bold : format.Italic ? italic : plain;
            var at = format.Size == TextSize.Normal ? size : (float)TextSizes.Points(format.Size);
            return new Piece(words, format, at, face, Measure(words, face, at));
        }

        private void Put(Row row, float x, float baseline, SKColor usual)
        {
            foreach (var piece in row.Pieces)
            {
                if (Colour(piece.Format.Highlight) is { } behind)
                {
                    using var paint = new SKPaint { Color = behind };
                    canvas.DrawRect(SKRect.Create(x, baseline - piece.Size, piece.Width, piece.Size * 1.3f), paint);
                }
                var link = piece.Format.Link is { Length: > 0 } address ? address : null;
                var colour = link is not null ? Colour(Blue)!.Value : Colour(piece.Format.Colour) ?? usual;
                Put(piece.Text, piece.Face, piece.Size, colour, x, baseline);
                if (piece.Format.Underline || link is not null)
                {
                    using var line = new SKPaint { Color = colour, StrokeWidth = 0.6f };
                    canvas.DrawLine(x, baseline + 1.6f, x + piece.Width, baseline + 1.6f, line);
                }
                if (link is not null && Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto")
                    canvas.DrawUrlAnnotation(SKRect.Create(x, baseline - piece.Size, piece.Width, piece.Size * 1.3f), uri.AbsoluteUri);
                x += piece.Width;
            }
        }

        private static float Shift(Alignment align, float spare) => align switch { Alignment.Centre => spare / 2, Alignment.Right => spare, _ => 0 };

        private void Right(string words, SKTypeface face, float size, SKColor colour, float baseline) =>
            Put(words, face, size, colour, margin + width - Measure(words, face, size), baseline);

        private void Put(string words, SKTypeface face, float size, SKColor colour, float x, float baseline)
        {
            using var font = new SKFont(face, size) { Subpixel = true };
            using var paint = new SKPaint { Color = colour, IsAntialias = true };
            canvas.DrawText(words, x, baseline, font, paint);
        }

        private void Line(float from, float to, float at)
        {
            using var line = new SKPaint { Color = rule, StrokeWidth = 0.75f };
            canvas.DrawLine(from, at, to, at, line);
        }

        private List<string> Plain(string words, SKTypeface face, float size, float wide) =>
            [.. Rows(new TextBlock(words, new RunFormat(Bold: face == bold)), size, wide).Select(r => string.Concat(r.Pieces.Select(p => p.Text)).TrimEnd())];

        private static SKTypeface Face(string? family, SKFontStyle style) => SKTypeface.FromFamilyName(family, style) ?? SKTypeface.FromFamilyName(null, style) ?? SKTypeface.CreateDefault();

        private static float Measure(string words, SKTypeface face, float size)
        {
            using var font = new SKFont(face, size) { Subpixel = true };
            return font.MeasureText(words);
        }

        private static SKColor? Colour(string? code) => code is { Length: > 0 } && Webignite.Core.Tools.Colours.Parse(code) is { } rgb ? new SKColor(rgb.R, rgb.G, rgb.B) : null;

        private static SKImage? Picture(string? base64)
        {
            if (string.IsNullOrEmpty(base64))
                return null;
            try
            {
                using var picture = Decoded(Convert.FromBase64String(base64));
                return picture is null ? null : SKImage.FromBitmap(picture);
            }
            catch (FormatException)
            {
                // Not a picture after all: the letter goes without it.
                return null;
            }
        }
    }
}

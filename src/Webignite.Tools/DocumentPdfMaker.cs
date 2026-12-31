using SkiaSharp;
using Webignite.Core.Documents;
using Webignite.Core.Layout;

namespace Webignite.Tools;

/// <summary>A page drawn as a picture: BGRA pixels, four bytes each.</summary>
public sealed record DrawnPage(byte[] Pixels, int Width, int Height);

/// <summary>
/// Draws a quote or invoice as an A4 PDF from a <see cref="DocumentSheet"/>, laid out by its
/// <see cref="DocumentSheet.Design"/>: real text throughout, so it prints sharp and can be searched, with the Pay now
/// button a link. Long documents run onto more pages. <see cref="Draw"/> gives the same pages as pictures, with where
/// everything landed, for the design tool.
/// </summary>
public static class DocumentPdfMaker
{
    /// <summary>A4 in points, 72 to the inch.</summary>
    public const int PageWidth = 595, PageHeight = 842;

    // On the PDF, as on paper: paid in green, void in red. Not app colours; a printed page has no palette.
    private static readonly SKColor Paid = new(46, 125, 50);
    private static readonly SKColor Void = new(198, 40, 40);

    // The letters offered: ones that come with Windows or a Mac, so a design reads the same on both PCs.
    private static readonly string[] Known =
    [
        "Arial", "Book Antiqua", "Calibri", "Cambria", "Candara", "Century Gothic", "Constantia", "Corbel", "Franklin Gothic Medium", "Garamond",
        "Georgia", "Helvetica Neue", "Lucida Sans Unicode", "Palatino Linotype", "Segoe UI", "Tahoma", "Times New Roman", "Trebuchet MS", "Verdana",
    ];

    /// <summary>The letters this computer has, of the ones offered.</summary>
    public static IReadOnlyList<string> Fonts()
    {
        var here = SKFontManager.Default.FontFamilies.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Known.Where(here.Contains)];
    }

    public static byte[] Make(DocumentSheet sheet)
    {
        using var memory = new MemoryStream();
        using (var document = SKDocument.CreatePdf(memory, new SKDocumentPdfMetadata { Title = Named(sheet), Creation = DateTime.Now }))
        {
            using (var painter = new Painter(sheet, () => document.BeginPage(PageWidth, PageHeight), document.EndPage))
                painter.All();
            document.Close();
        }
        return memory.ToArray();
    }

    /// <summary>The pages as pictures, <paramref name="scale"/> pixels to the point, and where everything is on them.</summary>
    public static (IReadOnlyList<DrawnPage> Pages, DesignPlaces Places) Draw(DocumentSheet sheet, double scale)
    {
        var pages = new List<DrawnPage>();
        var info = new SKImageInfo((int)Math.Round(PageWidth * scale), (int)Math.Round(PageHeight * scale), SKColorType.Bgra8888, SKAlphaType.Premul);
        using var picture = new SKBitmap(info);
        using var canvas = new SKCanvas(picture);
        using var painter = new Painter(sheet, () =>
        {
            canvas.ResetMatrix();
            canvas.Clear(SKColors.White);
            canvas.Scale((float)scale);
            return canvas;
        }, () =>
        {
            canvas.Flush();
            pages.Add(new DrawnPage(picture.Bytes, info.Width, info.Height));
        });
        return (pages, painter.All());
    }

    private static string Named(DocumentSheet sheet) => sheet.Title[..1] + sheet.Title[1..].ToLowerInvariant() + " " + sheet.Number;

    // One strip of a block that never splits over pages: how tall it is and how to draw it from its top.
    private sealed record Strip(string Block, float Height, Action<float> Draw);

    // The colours words have in a row: the design's own, or light on a dark row.
    private sealed record Inks(SKColor Ink, SKColor Muted, SKColor Accent, SKColor? Behind);

    // Lays the design out page by page: y is how far down the page it is.
    private sealed class Painter : IDisposable
    {
        private const float Gutter = 16;

        private readonly DocumentSheet sheet;
        private readonly DocumentDesign design;
        private readonly Func<SKCanvas> begin;
        private readonly Action end;
        private readonly SKTypeface plain, bold;
        private readonly SKImage? logo;
        private readonly float margin, width, size, scale, bottom;
        private readonly Inks inks;
        private readonly SKColor rule;

        private readonly List<BlockPlace> blocks = [];
        private readonly List<RowPlace> rows = [];
        private readonly List<(int Page, DesignBox Box)> tables = [];

        private SKCanvas canvas;
        private float y;
        private int page;
        private bool fresh = true;

        public Painter(DocumentSheet sheet, Func<SKCanvas> begin, Action end)
        {
            var kind = sheet.Title == "QUOTE" ? DocumentKind.Quote : DocumentKind.Invoice;
            this.sheet = sheet;
            this.begin = begin;
            this.end = end;
            design = DesignEditing.Tidy(sheet.Design ?? DesignPresets.Classic(kind), kind);
            var font = string.IsNullOrWhiteSpace(design.Font) ? null : design.Font;
            plain = SKTypeface.FromFamilyName(font) ?? SKTypeface.Default;
            bold = SKTypeface.FromFamilyName(font, SKFontStyle.Bold) ?? SKTypeface.Default;
            logo = Picture(sheet.Logo);
            margin = (float)design.Margin;
            width = PageWidth - 2 * margin;
            size = (float)design.TextSize;
            scale = size / 9.5f;
            bottom = design.ShowFooter ? PageHeight - 64 : PageHeight - margin;
            inks = new Inks(Colour(design.Ink), Colour(design.Muted), Colour(design.Accent), null);
            rule = Colour(design.Rule);
            canvas = begin();
            y = margin;
        }

        public void Dispose()
        {
            logo?.Dispose();
            plain.Dispose();
            bold.Dispose();
        }

        public DesignPlaces All()
        {
            for (var i = 0; i < design.Rows.Count; i++)
            {
                if (design.Rows[i].Cells.SelectMany(c => c.Blocks).FirstOrDefault(b => b.Kind == DesignBlockKind.Lines) is { } lines)
                    Lines(i, lines);
                else
                    Row(i);
            }
            Foot();
            end();
            return new DesignPlaces(blocks, rows, tables);
        }

        private void Row(int index)
        {
            var row = design.Rows[index];
            var filled = row.Fill is not null;
            var wide = filled && row.EdgeToEdge;
            var inset = filled && !wide ? 14f : 0;
            var pad = wide ? 20f : filled ? 12f : 0;
            var colours = filled ? On(row.Fill!) : inks;
            var cells = Cells(row, margin + inset, width - 2 * inset);
            var strips = row.Cells.Select((cell, i) => cell.Blocks.SelectMany(b => Strips(b, cells[i].X, cells[i].Width, colours)).ToList()).ToList();
            // Nothing to show, such as no notes on this one: the row closes up. A row of only lines or spaces is there on purpose.
            var said = row.Cells.SelectMany(c => c.Blocks).Where(b => b.Kind is not (DesignBlockKind.Divider or DesignBlockKind.Space)).Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
            if (said.Count > 0 && !strips.Any(cell => cell.Any(s => said.Contains(s.Block))))
                return;

            // A band to the edges at the very top of the page starts at the edge of the paper.
            var fromEdge = wide && fresh && page == 0;
            if (fromEdge)
                y = 8;
            var tallest = strips.Max(cell => cell.Sum(s => s.Height));
            var whole = tallest + 2 * pad;
            if (y + whole > bottom && !fresh)
            {
                // Long notes and terms start here and run on; anything else moves to the next page whole when it fits there.
                var runsOn = row.Cells.Count == 1 && row.Cells[0].Blocks.All(b => b.Kind is DesignBlockKind.Notes or DesignBlockKind.Terms or DesignBlockKind.Text) && bottom - y > 70 * scale + 2 * pad;
                if (!runsOn)
                    Turn();
            }

            var next = new int[strips.Count];
            while (true)
            {
                var room = bottom - y - 2 * pad;
                var take = new int[strips.Count];
                var heights = new float[strips.Count];
                for (var i = 0; i < strips.Count; i++)
                    while (next[i] + take[i] < strips[i].Count && (heights[i] + strips[i][next[i] + take[i]].Height <= room || fresh && take[i] == 0))
                        heights[i] += strips[i][next[i] + take[i]++].Height;
                var used = heights.Max();
                var top = y;
                if (filled)
                {
                    using var fill = new SKPaint { Color = Colour(row.Fill!), IsAntialias = true };
                    if (wide)
                        canvas.DrawRect(SKRect.Create(0, fromEdge ? 0 : top, PageWidth, used + 2 * pad + (fromEdge ? top : 0)), fill);
                    else
                        canvas.DrawRoundRect(SKRect.Create(margin, top, width, used + 2 * pad), 4, 4, fill);
                }
                for (var i = 0; i < strips.Count; i++)
                {
                    var at = top + pad + row.Place switch { DesignPlace.Middle => (used - heights[i]) / 2, DesignPlace.Bottom => used - heights[i], _ => 0 };
                    foreach (var part in strips[i].Skip(next[i]).Take(take[i]))
                    {
                        part.Draw(at);
                        Placed(part.Block, cells[i].X, at, cells[i].Width, part.Height);
                        at += part.Height;
                    }
                    next[i] += take[i];
                }
                rows.Add(new RowPlace(index, row.Id, page, new DesignBox(margin, top, width, used + 2 * pad), [.. cells.Select(c => ((double)c.X, (double)c.Width))]));
                y = top + used + 2 * pad;
                fresh = false;
                if (next.Select((n, i) => n >= strips[i].Count).All(done => done))
                    break;
                Turn();
            }
            y += (float)row.Gap;
        }

        private static List<(float X, float Width)> Cells(DesignRow row, float x, float width)
        {
            var room = width - Gutter * (row.Cells.Count - 1);
            var all = row.Cells.Sum(c => c.Share);
            var cells = new List<(float, float)>();
            foreach (var cell in row.Cells)
            {
                var wide = (float)(room * cell.Share / all);
                cells.Add((x, wide));
                x += wide + Gutter;
            }
            return cells;
        }

        private List<Strip> Strips(DesignBlock block, float x, float w, Inks colours)
        {
            var strips = new List<Strip>();
            var ink = block.Colour is { } own ? Colour(own) : colours.Ink;
            var text = (float)(block.Size ?? size);
            var body = block.Bold ? bold : plain;
            void Add(float height, Action<float> draw) => strips.Add(new Strip(block.Id, height, draw));
            void Heading()
            {
                if ((block.Heading ?? DesignEditing.UsualHeading(block.Kind)) is { Length: > 0 } heading)
                    Add(14 * scale, top => Put(Fit(heading, plain, 7.5f * scale, w), plain, 7.5f * scale, colours.Muted, x, w, top + 8 * scale, block.Align));
            }
            void Words(IEnumerable<string> lines, float at, bool firstBold, float spacing = 13 / 9.5f, float baseline = 9 / 9.5f)
            {
                var step = at * spacing;
                var first = firstBold;
                foreach (var line in lines)
                {
                    var face = first ? bold : body;
                    first = false;
                    foreach (var part in line.Length == 0 ? [""] : Wrap(line, face, at, w))
                        Add(step, top => Put(part, face, at, ink, x, w, top + at * baseline, block.Align));
                }
            }
            void Paragraph(string? words)
            {
                if (string.IsNullOrWhiteSpace(words))
                    return;
                Heading();
                var at = (float)(block.Size ?? size - 0.5);
                Words(words.Split('\n').Select(l => l.Trim()), at, firstBold: false, spacing: 12.5f / 9, baseline: 1);
            }

            switch (block.Kind)
            {
                case DesignBlockKind.Logo:
                    Logo(block, x, w, colours, Add);
                    break;
                case DesignBlockKind.Title:
                {
                    var words = string.IsNullOrWhiteSpace(block.Text) ? sheet.Title : block.Text.Trim();
                    var at = (float)(block.Size ?? 22 * scale);
                    var colour = block.Colour is null ? colours.Accent : ink;
                    foreach (var part in Wrap(words, bold, at, w))
                        Add(at * 28 / 22, top => Put(Fit(part, bold, at, w), bold, at, colour, x, w, top + at * 20 / 22, block.Align));
                    break;
                }
                case DesignBlockKind.Number:
                {
                    var at = (float)(block.Size ?? 11 * scale);
                    var colour = block.Colour is null ? colours.Muted : ink;
                    Add(at * 20 / 11, top => Put(Fit(sheet.IsDraft ? "Draft" : sheet.Number, body, at, w), body, at, colour, x, w, top + at * 10 / 11, block.Align));
                    if (sheet.Stamp is { } stamp)
                        Add(18 * scale, top => Put(stamp, bold, 13 * scale, stamp == "VOID" ? Void : Paid, x, w, top + 10 * scale, block.Align));
                    break;
                }
                case DesignBlockKind.From when sheet.From.Count > 0:
                    Heading();
                    Words(sheet.From, text, firstBold: true);
                    break;
                case DesignBlockKind.To when sheet.To.Count > 0:
                    Heading();
                    Words(sheet.To, text, firstBold: true);
                    break;
                case DesignBlockKind.Bank when sheet.Bank.Count > 0:
                    Heading();
                    Words(sheet.Bank, text, firstBold: false);
                    break;
                case DesignBlockKind.Facts:
                    Facts(block, x, w, text, body, ink, colours, Add);
                    break;
                case DesignBlockKind.Totals:
                    Totals(block, x, w, text, body, ink, colours, Add);
                    break;
                case DesignBlockKind.PayButton when sheet.PayLink is { } link:
                    Button(block, link, x, w, colours, Add);
                    break;
                case DesignBlockKind.Notes:
                    Paragraph(sheet.Notes);
                    break;
                case DesignBlockKind.Terms:
                    Paragraph(sheet.Terms);
                    break;
                case DesignBlockKind.Text when !string.IsNullOrWhiteSpace(block.Text):
                    Heading();
                    Words(block.Text.Trim().Split('\n').Select(l => l.Trim()), text, firstBold: false);
                    break;
                case DesignBlockKind.Divider:
                    Add(6, top => Line(x, x + w, top + 3, block.Colour is { } colour ? Colour(colour) : rule));
                    break;
                case DesignBlockKind.Space:
                    Add((float)(block.Height ?? 12), _ => { });
                    break;
            }
            return strips;
        }

        private void Logo(DesignBlock block, float x, float w, Inks colours, Action<float, Action<float>> add)
        {
            if (logo is not null)
            {
                var most = Math.Min(w, block.Height is null ? 190 : w);
                var by = Math.Min(most / logo.Width, (float)(block.Height ?? 56) / logo.Height);
                var (wide, tall) = (logo.Width * by, logo.Height * by);
                var left = x + Shift(w - wide, block.Align);
                add(tall, top => canvas.DrawImage(logo, SKRect.Create(left, top, wide, tall), new SKSamplingOptions(SKCubicResampler.Mitchell)));
                return;
            }
            if (sheet.From.Count > 0)
                add(26, top => Put(Fit(sheet.From[0], bold, 18, w), bold, 18, block.Colour is { } own ? Colour(own) : colours.Ink, x, w, top + 20, block.Align));
        }

        private void Facts(DesignBlock block, float x, float w, float text, SKTypeface face, SKColor ink, Inks colours, Action<float, Action<float>> add)
        {
            if (sheet.Facts.Count == 0)
                return;
            var step = text * 13 / 9.5f;
            var each = block.Across ? (w - Gutter * (sheet.Facts.Count - 1)) / sheet.Facts.Count : w;
            // Too many to stand side by side: they go under each other after all.
            var across = block.Across && each >= 40;
            each = across ? each : w;
            var facts = sheet.Facts.Select((f, i) => (Label: f.Label.ToUpperInvariant(), Lines: Wrap(f.Value, face, text, each), X: across ? x + i * (each + Gutter) : x)).ToList();
            void One((string Label, List<string> Lines, float X) fact, float top)
            {
                Put(Fit(fact.Label, plain, 7.5f * scale, each), plain, 7.5f * scale, colours.Muted, fact.X, each, top + 8 * scale, block.Align);
                for (var i = 0; i < fact.Lines.Count; i++)
                    Put(Fit(fact.Lines[i], face, text, each), face, text, ink, fact.X, each, top + 14 * scale + text * 9 / 9.5f + i * step, block.Align);
            }
            float Tall((string Label, List<string> Lines, float X) fact) => 14 * scale + Math.Max(1, fact.Lines.Count) * step + 9 * scale;
            if (across)
                add(facts.Max(Tall), top => facts.ForEach(f => One(f, top)));
            else
                foreach (var fact in facts)
                    add(Tall(fact), top => One(fact, top));
        }

        private void Totals(DesignBlock block, float x, float w, float text, SKTypeface face, SKColor ink, Inks colours, Action<float, Action<float>> add)
        {
            var quiet = block.Colour is null ? colours.Muted : ink;
            foreach (var total in sheet.Totals)
            {
                var letters = total.Strong ? bold : face;
                var at = total.Strong ? text * 11 / 9.5f : text;
                var by = text / 9.5f;
                var fill = total.Strong && design.TotalFill is { } code ? code : null;
                var strong = fill is null ? ink : ColourInk.IsLight(fill) ? SKColors.White : inks.Ink;
                var amount = Measure(total.Value, letters, at);
                var label = Wrap(total.Label, letters, at, Math.Max(40, w - amount - 10));
                var extra = (label.Count - 1) * at * 1.3f;
                add((total.Strong ? 28 : 20) * by + extra, top =>
                {
                    if (fill is not null)
                    {
                        using var paint = new SKPaint { Color = Colour(fill), IsAntialias = true };
                        canvas.DrawRoundRect(SKRect.Create(x - 10, top - 2 * by, w + 18, 24 * by + extra), 4, 4, paint);
                    }
                    for (var i = 0; i < label.Count; i++)
                        Text(label[i], letters, at, total.Strong ? strong : quiet, x, top + 14 * by + i * at * 1.3f);
                    Put(total.Value, letters, at, total.Strong ? strong : ink, x, w, top + 14 * by, DesignAlign.Right);
                });
            }
        }

        private void Button(DesignBlock block, string link, float x, float w, Inks colours, Action<float, Action<float>> add)
        {
            var at = 10.5f * scale;
            var wide = Math.Min(w, Math.Max(150 * scale, Measure(sheet.PayLabel, bold, at) + 28));
            var back = block.Colour ?? (colours.Behind is null ? design.Accent : ColourInk.On(Hex(colours.Behind.Value)));
            var left = x + Shift(w - wide, block.Align);
            add(38 * scale, top =>
            {
                var button = SKRect.Create(left, top, wide, 30 * scale);
                using var fill = new SKPaint { Color = Colour(back), IsAntialias = true };
                canvas.DrawRoundRect(button, 5, 5, fill);
                Put(Fit(sheet.PayLabel, bold, at, wide - 8), bold, at, Colour(ColourInk.On(back)), left, wide, button.MidY + 4 * scale, DesignAlign.Centre);
                canvas.DrawUrlAnnotation(button, link);
            });
        }

        // The table of lines, with its headings again on each page it runs onto.
        private void Lines(int index, DesignBlock block)
        {
            var row = design.Rows[index];
            var table = design.Table;
            var all = table.Columns.Sum(c => c.Share);
            var columns = new List<(DesignColumn Column, float X, float Width)>();
            var x = margin;
            for (var i = 0; i < table.Columns.Count; i++)
            {
                var wide = (float)(width * table.Columns[i].Share / all);
                // Words that start where the last column ends need a little room between them.
                var room = i + 1 < table.Columns.Count && IsLeft(table.Columns[i + 1].Kind) ? 10 : 0;
                columns.Add((table.Columns[i], x, wide - room));
                x += wide;
            }
            var hasItem = columns.Any(c => c.Column.Kind == DesignColumnKind.Item);
            var hasWords = columns.Any(c => c.Column.Kind == DesignColumnKind.Description);
            var hasDiscount = columns.Any(c => c.Column.Kind == DesignColumnKind.Discount);
            var text = (float)(block.Size ?? size);
            var step = text * 13 / 9.5f;
            var face = block.Bold ? bold : plain;
            var ink = block.Colour is { } own ? Colour(own) : inks.Ink;
            var headInk = table.HeadInk is { } picked ? Colour(picked) : table.HeadFill is { } behind && ColourInk.IsLight(behind) ? SKColors.White : inks.Muted;
            var top = y;

            void Head()
            {
                top = y;
                if (table.HeadFill is { } fill)
                {
                    using var paint = new SKPaint { Color = Colour(fill), IsAntialias = true };
                    canvas.DrawRoundRect(SKRect.Create(margin - 8, y, width + 16, 22 * scale), 4, 4, paint);
                }
                foreach (var (column, left, wide) in columns)
                    Put(Fit(column.Heading ?? DesignEditing.UsualHeading(column.Kind), plain, HeadSize(column.Kind) * scale, wide), plain, HeadSize(column.Kind) * scale, headInk, left, wide,
                        y + 15 * scale, IsLeft(column.Kind) ? DesignAlign.Left : DesignAlign.Right);
                y += 24 * scale;
                if (table.HeadFill is null)
                    Line(margin - 8, margin + width + 8, y - 2 * scale, inks.Ink);
                fresh = false;
            }
            void PageDone()
            {
                var box = new DesignBox(margin, top, width, y - top);
                tables.Add((page, box));
                rows.Add(new RowPlace(index, row.Id, page, box, [(margin, width)]));
                blocks.Add(new BlockPlace(block.Id, page, box));
            }

            // Room for the headings and a line, or it starts on the next page.
            if (y + 50 * scale > bottom && !fresh)
                Turn();
            Head();
            var number = 0;
            var striped = false;
            foreach (var line in sheet.Rows)
            {
                var priced = line.Amount is not null;
                if (priced)
                    number++;
                var cells = new List<(List<string> Lines, float X, float Width, DesignAlign Align)>();
                if (!priced)
                {
                    // Words only: they run across from where the words start.
                    var from = columns.First(c => DesignEditing.IsWords(c.Column.Kind)).X;
                    cells.Add((Broken(line.Description, face, text, margin + width - from), from, margin + width - from, DesignAlign.Left));
                }
                else
                {
                    foreach (var (column, left, wide) in columns)
                    {
                        var words = column.Kind switch
                        {
                            DesignColumnKind.Index => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            DesignColumnKind.Item => hasWords ? line.Item : line.ItemOnly(hasDiscount),
                            DesignColumnKind.Description => line.Words(hasItem, hasDiscount),
                            DesignColumnKind.Quantity => line.Quantity,
                            DesignColumnKind.Price => line.Price,
                            DesignColumnKind.Discount => line.Discount,
                            _ => line.Amount,
                        } ?? "";
                        cells.Add((DesignEditing.IsWords(column.Kind) ? Broken(words, face, text, wide) : [words], left, wide, IsLeft(column.Kind) ? DesignAlign.Left : DesignAlign.Right));
                    }
                }
                var tall = Math.Max(1, cells.Max(c => c.Lines.Count));
                if (y + tall * step + 12 * scale > bottom && !(y <= top + 24 * scale))
                {
                    PageDone();
                    Turn();
                    Head();
                }
                // A line longer than a page runs on, as many of its words as fit at a time.
                for (var done = 0; done < tall;)
                {
                    var fits = Math.Max(1, (int)((bottom - y - 12 * scale) / step));
                    var now = Math.Min(fits, tall - done);
                    var height = now * step + 12 * scale;
                    if (striped && table.Stripe is { } stripe)
                    {
                        using var paint = new SKPaint { Color = Colour(stripe), IsAntialias = true };
                        canvas.DrawRect(SKRect.Create(margin - 8, y, width + 16, height), paint);
                    }
                    foreach (var (lines, left, wide, align) in cells)
                        for (var i = 0; i < now && done + i < lines.Count; i++)
                            PutWhole(lines[done + i], face, text, ink, left, wide, y + 16 * text / 9.5f + i * step, align);
                    y += height;
                    done += now;
                    if (table.Rules)
                        Line(margin - 8, margin + width + 8, y, rule);
                    if (done < tall)
                    {
                        PageDone();
                        Turn();
                        Head();
                    }
                }
                striped = !striped;
            }
            PageDone();
            y += (float)row.Gap;
        }

        private static bool IsLeft(DesignColumnKind kind) => DesignEditing.IsWords(kind) || kind == DesignColumnKind.Index;

        private static float HeadSize(DesignColumnKind kind) => IsLeft(kind) ? 7.5f : 8;

        private static List<string> Broken(string words, SKTypeface face, float text, float wide) => [.. words.Split('\n').SelectMany(l => Wrap(l, face, text, wide))];

        // A block's place on a page grows as its strips are drawn.
        private void Placed(string id, float x, float top, float w, float height)
        {
            var at = blocks.FindIndex(b => b.Id == id && b.Page == page);
            if (at < 0)
                blocks.Add(new BlockPlace(id, page, new DesignBox(x, top, w, height)));
            else
                blocks[at] = blocks[at] with { Box = blocks[at].Box with { Height = top + height - blocks[at].Box.Y } };
        }

        private void Turn()
        {
            Foot();
            end();
            canvas = begin();
            page++;
            y = margin;
            Text($"{Named(sheet)}, page {page + 1}", plain, 8.5f, inks.Muted, margin, y + 8);
            y += 24;
            fresh = true;
        }

        private void Foot()
        {
            if (!design.ShowFooter || (string.IsNullOrWhiteSpace(design.Footer) ? sheet.Footer : design.Footer.Trim()) is not { } footer)
                return;
            Line(margin - 8, margin + width + 8, PageHeight - 46, rule);
            Text(Fit(footer.ReplaceLineEndings(" "), plain, 8.5f, width), plain, 8.5f, inks.Muted, margin, PageHeight - 30);
        }

        private static float Shift(float spare, DesignAlign align) => align switch { DesignAlign.Centre => spare / 2, DesignAlign.Right => spare, _ => 0 };

        private void Put(string words, SKTypeface face, float at, SKColor colour, float x, float w, float baseline, DesignAlign align) =>
            Text(words, face, at, colour, align == DesignAlign.Left ? x : x + Shift(w - Measure(words, face, at), align), baseline);

        // A figure is never cut short: one too wide for its column is written smaller.
        private void PutWhole(string words, SKTypeface face, float at, SKColor colour, float x, float w, float baseline, DesignAlign align)
        {
            var wide = Measure(words, face, at);
            Put(words, face, wide > w && w > 0 ? Math.Max(at * w / wide, 4) : at, colour, x, w, baseline, align);
        }

        private void Text(string words, SKTypeface face, float at, SKColor colour, float x, float baseline)
        {
            using var font = new SKFont(face, at) { Subpixel = true };
            using var paint = new SKPaint { Color = colour, IsAntialias = true };
            canvas.DrawText(words, x, baseline, font, paint);
        }

        private void Line(float from, float to, float at, SKColor colour)
        {
            using var line = new SKPaint { Color = colour, StrokeWidth = 0.75f };
            canvas.DrawLine(from, at, to, at, line);
        }
    }

    private static Inks On(string fill)
    {
        var ink = Colour(ColourInk.On(fill));
        return new Inks(ink, ink.WithAlpha(190), ink, Colour(fill));
    }

    private static string Hex(SKColor colour) => $"#{colour.Red:X2}{colour.Green:X2}{colour.Blue:X2}";

    private static SKColor Colour(string code) => Webignite.Core.Tools.Colours.Parse(code) is { } rgb ? new SKColor(rgb.R, rgb.G, rgb.B) : SKColors.Black;

    private static SKImage? Picture(string? logo)
    {
        if (string.IsNullOrEmpty(logo))
            return null;
        try
        {
            using var picture = SKBitmap.Decode(Convert.FromBase64String(logo));
            return picture is { Width: > 0, Height: > 0 } ? SKImage.FromBitmap(picture) : null;
        }
        catch (FormatException)
        {
            // Not a picture after all: the name is shown instead.
            return null;
        }
    }

    private static float Measure(string words, SKTypeface face, float size)
    {
        using var font = new SKFont(face, size) { Subpixel = true };
        return font.MeasureText(words);
    }

    private static string Fit(string words, SKTypeface face, float size, float width)
    {
        using var font = new SKFont(face, size);
        if (font.MeasureText(words) <= width)
            return words;
        var cut = words;
        while (cut.Length > 1 && font.MeasureText(cut + "…") > width)
            cut = cut[..^1];
        return cut.TrimEnd() + "…";
    }

    // Broken at spaces to fit the width; a word wider than that on its own (a web address) is broken where it must be.
    private static List<string> Wrap(string words, SKTypeface face, float size, float width)
    {
        using var font = new SKFont(face, size);
        var lines = new List<string>();
        var line = "";
        foreach (var piece in words.Split(' '))
        {
            var word = piece;
            var longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.MeasureText(longer) > width)
            {
                lines.Add(line);
                line = word;
            }
            else
            {
                line = longer;
            }
            while (line.Length > 1 && !line.Contains(' ') && font.MeasureText(line) > width)
            {
                var fits = Math.Max(1, (int)font.BreakText(line, width));
                if (fits >= line.Length)
                    break;
                // Never through the middle of an emoji.
                if (fits > 1 && char.IsHighSurrogate(line[fits - 1]))
                    fits--;
                lines.Add(line[..fits]);
                line = line[fits..];
            }
        }
        if (line.Length > 0)
            lines.Add(line);
        return lines;
    }
}

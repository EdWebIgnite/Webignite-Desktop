using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;
using Webignite.Core.Tools;

namespace Webignite.Tools;

/// <summary>
/// Putting PDFs together page by page with PDFium: pages in a new order,
/// from several files, turned, with words and a signature put on. The files given are never changed; a new PDF
/// is made each time. One at a time, as PDFium isn't safe to use from two threads at once.
/// </summary>
public static class PdfEdit
{
    /// <summary>
    /// The pages listed, from the files given, with their turns and anything stamped on, as a new PDF. A page with a black
    /// box on it goes in as a picture of itself with the black in it, so nothing of what was there is left in the file.
    /// </summary>
    public static byte[] Build(IReadOnlyList<byte[]> files, IReadOnlyList<PdfPage> pages, IReadOnlyList<PdfStamp> stamps)
    {
        if (stamps.Any(s => s.Black))
            return Blacken(Build(files, pages, [.. stamps.Where(s => !s.Black)]), [.. stamps.Where(s => s.Black)]);
        lock (PdfPages.Gate)
        {
            Pdfium.Start();
            if (Whole(files, pages, stamps) is { } whole)
                return whole;
            var opened = new List<Pdfium.Document>();
            var target = Pdfium.FPDF_CreateNewDocument();
            try
            {
                foreach (var file in files)
                    opened.Add(Open(file));
                for (var i = 0; i < pages.Count; i++)
                {
                    var page = pages[i];
                    Pdfium.Flatten(opened[page.Source], page.Page);
                    if (!Pdfium.FPDF_ImportPages(target, opened[page.Source].Handle, (page.Page + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), i))
                        throw new IOException($"Page {page.Page + 1} couldn't be copied.");
                    TurnAndStamp(target, i, page.Turns, stamps);
                }
                return Pdfium.Save(target);
            }
            finally
            {
                Pdfium.FPDF_CloseDocument(target);
                foreach (var document in opened)
                    document.Dispose();
            }
        }
    }

    // A new PDF of the pages: those with black boxes as pictures of themselves, sharp enough to print, and the others copied
    // without anything they only carried along. Nothing else of the old file comes with (its title, bookmarks, attachments,
    // the workings of a form), as any of it may say what is under the black.
    private static byte[] Blacken(byte[] pdf, IReadOnlyList<PdfStamp> boxes)
    {
        const int dotsPerInch = 200, quality = 88;
        lock (PdfPages.Gate)
        {
            using var source = Open(pdf);
            var target = Pdfium.FPDF_CreateNewDocument();
            try
            {
                for (var i = 0; i < source.PageCount; i++)
                {
                    var here = boxes.Where(b => b.Page == i).ToList();
                    if (here.Count == 0)
                    {
                        Pdfium.Flatten(source, i);
                        Pdfium.DropUnused(source, i);
                        if (!Pdfium.FPDF_ImportPages(target, source.Handle, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), i))
                            throw new IOException($"Page {i + 1} couldn't be copied.");
                        continue;
                    }
                    if (Pdfium.FPDF_GetPageSizeByIndex(source.Handle, i, out var width, out var height) == 0)
                        throw new IOException($"Page {i + 1} couldn't be read.");
                    var across = PdfPlan.DrawnWidth(width, height, dotsPerInch, 5000);
                    var (pixels, wide, high) = Pdfium.Draw(source, i, across, across * 20);
                    foreach (var box in here)
                        PaintBlack(pixels, wide, high, box);
                    var page = Pdfium.FPDFPage_New(target, i, width, height);
                    try
                    {
                        Pdfium.PutJpeg(target, page, Jpeg(pixels, wide, high, quality), width, height);
                    }
                    finally
                    {
                        Pdfium.FPDF_ClosePage(page);
                    }
                }
                return Pdfium.Save(target);
            }
            finally
            {
                Pdfium.FPDF_CloseDocument(target);
            }
        }
    }

    // Black over every pixel the box touches, in the picture itself.
    private static void PaintBlack(byte[] pixels, int width, int height, PdfStamp box)
    {
        var (left, top) = (Math.Clamp((int)Math.Floor(box.X * width), 0, width), Math.Clamp((int)Math.Floor(box.Y * height), 0, height));
        var (right, bottom) = (Math.Clamp((int)Math.Ceiling((box.X + box.Width) * width), 0, width), Math.Clamp((int)Math.Ceiling((box.Y + box.Height) * height), 0, height));
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var at = (y * width + x) * 4;
                (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (0, 0, 0, 255);
            }
        }
    }

    private static byte[] Jpeg(byte[] pixels, int width, int height, int quality)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return jpeg.ToArray();
    }

    /// <summary>
    /// What to black out on the pages of a PDF, as black boxes over it: the words given, or with none the ID, bank account
    /// and card numbers. Also how many pages have no words to search, as a scan has none.
    /// </summary>
    public static (IReadOnlyList<PdfStamp> Boxes, int Wordless) FindToBlackOut(byte[] pdf, string? words)
    {
        lock (PdfPages.Gate)
        {
            using var document = Open(pdf);
            var found = new List<PdfStamp>();
            var wordless = 0;
            for (var i = 0; i < document.PageCount; i++)
            {
                var letters = Pdfium.Letters(document, i);
                if (letters.All(l => char.IsWhiteSpace(l.Letter)))
                    wordless++;
                found.AddRange(words is null ? PdfBlackout.FindNumbers(i, letters) : PdfBlackout.Find(i, letters, words));
            }
            return (found, wordless);
        }
    }

    /// <summary>Whether a PDF opens only with a password.</summary>
    public static bool IsLocked(byte[] pdf)
    {
        lock (PdfPages.Gate)
        {
            using var document = Pdfium.TryOpen(pdf, null);
            return document is null;
        }
    }

    /// <summary>A locked PDF without its password, to work on. Null when that isn't its password.</summary>
    public static byte[]? Unlock(byte[] pdf, string password)
    {
        lock (PdfPages.Gate)
        {
            using var document = Pdfium.TryOpen(pdf, password);
            return document is null ? null : Pdfium.Save(document.Handle, unlocked: true);
        }
    }

    /// <summary>
    /// What a new PDF of these pages leaves behind: the workings of a form (what was typed stays, as part of the page) and
    /// the bookmarks. Nothing when the pages are all of one file in their own order, as that file itself is then kept, unless
    /// something is <paramref name="blackedOut"/>.
    /// </summary>
    public static (bool Form, bool Bookmarks) LeavesBehind(IReadOnlyList<byte[]> files, IReadOnlyList<PdfPage> pages, bool blackedOut = false)
    {
        lock (PdfPages.Gate)
        {
            var (form, bookmarks) = (false, false);
            foreach (var source in pages.Select(p => p.Source).Distinct())
            {
                using var document = Open(files[source]);
                if (!blackedOut && PdfPlan.IsWhole(pages, document.PageCount))
                    return (false, false);
                var has = Pdfium.Workings(document);
                form |= has.Form;
                bookmarks |= has.Bookmarks;
            }
            return (form, bookmarks);
        }
    }

    // Every page of one file in its own order: turned and written on in the file itself, which keeps its form and bookmarks.
    // Null when it isn't that, or when what came out can't be read back, so the pages are copied into a new one instead.
    private static byte[]? Whole(IReadOnlyList<byte[]> files, IReadOnlyList<PdfPage> pages, IReadOnlyList<PdfStamp> stamps)
    {
        if (pages.Count == 0)
            return null;
        using var document = Open(files[pages[0].Source]);
        if (!PdfPlan.IsWhole(pages, document.PageCount))
            return null;
        try
        {
            for (var i = 0; i < pages.Count; i++)
            {
                if (pages[i].Turns == 0 && stamps.All(s => s.Page != i))
                    continue;
                // Words put over a form's box would sit under it, so on this page the boxes become part of the page.
                if (stamps.Any(s => s.Page == i))
                    Pdfium.Flatten(document, i);
                TurnAndStamp(document.Handle, i, pages[i].Turns, stamps);
            }
            var made = Pdfium.Save(document.Handle);
            using var check = Pdfium.Open(made);
            return check.PageCount == pages.Count ? made : null;
        }
        catch (Exception e) when (e is IOException or InvalidDataException)
        {
            return null;
        }
    }

    private static void TurnAndStamp(IntPtr document, int index, int turn, IReadOnlyList<PdfStamp> stamps)
    {
        var loaded = Pdfium.FPDF_LoadPage(document, index);
        if (loaded == IntPtr.Zero)
            throw new IOException($"Page {index + 1} couldn't be read.");
        try
        {
            var turns = (Pdfium.FPDFPage_GetRotation(loaded) + turn) % 4;
            Pdfium.FPDFPage_SetRotation(loaded, turns);
            var onPage = stamps.Where(s => s.Page == index).ToList();
            if (onPage.Count > 0)
                Stamp(document, loaded, onPage, turns);
        }
        finally
        {
            Pdfium.FPDF_ClosePage(loaded);
        }
    }

    /// <summary>How many pages a PDF has, and the size of each as shown, in points, for laying out thumbnails.</summary>
    public static IReadOnlyList<(double Width, double Height)> PageSizes(byte[] pdf)
    {
        lock (PdfPages.Gate)
        {
            using var document = Open(pdf);
            var sizes = new List<(double, double)>();
            for (var i = 0; i < document.PageCount; i++)
            {
                if (Pdfium.FPDF_GetPageSizeByIndex(document.Handle, i, out var width, out var height) == 0)
                    throw new IOException($"Page {i + 1} couldn't be read.");
                sizes.Add((width, height));
            }
            return sizes;
        }
    }

    /// <summary>
    /// A smaller copy: each page redrawn as a picture at <paramref name="dotsPerInch"/> and saved as JPEG. Text in it
    /// can't be picked or searched afterwards, which is why it's a copy.
    /// </summary>
    public static byte[] Smaller(byte[] pdf, int dotsPerInch = 110, int quality = 70)
    {
        var sizes = PageSizes(pdf);
        var pictures = new List<(byte[] Jpeg, int Width, int Height, double PageWidth, double PageHeight)>();
        for (var i = 0; i < sizes.Count; i++)
        {
            var (width, height) = sizes[i];
            using var page = Render(pdf, i, PdfPlan.DrawnWidth(width, height, dotsPerInch, 3500));
            using var image = SKImage.FromBitmap(page);
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, quality);
            pictures.Add((jpeg.ToArray(), page.Width, page.Height, width, height));
        }
        return FromJpegs(pictures);
    }

    /// <summary>Each page as a PNG picture at <paramref name="dotsPerInch"/>.</summary>
    public static IReadOnlyList<byte[]> Pictures(byte[] pdf, int dotsPerInch = 150)
    {
        var sizes = PageSizes(pdf);
        var pictures = new List<byte[]>();
        for (var i = 0; i < sizes.Count; i++)
        {
            using var page = Render(pdf, i, PdfPlan.DrawnWidth(sizes[i].Width, sizes[i].Height, dotsPerInch, 5000));
            using var image = SKImage.FromBitmap(page);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            pictures.Add(png.ToArray());
        }
        return pictures;
    }

    // One page drawn as a Skia picture about this wide, white behind.
    private static SKBitmap Render(byte[] pdf, int index, int width)
    {
        lock (PdfPages.Gate)
        {
            using var document = Open(pdf);
            // Drawn on white already, so the picture can be taken as it is.
            var (raw, w, h) = Pdfium.Draw(document, index, width, width * 4);
            var bitmap = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
            Marshal.Copy(raw, 0, bitmap.GetPixels(), raw.Length);
            return bitmap;
        }
    }

    // A PDF of pages each filled with a JPEG, at the page sizes given.
    private static byte[] FromJpegs(List<(byte[] Jpeg, int Width, int Height, double PageWidth, double PageHeight)> pages)
    {
        lock (PdfPages.Gate)
        {
            Pdfium.Start();
            var target = Pdfium.FPDF_CreateNewDocument();
            try
            {
                for (var i = 0; i < pages.Count; i++)
                {
                    var (jpeg, width, height, pageWidth, pageHeight) = pages[i];
                    var page = Pdfium.FPDFPage_New(target, i, pageWidth, pageHeight);
                    try
                    {
                        // The JPEG goes in as it is, so the copy really is smaller.
                        Pdfium.PutJpeg(target, page, jpeg, pageWidth, pageHeight);
                    }
                    finally
                    {
                        Pdfium.FPDF_ClosePage(page);
                    }
                }
                return Pdfium.Save(target);
            }
            finally
            {
                Pdfium.FPDF_CloseDocument(target);
            }
        }
    }

    private static Pdfium.Document Open(byte[] file)
    {
        try
        {
            return Pdfium.Open(file);
        }
        catch (InvalidDataException e)
        {
            throw new IOException("One of the PDFs couldn't be read. It may be locked with a password or damaged.", e);
        }
    }

    // Words and pictures on a page, placed where they show on the page as it sits (turned or not).
    private static void Stamp(IntPtr document, IntPtr page, IReadOnlyList<PdfStamp> stamps, int turns)
    {
        // The part of the page that shows, before any turn: its MediaBox, less what its CropBox cuts off. Neither has
        // to start at 0, 0.
        if (!Pdfium.FPDFPage_GetMediaBox(page, out var left, out var bottom, out var right, out var top))
            throw new IOException("A page's size couldn't be read.");
        if (Pdfium.FPDFPage_GetCropBox(page, out var cropLeft, out var cropBottom, out var cropRight, out var cropTop)
            && Math.Min(right, cropRight) > Math.Max(left, cropLeft) && Math.Min(top, cropTop) > Math.Max(bottom, cropBottom))
            (left, bottom, right, top) = (Math.Max(left, cropLeft), Math.Max(bottom, cropBottom), Math.Min(right, cropRight), Math.Min(top, cropTop));
        var width = (double)(right - left);
        var height = (double)(top - bottom);
        // The page as shown: turned a quarter, it shows its height across.
        var (shownWidth, shownHeight) = turns % 2 == 1 ? (height, width) : (width, height);
        foreach (var stamp in stamps)
        {
            if (stamp.Picture is { } picture)
            {
                var w = stamp.Width * shownWidth;
                var h = stamp.Height * shownHeight;
                var (x, y) = PdfPlan.ToPdf(stamp.X, stamp.Y + stamp.Height, width, height, turns);
                (x, y) = (x + left, y + bottom);
                using var bitmap = new SKBitmap(stamp.PictureWidth, stamp.PictureHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
                Marshal.Copy(picture, 0, bitmap.GetPixels(), picture.Length);
                var image = Picture(document, page, bitmap.Copy());
                Place(image, x, y, w, h, turns);
                Pdfium.FPDFPage_InsertObject(page, image);
            }
            else if (stamp.Text is { Length: > 0 } typed)
            {
                // Two letters nobody sees, often in pasted words, which Helvetica has no shape for: they would show as \u00FF.
                var text = typed.Replace('\u00A0', ' ').Replace("\u00AD", "", StringComparison.Ordinal);
                var size = stamp.Height * shownHeight;
                var font = Font(document, text);
                // The baseline sits about four fifths of the way down the line.
                var (x, y) = PdfPlan.ToPdf(stamp.X, stamp.Y + stamp.Height * 0.8, width, height, turns);
                (x, y) = (x + left, y + bottom);
                foreach (var (line, index) in text.Split('\n').Select((l, i) => (l, i)))
                {
                    var words = Pdfium.FPDFPageObj_CreateTextObj(document, font, (float)size);
                    var wide = Encoding.Unicode.GetBytes(line.TrimEnd('\r') + "\0");
                    var handle = GCHandle.Alloc(wide, GCHandleType.Pinned);
                    try
                    {
                        Pdfium.FPDFText_SetText(words, handle.AddrOfPinnedObject());
                    }
                    finally
                    {
                        handle.Free();
                    }
                    Pdfium.FPDFPageObj_SetFillColor(words, 20, 20, 20, 255);
                    var (lx, ly) = turns switch
                    {
                        1 => (x + index * size * 1.2, y),
                        2 => (x, y + index * size * 1.2),
                        3 => (x - index * size * 1.2, y),
                        _ => (x, y - index * size * 1.2),
                    };
                    Turn(words, lx, ly, turns);
                    Pdfium.FPDFPage_InsertObject(page, words);
                }
            }
        }
        Pdfium.FPDFPage_GenerateContent(page);
    }

    // Helvetica, which every PDF reader has, for the letters it has (Western European). Words with others (Polish,
    // Greek, Cyrillic) take a font of this PC's that has them, which goes into the PDF.
    private static IntPtr Font(IntPtr document, string text)
    {
        if (text.EnumerateRunes().Where(r => !Rune.IsControl(r)).FirstOrDefault(r => !InHelvetica(r)) is { Value: not 0 } other)
        {
            using var face = SKFontManager.Default.MatchCharacter("Arial", other.Value);
            using var stream = face?.OpenStream(out _);
            if (stream is { Length: > 0 })
            {
                var data = new byte[stream.Length];
                if (stream.Read(data, data.Length) == data.Length)
                {
                    const int trueType = 2;
                    var loaded = Pdfium.FPDFText_LoadFont(document, data, (uint)data.Length, trueType, cid: true);
                    if (loaded != IntPtr.Zero)
                        return loaded;
                }
            }
        }
        return Pdfium.FPDFText_LoadStandardFont(document, "Helvetica");
    }

    // Latin 1, and what a PDF's usual letters add to it: the euro, curly quotes, dashes, and a few accented letters.
    private static bool InHelvetica(Rune letter) => letter.Value is >= 0x20 and <= 0x7E or >= 0xA0 and <= 0xFF
        || "\u20AC\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u017D\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u017E\u0178".EnumerateRunes().Contains(letter);

    // A picture object on a page, from a Skia picture (four bytes a pixel), which it then lets go.
    private static IntPtr Picture(IntPtr document, IntPtr page, SKBitmap bitmap)
    {
        using (bitmap)
        {
            var image = Pdfium.FPDFPageObj_NewImageObj(document);
            var pdfBitmap = Pdfium.FPDFBitmap_CreateEx(bitmap.Width, bitmap.Height, 4 /* BGRA */, bitmap.GetPixels(), bitmap.RowBytes);
            try
            {
                var pages = new[] { page };
                if (!Pdfium.FPDFImageObj_SetBitmap(pages, 1, image, pdfBitmap))
                    throw new IOException("A picture couldn't be put on the page.");
            }
            finally
            {
                Pdfium.FPDFBitmap_Destroy(pdfBitmap);
            }
            return image;
        }
    }

    // An image's box: its bottom-left corner as shown at (x, y), sized as shown, turned with the page.
    private static void Place(IntPtr image, double x, double y, double width, double height, int turns)
    {
        switch (turns)
        {
            case 1:
                Pdfium.FPDFImageObj_SetMatrix(image, 0, width, -height, 0, x, y);
                break;
            case 2:
                Pdfium.FPDFImageObj_SetMatrix(image, -width, 0, 0, -height, x, y);
                break;
            case 3:
                Pdfium.FPDFImageObj_SetMatrix(image, 0, -width, height, 0, x, y);
                break;
            default:
                Pdfium.FPDFImageObj_SetMatrix(image, width, 0, 0, height, x, y);
                break;
        }
    }

    // Text set at (x, y) and turned with the page so it reads upright as shown.
    private static void Turn(IntPtr words, double x, double y, int turns)
    {
        var (a, b, c, d) = turns switch
        {
            1 => (0d, 1d, -1d, 0d),
            2 => (-1d, 0d, 0d, -1d),
            3 => (0d, -1d, 1d, 0d),
            _ => (1d, 0d, 0d, 1d),
        };
        Pdfium.FPDFPageObj_Transform(words, a, b, c, d, x, y);
    }
}

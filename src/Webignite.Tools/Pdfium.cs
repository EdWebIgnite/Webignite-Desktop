using System.Runtime.InteropServices;
using Webignite.Core.Tools;

namespace Webignite.Tools;

/// <summary>
/// PDFium, Google's PDF library (not a browser), called directly. The library itself comes from the bblanchon
/// PDFium packages, which follow Chromium's PDFium closely, so fixes for files made to attack PDF readers arrive
/// with each update. Callers hold <see cref="PdfPages.Gate"/>: PDFium isn't safe to use from two threads at once.
/// </summary>
internal static class Pdfium
{
    private const string Library = "pdfium";
    private static bool started;

    /// <summary>Starts PDFium the first time it's needed.</summary>
    public static void Start()
    {
        if (started)
            return;
        FPDF_InitLibrary();
        started = true;
    }

    /// <summary>
    /// Opens a PDF from memory. PDFium reads the copy for as long as the document is open, so it lives with it.
    /// A file that isn't a PDF, is damaged or wants a password throws <see cref="InvalidDataException"/>.
    /// </summary>
    public static Document Open(byte[] file) => TryOpen(file, null) ?? throw new InvalidDataException("The PDF is locked with a password.");

    /// <summary>Opens a PDF with a password, or none. Null when it is locked and that isn't its password.</summary>
    public static Document? TryOpen(byte[] file, string? password)
    {
        Start();
        var memory = Marshal.AllocHGlobal(Math.Max(1, file.Length));
        Marshal.Copy(file, 0, memory, file.Length);
        var handle = LoadWith(memory, file.Length, password);
        if (handle == IntPtr.Zero)
        {
            var error = FPDF_GetLastError();
            Marshal.FreeHGlobal(memory);
            return error == 4 ? null : throw new InvalidDataException("It isn't a PDF that can be read. It may be damaged.");
        }
        return new Document(handle, memory);
    }

    // A password goes in as UTF-8 with a zero at its end, which newer files want; PDFium tries the older letters itself.
    private static IntPtr LoadWith(IntPtr memory, int size, string? password)
    {
        if (password is null)
            return FPDF_LoadMemDocument(memory, size, IntPtr.Zero);
        var words = Marshal.StringToCoTaskMemUTF8(password);
        try
        {
            return FPDF_LoadMemDocument(memory, size, words);
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUTF8(words);
        }
    }

    /// <summary>An open PDF and the memory it reads from; both go when it's disposed.</summary>
    public sealed class Document(IntPtr handle, IntPtr memory) : IDisposable
    {
        private bool closed;
        private IntPtr form;
        private IntPtr formInfo;

        public IntPtr Handle => handle;

        /// <summary>
        /// PDFium's own workings for a PDF with boxes to fill in, started when first needed: they draw what was typed into a
        /// box where the file doesn't hold a drawing of it. Zero when it has no boxes.
        /// </summary>
        public IntPtr Form
        {
            get
            {
                if (form != IntPtr.Zero || FPDF_GetFormType(handle) == 0)
                    return form;
                // The version, and no callbacks: nobody types in it here. It is read for as long as the form is open.
                formInfo = Marshal.AllocHGlobal(FormInfoSize);
                Marshal.Copy(new byte[FormInfoSize], 0, formInfo, FormInfoSize);
                Marshal.WriteInt32(formInfo, 1);
                form = FPDFDOC_InitFormFillEnvironment(handle, formInfo);
                return form;
            }
        }
        public int PageCount => FPDF_GetPageCount(handle);

        // Closing native memory twice would bring the whole app down, so a second call does nothing.
        public void Dispose()
        {
            if (closed)
                return;
            closed = true;
            if (form != IntPtr.Zero)
                FPDFDOC_ExitFormFillEnvironment(form);
            if (formInfo != IntPtr.Zero)
                Marshal.FreeHGlobal(formInfo);
            FPDF_CloseDocument(handle);
            if (memory != IntPtr.Zero)
                Marshal.FreeHGlobal(memory);
        }
    }

    // Room for every callback there is, all left empty.
    private const int FormInfoSize = 512;

    /// <summary>
    /// Makes a page's boxes to fill in part of the page, with what was typed in them, as they'd print. Without this they
    /// are left out of a drawing, and of a page copied into another PDF. A page without any stays as it is. It changes the
    /// PDF as it is open here, never the file.
    /// </summary>
    public static void Flatten(Document document, int index)
    {
        var page = FPDF_LoadPage(document.Handle, index);
        if (page == IntPtr.Zero)
            return;
        try
        {
            if (!HasBoxes(page))
                return;
            if (document.Form is var form && form != IntPtr.Zero)
            {
                FORM_OnAfterLoadPage(page, form);
                FORM_OnBeforeClosePage(page, form);
            }
            if (FPDFPage_Flatten(page, 0) == 0)
                throw new IOException($"What was filled in on page {index + 1} couldn't be read.");
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private static bool HasBoxes(IntPtr page)
    {
        for (var i = 0; i < FPDFPage_GetAnnotCount(page); i++)
        {
            var note = FPDFPage_GetAnnot(page, i);
            if (note == IntPtr.Zero)
                continue;
            var kind = FPDFAnnot_GetSubtype(note);
            FPDFPage_CloseAnnot(note);
            if (kind == Widget)
                return true;
        }
        return false;
    }

    private const int Widget = 20;

    /// <summary>Whether a PDF has boxes to fill in, and whether it has bookmarks.</summary>
    public static (bool Form, bool Bookmarks) Workings(Document document) =>
        (FPDF_GetFormType(document.Handle) != 0, FPDFBookmark_GetFirstChild(document.Handle, IntPtr.Zero) != IntPtr.Zero);

    /// <summary>
    /// One page drawn on white as four bytes a pixel (blue, green, red, alpha), as big as fits in the box given,
    /// keeping its shape and any turn it has.
    /// </summary>
    public static (byte[] Pixels, int Width, int Height) Draw(Document document, int index, int boxWidth, int boxHeight)
    {
        Flatten(document, index);
        var page = FPDF_LoadPage(document.Handle, index);
        if (page == IntPtr.Zero)
            throw new InvalidDataException($"Page {index + 1} couldn't be read.");
        try
        {
            var (pageWidth, pageHeight) = (FPDF_GetPageWidthF(page), FPDF_GetPageHeightF(page));
            var scale = Math.Min(boxWidth / pageWidth, boxHeight / pageHeight);
            var width = Math.Max(1, (int)Math.Round(pageWidth * scale));
            var height = Math.Max(1, (int)Math.Round(pageHeight * scale));
            var bitmap = FPDFBitmap_Create(width, height, 1);
            if (bitmap == IntPtr.Zero)
                throw new InvalidDataException("The page is too big to draw.");
            try
            {
                FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
                FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, RenderAnnotations);
                var stride = FPDFBitmap_GetStride(bitmap);
                var buffer = FPDFBitmap_GetBuffer(bitmap);
                var pixels = new byte[width * height * 4];
                for (var row = 0; row < height; row++)
                    Marshal.Copy(buffer + row * stride, pixels, row * width * 4, width * 4);
                return (pixels, width, height);
            }
            finally
            {
                FPDFBitmap_Destroy(bitmap);
            }
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// The words on a page, in reading order as PDFium finds them. A scanned page has none. A no-break space reads as
    /// an ordinary one: fonts such as Arial draw both with one shape, so which of the two comes back is chance, and a
    /// search for two words has to find them either way.
    /// </summary>
    public static string Text(Document document, int index)
    {
        Flatten(document, index); // what was typed in a form's boxes is part of what it says
        var page = FPDF_LoadPage(document.Handle, index);
        if (page == IntPtr.Zero)
            return "";
        var textPage = FPDFText_LoadPage(page);
        try
        {
            if (textPage == IntPtr.Zero)
                return "";
            var count = FPDFText_CountChars(textPage);
            if (count <= 0)
                return "";
            var buffer = new ushort[count + 1];
            var written = FPDFText_GetText(textPage, 0, count, buffer);
            var chars = new char[Math.Max(0, written - 1)];
            for (var i = 0; i < chars.Length; i++)
                chars[i] = buffer[i] == 0xA0 ? ' ' : (char)buffer[i];
            return new string(chars);
        }
        finally
        {
            if (textPage != IntPtr.Zero)
                FPDFText_ClosePage(textPage);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// The letters of a page and the box each takes up, as shares of the page as shown, from the top left. None on a
    /// scanned page.
    /// </summary>
    public static IReadOnlyList<PdfLetter> Letters(Document document, int index)
    {
        Flatten(document, index);
        var page = FPDF_LoadPage(document.Handle, index);
        if (page == IntPtr.Zero)
            return [];
        var textPage = FPDFText_LoadPage(page);
        try
        {
            var letters = new List<PdfLetter>();
            const int fine = 1_000_000; // the page as so many steps across and down, as PDFium answers in whole ones
            for (var i = 0; textPage != IntPtr.Zero && i < FPDFText_CountChars(textPage); i++)
            {
                var letter = (char)FPDFText_GetUnicode(textPage, i);
                if (!FPDFText_GetLooseCharBox(textPage, i, out var box) || box.Right <= box.Left || box.Top <= box.Bottom
                    || !FPDF_PageToDevice(page, 0, 0, fine, fine, 0, box.Left, box.Top, out var x1, out var y1)
                    || !FPDF_PageToDevice(page, 0, 0, fine, fine, 0, box.Right, box.Bottom, out var x2, out var y2))
                {
                    letters.Add(new PdfLetter(letter, 0, 0, 0, 0));
                    continue;
                }
                letters.Add(new PdfLetter(letter, Math.Min(x1, x2) / (double)fine, Math.Min(y1, y2) / (double)fine,
                    Math.Abs(x2 - x1) / (double)fine, Math.Abs(y2 - y1) / (double)fine));
            }
            return letters;
        }
        finally
        {
            if (textPage != IntPtr.Zero)
                FPDFText_ClosePage(textPage);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// Drops what a page carries along but doesn't show. Many programs give every page of a PDF one shared list of
    /// pictures and letters, so a page copied on its own would take another page's scan with it. PDFium goes through the
    /// list when a page's content is written again, so a line of no length is put on to have it do so.
    /// </summary>
    public static void DropUnused(Document document, int index)
    {
        var page = FPDF_LoadPage(document.Handle, index);
        if (page == IntPtr.Zero)
            throw new IOException($"Page {index + 1} couldn't be read.");
        try
        {
            FPDFPage_InsertObject(page, FPDFPageObj_CreateNewPath(0, 0));
            if (!FPDFPage_GenerateContent(page))
                throw new IOException($"Page {index + 1} couldn't be written.");
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// A JPEG put on a page as it is, without decoding it again (so it stays small), filling the box of
    /// <paramref name="width"/> by <paramref name="height"/> points at the page's bottom left.
    /// </summary>
    public static void PutJpeg(IntPtr document, IntPtr page, byte[] jpeg, double width, double height)
    {
        var image = FPDFPageObj_NewImageObj(document);
        // PDFium reads the picture through this during the call ("inline"), copying from the array as it goes.
        GetBlock read = (param, position, buffer, size) =>
        {
            var (from, length) = ((long)position.Value, (long)size.Value);
            if (from < 0 || length < 0 || from + length > jpeg.Length)
                return 0;
            Marshal.Copy(jpeg, (int)from, buffer, (int)length);
            return 1;
        };
        var access = new FileAccess { FileLength = new CULong((nuint)jpeg.Length), GetBlock = Marshal.GetFunctionPointerForDelegate(read) };
        var loaded = FPDFImageObj_LoadJpegFileInline([page], 1, image, ref access);
        GC.KeepAlive(read);
        if (!loaded)
        {
            // Not on a page yet, so it is ours to free.
            FPDFPageObj_Destroy(image);
            throw new IOException("A picture couldn't be put on the page.");
        }
        FPDFImageObj_SetMatrix(image, width, 0, 0, height, 0, 0);
        FPDFPage_InsertObject(page, image);
        FPDFPage_GenerateContent(page);
    }

    // Saving: PDFium hands the file over in pieces to a callback, which keeps them.
    [ThreadStatic] private static MemoryStream? saving;

    private static readonly WriteBlock Writer = (_, data, size) =>
    {
        var piece = new byte[size];
        Marshal.Copy(data, piece, 0, (int)size);
        saving!.Write(piece);
        return 1;
    };

    /// <param name="document">The PDF as it is open now.</param>
    /// <param name="unlocked">Without the password it was opened with.</param>
    public static byte[] Save(IntPtr document, bool unlocked = false)
    {
        saving = new MemoryStream();
        try
        {
            var write = new FileWrite { Version = 1, WriteBlock = Marshal.GetFunctionPointerForDelegate(Writer) };
            if (!FPDF_SaveAsCopy(document, ref write, unlocked ? RemoveSecurity : 0))
                throw new IOException("The PDF couldn't be saved.");
            return saving.ToArray();
        }
        finally
        {
            saving = null;
        }
    }

    private const int RenderAnnotations = 0x01;
    private const uint RemoveSecurity = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public float Left;
        public float Top;
        public float Right;
        public float Bottom;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int WriteBlock(IntPtr self, IntPtr data, uint size);

    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite
    {
        public int Version;
        public IntPtr WriteBlock;
    }

    // C's unsigned long: 32 bits on Windows, 64 on Linux and macOS, hence CULong.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetBlock(IntPtr param, CULong position, IntPtr buffer, CULong size);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAccess
    {
        public CULong FileLength;
        public IntPtr GetBlock;
        public IntPtr Param;
    }

    [DllImport(Library)] private static extern void FPDF_InitLibrary();
    [DllImport(Library)] private static extern int FPDF_GetFormType(IntPtr document);
    [DllImport(Library)] private static extern IntPtr FPDFDOC_InitFormFillEnvironment(IntPtr document, IntPtr info);
    [DllImport(Library)] private static extern void FPDFDOC_ExitFormFillEnvironment(IntPtr form);
    [DllImport(Library)] private static extern void FORM_OnAfterLoadPage(IntPtr page, IntPtr form);
    [DllImport(Library)] private static extern void FORM_OnBeforeClosePage(IntPtr page, IntPtr form);
    [DllImport(Library)] private static extern int FPDFPage_Flatten(IntPtr page, int forPrint);
    [DllImport(Library)] private static extern int FPDFPage_GetAnnotCount(IntPtr page);
    [DllImport(Library)] private static extern IntPtr FPDFPage_GetAnnot(IntPtr page, int index);
    [DllImport(Library)] private static extern int FPDFAnnot_GetSubtype(IntPtr note);
    [DllImport(Library)] private static extern void FPDFPage_CloseAnnot(IntPtr note);
    [DllImport(Library)] private static extern IntPtr FPDFBookmark_GetFirstChild(IntPtr document, IntPtr parent);
    [DllImport(Library)] private static extern uint FPDF_GetLastError();
    [DllImport(Library)] public static extern IntPtr FPDF_CreateNewDocument();
    [DllImport(Library)] private static extern IntPtr FPDF_LoadMemDocument(IntPtr data, int size, IntPtr password);
    [DllImport(Library)] public static extern void FPDF_CloseDocument(IntPtr document);
    [DllImport(Library)] public static extern int FPDF_GetPageCount(IntPtr document);
    [DllImport(Library)] public static extern int FPDF_GetPageSizeByIndex(IntPtr document, int index, out double width, out double height);
    [DllImport(Library, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool FPDF_ImportPages(IntPtr target, IntPtr source, [MarshalAs(UnmanagedType.LPStr)] string? pages, int index);
    [DllImport(Library)] public static extern IntPtr FPDF_LoadPage(IntPtr document, int index);
    [DllImport(Library)] public static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(Library)] private static extern float FPDF_GetPageWidthF(IntPtr page);
    [DllImport(Library)] private static extern float FPDF_GetPageHeightF(IntPtr page);
    [DllImport(Library)] private static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int width, int height, int rotate, int flags);
    [DllImport(Library)] private static extern IntPtr FPDFBitmap_Create(int width, int height, int alpha);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
    [DllImport(Library)] private static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
    [DllImport(Library)] private static extern int FPDFBitmap_GetStride(IntPtr bitmap);
    [DllImport(Library)] private static extern IntPtr FPDFText_LoadPage(IntPtr page);
    [DllImport(Library)] private static extern void FPDFText_ClosePage(IntPtr textPage);
    [DllImport(Library)] private static extern int FPDFText_CountChars(IntPtr textPage);
    [DllImport(Library)] private static extern int FPDFText_GetText(IntPtr textPage, int start, int count, [Out] ushort[] result);
    [DllImport(Library)] private static extern uint FPDFText_GetUnicode(IntPtr textPage, int index);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FPDFText_GetLooseCharBox(IntPtr textPage, int index, out Box box);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FPDF_PageToDevice(IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, double pageX, double pageY, out int x, out int y);
    [DllImport(Library)] private static extern IntPtr FPDFPageObj_CreateNewPath(float x, float y);
    [DllImport(Library)] public static extern IntPtr FPDFPage_New(IntPtr document, int index, double width, double height);
    [DllImport(Library)] public static extern int FPDFPage_GetRotation(IntPtr page);
    [DllImport(Library)] public static extern void FPDFPage_SetRotation(IntPtr page, int rotation);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool FPDFPage_GetMediaBox(IntPtr page, out float left, out float bottom, out float right, out float top);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool FPDFPage_GetCropBox(IntPtr page, out float left, out float bottom, out float right, out float top);
    [DllImport(Library)] public static extern IntPtr FPDFText_LoadFont(IntPtr document, byte[] data, uint size, int fontType, [MarshalAs(UnmanagedType.Bool)] bool cid);
    [DllImport(Library)] public static extern void FPDFPage_InsertObject(IntPtr page, IntPtr item);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool FPDFPage_GenerateContent(IntPtr page);
    [DllImport(Library)] public static extern IntPtr FPDFPageObj_NewImageObj(IntPtr document);
    [DllImport(Library)] private static extern void FPDFPageObj_Destroy(IntPtr item);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FPDFImageObj_LoadJpegFileInline(IntPtr[] pages, int count, IntPtr image, ref FileAccess file);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool FPDFImageObj_SetBitmap(IntPtr[] pages, int count, IntPtr image, IntPtr bitmap);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool FPDFImageObj_SetMatrix(IntPtr image, double a, double b, double c, double d, double e, double f);
    [DllImport(Library)] public static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr firstScan, int stride);
    [DllImport(Library)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);
    [DllImport(Library, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)] public static extern IntPtr FPDFText_LoadStandardFont(IntPtr document, [MarshalAs(UnmanagedType.LPStr)] string font);
    [DllImport(Library)] public static extern IntPtr FPDFPageObj_CreateTextObj(IntPtr document, IntPtr font, float size);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool FPDFText_SetText(IntPtr text, IntPtr wideText);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] public static extern bool FPDFPageObj_SetFillColor(IntPtr item, uint r, uint g, uint b, uint a);
    [DllImport(Library)] public static extern void FPDFPageObj_Transform(IntPtr item, double a, double b, double c, double d, double e, double f);
    [DllImport(Library)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FPDF_SaveAsCopy(IntPtr document, ref FileWrite write, uint flags);
}

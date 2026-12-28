using Webignite.Core;
using Webignite.Core.Files;

namespace Webignite.Desktop.Files;

/// <summary>
/// The words in a file, for searching inside files and for Quick Look: text files as they are, Word documents
/// from their XML, PDFs through the PDF library (read from disk only when a PDF is first looked at).
/// </summary>
public static class FileReading
{
    /// <summary>The text, at most <paramref name="most"/> characters, or null when it can't be read.</summary>
    public static string? Text(string path, int most = 2_000_000)
    {
        try
        {
            var size = new FileInfo(path).Length;
            if (size > FileSearch.LargestToLookInside)
                return null;
            var name = Path.GetFileName(path);
            string text;
            if (FileSearch.IsPlainText(name))
            {
                // Rich text is mostly codes, so it is read whole; the rest only as far as is wanted.
                var rich = Path.GetExtension(name).Equals(".rtf", StringComparison.OrdinalIgnoreCase);
                var bytes = new byte[rich ? size : Math.Min(size, most * 4L)];
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var read = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
                    if (read < bytes.Length)
                        bytes = bytes[..read];
                }
                text = bytes.Length < size ? TextFiles.DecodeStart(bytes) : TextFiles.Decode(bytes);
                if (rich && RtfText.Is(text))
                    text = RtfText.Read(text);
            }
            else if (FileSearch.IsWord(name))
            {
                using var stream = File.OpenRead(path);
                text = WordText.Read(stream);
            }
            else if (FileKinds.IsPdf(name))
            {
                text = PdfText(File.ReadAllBytes(path));
            }
            else
            {
                return null;
            }
            return text.Length > most ? text[..most] : text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException or DllNotFoundException)
        {
            return null;
        }
    }

    // A method of its own, so the PDF library is only read from disk when a PDF is looked inside.
    private static string PdfText(byte[] pdf) => Webignite.Tools.PdfText.Read(pdf);
}

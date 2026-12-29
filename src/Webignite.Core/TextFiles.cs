using System.Globalization;
using System.Text;

namespace Webignite.Core;

/// <summary>
/// The words of a file from another program (a bank's CSV, contacts from Outlook). Excel and Outlook still save CSV files
/// in Windows' own code page rather than UTF-8, which would turn André into Andr?.
/// </summary>
public static class TextFiles
{
    /// <summary>The text: as its first bytes say, else UTF-8 when it is that, else in <paramref name="codePage"/> (Windows' for the PC's region when not given).</summary>
    public static string Decode(byte[] bytes, int? codePage = null)
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..])
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes is [0xFF, 0xFE, ..])
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xFE, 0xFF, ..])
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Windows(codePage ?? CultureInfo.CurrentCulture.TextInfo.ANSICodePage).GetString(bytes);
        }
    }

    /// <summary>
    /// The start of a file too long to read whole. A letter cut in half at the end is left off, so it doesn't make a
    /// UTF-8 file look like one that isn't.
    /// </summary>
    public static string DecodeStart(byte[] bytes, int? codePage = null)
    {
        var end = bytes.Length;
        // Back over the last letter's later bytes to its first, and drop it when it isn't all there.
        var first = end - 1;
        while (first >= 0 && end - first < 4 && (bytes[first] & 0xC0) == 0x80)
            first--;
        if (first >= 0 && bytes[first] >= 0xC0 && end - first < (bytes[first] >= 0xF0 ? 4 : bytes[first] >= 0xE0 ? 3 : 2))
            end = first;
        return Decode(end == bytes.Length ? bytes : bytes[..end], codePage);
    }

    // A region with no code page of its own (0) gets the Western one, 1252.
    private static Encoding Windows(int codePage) =>
        (codePage > 0 ? CodePagesEncodingProvider.Instance.GetEncoding(codePage) : null) ?? CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;

    public static async Task<string> ReadAsync(string path) => Decode(await File.ReadAllBytesAsync(path));

    public static string Read(string path) => Decode(File.ReadAllBytes(path));
}

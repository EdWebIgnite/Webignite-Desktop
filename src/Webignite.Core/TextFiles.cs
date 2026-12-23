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

    // A region with no code page of its own (0) gets the Western one, 1252.
    private static Encoding Windows(int codePage) =>
        (codePage > 0 ? CodePagesEncodingProvider.Instance.GetEncoding(codePage) : null) ?? CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;

    public static async Task<string> ReadAsync(string path) => Decode(await File.ReadAllBytesAsync(path));

    public static string Read(string path) => Decode(File.ReadAllBytes(path));
}

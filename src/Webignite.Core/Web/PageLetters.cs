using System.Text;
using System.Text.RegularExpressions;

namespace Webignite.Core.Web;

/// <summary>
/// Turns a page's bytes into words. A page says which letters it is written in with a mark at its start, in the
/// server's answer or in a note of its own near the top, and a browser goes by them in that order. Without this an older
/// page's é comes out as a question mark.
/// </summary>
public static partial class PageLetters
{
    // A browser looks for the page's own note in about this much of it.
    private const int NoteWithin = 4096;

    /// <param name="page">The page as it came.</param>
    /// <param name="served">The charset in the server's Content-Type, if it gave one.</param>
    public static string Read(ReadOnlySpan<byte> page, string? served = null)
    {
        if (page.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            return Encoding.UTF8.GetString(page[3..]);
        if (page.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
            return Encoding.Unicode.GetString(page[2..]);
        if (page.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            return Encoding.BigEndianUnicode.GetString(page[2..]);
        return (Named(served) ?? Named(Note(page)) ?? Encoding.UTF8).GetString(page);
    }

    // The note is in plain letters whatever the rest is written in. One that says UTF-16 can't be, as it was just read as plain letters.
    private static string? Note(ReadOnlySpan<byte> page)
    {
        var top = Encoding.Latin1.GetString(page[..Math.Min(page.Length, NoteWithin)]);
        return NoteInMeta().Match(top) is { Success: true } note && !note.Groups[1].Value.StartsWith("utf-16", StringComparison.OrdinalIgnoreCase) ? note.Groups[1].Value : null;
    }

    private static Encoding? Named(string? name)
    {
        var tidy = (name ?? "").Trim().Trim('"', '\'').ToLowerInvariant();
        if (tidy.Length == 0)
            return null;
        // What pages call Latin 1 is read as Windows' own version of it, which has the curly quotes and the euro as well.
        if (tidy is "iso-8859-1" or "latin1" or "latin-1" or "us-ascii" or "ascii")
            tidy = "windows-1252";
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(tidy) ?? Encoding.GetEncoding(tidy);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    [GeneratedRegex("""<meta[^>]*?charset\s*=\s*["']?\s*([A-Za-z0-9_:.\-]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex NoteInMeta();
}

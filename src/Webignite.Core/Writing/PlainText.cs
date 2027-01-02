using System.Globalization;
using System.Text;

namespace Webignite.Core.Writing;

/// <summary>
/// Cutting and folding text that may hold emoji. An emoji is two characters to .NET; half of one on its own is not
/// valid text, and taking accents off it throws, so nothing here leaves half an emoji or trips over one. Nor over U+FFFE,
/// which is never a letter and throws too: a file that isn't really text can hold one.
/// </summary>
public static class PlainText
{
    /// <summary>The first <paramref name="length"/> characters, one fewer when the cut would fall through an emoji.</summary>
    public static string Cut(string text, int length)
    {
        if (text.Length <= length)
            return text;
        return length > 0 && char.IsHighSurrogate(text[length - 1]) && char.IsLowSurrogate(text[length]) ? text[..(length - 1)] : text[..length];
    }

    /// <summary>The text with its accents apart from their letters, ready to drop. Half an emoji, or U+FFFE, becomes a question mark box.</summary>
    public static string Decomposed(string text) => Whole(text).Normalize(NormalizationForm.FormD);

    /// <summary>
    /// The text in plain letters, for a web address or a file name: "København Straße" is "Kobenhavn Strasse". Letters
    /// that are not an accent on another one (ø, ß, æ) are written the way they usually are without them.
    /// </summary>
    public static string PlainLetters(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in Decomposed(text))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            plain.Append(c switch
            {
                'ø' => "o", 'Ø' => "O", 'ß' => "ss", 'ẞ' => "SS", 'æ' => "ae", 'Æ' => "Ae", 'œ' => "oe", 'Œ' => "Oe", 'ł' => "l", 'Ł' => "L",
                'đ' or 'ð' => "d", 'Đ' or 'Ð' => "D", 'þ' => "th", 'Þ' => "Th", 'ı' => "i", 'ħ' => "h", 'Ħ' => "H", 'ŋ' => "n", 'Ŋ' => "N", 'ŧ' => "t", 'Ŧ' => "T",
                _ => c.ToString(),
            });
        }
        return plain.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>One character without its accent; half an emoji or U+FFFE is left as it is.</summary>
    public static char WithoutAccent(char c) =>
        c < 128 || char.IsSurrogate(c) || c == NotACharacter ? c : c.ToString().Normalize(NormalizationForm.FormD)[0];

    /// <summary>Without accents, lower case, for finding "léràto" by "lerato".</summary>
    public static string Fold(string text)
    {
        var decomposed = Decomposed(text);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }

    private const char NotACharacter = '\uFFFE';

    // The same text with any half emoji or U+FFFE made into the usual "unknown" mark, copied only when there is one.
    private static string Whole(string text)
    {
        StringBuilder? mended = null;
        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i]) && text[i] != NotACharacter)
                continue;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
                continue;
            }
            (mended ??= new StringBuilder(text))[i] = '\uFFFD';
        }
        return mended?.ToString() ?? text;
    }
}

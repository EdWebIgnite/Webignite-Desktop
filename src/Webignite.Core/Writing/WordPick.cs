namespace Webignite.Core.Writing;

/// <summary>What a double click picks in a line of text.</summary>
public static class WordPick
{
    /// <summary>
    /// The word at a place in the text, as its start and end. A mark with letters or digits on both sides is part of
    /// the word, so an email address, a website, INV-0123 and 1234.56 come whole. On a space, the spaces.
    /// </summary>
    public static (int Start, int End) At(string text, int index)
    {
        if (text.Length == 0)
            return (0, 0);
        index = Math.Clamp(index, 0, text.Length - 1);
        Func<int, bool> same = InWord(text, index) ? i => InWord(text, i)
            : char.IsWhiteSpace(text[index]) ? i => char.IsWhiteSpace(text[i]) && text[i] is not ('\n' or '\r')
            : i => i == index;
        var (start, end) = (index, index + 1);
        while (start > 0 && same(start - 1))
            start--;
        while (end < text.Length && same(end))
            end++;
        return (start, end);
    }

    private static bool InWord(string text, int i) =>
        IsLetter(text[i]) || (text[i] is '-' or '_' or '.' or '@' or '\'' or '’' or '+' or '&'
            && i > 0 && i < text.Length - 1 && IsLetter(text[i - 1]) && IsLetter(text[i + 1]));

    // Marks over letters and the two halves of a rare letter count too, so a word isn't cut inside a letter.
    private static bool IsLetter(char c) => char.IsLetterOrDigit(c) || char.IsSurrogate(c)
        || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark;
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Webignite.Core.Tools;

/// <summary>One letter on a page and the box it takes up, as shares of the page as shown, from the top left.</summary>
public readonly record struct PdfLetter(char Letter, double X, double Y, double Width, double Height);

/// <summary>
/// Finding what to black out on a page: words typed in, or the numbers that shouldn't go to others (ID, bank account, IBAN
/// and card numbers). What is found comes back as black boxes over it, a box for each line it runs over.
/// </summary>
public static partial class PdfBlackout
{
    /// <summary>
    /// Every place these words stand on the page, whatever their capitals and however many spaces are between them. A number
    /// is found with or without spaces and dashes in it.
    /// </summary>
    public static IReadOnlyList<PdfStamp> Find(int page, IReadOnlyList<PdfLetter> letters, string? words)
    {
        var wanted = (words ?? "").Trim();
        if (wanted.Length == 0)
            return [];
        if (wanted.Any(char.IsAsciiDigit) && wanted.All(c => char.IsAsciiDigit(c) || c is ' ' or '-' or '+' or '(' or ')'))
            return Matches(page, letters, new Regex(string.Join(@"[\s\-()]*", wanted.Where(char.IsAsciiDigit)), RegexOptions.CultureInvariant));
        var pattern = string.Join(" ", wanted.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape));
        return Matches(page, letters, new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    /// <summary>ID numbers, bank account numbers, IBANs and card numbers on the page.</summary>
    public static IReadOnlyList<PdfStamp> FindNumbers(int page, IReadOnlyList<PdfLetter> letters)
    {
        var (text, places) = Line(letters);
        var found = new List<(int From, int Length)>();
        foreach (Match match in Iban().Matches(text))
        {
            if (IsIban(match.Value))
                found.Add((match.Index, match.Length));
        }
        foreach (Match match in LongNumber().Matches(text))
        {
            if (found.Any(f => match.Index < f.From + f.Length && f.From < match.Index + match.Length))
                continue;
            var digits = string.Concat(match.Value.Where(char.IsAsciiDigit));
            if (IsIdNumber(digits) || IsCard(digits) || digits.Length <= 16 && AccountBefore().IsMatch(text[Math.Max(0, match.Index - 60)..match.Index]))
                found.Add((match.Index, match.Length));
        }
        return [.. found.OrderBy(f => f.From).SelectMany(f => Boxes(page, letters, places, f.From, f.Length))];
    }

    /// <summary>A South African ID number: 13 digits that start with a date of birth and end in the right check digit.</summary>
    public static bool IsIdNumber(string digits) =>
        digits.Length == 13
        && int.Parse(digits.AsSpan(2, 2), CultureInfo.InvariantCulture) is >= 1 and <= 12
        && int.Parse(digits.AsSpan(4, 2), CultureInfo.InvariantCulture) is >= 1 and <= 31
        && CheckDigitFits(digits);

    /// <summary>A bank card's number: 15 or 16 digits, starting as cards do, that end in the right check digit.</summary>
    public static bool IsCard(string digits) => digits.Length is 15 or 16 && digits[0] is >= '2' and <= '6' && CheckDigitFits(digits);

    /// <summary>A bank account's international number, with its own check (the remainder by 97).</summary>
    public static bool IsIban(string text)
    {
        var tight = string.Concat(text.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        if (tight.Length is < 15 or > 34)
            return false;
        var left = 0;
        foreach (var c in tight[4..] + tight[..4])
        {
            if (char.IsAsciiDigit(c))
                left = (left * 10 + (c - '0')) % 97;
            else if (char.IsAsciiLetterUpper(c))
                left = (left * 100 + (c - 'A' + 10)) % 97;
            else
                return false;
        }
        return left == 1;
    }

    // Luhn: every second digit from the right counts double, and the sum ends in 0.
    private static bool CheckDigitFits(string digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var digit = digits[^(i + 1)] - '0';
            if (i % 2 == 1)
                digit = digit * 2 > 9 ? digit * 2 - 9 : digit * 2;
            sum += digit;
        }
        return sum % 10 == 0;
    }

    private static IReadOnlyList<PdfStamp> Matches(int page, IReadOnlyList<PdfLetter> letters, Regex wanted)
    {
        var (text, places) = Line(letters);
        return [.. wanted.Matches(text).Where(m => m.Length > 0).SelectMany(m => Boxes(page, letters, places, m.Index, m.Length))];
    }

    // The page's words as one line, each run of spaces and line ends as one space, and which letter each sign is.
    private static (string Text, List<int> Places) Line(IReadOnlyList<PdfLetter> letters)
    {
        var text = new StringBuilder(letters.Count);
        var places = new List<int>(letters.Count);
        for (var i = 0; i < letters.Count; i++)
        {
            // A mark for "a word broken over two lines", and signs that aren't shown, aren't part of the words.
            if (letters[i].Letter is '\u0002' or '\uFFFE' or '\u00AD' or '\0')
                continue;
            var space = char.IsWhiteSpace(letters[i].Letter);
            if (space && text.Length > 0 && text[^1] == ' ')
                continue;
            text.Append(space ? ' ' : letters[i].Letter);
            places.Add(i);
        }
        return (text.ToString(), places);
    }

    // The boxes over some letters, one for each line, a touch bigger than the letters. Writing that runs up or down the page,
    // as on a page turned on its side, is one box as well, and so is writing upside down.
    private static IEnumerable<PdfStamp> Boxes(int page, IReadOnlyList<PdfLetter> letters, List<int> places, int from, int length)
    {
        (double Left, double Top, double Right, double Bottom)? box = null;
        var (count, upright) = (0, false);
        foreach (var letter in places.Skip(from).Take(length).Select(i => letters[i]))
        {
            if (letter.Width <= 0 || letter.Height <= 0 || char.IsWhiteSpace(letter.Letter))
                continue;
            var (left, top, right, bottom) = (letter.X, letter.Y, letter.X + letter.Width, letter.Y + letter.Height);
            if (box is { } so)
            {
                var (middle, centre) = ((top + bottom) / 2, (left + right) / 2);
                var beside = !upright && middle > so.Top && middle < so.Bottom && left > so.Left - letter.Width * 2.5;
                var under = (upright || count == 1 && !beside) && centre > so.Left && centre < so.Right
                    && top < so.Bottom + letter.Height * 1.5 && bottom > so.Top - letter.Height * 1.5;
                if (beside || under)
                {
                    (count, upright) = (count + 1, under);
                    box = (Math.Min(so.Left, left), Math.Min(so.Top, top), Math.Max(so.Right, right), Math.Max(so.Bottom, bottom));
                    continue;
                }
                yield return Padded(page, so);
            }
            box = (left, top, right, bottom);
            (count, upright) = (1, false);
        }
        if (box is { } last)
            yield return Padded(page, last);
    }

    private static PdfStamp Padded(int page, (double Left, double Top, double Right, double Bottom) box)
    {
        var edge = Math.Min(box.Bottom - box.Top, box.Right - box.Left) * 0.12;
        return Box(page, box.Left - edge, box.Top - edge, box.Right + edge, box.Bottom + edge);
    }

    /// <summary>A black box between two corners, whichever way it was drawn, kept on the page.</summary>
    public static PdfStamp Box(int page, double x1, double y1, double x2, double y2)
    {
        var (left, right) = (Math.Clamp(Math.Min(x1, x2), 0, 1), Math.Clamp(Math.Max(x1, x2), 0, 1));
        var (top, bottom) = (Math.Clamp(Math.Min(y1, y2), 0, 1), Math.Clamp(Math.Max(y1, y2), 0, 1));
        return new PdfStamp(page, left, top, right - left, bottom - top) { Black = true };
    }

    /// <summary>The boxes that aren't inside one that is there already, so finding twice doesn't put down two.</summary>
    public static IReadOnlyList<PdfStamp> NotYet(IReadOnlyList<PdfStamp> found, IReadOnlyList<PdfStamp> there)
    {
        const double near = 0.0005;
        return [.. found.Where(f => !there.Any(t => t.Black && t.Page == f.Page && f.X >= t.X - near && f.Y >= t.Y - near
            && f.X + f.Width <= t.X + t.Width + near && f.Y + f.Height <= t.Y + t.Height + near))];
    }

    /// <summary>What to say once words or numbers were looked for.</summary>
    /// <param name="found">The boxes put down.</param>
    /// <param name="wordless">Pages with no words to search, as scans have none.</param>
    public static string Say(IReadOnlyList<PdfStamp> found, int wordless)
    {
        var pages = found.Select(f => f.Page).Distinct().Order().ToList();
        var said = found.Count == 0
            ? "Nothing new found to black out."
            : $"Blacked out {Count(found.Count, "place", "places")} on {(pages.Count == 1 ? $"page {pages[0] + 1}" : Count(pages.Count, "page", "pages"))}. Look every page over, then save.";
        return wordless == 0 ? said : $"{said} {Count(wordless, "page is a picture", "pages are pictures")}, so draw the boxes there yourself.";
    }

    private static string Count(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

    [GeneratedRegex(@"(?<![\dA-Za-z])\d(?:[ \-]?\d){5,18}(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex LongNumber();

    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?(?![A-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Iban();

    // "Account number:", "Acc. no", "A/C" or "Rekeningnommer" with no other number between it and this one.
    [GeneratedRegex(@"(?<![a-z])(?:acc(?:ount|t)?|a/c|rek(?:ening(?:nommer)?)?)(?![a-z])\D{0,40}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AccountBefore();
}

using System.Globalization;
using System.Text;

namespace Webignite.Core.Files;

/// <summary>The words in a rich text file (.rtf), without the codes for how they look.</summary>
public static class RtfText
{
    // Groups that hold something other than the words: fonts, colours, pictures, who wrote it.
    private static readonly HashSet<string> NotWords = new(StringComparer.Ordinal)
    {
        "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "header", "headerl", "headerr", "headerf", "footer", "footerl", "footerr", "footerf",
        "listtable", "listoverridetable", "revtbl", "rsidtbl", "generator", "themedata", "colorschememapping", "datastore", "latentstyles", "xmlnstbl", "fldinst",
    };

    public static bool Is(string text) => text.StartsWith(@"{\rtf", StringComparison.Ordinal);

    /// <summary>The words, a line for each paragraph. <paramref name="codePage"/> is used when the file doesn't name its own.</summary>
    public static string Read(string rtf, int codePage = 1252)
    {
        var words = new StringBuilder();
        var groups = new Stack<(bool Skip, int After)>();
        var letters = new List<byte>(); // \'e9: letters in the file's code page, together, as some take two
        var (skip, after, left) = (false, 1, 0);
        void Say(string text)
        {
            Letters();
            if (left > 0)
                left--; // what is shown instead of a \u letter, by a program that can't show it
            else if (!skip)
                words.Append(text);
        }
        void Letters()
        {
            if (letters.Count == 0)
                return;
            words.Append(Page(codePage).GetString([.. letters]));
            letters.Clear();
        }
        for (var i = 0; i < rtf.Length; i++)
        {
            var c = rtf[i];
            if (c == '{')
            {
                Letters();
                groups.Push((skip, after));
            }
            else if (c == '}')
            {
                Letters();
                if (groups.Count > 0)
                    (skip, after) = groups.Pop();
                left = 0;
            }
            else if (c is '\r' or '\n')
            {
                continue;
            }
            else if (c != '\\' || i + 1 >= rtf.Length)
            {
                Say(c.ToString());
            }
            else if (rtf[i + 1] is '\\' or '{' or '}')
            {
                Say(rtf[++i].ToString());
            }
            else if (rtf[i + 1] == '\'')
            {
                if (i + 3 < rtf.Length && byte.TryParse(rtf.AsSpan(i + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var letter))
                {
                    if (left > 0)
                        left--;
                    else if (!skip)
                        letters.Add(letter);
                }
                i += 3;
            }
            else if (rtf[i + 1] == '*')
            {
                Letters();
                skip = true; // "\*" marks a group for programs that know it
                i++;
            }
            else if (rtf[i + 1] is '~' or '_' or '-')
            {
                if (rtf[++i] != '-')
                    Say(rtf[i] == '~' ? " " : "-");
            }
            else if (char.IsAsciiLetter(rtf[i + 1]))
            {
                Letters();
                var start = i + 1;
                var end = start;
                while (end < rtf.Length && char.IsAsciiLetter(rtf[end]))
                    end++;
                var word = rtf[start..end];
                var number = end;
                if (number < rtf.Length && rtf[number] == '-')
                    number++;
                while (number < rtf.Length && char.IsAsciiDigit(rtf[number]))
                    number++;
                int? value = int.TryParse(rtf.AsSpan(end, number - end), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;
                i = number < rtf.Length && rtf[number] == ' ' ? number : number - 1;
                if (NotWords.Contains(word))
                    skip = true;
                else if (word is "par" or "line" or "sect" or "page" or "row")
                    Say("\n");
                else if (word is "tab" or "cell")
                    Say("\t");
                else if (word == "ansicpg" && value is > 0)
                    codePage = value.Value;
                else if (word == "uc")
                    after = Math.Max(0, value ?? 1);
                else if (word == "u" && value is { } code)
                {
                    left = 0;
                    Say(((char)(ushort)(short)code).ToString());
                    left = after;
                }
                else if (Marks.TryGetValue(word, out var mark))
                    Say(mark);
            }
            else
            {
                i++;
            }
        }
        Letters();
        return words.ToString().TrimEnd();
    }

    private static readonly Dictionary<string, string> Marks = new(StringComparer.Ordinal)
    {
        ["lquote"] = "\u2018", ["rquote"] = "\u2019", ["ldblquote"] = "\u201C", ["rdblquote"] = "\u201D", ["bullet"] = "\u2022", ["endash"] = "\u2013", ["emdash"] = "\u2014",
    };

    private static Encoding Page(int codePage) => CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;
}

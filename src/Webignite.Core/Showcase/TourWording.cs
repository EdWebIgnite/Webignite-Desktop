using System.Text.RegularExpressions;

namespace Webignite.Core.Showcase;

/// <summary>What the tour's captions must not have: em dashes, American spellings, or nothing at all.</summary>
public static class TourWording
{
    // A few American spellings that slip in, and their British ones.
    private static readonly (string American, string British)[] Spellings =
    [
        ("color", "colour"), ("organize", "organise"), ("organization", "organisation"), ("center", "centre"),
        ("favorite", "favourite"), ("canceled", "cancelled"), ("traveled", "travelled"),
        ("prioritize", "prioritise"), ("analyze", "analyse"),
        ("summarize", "summarise"), ("behavior", "behaviour"), ("catalog", "catalogue"),
    ];

    private const char EmDash = (char)0x2014;

    /// <summary>What is wrong with one caption, or nothing.</summary>
    public static IReadOnlyList<string> Problems(string text)
    {
        var problems = new List<string>();
        if (text.Contains(EmDash, StringComparison.Ordinal))
            problems.Add("has an em dash");
        foreach (var (american, british) in Spellings)
        {
            if (Regex.IsMatch(text, $@"\b{american}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                problems.Add($"says \"{american}\", not \"{british}\"");
        }
        return problems;
    }
}

namespace Webignite.Core.Documents;

/// <summary>Money rules. Amounts are always decimal, never double, and round half away from zero to cents.</summary>
public static class Money
{
    public static decimal Cents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The currency amounts are shown in: one of <see cref="Currencies.All"/>, Rand until Settings says otherwise.
    /// Set once by the app as it starts and when Settings changes it; until each company has its own currency, it
    /// is the same for the whole app.
    /// </summary>
    public static string Currency { get; set; } = Currencies.Default;

    /// <summary>An amount in the app's currency, e.g. £12,345.60 or R 12 345.60.</summary>
    public static string Show(decimal value) => Currencies.Format(value, Currency);

    /// <summary>An amount in a given currency, such as a company's own; the usual one when none is given.</summary>
    public static string Show(decimal value, string? currency) =>
        Currencies.Format(value, currency is { Length: 3 } ? currency : Currency);

    /// <summary>Reads an amount the way people type it: "£1,250", "R1 250", "1,250", "1250,50", "1,250.50" or "1.250,50". Null if it isn't a number.</summary>
    public static decimal? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var cleaned = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        var sign = cleaned.StartsWith('-') ? "-" : "";
        cleaned = sign + cleaned[sign.Length..].TrimStart('R', 'r', '£', '€', '$');
        // Accept a comma as the decimal mark when there is no dot, as many people type it, except where it
        // can only be grouping: "1,250" is R 1 250, while "1250,50" and "12,5" are decimals.
        // Dots for thousands and a comma for the decimals, as much of Europe writes it: "1.250,50" is 1250.50.
        if (cleaned.LastIndexOf(',') > cleaned.LastIndexOf('.') && cleaned.Contains('.'))
            cleaned = cleaned.Replace(".", "").Replace(',', '.');
        else if (!cleaned.Contains('.') && cleaned.Count(c => c == ',') == 1 && !IsThousands(cleaned))
            cleaned = cleaned.Replace(',', '.');
        else
            cleaned = cleaned.Replace(",", "");
        return decimal.TryParse(cleaned, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    // One to three digits (not starting with 0), a comma, then exactly three digits: "1,250", "-12,500".
    private static bool IsThousands(string text)
    {
        var comma = text.IndexOf(',');
        var before = text[..comma].TrimStart('-');
        var after = text[(comma + 1)..];
        return before.Length is >= 1 and <= 3 && before[0] != '0' && before.All(char.IsDigit)
            && after.Length == 3 && after.All(char.IsDigit);
    }
}

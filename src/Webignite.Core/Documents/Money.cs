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

    /// <summary>A price each, to the cent, or to as many as four decimals when it has them, as Xero keeps them.</summary>
    public static string ShowPrice(decimal value, string? currency)
    {
        var price = Math.Round(value, 4, MidpointRounding.AwayFromZero);
        var shown = Show(decimal.Truncate(price * 100) / 100, currency);
        var rest = Math.Abs(price * 100 - decimal.Truncate(price * 100)).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        return rest == "0" ? shown : (price < 0 && !shown.StartsWith('-') ? "-" : "") + shown + rest[2..];
    }

    /// <summary>The currency a document or an amount is in: its own when it has one, else the app's.</summary>
    public static string CurrencyOf(string? currency) => currency is { Length: 3 } ? currency.ToUpperInvariant() : Currency;

    /// <summary>
    /// Amounts added up and shown, each currency on its own as they can't be added together: "R 5 600.00 + $200.00",
    /// the app's currency first. Nothing at all is nought in the app's currency.
    /// </summary>
    public static string ShowSum(IEnumerable<(decimal Amount, string? Currency)> amounts)
    {
        var sums = amounts.GroupBy(a => CurrencyOf(a.Currency)).Select(g => (Code: g.Key, Amount: g.Sum(a => a.Amount)))
            .Where(s => s.Amount != 0).OrderBy(s => s.Code == Currency ? 0 : 1).ThenBy(s => s.Code, StringComparer.Ordinal).ToList();
        return sums.Count == 0 ? Show(0) : string.Join(" + ", sums.Select(s => Show(s.Amount, s.Code)));
    }

    /// <summary>The same without cents, for where there is little room: "R 6 825 + $200".</summary>
    public static string ShowWholeSum(IEnumerable<(decimal Amount, string? Currency)> amounts)
    {
        var sums = amounts.GroupBy(a => CurrencyOf(a.Currency)).Select(g => (Math.Round(g.Sum(a => a.Amount), 0, MidpointRounding.AwayFromZero), (string?)g.Key));
        return string.Join(" + ", ShowSum(sums).Split(" + ").Select(s => s.LastIndexOf('.') is >= 0 and var cents ? s[..cents] : s));
    }

    /// <summary>The same for quotes and invoices: what <paramref name="amount"/> gives for each, in its own currency.</summary>
    public static string ShowSum(IEnumerable<StoredDocument> documents, Func<StoredDocument, decimal> amount) =>
        ShowSum(documents.Select(d => (amount(d), d.Document.Currency)));

    /// <summary>One quote's or invoice's amount, in its own currency.</summary>
    public static string Show(StoredDocument stored, decimal amount) => Show(amount, stored.Document.Currency);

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

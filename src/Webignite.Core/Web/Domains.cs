namespace Webignite.Core.Web;

public static class Domains
{
    /// <summary>
    /// The one rule for turning a website, address or email into its domain, used by the site check, uptime
    /// and client mail matching: "https://www.Karoo.co.za/menu" becomes "karoo.co.za". Null when it isn't a domain.
    /// </summary>
    public static string? Of(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;
        var text = input.Trim().ToLowerInvariant();
        var scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
            text = text[(scheme + 3)..];
        text = text.Split('/', '?', '#')[0].Split(':')[0].TrimEnd('.');
        if (text.Contains('@'))
            text = text[(text.LastIndexOf('@') + 1)..];
        if (text.StartsWith("www.", StringComparison.Ordinal))
            text = text[4..];
        if (text.Length is 0 or > 253 || !text.Contains('.'))
            return null;
        foreach (var label in text.Split('.'))
        {
            if (label.Length is 0 or > 63 || label.StartsWith('-') || label.EndsWith('-') || !label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                return null;
        }
        return text;
    }

    // What stands before a country's two letters as part of the ending: co.za, org.za, co.uk, com.au.
    private static readonly HashSet<string> UnderCountries = new(StringComparer.Ordinal)
    {
        "co", "com", "org", "net", "gov", "ac", "edu", "web", "law", "nom", "school", "mil", "ltd", "plc", "or", "ne", "go", "gob", "gen", "nic", "alt",
    };

    /// <summary>
    /// The domain as it is bought, for a name inside it: "shop.karoo.co.za" is part of "karoo.co.za". A domain that is
    /// already the bought one comes back as it is.
    /// </summary>
    public static string Main(string domain)
    {
        var labels = domain.Split('.');
        var ending = labels.Length > 2 && labels[^1].Length == 2 && UnderCountries.Contains(labels[^2]) ? 2 : 1;
        return labels.Length <= ending + 1 ? domain : string.Join('.', labels[^(ending + 1)..]);
    }
}

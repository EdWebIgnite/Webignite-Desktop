namespace Webignite.Core.Mail;

/// <summary>A mailto: link clicked in a mail, as the new mail it asks for: who to, the subject and the words. Never files, whatever it says.</summary>
public sealed record MailtoLink
{
    public IReadOnlyList<MailPerson> To { get; init; } = [];
    public IReadOnlyList<MailPerson> Cc { get; init; } = [];
    public string Subject { get; init; } = "";
    public string Body { get; init; } = "";

    /// <summary>Null when it isn't a mailto: link, or names nobody.</summary>
    public static MailtoLink? Parse(string? link)
    {
        var text = System.Net.WebUtility.HtmlDecode(link ?? "").Trim();
        if (!text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return null;
        var asked = text["mailto:".Length..].Split('?', 2);
        var made = new MailtoLink { To = People(asked[0]) };
        foreach (var part in asked.Length < 2 ? [] : asked[1].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            var value = pair.Length < 2 ? "" : pair[1];
            // Only what a person would type: a Bcc is left out, as it would go unseen.
            made = pair[0].ToLowerInvariant() switch
            {
                "to" => made with { To = [.. made.To, .. People(value)] },
                "cc" => made with { Cc = [.. made.Cc, .. People(value)] },
                "subject" => made with { Subject = OneLine(Plain(value)) },
                "body" => made with { Body = Plain(value).ReplaceLineEndings("\n") },
                _ => made,
            };
        }
        return made.To.Count + made.Cc.Count == 0 ? null : made;
    }

    private static List<MailPerson> People(string list) =>
        [.. list.Split(',').Select(a => Plain(a).Trim()).Where(a => a.IndexOfAny(['\r', '\n']) < 0 && Recipients.Chip(a).Valid)
            .SelectMany(a => Recipients.Parse(a).People)];

    private static string OneLine(string text) => string.Join(' ', text.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

    private static string Plain(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return value;
        }
    }
}

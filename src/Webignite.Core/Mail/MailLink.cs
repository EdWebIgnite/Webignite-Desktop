namespace Webignite.Core.Mail;

/// <summary>A mail link (<c>mailto:</c>) read into the mail it starts: who to, the subject and the words, when it gives them.</summary>
public static class MailLink
{
    /// <summary>The mail to write from <paramref name="accountId"/>; null when it isn't a mail link or names nobody that can be written to.</summary>
    public static OutgoingMail? Start(Uri link, string accountId)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (!link.IsAbsoluteUri || !link.Scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase))
            return null;
        var text = link.OriginalString[(link.OriginalString.IndexOf(':', StringComparison.Ordinal) + 1)..];
        var question = text.IndexOf('?', StringComparison.Ordinal);
        var to = Read(question < 0 ? text : text[..question]);
        List<MailPerson> cc = [], bcc = [];
        var (subject, body) = ("", "");
        foreach (var part in question < 0 ? [] : text[(question + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = part.IndexOf('=', StringComparison.Ordinal);
            if (at < 0)
                continue;
            var value = part[(at + 1)..];
            switch (part[..at].ToLowerInvariant())
            {
                case "to": to.AddRange(Read(value)); break;
                case "cc": cc.AddRange(Read(value)); break;
                case "bcc": bcc.AddRange(Read(value)); break;
                case "subject": subject = Uri.UnescapeDataString(value).ReplaceLineEndings(" ").Trim(); break;
                case "body": body = Uri.UnescapeDataString(value).ReplaceLineEndings("\n"); break;
            }
        }
        return to.Count + cc.Count + bcc.Count == 0 && subject.Length + body.Length == 0
            ? null
            : new OutgoingMail { AccountId = accountId, To = to, Cc = cc, Bcc = bcc, Subject = subject, Body = body };
    }

    // Split before it is unescaped, as a comma inside a name comes as %2C.
    private static List<MailPerson> Read(string addresses) =>
        [.. addresses.Split(',', StringSplitOptions.RemoveEmptyEntries).SelectMany(a => Recipients.Parse(Uri.UnescapeDataString(a)).People)];
}

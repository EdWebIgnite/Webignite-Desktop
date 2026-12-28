namespace Webignite.Core.Mail;

/// <summary>
/// A mailbox the app reads and sends from. The password is never kept here; it lives in
/// Windows Credential Manager under the account's id.
/// </summary>
public sealed record MailAccount
{
    public required string Id { get; init; }

    /// <summary>The name people see on mail you send, e.g. "Eddie Teichert" or "Webignite Accounts".</summary>
    public required string DisplayName { get; init; }

    public required string Address { get; init; }
    public required string ImapHost { get; init; }
    public int ImapPort { get; init; } = 993;
    public required string SmtpHost { get; init; }
    public int SmtpPort { get; init; } = 465;

    /// <summary>Sign-in name. Most servers, xneelo included, use the full address.</summary>
    public string? UserName { get; init; }

    public string? Signature { get; init; }

    /// <summary>A logo or banner shown under the signature in the HTML version of mail sent from here.</summary>
    public byte[]? SignatureImage { get; init; }

    /// <summary>The picture's type, e.g. image/png.</summary>
    public string? SignatureImageType { get; init; }

    /// <summary>Whether invoices and quotes are sent from this mailbox.</summary>
    public bool SendsInvoices { get; init; }

    /// <summary>Whether Claude and ChatGPT may read this mailbox and draft replies in it.</summary>
    public bool AssistantsMayRead { get; init; } = true;

    public DateTimeOffset Created { get; init; }

    public string SignInName => string.IsNullOrWhiteSpace(UserName) ? Address : UserName;

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

public static class MailAccounts
{
    /// <summary>
    /// Whether this mailbox's server puts what it sends in Sent by itself, as Google and Microsoft do, so a copy from
    /// Ignis would be the second one.
    /// </summary>
    public static bool KeepsSentItself(MailAccount account)
    {
        var host = account.SmtpHost.Trim();
        return SentKeepers.Any(k => host.Equals(k, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + k, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] SentKeepers = ["gmail.com", "googlemail.com", "office365.com", "outlook.com", "hotmail.com", "live.com"];

    /// <summary>Whether two versions of a mailbox sign in to incoming mail the same way (the watch and open connections can stay).</summary>
    public static bool SameSignIn(MailAccount a, MailAccount b) =>
        a.Address == b.Address && a.SignInName == b.SignInName && a.ImapHost == b.ImapHost && a.ImapPort == b.ImapPort;

    /// <summary>The mailbox invoices, quotes, reminders and statements go out from. Null when none is ticked.</summary>
    public static MailAccount? ForInvoices(IEnumerable<MailAccount> accounts) => accounts.FirstOrDefault(a => a.SendsInvoices);

    /// <summary>The mailbox everyday mail goes out from: the first that isn't for invoices, else the first.</summary>
    public static MailAccount? ForEveryday(IEnumerable<MailAccount> accounts)
    {
        var list = accounts.ToList();
        return list.FirstOrDefault(a => !a.SendsInvoices) ?? list.FirstOrDefault();
    }

    /// <summary>
    /// Server settings for a webignite.co.za mailbox on xneelo, so only the password has to be typed.
    /// Other domains get guesses in the usual mail.domain / smtp.domain shape.
    /// </summary>
    public static MailAccount Suggest(string address, string displayName)
    {
        var domain = Domain(address);
        var known = Known.FirstOrDefault(k => k.Domains.Contains(domain));
        return new MailAccount
        {
            Id = MailAccount.NewId(),
            DisplayName = displayName.Trim(),
            Address = address.Trim().ToLowerInvariant(),
            ImapHost = known.Imap ?? (domain.Length == 0 ? "" : "mail." + domain),
            SmtpHost = known.Smtp ?? (domain.Length == 0 ? "" : "smtp." + domain),
            SmtpPort = known.SmtpPort is > 0 and var port ? port : 465,
            SendsInvoices = address.Trim().StartsWith("accounts@", StringComparison.OrdinalIgnoreCase),
        };
    }

    // The big mail services, whose servers aren't named after the address.
    private static readonly (string[] Domains, string? Imap, string? Smtp, int SmtpPort)[] Known =
    [
        (["gmail.com", "googlemail.com"], "imap.gmail.com", "smtp.gmail.com", 465),
        (["outlook.com", "hotmail.com", "live.com", "msn.com", "outlook.co.za", "hotmail.co.za", "live.co.za"], "outlook.office365.com", "smtp-mail.outlook.com", 587),
        (["yahoo.com", "ymail.com", "yahoo.co.za", "yahoo.co.uk"], "imap.mail.yahoo.com", "smtp.mail.yahoo.com", 465),
        (["icloud.com", "me.com", "mac.com"], "imap.mail.me.com", "smtp.mail.me.com", 587),
    ];

    private static string Domain(string address) => address.Contains('@') ? address[(address.LastIndexOf('@') + 1)..].Trim().ToLowerInvariant() : "";

    /// <summary>What to know before typing the password of a mailbox at one of the big services; null for any other.</summary>
    public static string? SignInNote(string address) => Domain(address) switch
    {
        "gmail.com" or "googlemail.com" => "Gmail takes an app password here, made in the Google account under Security. The usual password isn't accepted.",
        "icloud.com" or "me.com" or "mac.com" => "iCloud takes an app-specific password here, made in the Apple account. The usual password isn't accepted.",
        "yahoo.com" or "ymail.com" or "yahoo.co.za" or "yahoo.co.uk" => "Yahoo takes an app password here, made in the Yahoo account under Security. The usual password isn't accepted.",
        "outlook.com" or "hotmail.com" or "live.com" or "msn.com" or "outlook.co.za" or "hotmail.co.za" or "live.co.za" =>
            "Microsoft no longer lets mail programs sign in with a password, so this mailbox will probably be refused.",
        _ => null,
    };

    public static IReadOnlyList<string> Check(MailAccount account, IEnumerable<MailAccount> others)
    {
        var problems = new List<string>();
        if (!Addresses.LooksValid(account.Address))
            problems.Add("The email address doesn't look right.");
        else if (others.Any(o => o.Id != account.Id && string.Equals(o.Address, account.Address, StringComparison.OrdinalIgnoreCase)))
            problems.Add("That mailbox is already added.");
        if (string.IsNullOrWhiteSpace(account.DisplayName))
            problems.Add("Type the name people should see, like Thandi Nkosi.");
        if (string.IsNullOrWhiteSpace(account.ImapHost) || account.ImapHost.Contains(' '))
            problems.Add("Type the incoming (IMAP) server.");
        if (string.IsNullOrWhiteSpace(account.SmtpHost) || account.SmtpHost.Contains(' '))
            problems.Add("Type the outgoing (SMTP) server.");
        if (account.ImapPort is < 1 or > 65535 || account.SmtpPort is < 1 or > 65535)
            problems.Add("Ports are numbers from 1 to 65535.");
        return problems;
    }
}

public static class SignatureImages
{
    /// <summary>Big enough for a logo or banner; small enough not to bloat every mail.</summary>
    public const int MaxBytes = 300 * 1024;

    /// <summary>The picture's type from its first bytes (PNG, JPEG or GIF), or a problem to show.</summary>
    public static (string? Type, string? Problem) Check(byte[] bytes)
    {
        if (bytes.Length > MaxBytes)
            return (null, $"That picture is {bytes.Length / 1024} KB. Use one under {MaxBytes / 1024} KB, for example a logo saved at about 400 pixels wide.");
        if (bytes is [0x89, (byte)'P', (byte)'N', (byte)'G', ..])
            return ("image/png", null);
        if (bytes is [0xFF, 0xD8, 0xFF, ..])
            return ("image/jpeg", null);
        if (bytes is [(byte)'G', (byte)'I', (byte)'F', ..])
            return ("image/gif", null);
        return (null, "Use a PNG, JPG or GIF picture.");
    }

    /// <summary>
    /// Whether the picture goes under this mail: when the mailbox has one and the signature text is
    /// still in the mail (deleting the signature drops the picture too).
    /// </summary>
    public static bool Belongs(MailAccount account, string body) =>
        account.SignatureImage is { Length: > 0 }
        && (string.IsNullOrWhiteSpace(account.Signature) || body.Contains(account.Signature.Trim(), StringComparison.Ordinal));
}

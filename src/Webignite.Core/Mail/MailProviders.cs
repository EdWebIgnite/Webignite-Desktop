namespace Webignite.Core.Mail;

/// <summary>What a mail service wants typed where the password goes.</summary>
public enum MailSignIn
{
    /// <summary>The mailbox's own password.</summary>
    Password,

    /// <summary>A password made for one program in the account's security settings. The everyday one is turned down.</summary>
    AppPassword,

    /// <summary>Only the service's own sign-in window will do, and Ignis has none yet, so no password works.</summary>
    OwnWindow,
}

/// <summary>A mail service whose servers and ways are known, so only the address and a password are typed.</summary>
public sealed record MailProvider
{
    public required string Id { get; init; }

    /// <summary>As the person knows it, e.g. "Gmail or Google Workspace".</summary>
    public required string Name { get; init; }

    public required string ImapHost { get; init; }
    public int ImapPort { get; init; } = 993;
    public required string SmtpHost { get; init; }
    public int SmtpPort { get; init; } = 465;

    /// <summary>What comes after the @ in its own addresses.</summary>
    public IReadOnlyList<string> Domains { get; init; } = [];

    /// <summary>How its own addresses' domains start where it has one for many countries, e.g. "yahoo." for yahoo.co.uk.</summary>
    public IReadOnlyList<string> DomainStarts { get; init; } = [];

    /// <summary>How the names of its receiving servers (MX) end, which shows that somebody's own domain has its mail here.</summary>
    public IReadOnlyList<string> MailExchangers { get; init; } = [];

    public MailSignIn SignIn { get; init; }

    /// <summary>Incoming mail may sign in with only the part before the @, as Apple's does for most accounts.</summary>
    public bool NameBeforeAt { get; init; }

    /// <summary>What the person has to know before the password box, in plain words. Empty when there is nothing to know.</summary>
    public string Help { get; init; } = "";

    /// <summary>The service's own page for it, and what the link says.</summary>
    public Uri? HelpLink { get; init; }

    public string? HelpLinkText { get; init; }

    /// <summary>What to know on top when the address is on the person's own domain.</summary>
    public string? OwnDomainHelp { get; init; }
}

/// <summary>
/// The mail services Ignis knows. Every setting here is from the service's own help pages (December 2026); a service
/// that isn't here still works with the servers typed in, or guessed as mail.domain and smtp.domain.
/// </summary>
public static class MailProviders
{
    public static IReadOnlyList<MailProvider> All { get; } =
    [
        new()
        {
            Id = "apple", Name = "iCloud Mail (Apple)",
            ImapHost = "imap.mail.me.com", SmtpHost = "smtp.mail.me.com", SmtpPort = 587,
            Domains = ["icloud.com", "me.com", "mac.com"], MailExchangers = ["mail.icloud.com"],
            SignIn = MailSignIn.AppPassword, NameBeforeAt = true,
            Help = "Apple wants an app-specific password here, not the password of your Apple Account. Make one at account.apple.com, under Sign-In and Security, App-Specific Passwords. Two-factor authentication has to be on.",
            HelpLink = new Uri("https://support.apple.com/102654"), HelpLinkText = "Apple's steps for making one",
            OwnDomainHelp = "With your own domain on iCloud, tick Show server settings and type your @icloud.com address as the sign-in name.",
        },
        new()
        {
            Id = "google", Name = "Gmail or Google Workspace",
            ImapHost = "imap.gmail.com", SmtpHost = "smtp.gmail.com",
            Domains = ["gmail.com", "googlemail.com"], MailExchangers = ["google.com", "googlemail.com"],
            SignIn = MailSignIn.AppPassword,
            Help = "Google wants an app password here, not your Google password. Turn on 2-Step Verification in your Google Account first, then make an app password and paste it in. On a work or school account, your administrator may have switched app passwords off.",
            HelpLink = new Uri("https://myaccount.google.com/apppasswords"), HelpLinkText = "Make an app password at Google",
        },
        new()
        {
            Id = "outlook", Name = "Outlook.com, Hotmail or Live",
            ImapHost = "outlook.office365.com", SmtpHost = "smtp-mail.outlook.com", SmtpPort = 587,
            Domains = ["msn.com", "windowslive.com", "live.com", "live.co.za", "live.co.uk", "live.com.au", "live.ca", "live.ie", "live.nl", "live.fr", "live.de", "live.it"],
            DomainStarts = ["outlook.", "hotmail."],
            SignIn = MailSignIn.OwnWindow, Help = MicrosoftHelp,
        },
        new()
        {
            Id = "microsoft365", Name = "Microsoft 365 (work or school)",
            ImapHost = "outlook.office365.com", SmtpHost = "smtp.office365.com", SmtpPort = 587,
            MailExchangers = ["protection.outlook.com", "mx.microsoft"],
            SignIn = MailSignIn.OwnWindow, Help = MicrosoftHelp,
        },
        new()
        {
            Id = "yahoo", Name = "Yahoo Mail",
            ImapHost = "imap.mail.yahoo.com", SmtpHost = "smtp.mail.yahoo.com",
            Domains = ["ymail.com", "rocketmail.com"], DomainStarts = ["yahoo."],
            SignIn = MailSignIn.AppPassword,
            Help = "Yahoo wants an app password here, not your Yahoo password. Make one in your Yahoo account, under Security, Generate app password.",
        },
        new()
        {
            Id = "aol", Name = "AOL Mail",
            ImapHost = "imap.aol.com", SmtpHost = "smtp.aol.com",
            Domains = ["aol.com"],
            SignIn = MailSignIn.AppPassword,
            Help = "AOL wants an app password here, not your AOL password. Make one in your AOL account, under Security, Generate app password.",
        },
        new()
        {
            Id = "fastmail", Name = "Fastmail",
            ImapHost = "imap.fastmail.com", SmtpHost = "smtp.fastmail.com",
            Domains = ["fastmail.com", "fastmail.fm"], MailExchangers = ["messagingengine.com"],
            SignIn = MailSignIn.AppPassword,
            Help = "Fastmail wants an app password here, not your Fastmail password. Make one in Fastmail's settings, under Privacy and Security.",
        },
        new()
        {
            Id = "zoho", Name = "Zoho Mail",
            ImapHost = "imap.zoho.com", SmtpHost = "smtp.zoho.com",
            Domains = ["zoho.com", "zohomail.com"],
            Help = ZohoHelp,
        },
        new()
        {
            Id = "zoho-paid", Name = "Zoho Mail on your own domain",
            ImapHost = "imappro.zoho.com", SmtpHost = "smtppro.zoho.com",
            MailExchangers = ["zoho.com"],
            Help = ZohoHelp,
        },
        new()
        {
            Id = "gmx", Name = "GMX",
            ImapHost = "imap.gmx.com", SmtpHost = "mail.gmx.com",
            Domains = ["gmx.com", "gmx.us"],
            Help = "GMX only lets a mail program in once POP3 and IMAP are switched on in its own settings.",
            HelpLink = new Uri("https://support.gmx.com/pop-imap/toggle.html"), HelpLinkText = "GMX's steps for switching it on",
        },
        new()
        {
            Id = "mweb", Name = "Mweb",
            ImapHost = "imap.mweb.co.za", SmtpHost = "smtp.mweb.co.za", SmtpPort = 587,
            Domains = ["mweb.co.za"],
        },
    ];

    private const string MicrosoftHelp = "Microsoft only lets a mail program in through its own sign-in window, and Ignis doesn't have that yet. "
        + "Until it does, an Outlook.com, Hotmail, Live or Microsoft 365 mailbox can't be added: a password typed here is turned down.";

    /// <summary>Said where Microsoft's sign-in is offered, in place of a password box.</summary>
    public const string MicrosoftSignInHelp = "Microsoft takes no password here. Click Sign in with Microsoft and sign in on Microsoft's page in your browser: "
        + "Ignis never sees the password, and you can take its access away in your Microsoft account at any time.";

    /// <summary>Said when a password was typed for Microsoft's mail all the same, and turned down.</summary>
    public const string MicrosoftTypedPassword = "Microsoft takes no password typed into a mail program. In Ignis on a PC, pick Outlook.com or Microsoft 365 "
        + "under Which mail do you use? and click Sign in with Microsoft. A phone signed in from that PC then gets the mailbox by itself.";

    /// <summary>Said on a phone, which gets such a mailbox from the PC.</summary>
    public const string MicrosoftOnPhoneHelp = "Microsoft takes no password here. Add this mailbox in Ignis on your PC with Sign in with Microsoft: "
        + "a phone signed in from that PC then gets it by itself.";

    private const string ZohoHelp = "Zoho only lets a mail program in once IMAP access is switched on in Zoho Mail's settings. "
        + "With two-step sign-in on, it wants an app-specific password, not your Zoho password.";

    public static MailProvider? Find(string? id) => All.FirstOrDefault(p => p.Id == id);

    /// <summary>The part after the @, tidied; empty when there is none.</summary>
    public static string DomainOf(string? address)
    {
        var text = address?.Trim() ?? "";
        var at = text.LastIndexOf('@');
        return at < 0 ? "" : text[(at + 1)..].Trim().TrimEnd('.').ToLowerInvariant();
    }

    /// <summary>The service an address is with, going by what comes after the @. Null for somebody's own domain.</summary>
    public static MailProvider? ForAddress(string? address)
    {
        var domain = DomainOf(address);
        return domain.Length == 0 ? null
            : All.FirstOrDefault(p => p.Domains.Contains(domain) || p.DomainStarts.Any(s => domain.StartsWith(s, StringComparison.Ordinal)));
    }

    /// <summary>
    /// The service that takes in a domain's mail, going by its MX records as a lookup gives them ("10 aspmx.l.google.com.").
    /// Null when it is nobody known, or a filter that stands in front of the real one.
    /// </summary>
    public static MailProvider? ForMailExchangers(IEnumerable<string> records)
    {
        var hosts = records.Select(r => r.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.TrimEnd('.').ToLowerInvariant())
            .Where(h => !string.IsNullOrEmpty(h)).ToList();
        return All.FirstOrDefault(p => p.MailExchangers.Any(end => hosts.Any(h => h == end || h!.EndsWith("." + end, StringComparison.Ordinal))));
    }

    /// <summary>The service a mailbox is set up for, going by its incoming and outgoing servers.</summary>
    public static MailProvider? ForServers(string? imapHost, string? smtpHost)
    {
        var imap = imapHost?.Trim() ?? "";
        var matches = All.Where(p => p.ImapHost.Equals(imap, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.FirstOrDefault(p => p.SmtpHost.Equals(smtpHost?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? matches.FirstOrDefault();
    }

    /// <summary>What goes above the password box: "App password" where the everyday one is turned down.</summary>
    public static string PasswordLabel(MailProvider? provider) => provider?.SignIn == MailSignIn.AppPassword ? "App password" : "Password";

    /// <summary>What the empty password box says.</summary>
    public static string PasswordHint(MailProvider? provider) =>
        provider?.SignIn == MailSignIn.AppPassword ? "The app password you made for Ignis" : "The mailbox password";

    /// <summary>What to know before typing the password, with the extra for an own domain. Empty when there is nothing.</summary>
    public static string HelpFor(MailProvider? provider, string? address) => HelpFor(provider, address, MicrosoftMail.Ready);

    /// <summary>The same for a phone, which gets a mailbox that uses its service's own sign-in from the PC.</summary>
    public static string HelpOnPhone(MailProvider? provider, string? address) =>
        provider?.SignIn == MailSignIn.OwnWindow && MicrosoftMail.Ready ? MicrosoftOnPhoneHelp : HelpFor(provider, address, ownSignIn: false);

    /// <summary>The same, saying whether the service's own sign-in can be used (<see cref="MicrosoftMail.Ready"/>).</summary>
    public static string HelpFor(MailProvider? provider, string? address, bool ownSignIn)
    {
        if (provider is null)
            return "";
        if (provider.SignIn == MailSignIn.OwnWindow && ownSignIn)
            return MicrosoftSignInHelp;
        var ownDomain = DomainOf(address) is { Length: > 0 } && ForAddress(address) != provider;
        return ownDomain && provider.OwnDomainHelp is { } more ? (provider.Help + " " + more).Trim() : provider.Help;
    }
}

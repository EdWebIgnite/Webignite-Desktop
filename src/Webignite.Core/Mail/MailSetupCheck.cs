namespace Webignite.Core.Mail;

/// <summary>A server to try: its name and port.</summary>
public sealed record MailServer(string Host, int Port);

public enum MailTryResult
{
    /// <summary>Connected and signed in.</summary>
    Worked,

    /// <summary>The server is there and turned the name or password down.</summary>
    Refused,

    /// <summary>The server couldn't be reached or spoken to: no such name, nothing on that port, a certificate that can't be trusted.</summary>
    Failed,
}

/// <summary>How one try went, with the problem worded for the person when it didn't work.</summary>
public sealed record MailTry(MailTryResult Result, string? Problem = null)
{
    public static MailTry Worked { get; } = new(MailTryResult.Worked);
}

/// <summary>
/// A mailbox after it was checked with its servers: as it worked (the servers and sign-in names that got in), or the
/// problem. <see cref="Refused"/> says the server was reached and turned the sign-in down.
/// </summary>
public sealed record MailChecked(MailAccount Account, string? Problem = null, bool Refused = false);

/// <summary>
/// Checks a mailbox before it is saved, trying what a person would otherwise have to find out and type themselves.
/// Where the servers are only the guess from the address (mail.domain and smtp.domain), the other usual names and
/// port 587 are tried too, as many hosts use mail.domain for both, or imap.domain. Where the service is known to take
/// the part before the @ as the sign-in name (Apple's incoming server), both are tried. A sign-in the server turned
/// down is never tried on another server, so a wrong password costs two tries at most. The trying itself is handed in,
/// so this has no mail library in it.
/// </summary>
public static class MailSetupCheck
{
    /// <summary>The incoming servers to try, the mailbox's own first.</summary>
    public static IReadOnlyList<MailServer> ImapServers(MailAccount account)
    {
        var domain = MailProviders.DomainOf(account.Address);
        var own = new MailServer(account.ImapHost.Trim(), account.ImapPort);
        return IsGuess(account, domain) && own == new MailServer("mail." + domain, 993)
            ? [own, new("imap." + domain, 993)]
            : [own];
    }

    /// <summary>The outgoing servers to try, the mailbox's own first.</summary>
    public static IReadOnlyList<MailServer> SmtpServers(MailAccount account)
    {
        var domain = MailProviders.DomainOf(account.Address);
        var own = new MailServer(account.SmtpHost.Trim(), account.SmtpPort);
        return IsGuess(account, domain) && own == new MailServer("smtp." + domain, 465)
            ? [own, new("smtp." + domain, 587), new("mail." + domain, 465), new("mail." + domain, 587)]
            : [own];
    }

    // Only an own domain's servers are guessed; a known service's are as its help pages give them.
    private static bool IsGuess(MailAccount account, string domain) =>
        domain.Length > 0 && MailProviders.ForAddress(account.Address) is null && MailProviders.ForServers(account.ImapHost, account.SmtpHost) is null;

    /// <summary>The sign-in names to try for incoming mail. A name the person typed is the only one.</summary>
    public static IReadOnlyList<string> ImapNames(MailAccount account)
    {
        if (!string.IsNullOrWhiteSpace(account.UserName) && !account.UserName.Trim().Equals(account.Address, StringComparison.OrdinalIgnoreCase))
            return [account.UserName.Trim()];
        var before = BeforeAt(account.Address);
        return MailProviders.ForServers(account.ImapHost, account.SmtpHost) is { NameBeforeAt: true } && before.Length > 0
            ? [before, account.Address]
            : [account.Address];
    }

    /// <summary>The sign-in names to try for sending, once incoming mail got in with <paramref name="imapName"/>.</summary>
    public static IReadOnlyList<string> SmtpNames(MailAccount account, string imapName)
    {
        if (!string.IsNullOrWhiteSpace(account.SmtpUserName))
            return [account.SmtpUserName.Trim()];
        return MailProviders.ForServers(account.ImapHost, account.SmtpHost) is { NameBeforeAt: true }
            ? [.. new[] { account.Address, imapName }.Distinct(StringComparer.OrdinalIgnoreCase)]
            : [.. new[] { imapName, account.Address }.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string BeforeAt(string address) => address.Contains('@') ? address[..address.LastIndexOf('@')].Trim() : "";

    /// <summary>
    /// Signs in to incoming and then outgoing mail, and gives the mailbox back with the servers and names that worked.
    /// </summary>
    public static async Task<MailChecked> RunAsync(MailAccount account, Func<MailServer, string, Task<MailTry>> imap, Func<MailServer, string, Task<MailTry>> smtp)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(imap);
        ArgumentNullException.ThrowIfNull(smtp);
        var incoming = await FindAsync(ImapServers(account), ImapNames(account), imap);
        if (incoming.Problem is not null)
            return new MailChecked(account, incoming.Problem, incoming.Refused);
        var outgoing = await FindAsync(SmtpServers(account), SmtpNames(account, incoming.Name), smtp);
        if (outgoing.Problem is not null)
            return new MailChecked(account, outgoing.Problem, outgoing.Refused);
        var worked = account with
        {
            ImapHost = incoming.Server.Host,
            ImapPort = incoming.Server.Port,
            SmtpHost = outgoing.Server.Host,
            SmtpPort = outgoing.Server.Port,
            UserName = incoming.Name.Equals(account.SignInName, StringComparison.Ordinal) ? account.UserName : incoming.Name,
        };
        return new MailChecked(worked with { SmtpUserName = outgoing.Name.Equals(worked.SignInName, StringComparison.OrdinalIgnoreCase) ? null : outgoing.Name });
    }

    private static async Task<(MailServer Server, string Name, string? Problem, bool Refused)> FindAsync(
        IReadOnlyList<MailServer> servers, IReadOnlyList<string> names, Func<MailServer, string, Task<MailTry>> attempt)
    {
        string? first = null;
        foreach (var server in servers)
        {
            string? refused = null;
            foreach (var name in names)
            {
                var tried = await attempt(server, name);
                if (tried.Result == MailTryResult.Worked)
                    return (server, name, null, false);
                if (tried.Result == MailTryResult.Failed)
                {
                    first ??= tried.Problem ?? "Couldn't reach the mail server.";
                    break;
                }
                refused ??= tried.Problem ?? "The mail server didn't accept the password.";
            }
            // The server is the right one and said no: another server wouldn't say yes to the same password.
            if (refused is not null)
                return (server, names[0], refused, true);
        }
        return (servers[0], names[0], first ?? "Couldn't reach the mail server.", false);
    }

    /// <summary>
    /// What to tell the person when the check didn't pass: the problem, and where the sign-in was turned down, what
    /// the mail service wants in the password box (an app password, or a switch in its own settings).
    /// </summary>
    public static string? Said(MailChecked check) => Said(check, MicrosoftMail.Ready);

    /// <summary>The same, saying whether the service's own sign-in can be used (<see cref="MicrosoftMail.Ready"/>).</summary>
    public static string? Said(MailChecked check, bool ownSignIn)
    {
        ArgumentNullException.ThrowIfNull(check);
        if (check.Problem is null)
            return null;
        if (!check.Refused)
            return check.Problem;
        var provider = MailProviders.ForServers(check.Account.ImapHost, check.Account.SmtpHost);
        // A password was typed for a service that takes none: where its own sign-in is, is what helps.
        var help = provider?.SignIn == MailSignIn.OwnWindow && ownSignIn
            ? MailProviders.MicrosoftTypedPassword
            : MailProviders.HelpFor(provider, check.Account.Address, ownSignIn);
        return help.Length > 0 ? check.Problem + " " + help : check.Problem;
    }
}

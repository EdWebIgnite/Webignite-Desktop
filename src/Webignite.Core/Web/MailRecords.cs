using System.Net;

namespace Webignite.Core.Web;

/// <summary>A mail service a domain may send through, and what its SPF record must include for it.</summary>
public sealed record MailSender(string Name, string Include);

/// <summary>How strictly mail that fails SPF is to be treated.</summary>
public enum SpfEnding
{
    /// <summary>~all: mark it as suspect. The safe choice while setting up.</summary>
    Soft,

    /// <summary>-all: refuse it. Only once every sender is in the record.</summary>
    Hard,
}

public sealed record SpfChoices
{
    /// <summary>The servers that receive this domain's mail may send it too (mx).</summary>
    public bool MailServers { get; init; } = true;

    /// <summary>The website's own server may send mail, as contact forms do (a).</summary>
    public bool WebServer { get; init; }

    public IReadOnlyList<MailSender> Senders { get; init; } = [];

    /// <summary>Anything else, as typed: other services' includes (a domain) and servers' addresses.</summary>
    public string Others { get; init; } = "";

    public SpfEnding Ending { get; init; } = SpfEnding.Soft;
}

/// <summary>A record ready to paste in at the host: where it goes, its kind, what it says, and anything to know.</summary>
public sealed record BuiltRecord(string Host, string Type, string Value, IReadOnlyList<string> Notes);

public enum DmarcPolicy
{
    None,
    Quarantine,
    Reject,
}

/// <summary>
/// Builds the DNS records that decide whether a domain's mail is trusted: SPF (who may send) and DMARC (what to
/// do with mail that fails). DKIM keys are made by the mail host, so there's nothing to build, only where it goes.
/// </summary>
public static class MailRecords
{
    /// <summary>The services worth a tick-box. Each include is the one the service itself publishes.</summary>
    public static readonly IReadOnlyList<MailSender> KnownSenders =
    [
        new("xneelo", "spf.host-h.net"),
        new("Google Workspace", "_spf.google.com"),
        new("Microsoft 365", "spf.protection.outlook.com"),
        new("Mailchimp", "servers.mcsv.net"),
        new("Brevo", "spf.brevo.com"),
        new("SendGrid", "sendgrid.net"),
        new("Mailgun", "mailgun.org"),
        new("Zoho Mail", "zoho.com"),
    ];

    /// <summary>A mail server may look up at most this many names while reading one SPF record.</summary>
    public const int MostLookups = 10;

    public static BuiltRecord Spf(SpfChoices choices)
    {
        var parts = new List<string> { "v=spf1" };
        var notes = new List<string>();
        if (choices.MailServers)
            parts.Add("mx");
        if (choices.WebServer)
            parts.Add("a");
        foreach (var sender in choices.Senders)
            parts.Add("include:" + sender.Include);
        foreach (var typed in choices.Others.Split([' ', ',', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var other = typed.Trim();
            var bare = other.Contains(':') && !IPAddress.TryParse(other, out _) && !other.Contains('/') ? other[(other.IndexOf(':') + 1)..] : other;
            var slash = other.Split('/')[0];
            if (other.StartsWith("include:", StringComparison.OrdinalIgnoreCase) || other.StartsWith("ip4:", StringComparison.OrdinalIgnoreCase)
                || other.StartsWith("ip6:", StringComparison.OrdinalIgnoreCase) || other.StartsWith("a:", StringComparison.OrdinalIgnoreCase)
                || other.StartsWith("mx:", StringComparison.OrdinalIgnoreCase))
                Add(other);
            else if (IPAddress.TryParse(slash, out var address))
                Add((address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "ip6:" : "ip4:") + other);
            else if (Domains.Of(bare) is { } domain)
                Add("include:" + domain);
            else
                notes.Add($"\"{other}\" isn't a server's address or a service's domain, so it was left out.");
        }
        parts.Add(choices.Ending == SpfEnding.Hard ? "-all" : "~all");

        var value = string.Join(' ', parts);
        if (parts.Count == 2)
            notes.Add("Nothing may send mail for this domain with this record. That is right only for a domain that sends no mail at all.");
        var lookups = Lookups(value);
        if (lookups > MostLookups)
            notes.Add($"This needs {lookups} lookups and mail servers stop at {MostLookups}, so it would fail. Take out a service that isn't used.");
        else if (parts.Count(p => p.StartsWith("include:", StringComparison.OrdinalIgnoreCase)) > 1)
            notes.Add($"This has {lookups} lookups of the {MostLookups} mail servers allow, and each service's own record can use more. Once it is saved, read the domain's record here to see the whole count.");
        if (value.Length > 255)
            notes.Add("It is longer than 255 characters. Most hosts split it for you; if yours complains, take out a sender.");
        if (choices.Ending == SpfEnding.Hard)
            notes.Add("-all refuses mail from anything not listed. Make sure every service that sends for this domain is ticked.");
        notes.Add("A domain may have only one SPF record. If there is one already, change it rather than adding this beside it.");
        return new BuiltRecord("@", "TXT", value, notes);

        void Add(string part)
        {
            if (!parts.Contains(part, StringComparer.OrdinalIgnoreCase))
                parts.Add(part);
        }
    }

    /// <summary>How many names a mail server must look up to read this SPF record (the limit is 10).</summary>
    public static int Lookups(string spf) => Terms(spf).Count(NeedsLookup);

    // The parts of the record in lower case, without the + - ~ or ? that says what to do when one fits.
    private static IEnumerable<string> Terms(string spf) =>
        spf.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.TrimStart('+', '-', '~', '?').ToLowerInvariant());

    private static bool NeedsLookup(string term) =>
        term.Split(':', '/')[0] is "a" or "mx" or "ptr" or "include" or "exists" || term.StartsWith("redirect=", StringComparison.Ordinal);

    /// <summary>
    /// How many lookups the record needs with those inside the records it includes, which count towards the same 10.
    /// <paramref name="txt"/> gives a name's TXT records. It stops counting well past the limit.
    /// </summary>
    public static async Task<int> LookupsAsync(string spf, Func<string, Task<IReadOnlyList<string>>> txt)
    {
        const int enough = 30;
        var count = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        await CountAsync(spf);
        return count;

        async Task CountAsync(string record)
        {
            foreach (var term in Terms(record).Where(NeedsLookup))
            {
                if (++count >= enough)
                    return;
                var inside = term.StartsWith("include:", StringComparison.Ordinal) ? term["include:".Length..]
                    : term.StartsWith("redirect=", StringComparison.Ordinal) ? term["redirect=".Length..] : "";
                // A name with % in it is worked out from each mail, so there is nothing to look up here. One already read isn't read again, or two that include each other would never end.
                if (inside.Length == 0 || inside.Contains('%') || !seen.Add(inside))
                    continue;
                if ((await txt(inside)).FirstOrDefault(t => t.StartsWith("v=spf1", StringComparison.OrdinalIgnoreCase)) is { } next)
                    await CountAsync(next);
            }
        }
    }

    public static bool IsDmarc(string record) => record.StartsWith("v=DMARC1", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What the records themselves don't say: how many lookups SPF needs with its includes, and which domains DMARC
    /// sends reports to without their having said they take them. A lookup that fails counts against nobody.
    /// </summary>
    public static async Task<(int? SpfLookups, IReadOnlyList<string> ReportsRefused)> LookDeeperAsync(string domain, IReadOnlyList<string> txt, IReadOnlyList<string> dmarcTxt,
        Func<string, Task<IReadOnlyList<string>>> lookUp)
    {
        int? lookups = null;
        if (txt.FirstOrDefault(t => t.StartsWith("v=spf1", StringComparison.OrdinalIgnoreCase)) is { } spf)
        {
            lookups = await LookupsAsync(spf, async name =>
            {
                try
                {
                    return await lookUp(name);
                }
                catch (HttpRequestException)
                {
                    return [];
                }
            });
        }
        var refused = new List<string>();
        foreach (var other in dmarcTxt.FirstOrDefault(IsDmarc) is { } dmarc ? ReportsElsewhere(dmarc, domain) : [])
        {
            try
            {
                if (!(await lookUp(ReportsHost(domain, other))).Any(IsDmarc))
                    refused.Add(other);
            }
            catch (HttpRequestException)
            {
                // Not known, so not said.
            }
        }
        return (lookups, refused);
    }

    /// <summary>The domains a DMARC record sends reports to that aren't this one. Each must say it takes them, at <see cref="ReportsHost"/>.</summary>
    public static IReadOnlyList<string> ReportsElsewhere(string dmarc, string domain) =>
        [.. dmarc.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2 && p[0].Trim().ToLowerInvariant() is "rua" or "ruf")
            .SelectMany(p => p[1].Split(',')).Where(a => a.Contains('@')).Select(a => Domains.Of(a[(a.IndexOf(':') + 1)..].Split('!')[0].Trim())).OfType<string>()
            .Where(d => Domains.Main(d) != Domains.Main(domain)).Distinct(StringComparer.Ordinal)];

    /// <summary>Where the domain that gets the reports says it takes them, with a TXT record of v=DMARC1.</summary>
    public static string ReportsHost(string domain, string reportsTo) => $"{domain}._report._dmarc.{reportsTo}";

    /// <summary>
    /// A DMARC record. <paramref name="reportsTo"/> is where the daily reports go; without one the record still
    /// works but nobody sees who is sending as the domain.
    /// </summary>
    /// <param name="domain">The domain the record is for, to say when the reports' own domain needs a record as well.</param>
    public static BuiltRecord Dmarc(DmarcPolicy policy, string? reportsTo, int percent = 100, string? domain = null)
    {
        var notes = new List<string>();
        var parts = new List<string> { "v=DMARC1", "p=" + policy.ToString().ToLowerInvariant() };
        var address = (reportsTo ?? "").Trim();
        if (address.Length > 0)
        {
            if (address.Count(c => c == '@') == 1 && Domains.Of(address) is not null && !address.Contains(' '))
            {
                parts.Add("rua=mailto:" + address);
                if (Domains.Of(domain) is { } own && ReportsElsewhere("rua=mailto:" + address, own) is [var other, ..])
                    notes.Add($"The reports go to another domain, which must say it takes them: a TXT record on {other} with the host {own}._report._dmarc and the value v=DMARC1.");
            }
            else
                notes.Add("That doesn't look like an email address, so no reports are asked for.");
        }
        else
            notes.Add("With no address for reports, nobody sees who is sending mail as this domain. Add one to find out before tightening the policy.");
        percent = Math.Clamp(percent, 1, 100);
        if (percent < 100 && policy != DmarcPolicy.None)
            parts.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"pct={percent}"));
        notes.Add(policy switch
        {
            DmarcPolicy.None => "p=none only watches: nothing is blocked. Start here, read the reports for a few weeks, then move to quarantine.",
            DmarcPolicy.Quarantine => "p=quarantine sends failing mail to spam. Use it once the reports show only your own senders.",
            _ => "p=reject refuses failing mail outright. Only once SPF and DKIM pass for everything that sends as this domain.",
        });
        return new BuiltRecord("_dmarc", "TXT", string.Join("; ", parts), notes);
    }

    /// <summary>What a domain has now, as the site check words it, without the DKIM guesswork.</summary>
    public static IReadOnlyList<DomainFinding> Now(IReadOnlyList<string> txt, IReadOnlyList<string> dmarcTxt, bool hasMail, int? spfLookups = null, string? dmarcFrom = null,
        IReadOnlyList<string>? reportsRefused = null) => DomainReport.MailAuth(txt, dmarcTxt, hasMail, null, spfLookups, dmarcFrom, reportsRefused);

    /// <summary>Where a DKIM key goes, for the selector the mail host gives: "default" becomes "default._domainkey".</summary>
    public static string DkimHost(string? selector)
    {
        var name = (selector ?? "").Trim().Trim('.').ToLowerInvariant();
        const string ending = "._domainkey";
        if (name.EndsWith(ending, StringComparison.Ordinal))
            name = name[..^ending.Length];
        return name.Length == 0 ? "" : name + ending;
    }

    /// <summary>What a DKIM record found in DNS says about itself.</summary>
    public static string DkimVerdict(IReadOnlyList<string> txt)
    {
        var record = txt.FirstOrDefault(t => t.Contains("p=", StringComparison.OrdinalIgnoreCase));
        if (record is null)
            return txt.Count == 0 ? "Nothing is there. Check the selector with the mail host: it is the name before ._domainkey." : "There is a record, but it isn't a DKIM key.";
        var key = record.Split(';').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("p=", StringComparison.OrdinalIgnoreCase))?[2..].Trim() ?? "";
        if (key.Length == 0)
            return "The key has been withdrawn (p= is empty), so mail signed with this selector fails.";
        // The newer kind (Ed25519) is short by nature, and as strong as a long one of the older kind.
        if (record.Split(';').Any(p => p.Replace(" ", "", StringComparison.Ordinal).Trim().Equals("k=ed25519", StringComparison.OrdinalIgnoreCase)))
            return "A DKIM key is there, of the newer short kind (Ed25519). Not every mail server reads those yet, so keep an ordinary RSA one beside it.";
        return KeyBits(key) is < 2048 and var bits
            ? $"A DKIM key is there. It is a short one ({bits} bits); ask the host for a 2048-bit key when it is next changed."
            : "A DKIM key is there and looks right.";
    }

    // How strong an RSA key is, from the key itself; from its length when it can't be read as one.
    private static int KeyBits(string key)
    {
        var packed = string.Concat(key.Where(c => !char.IsWhiteSpace(c)));
        try
        {
            using var rsa = System.Security.Cryptography.RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(packed), out _);
            return rsa.KeySize;
        }
        catch (Exception e) when (e is FormatException or System.Security.Cryptography.CryptographicException)
        {
            // A 1024-bit key is about 216 letters and digits long, a 2048-bit one 392.
            return packed.Length < 380 ? 1024 : 2048;
        }
    }
}

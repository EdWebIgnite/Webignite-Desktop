using System.Globalization;
using System.Text.Json;

namespace Webignite.Core.Web;

/// <summary>One line of a domain check. A problem shows in red.</summary>
public sealed record DomainFinding(string Label, string Value, bool Problem = false);

/// <summary>What was looked up for a domain, raw, so the rules can be tested without a network.</summary>
public sealed record DomainLookup
{
    public required string Domain { get; init; }
    public required DateOnly Today { get; init; }
    public IReadOnlyList<string> Addresses { get; init; } = [];

    /// <summary>Where www. points, looked up only when the bare name points nowhere.</summary>
    public IReadOnlyList<string> WwwAddresses { get; init; } = [];

    /// <summary>The lookups the name servers answered with an error ("A", "MX", "TXT", "DMARC"): what they would have said isn't known.</summary>
    public IReadOnlySet<string> Failed { get; init; } = new HashSet<string>();
    public IReadOnlyList<string> NameServers { get; init; } = [];
    public IReadOnlyList<string> MailServers { get; init; } = [];
    public IReadOnlyList<string> Txt { get; init; } = [];
    public IReadOnlyList<string> DmarcTxt { get; init; } = [];

    /// <summary>For a name inside a domain, the domain's own DMARC, which holds for it when it has none.</summary>
    public IReadOnlyList<string> MainDmarcTxt { get; init; } = [];

    /// <summary>How many lookups the SPF record needs, with those inside its includes. Null when that wasn't counted.</summary>
    public int? SpfLookups { get; init; }

    /// <summary>The domains DMARC reports are sent to that haven't said they take them.</summary>
    public IReadOnlyList<string> ReportsRefused { get; init; } = [];
    public string? RdapJson { get; init; }
    public string? RdapProblem { get; init; }

    /// <summary>The ending's own registry was asked and has no such name.</summary>
    public bool NotRegistered { get; init; }
    public DateTimeOffset? CertificateExpires { get; init; }

    /// <summary>The moment it was looked up, for a certificate that ran out earlier the same day.</summary>
    public DateTimeOffset? Now { get; init; }
    public string? CertificateIssuer { get; init; }
    public string? CertificateProblem { get; init; }
    /// <summary>TXT records found at each DKIM selector tried (selector._domainkey.domain). Null when not looked up.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Dkim { get; init; }
}

/// <summary>
/// Turns a domain's DNS, registration and certificate into plain findings: where it points, who hosts the
/// mail, when it expires, and whether SPF and DMARC are set up so invoices don't land in spam.
/// </summary>
public static class DomainReport
{
    public const int CertificateWarnDays = 14;
    public const int RegistrationWarnDays = 30;

    /// <summary>
    /// The server couldn't find out (its own trouble, or the domain's name servers don't answer), so having no answer
    /// says nothing about the domain. No such name (3) is an answer.
    /// </summary>
    public static bool DnsFailed(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("Status", out var status) && status.TryGetInt32(out var code) && code is not (0 or 3);
    }

    /// <summary>Whether a domain's MX records name a server. A lone "0 ." says the opposite: it takes no mail at all.</summary>
    public static bool TakesMail(IReadOnlyList<string> mailServers) => mailServers.Any(m => !IsNoMail(m));

    private static bool IsNoMail(string server) => server.Trim().TrimEnd('.').TrimEnd() is "0" or "";

    /// <summary>The answers in a DNS-over-HTTPS JSON reply, of one record type (1 A, 2 NS, 15 MX, 16 TXT).</summary>
    public static IReadOnlyList<string> DnsAnswers(string json, int type)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("Answer", out var answers) || answers.ValueKind != JsonValueKind.Array)
            return [];
        var list = new List<string>();
        foreach (var answer in answers.EnumerateArray())
        {
            if (answer.TryGetProperty("type", out var t) && t.GetInt32() == type && answer.TryGetProperty("data", out var data))
                list.Add(Clean(data.GetString() ?? "", type));
        }
        return list;
    }

    // TXT records arrive quoted, sometimes split into several quoted pieces, and from some servers with no quotes; MX as "10 mail.example.com.".
    private static string Clean(string data, int type)
    {
        if (type == 16)
            return !data.Contains('"') ? data.Trim() : string.Concat(data.Split('"').Where((_, i) => i % 2 == 1));
        return data.TrimEnd('.');
    }

    public static IReadOnlyList<DomainFinding> Build(DomainLookup look)
    {
        var findings = new List<DomainFinding>();
        const string failed = "The name servers answered with an error, so this couldn't be read. Try again in a minute.";
        var main = Domains.Main(look.Domain);
        var inside = !string.Equals(main, look.Domain, StringComparison.OrdinalIgnoreCase);

        if (look.Addresses.Count == 0 && look.WwwAddresses.Count > 0)
            findings.Add(new("Website", $"Only www.{look.Domain} points anywhere ({string.Join(", ", look.WwwAddresses)}). Someone who leaves out the www gets nothing.", true));
        else if (look.Addresses.Count == 0 && look.Failed.Contains("A"))
            findings.Add(new("Website", failed));
        else if (look.Addresses.Count == 0)
            findings.Add(new("Website", "The domain doesn't point anywhere. No website will load.", true));
        else
            findings.Add(new("Website", "Points to " + string.Join(", ", look.Addresses)));

        if (look.CertificateProblem is { } certProblem)
            findings.Add(new("Security certificate", certProblem, true));
        else if (look.CertificateExpires is { } expires)
        {
            var days = DateOnly.FromDateTime(expires.UtcDateTime).DayNumber - look.Today.DayNumber;
            var who = look.CertificateIssuer is { Length: > 0 } issuer ? $" from {issuer}" : "";
            findings.Add(days < 0 || look.Now >= expires
                ? new("Security certificate", $"Expired {Ago(-days)}. Visitors get a warning page.", true)
                : new("Security certificate", $"Valid{who} until {Date(expires)} ({Left(days)})." +
                    (days <= CertificateWarnDays ? " It should renew by itself soon; check if it doesn't." : ""), days <= CertificateWarnDays));
        }

        // The registry only knows the domain itself, so for a name inside it that is what was asked about.
        findings.AddRange(Registration(look).Select(f => inside ? f with { Value = $"{main}: {f.Value}" } : f));

        findings.Add(look.NameServers.Count == 0
            ? new("DNS is at", "No name servers found.", true)
            : new("DNS is at", string.Join(", ", look.NameServers.Order(StringComparer.Ordinal)) + Host(look.NameServers)));

        var hasMail = TakesMail(look.MailServers);
        if (look.MailServers.Count == 0 && look.Failed.Contains("MX"))
            findings.Add(new("Mail", failed));
        else if (look.MailServers.Count == 0)
            findings.Add(inside ? new("Mail", $"None of its own, which is fine unless mail is sent to addresses ending in @{look.Domain}.")
                : new("Mail", "No mail servers, so mail to this domain bounces.", true));
        else if (!hasMail)
            findings.Add(new("Mail", "It says it takes no mail at all, which is right for a domain used only for a website."));
        else
        {
            var servers = look.MailServers.Where(m => !IsNoMail(m)).Select(m => m.Split(' ', 2) is [var pref, var host] && int.TryParse(pref, out var p) ? (p, host) : (0, m))
                .OrderBy(m => m.Item1).Select(m => m.Item2).ToList();
            findings.Add(new("Mail", "Goes to " + string.Join(", ", servers) + Host(servers)));
        }

        var ownDmarc = look.DmarcTxt.Any(MailRecords.IsDmarc) || !inside;
        var auth = MailAuth(look.Txt, ownDmarc ? look.DmarcTxt : look.MainDmarcTxt, hasMail, look.Dkim, look.SpfLookups, ownDmarc ? null : main, look.ReportsRefused);
        findings.AddRange(auth.Select(f => f.Label switch
        {
            "SPF" when look.Failed.Contains("TXT") => f with { Value = failed, Problem = false },
            "DMARC" when look.Failed.Contains("DMARC") => f with { Value = failed, Problem = false },
            _ => f,
        }));
        return findings;
    }

    /// <summary>SPF and DMARC: what decides whether this domain's mail is trusted or sent to spam.</summary>
    /// <param name="spfLookups">The lookups SPF needs with those inside its includes, when they were counted.</param>
    /// <param name="dmarcFrom">The domain the DMARC record is from, when it is not this name's own.</param>
    /// <param name="reportsRefused">The domains DMARC reports go to that haven't said they take them.</param>
    public static IReadOnlyList<DomainFinding> MailAuth(IReadOnlyList<string> txt, IReadOnlyList<string> dmarcTxt, bool hasMail,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? dkim = null, int? spfLookups = null, string? dmarcFrom = null, IReadOnlyList<string>? reportsRefused = null)
    {
        var findings = new List<DomainFinding>();
        var spf = txt.Where(t => t.StartsWith("v=spf1", StringComparison.OrdinalIgnoreCase)).ToList();
        if (spf.Count == 0)
            findings.Add(new("SPF", hasMail ? "Missing. Mail from this domain is more likely to land in spam." : "None, which is fine for a domain that sends no mail.", hasMail));
        else if (spf.Count > 1)
            findings.Add(new("SPF", "There are two SPF records. Mail servers then ignore both; merge them into one.", true));
        else
        {
            var record = spf[0];
            var parts = record.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var ending = parts.LastOrDefault(p => p.TrimStart('+', '-', '~', '?').Equals("all", StringComparison.OrdinalIgnoreCase))?.ToLowerInvariant();
            var own = MailRecords.Lookups(record);
            var lookups = Math.Max(own, spfLookups ?? 0);
            if (ending is "+all" or "all")
                findings.Add(new("SPF", record + ". It ends in +all, which lets anyone send as this domain. Use ~all.", true));
            else if (lookups > MailRecords.MostLookups)
                findings.Add(new("SPF", record + $". It has {lookups} lookups{(lookups > own ? ", counting those inside the services it includes" : "")}; more than {MailRecords.MostLookups} makes it fail.", true));
            else if (ending == "?all" || ending is null && !parts.Any(p => p.StartsWith("redirect=", StringComparison.OrdinalIgnoreCase)))
                findings.Add(new("SPF", record + $". It {(ending is null ? "doesn't say what to do with mail from anywhere else" : "ends in ?all")}, so it stops nobody. End it in ~all."));
            else
                findings.Add(new("SPF", record));
        }

        if (dkim is not null)
            findings.Add(Dkim(dkim, hasMail));

        var dmarc = dmarcTxt.FirstOrDefault(MailRecords.IsDmarc);
        if (dmarc is null)
            findings.Add(new("DMARC", hasMail ? "Missing. Gmail and Outlook trust mail more with one. Start with v=DMARC1; p=none" : "None.", hasMail));
        else
        {
            string? Tag(string name) => dmarc.Split(';').Select(p => p.Split('=', 2)).FirstOrDefault(p => p.Length == 2 && p[0].Trim().Equals(name, StringComparison.OrdinalIgnoreCase))?[1].Trim().ToLowerInvariant();
            // A domain can ask for something else for the names inside it (sp=).
            var policy = (dmarcFrom is null ? null : Tag("sp")) ?? Tag("p");
            var refused = reportsRefused is { Count: > 0 } r ? r[0] : null;
            findings.Add(new("DMARC", (dmarcFrom is null ? "" : $"Goes by the one on {dmarcFrom}: ") + dmarc + policy switch
            {
                "none" => ". Watching only; fine to start, move to quarantine once reports look clean.",
                "quarantine" or "reject" => "",
                _ => ". It has no p= policy, so it does nothing.",
            } + (refused is null ? "" : $"{(policy is "quarantine" or "reject" ? "." : "")} The reports to {refused} don't arrive, as {refused} has no record saying it takes them."),
                policy is not ("none" or "quarantine" or "reject") || refused is not null));
        }
        return findings;
    }

    /// <summary>
    /// The DKIM selectors worth trying. DKIM keys sit under a name only the mail host knows, so the usual
    /// names for Google, Microsoft 365, cPanel hosts like xneelo, and the bulk mail services are tried.
    /// </summary>
    public static readonly IReadOnlyList<string> DkimSelectors =
        ["default", "google", "selector1", "selector2", "k1", "k2", "s1", "s2", "dkim", "mail", "smtp", "mx", "zoho"];

    /// <summary>What the DKIM lookups found. Not finding one isn't proof there is none, so that isn't shown as a problem.</summary>
    public static DomainFinding Dkim(IReadOnlyDictionary<string, IReadOnlyList<string>> found, bool hasMail)
    {
        var keys = found.Where(f => f.Value.Any(IsDkimKey)).ToList();
        var live = keys.Where(f => f.Value.Any(v => IsDkimKey(v) && KeyValue(v) is not { Length: 0 })).Select(f => f.Key).Order(StringComparer.Ordinal).ToList();
        if (live.Count > 0)
            return new("DKIM", $"Set up. Found under {string.Join(", ", live)}.");
        if (keys.Count > 0)
            return new("DKIM", $"Found under {string.Join(", ", keys.Select(k => k.Key).Order(StringComparer.Ordinal))}, but the key is empty, so mail isn't signed. Switch DKIM on again at the mail host.", true);
        return new("DKIM", hasMail
            ? "None found under the usual names. It may use a name only the mail host knows; if not, ask them to switch DKIM on."
            : "None.");
    }

    private static bool IsDkimKey(string record) =>
        record.StartsWith("v=DKIM1", StringComparison.OrdinalIgnoreCase) || record.Split(';').Any(p => p.Trim().StartsWith("p=", StringComparison.OrdinalIgnoreCase));

    private static string? KeyValue(string record) =>
        record.Split(';').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("p=", StringComparison.OrdinalIgnoreCase))?[2..].Trim();

    /// <summary>What the registry's record says of a registered name: "Registered through xneelo until 31 May 2027 (200 days left)."</summary>
    public static string RegistrationLine(string rdapJson, DateOnly today)
    {
        try
        {
            return Registration(new DomainLookup { Domain = "", Today = today, RdapJson = rdapJson }).First().Value;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return "Registered. The registry's record couldn't be read.";
        }
    }

    private static IEnumerable<DomainFinding> Registration(DomainLookup look)
    {
        if (look.RdapJson is null && look.NotRegistered)
        {
            yield return new("Registration", "Nobody has registered it: the registry has no such name.", true);
            yield break;
        }
        if (look.RdapJson is null)
        {
            yield return new("Registration", look.RdapProblem ?? "The registry didn't say when it expires. Check with the registrar.");
            yield break;
        }
        using var doc = JsonDocument.Parse(look.RdapJson);
        var root = doc.RootElement;
        DateTimeOffset? expires = null;
        if (root.TryGetProperty("events", out var events) && events.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in events.EnumerateArray())
            {
                if (e.TryGetProperty("eventAction", out var action) && action.GetString() == "expiration"
                    && e.TryGetProperty("eventDate", out var date) && DateTimeOffset.TryParse(date.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
                    expires = when;
            }
        }
        var registrar = Registrar(root);
        var by = registrar is null ? "" : $" through {registrar}";
        if (expires is not { } until)
        {
            yield return new("Registration", $"Registered{by}. The registry didn't say when it expires.");
            yield break;
        }
        var days = DateOnly.FromDateTime(until.UtcDateTime).DayNumber - look.Today.DayNumber;
        yield return days < 0
            ? new("Registration", $"Expired {Ago(-days)}{by}. Renew it now or it can be lost.", true)
            : new("Registration", $"Registered{by} until {Date(until)} ({Left(days)}).", days <= RegistrationWarnDays);
    }

    // The registrar is the entity with the "registrar" role; its name sits in a vCard.
    private static string? Registrar(JsonElement root)
    {
        if (!root.TryGetProperty("entities", out var entities) || entities.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var entity in entities.EnumerateArray())
        {
            if (!entity.TryGetProperty("roles", out var roles) || !roles.EnumerateArray().Any(r => r.GetString() == "registrar"))
                continue;
            if (entity.TryGetProperty("vcardArray", out var vcard) && vcard.ValueKind == JsonValueKind.Array && vcard.GetArrayLength() > 1)
            {
                foreach (var field in vcard[1].EnumerateArray())
                {
                    if (field.ValueKind == JsonValueKind.Array && field.GetArrayLength() > 3 && field[0].GetString() == "fn")
                        return field[3].GetString();
                }
            }
            if (entity.TryGetProperty("handle", out var handle))
                return handle.GetString();
        }
        return null;
    }

    // Names the hosting company when the servers say who it is.
    private static string Host(IEnumerable<string> servers)
    {
        var all = string.Join(" ", servers).ToLowerInvariant();
        var known = new (string Part, string Name)[]
        {
            ("xneelo", "xneelo"), ("host-h.net", "xneelo"), ("dns-h.com", "xneelo"), ("hetzner", "Hetzner"), ("afrihost", "Afrihost"), ("cloudflare", "Cloudflare"),
            ("google.com", "Google"), ("googlemail", "Google"), ("outlook.com", "Microsoft 365"), ("azure-dns", "Microsoft Azure"),
            ("domains.co.za", "Domains.co.za"), ("register-dom", "Register Domain SA"), ("awsdns", "Amazon"), ("wix", "Wix"),
        };
        var match = known.FirstOrDefault(k => all.Contains(k.Part, StringComparison.Ordinal));
        return match.Name is null ? "" : $" ({match.Name})";
    }

    private static string Date(DateTimeOffset when) => when.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
    private static string Left(int days) => days == 0 ? "today is its last day" : Wording.Days(days) + " left";
    private static string Ago(int days) => Wording.Ago(days);
}

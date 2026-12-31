using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Webignite.Core.Web;

namespace Webignite.Services;

/// <summary>
/// The network side of the site check: DNS over HTTPS, the registry's RDAP record, the live certificate,
/// and Google's PageSpeed test. Read-only; nothing is changed anywhere. Tests hand in their own
/// <see cref="HttpClient"/> over a fake handler; the app uses <see cref="Default"/>.
/// </summary>
public sealed class SiteChecker(HttpClient http, Func<string, CancellationToken, Task<(DateTimeOffset? Expires, string? Issuer, string? Problem)>>? certificate = null)
{
    private readonly Func<string, CancellationToken, Task<(DateTimeOffset? Expires, string? Issuer, string? Problem)>> certificate = certificate ?? CertificateAsync;

    public static SiteChecker Default { get; } = new(new HttpClient { Timeout = TimeSpan.FromSeconds(100) });

    public async Task<IReadOnlyList<DomainFinding>> DomainAsync(string domain, CancellationToken cancel = default)
    {
        var main = Domains.Main(domain);
        var inside = main != domain;
        var where = AddressesAsync(domain, inside, cancel);
        var ns = NameServersAsync(domain, cancel);
        var mx = TryDnsAsync(domain, "MX", 15, cancel);
        var txt = TryDnsAsync(domain, "TXT", 16, cancel);
        var dmarc = TryDnsAsync("_dmarc." + domain, "TXT", 16, cancel);
        var mainDmarc = inside ? TryDnsAsync("_dmarc." + main, "TXT", 16, cancel) : dmarc;
        var rdap = RdapAsync(main, cancel);
        var cert = OnceKnownAsync();
        var dkim = DkimAsync(domain, cancel);
        await Task.WhenAll(where, ns, mx, txt, dmarc, mainDmarc, rdap, cert, dkim);

        var failed = new HashSet<string>();
        foreach (var (name, came) in new[] { ("A", where.Result.Own), ("MX", mx.Result), ("TXT", txt.Result), ("DMARC", dmarc.Result ?? (inside ? null : mainDmarc.Result)) })
            if (came is null)
                failed.Add(name);
        // One answer that didn't come is a line saying so; when nothing could be read there is no report to give.
        if (failed.Contains("A") && failed.Contains("MX") && failed.Contains("TXT"))
            throw new HttpRequestException("The domain's name servers answered with an error, so nothing could be looked up. Try again in a minute. If it keeps on, whoever runs its DNS needs to look.");

        var ownDmarc = dmarc.Result ?? [];
        var fromMain = inside && !ownDmarc.Any(MailRecords.IsDmarc);
        var (lookups, refused) = await MailRecords.LookDeeperAsync(fromMain ? main : domain, txt.Result ?? [], fromMain ? mainDmarc.Result ?? [] : ownDmarc,
            name => DnsAsync(name, "TXT", 16, cancel));

        return DomainReport.Build(new DomainLookup
        {
            Domain = domain,
            Today = DateOnly.FromDateTime(DateTime.Today),
            Now = DateTimeOffset.Now,
            Addresses = where.Result.Own ?? [],
            WwwAddresses = where.Result.Www,
            Failed = failed,
            NameServers = ns.Result,
            MailServers = mx.Result ?? [],
            Txt = txt.Result ?? [],
            DmarcTxt = ownDmarc,
            MainDmarcTxt = mainDmarc.Result ?? [],
            SpfLookups = lookups,
            ReportsRefused = refused,
            RdapJson = rdap.Result.Json,
            RdapProblem = rdap.Result.Problem,
            NotRegistered = rdap.Result.SaysNone,
            CertificateExpires = cert.Result.Expires,
            CertificateIssuer = cert.Result.Issuer,
            CertificateProblem = cert.Result.Problem,
            Dkim = dkim.Result,
        });

        // The certificate is on whichever name the site answers on.
        async Task<(DateTimeOffset? Expires, string? Issuer, string? Problem)> OnceKnownAsync()
        {
            var (own, www) = await where;
            return await certificate(own is { Count: 0 } && www.Count > 0 ? "www." + domain : domain, cancel);
        }
    }

    // Where the name points, on either kind of address (A and the newer AAAA), and where www does when the name itself
    // points nowhere. Null when the name servers couldn't say.
    private async Task<(IReadOnlyList<string>? Own, IReadOnlyList<string> Www)> AddressesAsync(string domain, bool inside, CancellationToken cancel)
    {
        var own = await BothAsync(domain);
        return (own, own is { Count: 0 } && !inside ? await BothAsync("www." + domain) ?? [] : []);

        async Task<IReadOnlyList<string>?> BothAsync(string name)
        {
            var older = TryDnsAsync(name, "A", 1, cancel);
            var newer = TryDnsAsync(name, "AAAA", 28, cancel);
            await Task.WhenAll(older, newer);
            IReadOnlyList<string> all = [.. older.Result ?? [], .. newer.Result ?? []];
            return all.Count == 0 && (older.Result is null || newer.Result is null) ? null : all;
        }
    }

    // Null when the name servers answered with an error, which says nothing about whether there is a record.
    private async Task<IReadOnlyList<string>?> TryDnsAsync(string name, string type, int code, CancellationToken cancel)
    {
        try
        {
            return await DnsAsync(name, type, code, cancel);
        }
        catch (DnsFailedException)
        {
            return null;
        }
    }

    // Tries the usual DKIM selector names. A failed lookup just counts as nothing found there.
    private async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> DkimAsync(string domain, CancellationToken cancel)
    {
        var lookups = DomainReport.DkimSelectors.Select(async selector =>
        {
            try
            {
                return (selector, await DnsAsync($"{selector}._domainkey.{domain}", "TXT", 16, cancel));
            }
            catch (HttpRequestException)
            {
                return (selector, (IReadOnlyList<string>)[]);
            }
        });
        return (await Task.WhenAll(lookups)).ToDictionary(r => r.selector, r => r.Item2);
    }

    // A subdomain usually has no NS records of its own, so walk up until some are found.
    private async Task<IReadOnlyList<string>> NameServersAsync(string domain, CancellationToken cancel)
    {
        for (var name = domain; name.Contains('.'); name = name[(name.IndexOf('.') + 1)..])
        {
            var found = await TryDnsAsync(name, "NS", 2, cancel);
            if (found is { Count: > 0 })
                return found;
        }
        return [];
    }

    private async Task<IReadOnlyList<string>> DnsAsync(string name, string type, int code, CancellationToken cancel)
    {
        var failed = false;
        foreach (var server in new[] { "https://cloudflare-dns.com/dns-query", "https://dns.google/resolve" })
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{server}?name={Uri.EscapeDataString(name)}&type={type}");
                request.Headers.Accept.ParseAdd("application/dns-json");
                using var response = await http.SendAsync(request, cancel);
                if (!response.IsSuccessStatusCode)
                    continue;
                var json = await response.Content.ReadAsStringAsync(cancel);
                if (!DomainReport.DnsFailed(json))
                    return DomainReport.DnsAnswers(json, code);
                failed = true;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !cancel.IsCancellationRequested)
            {
                // Try the next server.
            }
        }
        throw failed ? new DnsFailedException() : new HttpRequestException("Couldn't look up the domain. Check the internet connection.");
    }

    /// <summary>
    /// Whether a domain name is still free. DNS is asked for its name servers and the registry for its record, at
    /// the same time; <see cref="DomainAvailability.Judge"/> makes the call. Nothing is registered by asking.
    /// </summary>
    public async Task<DomainCheck> AvailabilityAsync(string domain, CancellationToken cancel = default)
    {
        var dns = NameServerAnswerAsync(domain, cancel);
        var registry = RegistryRecordAsync(domain, cancel);
        await Task.WhenAll(dns, registry);
        return DomainAvailability.Judge(new DomainFacts
        {
            Domain = domain,
            Today = DateOnly.FromDateTime(DateTime.Today),
            DnsStatus = dns.Result.Status,
            HasNameServers = dns.Result.HasNameServers,
            RegistryJson = registry.Result.Json,
            RegistrySaysNone = registry.Result.SaysNone,
        });
    }

    private async Task<(int? Status, bool HasNameServers)> NameServerAnswerAsync(string domain, CancellationToken cancel)
    {
        foreach (var server in new[] { "https://dns.google/resolve", "https://cloudflare-dns.com/dns-query" })
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{server}?name={Uri.EscapeDataString(domain)}&type=NS");
                request.Headers.Accept.ParseAdd("application/dns-json");
                using var response = await http.SendAsync(request, cancel);
                if (response.IsSuccessStatusCode && DomainAvailability.Dns(await response.Content.ReadAsStringAsync(cancel)) is { Status: not null } answer)
                    return answer;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
            {
                // Try the next server.
            }
        }
        return (null, false);
    }

    // rdap.org passes the question on to the ending's own registry. "Not found" from that registry means the name
    // is free; "not found" from rdap.org itself only means the ending's registry takes no such questions (.co.za).
    private async Task<(string? Json, bool SaysNone)> RegistryRecordAsync(string domain, CancellationToken cancel)
    {
        try
        {
            using var response = await http.GetAsync("https://rdap.org/domain/" + Uri.EscapeDataString(domain), cancel);
            if (response.IsSuccessStatusCode)
                return (await response.Content.ReadAsStringAsync(cancel), false);
            return (null, response.StatusCode == HttpStatusCode.NotFound && PassedOn(response));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            return (null, false);
        }
    }

    private async Task<(string? Json, string? Problem, bool SaysNone)> RdapAsync(string domain, CancellationToken cancel)
    {
        try
        {
            using var response = await http.GetAsync("https://rdap.org/domain/" + Uri.EscapeDataString(domain), cancel);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return (null, "The registry for this domain ending doesn't publish expiry dates. Check with the registrar.", PassedOn(response));
            if (!response.IsSuccessStatusCode)
                return (null, "The registry didn't answer. Try again later.", false);
            return (await response.Content.ReadAsStringAsync(cancel), null, false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            return (null, "The registry didn't answer. Try again later.", false);
        }
    }

    private static bool PassedOn(HttpResponseMessage response) =>
        response.RequestMessage?.RequestUri?.Host is { } host && !host.Equals("rdap.org", StringComparison.OrdinalIgnoreCase);

    private static async Task<(DateTimeOffset? Expires, string? Issuer, string? Problem)> CertificateAsync(string domain, CancellationToken cancel)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(domain, 443, timeout.Token);
            SslPolicyErrors errors = SslPolicyErrors.None;
            // The certificate is read, not trusted for anything: nothing is sent over this connection, and any
            // problem with it (expired, wrong name) is what the site check reports.
#pragma warning disable CA5359
            using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, e) =>
            {
                errors = e;
                return true; // Look at it either way; the errors are reported below.
            });
#pragma warning restore CA5359
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = domain }, timeout.Token);
            if (ssl.RemoteCertificate is null)
                return (null, null, "The site sent no certificate.");
            using var cert = new X509Certificate2(ssl.RemoteCertificate);
            var issuer = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: true);
            var expires = new DateTimeOffset(cert.NotAfter.ToUniversalTime(), TimeSpan.Zero);
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
                return (expires, issuer, $"The certificate is for a different name, so browsers warn visitors. Issued by {issuer}.");
            if (errors != SslPolicyErrors.None && expires > DateTimeOffset.UtcNow)
                return (expires, issuer, "Browsers don't trust the certificate, so visitors get a warning.");
            return (expires, issuer, null);
        }
        catch (Exception e) when (e is SocketException or IOException or AuthenticationException or OperationCanceledException)
        {
            return (null, null, "No secure (https) website answers on this domain.");
        }
    }

    /// <summary>
    /// Google's PageSpeed test, as a phone on mobile data sees the site. Takes up to a minute. Without a key the
    /// test draws on an allowance Google shares between everyone who has none, which is nearly always used up,
    /// so a key of the person's own (free from Google) is sent when there is one.
    /// </summary>
    public async Task<SpeedReport> SpeedAsync(string address, string? key = null, CancellationToken cancel = default)
    {
        var url = "https://www.googleapis.com/pagespeedonline/v5/runPagespeed?strategy=mobile&category=performance&url=" + Uri.EscapeDataString(address);
        var hasKey = !string.IsNullOrWhiteSpace(key);
        if (hasKey)
            url += "&key=" + Uri.EscapeDataString(key!.Trim());
        using var response = await http.GetAsync(url, cancel);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new SpeedQuotaException(hasKey
                ? "Your Google key has used up its tests for now. Try again in a minute; the daily allowance starts again overnight."
                : "Google only allows a few tests without a key, shared between everyone, and they are used up. Add a free key of your own below and it will work every time.");
        if (hasKey && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden
            && (await response.Content.ReadAsStringAsync(cancel)) is var why
            && (why.Contains("API key", StringComparison.OrdinalIgnoreCase) || why.Contains("API_KEY", StringComparison.Ordinal) || why.Contains("has not been used in project", StringComparison.OrdinalIgnoreCase)
                || why.Contains("SERVICE_DISABLED", StringComparison.Ordinal)))
            throw new SpeedKeyException(why.Contains("API key not valid", StringComparison.OrdinalIgnoreCase) || why.Contains("API_KEY_INVALID", StringComparison.Ordinal)
                ? "Google doesn't accept that key. Check it was copied whole, then save it again."
                : "Google has the key, but PageSpeed Insights isn't switched on for it. In Google Cloud, enable the PageSpeed Insights API for the key's project.");
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(response.StatusCode == HttpStatusCode.BadRequest || (int)response.StatusCode == 500
                ? "Google couldn't load the site. Check the address, and that the site is up."
                : $"Google's test didn't work ({(int)response.StatusCode}). Try again later.");
        return SpeedReport.Parse(await response.Content.ReadAsStringAsync(cancel));
    }
    /// <summary>Whether this PC reaches the internet at all: either of the two DNS services the site check uses answers.</summary>
    public static async Task<bool> OnlineAsync(CancellationToken cancel = default)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        foreach (var address in new[] { "https://dns.google/resolve?name=google.com&type=A", "https://cloudflare-dns.com/cdn-cgi/trace" })
        {
            try
            {
                using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancel);
                return true; // any answer at all came over the internet
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
            {
                // Try the other.
            }
        }
        return false;
    }

    /// <summary>
    /// Asks for a home page the ways a visitor would reach it: https, http when that gets nothing, and the same on www
    /// when the bare name doesn't answer at all. When nothing answers, what went wrong on the bare name is thrown.
    /// </summary>
    public static async Task<(int Status, bool Secure, bool OnWww)> AskHomeAsync(string domain, Func<Uri, CancellationToken, Task<int>> get, CancellationToken cancel = default)
    {
        Exception? first = null;
        foreach (var www in domain.StartsWith("www.", StringComparison.Ordinal) ? [false] : new[] { false, true })
        {
            foreach (var secure in new[] { true, false })
            {
                try
                {
                    return (await get(new Uri($"{(secure ? "https" : "http")}://{(www ? "www." : "")}{domain}/"), cancel), secure, www);
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException && !cancel.IsCancellationRequested)
                {
                    first ??= e;
                    // No such name: http won't find it either.
                    if (e.InnerException is SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData })
                        break;
                }
            }
        }
        throw first!;
    }

    /// <summary>
    /// One visit to a site's home page for the uptime watch: did it answer, how fast, and when the certificate
    /// runs out. A server error (500 and up), a home page that isn't there, or no answer within 20 seconds counts as down; a
    /// site without https is asked again over http, and one that doesn't answer on its bare name on www.
    /// </summary>
    public static async Task<UptimePing> PingAsync(string domain, CancellationToken cancel = default)
    {
        DateTimeOffset? expires = null;
        var trusted = true;
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            SslOptions = new SslClientAuthenticationOptions
            {
                // Uptime asks whether the site answers; a bad certificate is noted (trusted = false) and shown,
                // not a reason to say the site is down. Only a plain GET is sent, nothing private.
#pragma warning disable CA5359
                RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                {
                    // Only the first certificate: that's the client's own domain, before any redirect elsewhere.
                    if (certificate is not null && expires is null)
                    {
                        var notAfter = certificate is X509Certificate2 full ? full.NotAfter : new X509Certificate2(certificate).NotAfter;
                        expires = new DateTimeOffset(notAfter.ToUniversalTime(), TimeSpan.Zero);
                        trusted = errors == SslPolicyErrors.None;
                    }
                    return true;
                },
#pragma warning restore CA5359
            },
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Webignite-Uptime/1.0");
        var started = System.Diagnostics.Stopwatch.StartNew();
        var at = DateTimeOffset.UtcNow;
        try
        {
            var (status, secure, onWww) = await AskHomeAsync(domain, async (address, stop) =>
            {
                started.Restart();
                using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop);
                return (int)response.StatusCode;
            }, cancel);
            var (up, problem) = Uptime.Read(status, secure, trusted);
            return new(at, up, status, (int)started.ElapsedMilliseconds, expires, problem ?? (onWww ? $"Only www.{domain} answers. Someone who leaves out the www gets nothing." : null));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            if (cancel.IsCancellationRequested)
                throw;
            var problem = e is TaskCanceledException ? "The site took longer than 20 seconds to answer."
                : e.InnerException is SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData } ? "The domain doesn't point anywhere."
                : "The site didn't answer.";
            return new(at, false, null, (int)started.ElapsedMilliseconds, expires, problem);
        }
    }
}

/// <summary>The name servers answered, but with an error, so whether there is a record isn't known.</summary>
public sealed class DnsFailedException() : HttpRequestException("The domain's name servers answered with an error. Try again in a minute.");

/// <summary>Google refused the speed test for want of allowance: with no key that is the usual case, and a key fixes it.</summary>
public sealed class SpeedQuotaException(string message) : HttpRequestException(message);

/// <summary>The person's Google key was refused, or isn't allowed to run PageSpeed tests.</summary>
public sealed class SpeedKeyException(string message) : HttpRequestException(message);

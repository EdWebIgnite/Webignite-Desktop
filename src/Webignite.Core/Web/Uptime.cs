using System.Globalization;
using Webignite.Core.Clients;

namespace Webignite.Core.Web;

/// <summary>One visit to a watched site's home page.</summary>
public sealed record UptimePing(DateTimeOffset At, bool Up, int? Status, int Milliseconds, DateTimeOffset? CertificateExpires = null, string? Problem = null);

/// <summary>Checks and up checks on one day, for the uptime figure.</summary>
public sealed record UptimeDay(DateOnly Day, int Checks, int Up);

/// <summary>What is known about one watched site.</summary>
public sealed record WatchedSite
{
    public required string Domain { get; init; }
    public UptimePing? Last { get; init; }
    /// <summary>Failed checks in a row. One failure can be a blip; two in a row counts as down.</summary>
    public int Failures { get; init; }
    public DateTimeOffset? DownSince { get; init; }
    /// <summary>How long this app has itself seen it down, visit to visit: the time the PC was off or offline isn't in it.</summary>
    public TimeSpan SeenDown { get; init; }
    /// <summary>There were hours in this outage when nobody looked, so it may have been up in between.</summary>
    public bool Unseen { get; init; }
    /// <summary>Whether the "down" alert has gone out for this outage.</summary>
    public bool DownAlerted { get; init; }
    /// <summary>The certificate expiry date already warned about, so the warning goes out once per certificate.</summary>
    public DateOnly? CertificateAlerted { get; init; }
    public IReadOnlyList<UptimeDay> Days { get; init; } = [];
}

/// <summary>Which sites are watched, and what was found. Client websites are watched unless switched off.</summary>
public sealed record UptimeSettings
{
    public bool On { get; init; } = true;
    public int IntervalMinutes { get; init; } = 15;
    /// <summary>Sites that aren't on a client page, such as Webignite's own.</summary>
    public IReadOnlyList<string> Extra { get; init; } = [];
    /// <summary>Client websites not to watch.</summary>
    public IReadOnlyList<string> Off { get; init; } = [];
    public IReadOnlyDictionary<string, WatchedSite> Sites { get; init; } = new Dictionary<string, WatchedSite>();
}

/// <summary>A note to show when a site goes down, comes back, or its certificate is about to run out.</summary>
public sealed record UptimeAlert(string Domain, string Title, string Text, bool Problem);

/// <summary>A watched site with the client it belongs to, if any.</summary>
public sealed record WatchedDomain(string Domain, string? Client);

/// <summary>
/// Watching client websites: a visit to each home page every 15 minutes while the app is open. Two failed
/// visits in a row count as down (one can be a blip), and the certificate is warned about two weeks out.
/// </summary>
public static class Uptime
{
    public const int FailuresForDown = 2;
    public const int KeepDays = 30;
    public const int SlowMilliseconds = 5000;

    /// <summary>Visits further apart than this had the PC off or offline between them.</summary>
    public static readonly TimeSpan LongestGap = TimeSpan.FromHours(1);

    /// <summary>
    /// What an answer from a home page means: whether the site is up, and what to say about it. A server error or a
    /// home page that isn't there is down. One that turns this check away is up, with a note, as many sites let only
    /// browsers in.
    /// </summary>
    public static (bool Up, string? Problem) Read(int status, bool secure = true, bool trusted = true) => status switch
    {
        >= 500 => (false, $"The site answered with a server error ({status})."),
        404 or 410 => (false, $"The site answered, but its home page isn't there ({status})."),
        >= 400 => (true, $"The site answered, but didn't let this check in ({status})."),
        _ => (true, !secure ? "The site only answers without https, so browsers call it not secure." : trusted ? null : "Browsers don't trust the certificate."),
    };

    /// <summary>Client websites plus the extra sites, without the ones switched off. Each domain once.</summary>
    public static IReadOnlyList<WatchedDomain> Domains(IEnumerable<Client> clients, UptimeSettings settings)
    {
        var off = new HashSet<string>(settings.Off, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<WatchedDomain>();
        foreach (var client in clients.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (Webignite.Core.Web.Domains.Of(client.Website) is { } domain && !off.Contains(domain) && seen.Add(domain))
                list.Add(new(domain, client.Name));
        }
        foreach (var extra in settings.Extra)
        {
            if (Webignite.Core.Web.Domains.Of(extra) is { } domain && !off.Contains(domain) && seen.Add(domain))
                list.Add(new(domain, null));
        }
        return list;
    }

    /// <summary>Adds a site to watch. A client's site that was switched off is switched back on instead.</summary>
    public static UptimeSettings Add(UptimeSettings settings, string domain, IEnumerable<Client> clients)
    {
        // Switched off while it was a client's: when no client has it now, being off the list isn't enough to be watched.
        if (settings.Off.Contains(domain, StringComparer.OrdinalIgnoreCase))
            settings = settings with { Off = settings.Off.Where(d => !string.Equals(d, domain, StringComparison.OrdinalIgnoreCase)).ToList() };
        if (clients.Any(c => string.Equals(Webignite.Core.Web.Domains.Of(c.Website), domain, StringComparison.OrdinalIgnoreCase))
            || settings.Extra.Contains(domain, StringComparer.OrdinalIgnoreCase))
            return settings;
        return settings with { Extra = [.. settings.Extra, domain] };
    }

    /// <summary>Stops watching a site and forgets what was found.</summary>
    public static UptimeSettings Remove(UptimeSettings settings, string domain, IEnumerable<Client> clients)
    {
        var sites = settings.Sites.Where(s => !string.Equals(s.Key, domain, StringComparison.OrdinalIgnoreCase)).ToDictionary(s => s.Key, s => s.Value);
        var isClient = clients.Any(c => string.Equals(Webignite.Core.Web.Domains.Of(c.Website), domain, StringComparison.OrdinalIgnoreCase));
        return settings with
        {
            Extra = settings.Extra.Where(d => !string.Equals(d, domain, StringComparison.OrdinalIgnoreCase)).ToList(),
            Off = isClient && !settings.Off.Contains(domain, StringComparer.OrdinalIgnoreCase) ? [.. settings.Off, domain] : settings.Off,
            Sites = sites,
        };
    }

    /// <summary>Watches a site again as it was, with the days it had, after <see cref="Remove"/>.</summary>
    public static UptimeSettings PutBack(UptimeSettings settings, UptimeSettings before, string domain)
    {
        bool Same(string other) => string.Equals(other, domain, StringComparison.OrdinalIgnoreCase);
        var sites = settings.Sites.ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);
        if (before.Sites.FirstOrDefault(s => Same(s.Key)) is { Value: { } had } && !sites.ContainsKey(domain))
            sites[domain] = had;
        return settings with
        {
            Extra = before.Extra.Any(Same) && !settings.Extra.Any(Same) ? [.. settings.Extra, domain] : settings.Extra,
            Off = before.Off.Any(Same) ? settings.Off : [.. settings.Off.Where(d => !Same(d))],
            Sites = sites,
        };
    }

    /// <summary>Whether the checks are due.</summary>
    public static bool Due(UptimeSettings settings, DateTimeOffset? lastRun, DateTimeOffset now) =>
        settings.On && (lastRun is null || now - lastRun.Value >= TimeSpan.FromMinutes(Math.Max(5, settings.IntervalMinutes)));

    /// <summary>Adds a visit to what's known about the site, and says whether anyone needs to hear about it.</summary>
    public static (WatchedSite Site, UptimeAlert? Alert) Record(WatchedSite? site, string domain, UptimePing ping, DateOnly today)
    {
        site ??= new WatchedSite { Domain = domain };
        var days = site.Days.Where(d => d.Day > today.AddDays(-KeepDays)).ToList();
        var index = days.FindIndex(d => d.Day == today);
        var day = index >= 0 ? days[index] : new UptimeDay(today, 0, 0);
        day = day with { Checks = day.Checks + 1, Up = day.Up + (ping.Up ? 1 : 0) };
        if (index >= 0)
            days[index] = day;
        else
            days.Add(day);

        UptimeAlert? alert = null;
        var updated = site with { Last = ping, Days = days };
        // Between two visits close together it was down the whole time; over a longer gap nobody knows.
        if (site.DownSince is not null && site.Last is { } before)
        {
            var gap = ping.At - before.At;
            updated = gap > LongestGap ? updated with { Unseen = true } : updated with { SeenDown = site.SeenDown + gap };
        }
        if (ping.Up)
        {
            if (site.DownAlerted && site.DownSince is { } since)
                alert = new(domain, $"{domain} is back up", updated.Unseen ? $"Ignis saw it down for {Duration(updated.SeenDown)}, not counting the time this PC was off." : $"It was down for {Duration(ping.At - since)}.", Problem: false);
            updated = updated with { Failures = 0, DownSince = null, DownAlerted = false, SeenDown = TimeSpan.Zero, Unseen = false };
        }
        else
        {
            var failures = site.Failures + 1;
            var downSince = site.DownSince ?? ping.At;
            var confirmed = failures >= FailuresForDown;
            if (confirmed && !site.DownAlerted)
                alert = new(domain, $"{domain} is down", ping.Problem ?? "The site didn't answer.", Problem: true);
            updated = updated with { Failures = failures, DownSince = downSince, DownAlerted = site.DownAlerted || confirmed };
        }

        if (alert is null && ping.CertificateExpires is { } expires)
        {
            var expiryDay = DateOnly.FromDateTime(expires.UtcDateTime);
            var left = expiryDay.DayNumber - today.DayNumber;
            if (left <= DomainReport.CertificateWarnDays && site.CertificateAlerted != expiryDay)
            {
                alert = new(domain, left < 0 ? $"Certificate on {domain} has run out" : $"Certificate on {domain} runs out soon", CertificateText(left), Problem: true);
                updated = updated with { CertificateAlerted = expiryDay };
            }
        }
        return (updated, alert);
    }

    /// <summary>Whether the site counts as down: two failed visits in a row.</summary>
    public static bool IsDown(WatchedSite site) => site.Failures >= FailuresForDown;

    /// <summary>Share of visits in the last 30 days that found the site up, or null before the first visit.</summary>
    public static double? Percent(WatchedSite site)
    {
        var checks = site.Days.Sum(d => d.Checks);
        return checks == 0 ? null : 100.0 * site.Days.Sum(d => d.Up) / checks;
    }

    public static string PercentText(WatchedSite site) => Percent(site) is { } percent
        ? (percent >= 99.95 ? "100" : percent.ToString(percent >= 90 ? "0.0" : "0", CultureInfo.InvariantCulture)) + "% up"
        : "";

    /// <summary>"Up, 420 ms", "Down since 09:15", "Not checked yet".</summary>
    public static string Status(WatchedSite? site, DateTimeOffset now)
    {
        if (site?.Last is not { } last)
            return "Not checked yet";
        if (IsDown(site))
            return site.Unseen ? $"Down at {When(last.At, now)}, first seen down {When(site.DownSince ?? last.At, now)}" : $"Down since {When(site.DownSince ?? last.At, now)}";
        if (!last.Up)
            return "Didn't answer once. Checking again.";
        return last.Milliseconds >= SlowMilliseconds
            ? "Up but slow, " + (last.Milliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s"
            : $"Up, {last.Milliseconds} ms";
    }

    /// <summary>Days left on the certificate, as a short note. Empty when there's plenty of time.</summary>
    public static string Certificate(WatchedSite? site, DateOnly today)
    {
        if (site?.Last?.CertificateExpires is not { } expires)
            return "";
        var left = DateOnly.FromDateTime(expires.UtcDateTime).DayNumber - today.DayNumber;
        return left > DomainReport.CertificateWarnDays ? $"Certificate fine for {left} days" : CertificateText(left);
    }

    public static bool CertificateProblem(WatchedSite? site, DateOnly today) =>
        site?.Last?.CertificateExpires is { } expires
        && DateOnly.FromDateTime(expires.UtcDateTime).DayNumber - today.DayNumber <= DomainReport.CertificateWarnDays;

    /// <summary>The certificate has run out already, so visitors get a warning now.</summary>
    public static bool CertificateExpired(WatchedSite? site, DateOnly today) =>
        site?.Last?.CertificateExpires is { } expires && DateOnly.FromDateTime(expires.UtcDateTime) < today;

    /// <summary>One line over the watched sites: what is wrong, or that all is well and when that was seen.</summary>
    /// <param name="offline">This PC had no internet at the last round, so nothing was found out.</param>
    public static (string Text, bool Problem) Summary(IReadOnlyCollection<WatchedSite?> sites, UptimeSettings settings, DateTimeOffset? lastRun, bool offline, DateOnly today)
    {
        if (sites.Count == 0)
            return ("Add a website to a client page, or watch one from the box above.", false);
        if (offline)
            return ("This PC is offline, so the sites weren't checked.", false);
        var off = settings.On ? "" : " The watch is off, so they are only checked when you click Check now.";
        if (!settings.On && lastRun is null)
            return ("The watch is off. Tick Watch sites and they are checked every 15 minutes while Ignis is open.", false);
        var down = sites.Count(s => s is not null && IsDown(s));
        var expired = sites.Count(s => CertificateExpired(s, today));
        var soon = sites.Count(s => CertificateProblem(s, today)) - expired;
        var wrong = string.Join(" ", new[]
        {
            down == 0 ? "" : down == 1 ? "1 site is down." : $"{down} sites are down.",
            expired == 0 ? "" : expired == 1 ? "1 certificate has run out." : $"{expired} certificates have run out.",
            soon == 0 ? "" : soon == 1 ? "1 certificate runs out soon." : $"{soon} certificates run out soon.",
        }.Where(w => w.Length > 0));
        return wrong.Length > 0 ? (wrong + off, true)
            : lastRun is { } last ? (string.Create(CultureInfo.InvariantCulture, $"All up. Last checked at {last:HH:mm}.") + off, false)
            : ("Checked every 15 minutes while Ignis is open.", false);
    }

    private static string CertificateText(int left) => left switch
    {
        < 0 => "The certificate has run out. Visitors get a security warning.",
        0 => "The certificate runs out today.",
        1 => "The certificate runs out tomorrow.",
        _ => $"The certificate runs out in {left} days.",
    };

    private static string When(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        return local.Date == now.ToLocalTime().Date
            ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("d MMMM HH:mm", CultureInfo.InvariantCulture);
    }

    private static string Duration(TimeSpan span)
    {
        if (span.TotalMinutes < 60)
            return Count((int)Math.Max(1, Math.Round(span.TotalMinutes)), "minute");
        if (span.TotalHours < 48)
            return Count((int)Math.Round(span.TotalHours), "hour");
        return Count((int)span.TotalDays, "day");
    }

    private static string Count(int n, string unit) => Wording.Count(n, unit);
}

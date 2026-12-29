using Webignite.Core.Clients;
using Webignite.Core.Web;

namespace Webignite.Services;

/// <summary>
/// Visits every watched site, records what it found and returns what needs announcing. The visit itself
/// is handed in (<see cref="SiteChecker.PingAsync"/> in the app), so tests can answer for a site.
/// </summary>
public sealed class UptimeWatch(
    Func<IReadOnlyList<Client>> clients,
    Func<UptimeSettings> settings,
    Action<UptimeSettings> save,
    Func<string, CancellationToken, Task<UptimePing>>? ping = null,
    TimeProvider? clock = null,
    Func<CancellationToken, Task<bool>>? online = null)
{
    private readonly Func<CancellationToken, Task<bool>> online = online ?? SiteChecker.OnlineAsync;
    private readonly Func<string, CancellationToken, Task<UptimePing>> ping = ping ?? SiteChecker.PingAsync;
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private bool running;

    public DateTimeOffset? LastRun { get; private set; }

    /// <summary>The last round found this PC without internet, so it says nothing about the sites.</summary>
    public bool WasOffline { get; private set; }

    /// <summary>The sites were looked at and what was found is saved, so a page showing them can show it.</summary>
    public event Action? Checked;

    public bool Running => running;

    public bool Due(DateTimeOffset now) => Uptime.Due(settings(), LastRun, now);

    public async Task<IReadOnlyList<UptimeAlert>> RunAsync(CancellationToken cancel = default)
    {
        if (running)
            return [];
        running = true;
        LastRun = clock.GetLocalNow();
        try
        {
            var domains = Uptime.Domains(clients(), settings());
            using var gate = new SemaphoreSlim(4);
            var pings = await Task.WhenAll(domains.Select(async d =>
            {
                await gate.WaitAsync(cancel);
                try
                {
                    return (d.Domain, Ping: await ping(d.Domain, cancel));
                }
                finally
                {
                    gate.Release();
                }
            }));

            // A site that didn't answer at all may be this PC's own internet: with none, what was found says nothing
            // about the sites, so it isn't counted against them or announced.
            WasOffline = false;
            if (pings.Any(p => p.Ping is { Up: false, Status: null }) && !await online(cancel))
            {
                pings = [.. pings.Where(p => p.Ping.Up || p.Ping.Status is not null)];
                WasOffline = pings.Length == 0;
            }

            // Read the settings again: a site may have been added or removed while the visits ran.
            var current = settings();
            var still = Uptime.Domains(clients(), current).Select(d => d.Domain).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var sites = current.Sites.Where(s => still.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);
            var alerts = new List<UptimeAlert>();
            var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
            foreach (var (domain, result) in pings.Where(p => still.Contains(p.Domain)))
            {
                var (site, alert) = Uptime.Record(sites.GetValueOrDefault(domain), domain, result, today);
                sites[domain] = site;
                if (alert is not null)
                    alerts.Add(alert);
            }
            save(current with { Sites = sites });
            Checked?.Invoke();
            return alerts;
        }
        finally
        {
            running = false;
        }
    }
}

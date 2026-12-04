using Webignite.Core.Documents;
using Webignite.Data;
using Webignite.Xero;

namespace Webignite.Services;

/// <summary>
/// Reads payments and statuses from Xero for every open invoice and quote, saves what changed, ticks off
/// "chase" to-dos for invoices that are now paid, and returns payments to announce. Xero isn't changed. Each
/// company's are read from its own Xero organisation (<paramref name="xeroFor"/>, by company id; null for the one
/// connected in Settings).
/// </summary>
public sealed class PaymentWatch(LocalStore store, Func<string?, XeroApi?> xeroFor, TimeProvider? clock = null)
{
    /// <summary>One Xero organisation for everything.</summary>
    public PaymentWatch(LocalStore store, Func<XeroApi?> xero, TimeProvider? clock = null) : this(store, _ => xero(), clock)
    {
    }

    public static readonly TimeSpan Every = TimeSpan.FromMinutes(30);

    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private bool running;

    /// <summary>When Xero was last read successfully.</summary>
    public DateTimeOffset? LastRun { get; private set; }

    public DateTimeOffset? LastTry { get; private set; }

    public bool Due(DateTimeOffset now) => LastTry is not { } last || now - last >= Every;

    /// <summary>Returns the payments that came in, or a problem to show when asked by hand.</summary>
    public async Task<(IReadOnlyList<PaymentNews> News, string? Problem)> RunAsync(CancellationToken cancel = default)
    {
        if (running)
            return ([], null);
        if (xeroFor(null) is null)
            return ([], "Connect Xero in Settings first.");
        running = true;
        LastTry = clock.GetLocalNow();
        try
        {
            var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            var open = store.List().Where(d => Receivables.NeedsChecking(d, today)).ToList();
            var news = new List<PaymentNews>();
            var problems = new List<string>();
            // Each organisation on its own, so one that can't be read doesn't stop the others.
            foreach (var group in open.Select(d => (Doc: d, Api: xeroFor(d.Document.CompanyId))).Where(x => x.Api is not null)
                         .GroupBy(x => x.Api!.TenantId, StringComparer.Ordinal))
            {
                var docs = group.Select(x => x.Doc).ToList();
                try
                {
                    var standings = new XeroStandings(group.First().Api!);
                    var invoices = await standings.InvoicesAsync(docs.Where(d => d.Document.Kind == DocumentKind.Invoice).Select(d => d.Xero.Id!), cancel);
                    var quotes = await standings.QuotesAsync(docs.Where(d => d.Document.Kind == DocumentKind.Quote).Select(d => d.Xero.Id!), cancel);
                    Apply(docs, invoices, quotes, news);
                }
                catch (Exception e) when (e is XeroException or HttpRequestException or TaskCanceledException or InvalidOperationException)
                {
                    problems.Add(e.Message);
                }
            }
            if (problems.Count > 0)
                return (news, "Couldn't read payments from Xero: " + string.Join(" ", problems.Distinct()));
            LastRun = clock.GetLocalNow();
            return (news, null);
        }
        finally
        {
            running = false;
        }
    }

    private void Apply(List<StoredDocument> open, IReadOnlyDictionary<string, XeroStanding> invoices, IReadOnlyDictionary<string, XeroStanding> quotes, List<PaymentNews> news)
    {
        var now = clock.GetUtcNow();
        foreach (var doc in open)
        {
            var found = doc.Document.Kind == DocumentKind.Invoice ? invoices : quotes;
            if (!found.TryGetValue(doc.Xero.Id!, out var standing))
                continue;
            // Applied to the document as it is now: it may have been changed while Xero was being read.
            StoredDocument? changed = null;
            PaymentNews? payment = null;
            store.Update(doc.Id, current =>
            {
                (changed, payment) = Receivables.Apply(current, standing, now);
                return changed;
            });
            if (changed is null)
                continue;
            if (payment is not null)
                news.Add(payment);
            if (changed.Settled is not null)
                store.TickOffChasing(changed.Id, now);
        }
    }
}

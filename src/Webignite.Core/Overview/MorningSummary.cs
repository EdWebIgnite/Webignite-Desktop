using System.Globalization;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Core.Renewals;
using Webignite.Core.Web;

namespace Webignite.Core.Overview;

/// <summary>Which page a summary line opens.</summary>
public enum SummaryTarget { Invoices, Approvals, Mail, Renewals, Money, Settings, Chase, Statement, Clients, SiteCheck }

/// <summary>One line of the morning summary. A problem shows in red; the rest are plain.</summary>
public sealed record SummaryLine(string Text, SummaryTarget Target, bool Problem = false, MailSummary? Mail = null, ChaseItem? Chase = null, string? Customer = null, Client? Client = null)
{
    /// <summary>The company a statement is due from, when there are companies.</summary>
    public string? CompanyId { get; init; }

    /// <summary>
    /// What the line is about, the same from day to day while its words change ("7 days ago", then 8): a line
    /// dismissed from Needs you is remembered by this. Set where the line is made; otherwise worked out from what
    /// it carries, and last from its words with the numbers left out.
    /// </summary>
    public string Key
    {
        get => field ?? this switch
        {
            { Chase: { } chase } => $"chase:{chase.Stored.Id}:{chase.Kind}",
            { Mail: { From: { } from } } => $"mail:{from.Address.ToLowerInvariant()}",
            { Target: SummaryTarget.Statement, Customer: { } customer } => $"statement:{customer.ToLowerInvariant()}",
            { Client: { } client } => $"client:{client.Id}",
            _ => $"{Target}:{new string([.. Text.Where(c => !char.IsDigit(c))])}",
        };
        init;
    }
}

/// <summary>Everything the summary looks at, read by the app from the database.</summary>
public sealed record SummaryInput
{
    public required DateOnly Today { get; init; }
    public IReadOnlyList<StoredDocument> Documents { get; init; } = [];
    public IReadOnlyList<Renewal> Renewals { get; init; } = [];
    public IReadOnlyList<MoneyEntry> Entries { get; init; } = [];
    /// <summary>The currency <see cref="Entries"/> are in; null for the app's.</summary>
    public string? Currency { get; init; }
    public IReadOnlyList<MailSummary> Inbox { get; init; } = [];
    public IReadOnlyList<Client> Clients { get; init; } = [];
    public IReadOnlyCollection<string> OwnAddresses { get; init; } = [];
    public IReadOnlyDictionary<string, DateOnly> StatementsSent { get; init; } = new Dictionary<string, DateOnly>();
    /// <summary>The companies set up, by id with their names, for a customer who owes more than one.</summary>
    public IReadOnlyDictionary<string, string> CompanyNames { get; init; } = new Dictionary<string, string>();
    /// <summary>Watched websites, with what the last visits found.</summary>
    public IReadOnlyList<WatchedSite> Sites { get; init; } = [];
    public bool BackupsOn { get; init; } = true;
    public bool BackupOverdue { get; init; }

    /// <summary>A backup was tried and none has ever been made (<see cref="Webignite.Core.Backups.BackupRules.NeverWorked"/>).</summary>
    public bool BackupNeverWorked { get; init; }

    /// <summary>Said when sync with the other PC has stopped on this one for a while (<see cref="Webignite.Core.Sync.SyncTroubles.Line"/>); null while it works.</summary>
    public string? SyncStopped { get; init; }

    /// <summary>
    /// People whose mail needs no reply, by address, with the date of the newest mail of theirs that was waved off.
    /// A newer mail from them shows again.
    /// </summary>
    public IReadOnlyDictionary<string, DateTimeOffset> NoReplyNeeded { get; init; } = new Dictionary<string, DateTimeOffset>();

    /// <summary>Lines dismissed from Needs you, by <see cref="SummaryLine.Key"/>, with the day each was dismissed.</summary>
    public IReadOnlyDictionary<string, DateOnly> Dismissed { get; init; } = new Dictionary<string, DateOnly>();
}

/// <summary>
/// What needs Eddie today, in one place: money in, overdue invoices, things to approve, clients waiting on a
/// reply, renewals coming up and backups. Lines that need doing come first.
/// </summary>
public static class MorningSummary
{
    /// <summary>A client mail counts as waiting for this long; older ones are left to the inbox.</summary>
    public const int ReplyDays = 14;

    public const int RenewalDays = 14;
    private const int MaxChaseLines = 5;

    private static string Days(int days) => Wording.Days(days);

    public static IReadOnlyList<SummaryLine> Build(SummaryInput input)
    {
        var lines = new List<SummaryLine>();
        var today = input.Today;

        // First, as the other person can't reach this PC until it is put right.
        if (input.SyncStopped is { } stopped)
            lines.Add(new(stopped + " Open Settings, Account and sync.", SummaryTarget.Settings, Problem: true) { Key = "sync:stopped" });
        if (!input.BackupsOn)
            lines.Add(new("Backups are off. Choose a backup password in Settings.", SummaryTarget.Settings, Problem: true) { Key = "backups:off" });
        else if (input.BackupNeverWorked)
            lines.Add(new("No backup has worked yet. Settings, Backups says why.", SummaryTarget.Settings, Problem: true) { Key = "backups:never" });
        else if (input.BackupOverdue)
            lines.Add(new("The daily backup hasn't run for more than two days. Check Settings.", SummaryTarget.Settings, Problem: true) { Key = "backups:late" });

        foreach (var site in input.Sites.Where(Uptime.IsDown).OrderBy(s => s.DownSince))
        {
            var since = DateOnly.FromDateTime((site.DownSince ?? site.Last!.At).ToLocalTime().DateTime);
            lines.Add(new(since == today
                    ? $"{site.Domain} is down. It stopped answering at {(site.DownSince ?? site.Last!.At).ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)}."
                    : $"{site.Domain} has been down since {Day(since, today)}.",
                SummaryTarget.SiteCheck, Problem: true) { Key = $"site:{site.Domain}:down" });
        }
        foreach (var site in input.Sites.Where(s => !Uptime.IsDown(s) && Uptime.CertificateProblem(s, today)))
            lines.Add(new($"{site.Domain}: {Uptime.Certificate(site, today)}", SummaryTarget.SiteCheck, Problem: true) { Key = $"site:{site.Domain}:certificate" });

        var chases = Chasers.Find(input.Documents, today);
        var reminders = chases.Where(c => c.Kind == ChaseKind.Reminder).ToList();
        foreach (var chase in reminders.Take(MaxChaseLines))
        {
            var text = $"{chase.Number} for {chase.Customer} is {Days(chase.Days)} overdue ({Money.Show(chase.Stored, Receivables.Outstanding(chase.Stored))}{(chase.Stored.Xero.AmountPaid > 0 ? " still owed" : "")}).";
            lines.Add(chase.Due
                ? new(text, SummaryTarget.Chase, Problem: true, Chase: chase)
                : new($"{text} Reminder sent {Day(DateOnly.FromDateTime(chase.Stored.Delivery.Chased!.Value.ToLocalTime().DateTime), today)}.",
                    SummaryTarget.Invoices, Problem: true));
        }
        if (reminders.Count > MaxChaseLines)
            lines.Add(new($"{reminders.Count - MaxChaseLines} more overdue invoices.", SummaryTarget.Invoices, Problem: true));

        foreach (var renewal in input.Renewals.Where(r => RenewalRules.State(r, today) == RenewalState.Overdue).OrderBy(r => r.RenewsOn))
            lines.Add(new($"{renewal.Name} was due for renewal {On(renewal.RenewsOn, today)}.", SummaryTarget.Renewals, Problem: true) { Key = string.Create(CultureInfo.InvariantCulture, $"renewal:{renewal.Id}:{renewal.RenewsOn:yyyy-MM-dd}:late") });

        var approvals = Approvals.Waiting(input.Documents);
        var waiting = approvals.Count;
        if (waiting > 0)
            lines.Add(new(waiting == 1 ? "1 quote or invoice is waiting for your approval." : $"{waiting} quotes and invoices are waiting for your approval.",
                SummaryTarget.Approvals)
                // By the newest of them: dismissed, it stays away until another one comes in.
                { Key = string.Create(CultureInfo.InvariantCulture, $"approvals:{approvals.Max(w => w.Stored.Created).UtcTicks}") });

        // Client details Claude or ChatGPT suggested: nothing changed yet, so they wait for a yes.
        foreach (var client in input.Clients.Where(c => c.Suggested is { } s && ClientSuggestions.Changes(c, s).Count > 0).OrderBy(c => c.Suggested!.At))
        {
            var suggested = client.Suggested!;
            lines.Add(new(suggested.NewClient
                    ? $"{suggested.Who} added {client.Called} as a client. Check their details."
                    : $"{suggested.Who} suggested changes to the details of {client.Called}. Accept or turn them down on their page.",
                SummaryTarget.Clients, Client: client) { Key = $"client:{client.Id}:suggested:{suggested.At.UtcTicks}" });
        }

        foreach (var chase in chases.Where(c => c.Kind == ChaseKind.FollowUp).Take(MaxChaseLines))
            lines.Add(new($"{chase.Number} for {chase.Customer} was emailed {Days(chase.Days)} ago with no answer yet.", SummaryTarget.Chase, Chase: chase));

        if (Statements.IsStatementWeek(today))
        {
            var due = Statements.Due(input.Documents, input.StatementsSent, today, input.Clients);
            foreach (var one in due.Take(MaxChaseLines))
            {
                var with = one is { OneOfSeveral: true, CompanyId: { } id } && input.CompanyNames.GetValueOrDefault(id) is { } company ? $" with {company}" : "";
                lines.Add(new($"{one.Customer} has {one.OpenShown} open{with}. Send this month's statement.", SummaryTarget.Statement, Customer: one.Customer)
                {
                    Key = $"statement:{one.Customer.ToLowerInvariant()}:{today:yyyy-MM}" + (one.OneOfSeveral ? ":" + one.CompanyId : ""),
                    CompanyId = one.CompanyId,
                });
            }
            if (due.Count > MaxChaseLines)
                lines.Add(new($"{due.Count - MaxChaseLines} more clients are due a statement. Open a client to draft theirs.", SummaryTarget.Clients) { Key = string.Create(CultureInfo.InvariantCulture, $"statement:more:{today:yyyy-MM}") });
        }

        lines.AddRange(WaitingOnReply(input));

        foreach (var (client, days) in Onboarding.Stalled(input.Clients, today).Take(MaxChaseLines))
        {
            var outstanding = Onboarding.Outstanding(client);
            var list = string.Join(", ", outstanding.Take(3).Select(w => Onboarding.Plain(w).ToLowerInvariant())) + (outstanding.Count > 3 ? $", and {outstanding.Count - 3} more" : "");
            lines.Add(new($"Nothing in from {client.Name} for {Days(days)}. Still waiting on {list}.", SummaryTarget.Clients, Client: client)
                // By the day something last came in: dismissed, it stays away until something has come and it goes quiet again.
                { Key = string.Create(CultureInfo.InvariantCulture, $"client:{client.Id}:quiet:{today.AddDays(-days):yyyy-MM-dd}") });
        }

        foreach (var renewal in input.Renewals.Where(r => r.RenewsOn >= today && r.RenewsOn <= today.AddDays(RenewalDays)).OrderBy(r => r.RenewsOn))
        {
            var who = renewal.ClientName is { Length: > 0 } client ? $" for {client}" : "";
            lines.Add(new($"{renewal.Name}{who} renews {On(renewal.RenewsOn, today)}.", SummaryTarget.Renewals) { Key = string.Create(CultureInfo.InvariantCulture, $"renewal:{renewal.Id}:{renewal.RenewsOn:yyyy-MM-dd}") });
        }

        var received = Trends.ReceivedThisMonth(input.Entries, today);
        if (received > 0)
            lines.Add(new($"{Money.Show(received, input.Currency)} has come in so far in {today.ToString("MMMM", CultureInfo.InvariantCulture)}.", SummaryTarget.Money)
                { Key = string.Create(CultureInfo.InvariantCulture, $"received:{today:yyyy-MM}") });

        return [.. lines.Where(line => !IsDismissed(input.Dismissed, line, today))];
    }

    /// <summary>How long a dismissed problem (an overdue invoice, a site down, backups off) stays away before it is said again.</summary>
    public const int ProblemQuietDays = 7;

    /// <summary>
    /// Whether a line was dismissed from Needs you. Anything else stays away for good: a client who never answers
    /// a quote needn't be chased. A problem comes back after <see cref="ProblemQuietDays"/> days if it is still there.
    /// </summary>
    public static bool IsDismissed(IReadOnlyDictionary<string, DateOnly> dismissed, SummaryLine line, DateOnly today) =>
        dismissed.TryGetValue(line.Key, out var on) && (!line.Problem || today.DayNumber - on.DayNumber < ProblemQuietDays);

    /// <summary>The dismissals with this line added. Ones over a year old are forgotten, so the list stays short.</summary>
    public static IReadOnlyDictionary<string, DateOnly> Dismiss(IReadOnlyDictionary<string, DateOnly> dismissed, SummaryLine line, DateOnly today)
    {
        var list = dismissed.Where(d => today.DayNumber - d.Value.DayNumber < 400).ToDictionary(d => d.Key, d => d.Value);
        list[line.Key] = today;
        return list;
    }

    /// <summary>Undo: the line shows again.</summary>
    public static IReadOnlyDictionary<string, DateOnly> PutBack(IReadOnlyDictionary<string, DateOnly> dismissed, SummaryLine line) =>
        dismissed.Where(d => d.Key != line.Key).ToDictionary(d => d.Key, d => d.Value);

    /// <summary>
    /// Mail from clients in the last two weeks that hasn't been answered, one line per person, newest first.
    /// A sender counts as a client when the address matches the client's email, or its own domain.
    /// </summary>
    public static IReadOnlyList<SummaryLine> WaitingOnReply(SummaryInput input)
    {
        var since = input.Today.AddDays(-ReplyDays);
        var own = new HashSet<string>(input.OwnAddresses, StringComparer.OrdinalIgnoreCase);
        var lines = new List<SummaryLine>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mail in input.Inbox.Where(m => !m.Answered && m.From is not null && DateOnly.FromDateTime(m.Date.LocalDateTime) >= since)
                     .OrderByDescending(m => m.Date))
        {
            var from = mail.From!;
            if (own.Contains(from.Address) || !seen.Add(from.Address) || ClientFor(from.Address, input.Clients) is not { } client)
                continue;
            if (NeedsNoReply(input.NoReplyNeeded, mail))
                continue;
            var who = string.Equals(from.Display, client.Name, StringComparison.OrdinalIgnoreCase) ? client.Name : $"{from.Display} ({client.Name})";
            lines.Add(new($"{who} is waiting on a reply since {Day(DateOnly.FromDateTime(mail.Date.LocalDateTime), input.Today)}: {mail.Subject}",
                SummaryTarget.Mail, Mail: mail));
        }
        return lines;
    }

    /// <summary>Whether a mail was waved off as needing no reply, it or a newer one from the same person.</summary>
    public static bool NeedsNoReply(IReadOnlyDictionary<string, DateTimeOffset> waved, MailSummary mail) =>
        mail.From is { } from && waved.TryGetValue(from.Address.ToLowerInvariant(), out var upTo) && mail.Date <= upTo;

    /// <summary>
    /// The list after waving off a mail as needing no reply: up to its date for that person. People waved off long
    /// enough ago that their mail wouldn't show anyway are forgotten, so the list stays short.
    /// </summary>
    public static IReadOnlyDictionary<string, DateTimeOffset> NoReply(IReadOnlyDictionary<string, DateTimeOffset> waved, MailSummary mail, DateOnly today)
    {
        var keep = today.AddDays(-ReplyDays - 1).ToDateTime(TimeOnly.MinValue);
        var list = waved.Where(w => w.Value.Date >= keep).ToDictionary(w => w.Key, w => w.Value);
        if (mail.From is { } from)
        {
            var key = from.Address.ToLowerInvariant();
            list[key] = list.TryGetValue(key, out var before) && before > mail.Date ? before : mail.Date;
        }
        return list;
    }

    /// <summary>Undo: the person's mail shows again as waiting.</summary>
    public static IReadOnlyDictionary<string, DateTimeOffset> ReplyNeeded(IReadOnlyDictionary<string, DateTimeOffset> waved, MailSummary mail) =>
        mail.From is { } from ? waved.Where(w => !string.Equals(w.Key, from.Address, StringComparison.OrdinalIgnoreCase)).ToDictionary(w => w.Key, w => w.Value) : waved;

    public static Client? ClientFor(string address, IEnumerable<Client> clients) => ClientMail.For(clients, address);

    /// <summary>"today", "yesterday", "tomorrow", a weekday within a week, otherwise "3 November".</summary>
    public static string Day(DateOnly day, DateOnly today) => (today.DayNumber - day.DayNumber) switch
    {
        0 => "today",
        1 => "yesterday",
        -1 => "tomorrow",
        > -7 and < 7 => day.ToString("dddd", CultureInfo.InvariantCulture),
        _ => day.ToString("d MMMM", CultureInfo.InvariantCulture),
    };

    /// <summary>The same with "on" where English wants it: "on Thursday", but "tomorrow".</summary>
    public static string On(DateOnly day, DateOnly today) =>
        Math.Abs(today.DayNumber - day.DayNumber) <= 1 ? Day(day, today) : "on " + Day(day, today);
}

using Webignite.Core.Documents;

namespace Webignite.Core.Tasks;

public sealed record TaskSettings
{
    /// <summary>Days a draft can sit unfinished before a reminder appears.</summary>
    public int StaleDraftDays { get; init; } = 3;
}

/// <summary>
/// Works out the to-dos that quotes and invoices call for, so nobody has to remember them: following up a quote,
/// chasing an overdue invoice and finishing a forgotten draft. When to chase is decided by <see cref="Chasers"/>
/// alone (a week after a quote was emailed, an invoice once overdue and then weekly), so the to-dos and the
/// morning summary always agree.
/// </summary>
public static class AutomaticTasks
{
    public static IReadOnlyList<TaskItem> Suggest(IEnumerable<StoredDocument> documents, IReadOnlySet<string> knownKeys,
        TaskSettings settings, DateOnly today, DateTimeOffset now)
    {
        var all = documents.ToList();
        var tasks = new List<TaskItem>();
        // One to-do per chase that is due. A reminder round counts up each time one is emailed, so the next
        // week's reminder is a new to-do, and the one before it was ticked off when the mail went.
        // One to-do per number and customer, even when the same invoice is here twice (read in from Xero and made here).
        var chased = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var chase in Chasers.Find(all, today).Where(c => c.Due))
        {
            var stored = chase.Stored;
            if (OwnInvoicing.NumberOf(stored) is { Length: > 0 } number && !chased.Add($"{chase.Kind}|{number}|{CustomerOf(stored)}"))
                continue;
            var customer = CustomerOf(stored);
            if (chase.Kind == ChaseKind.FollowUp)
                Add(stored, customer, $"{FollowUpKey}{stored.Id}", $"Follow up {chase.Number}{For(customer)}", today);
            else
                Add(stored, customer, $"{ReminderKey}{stored.Id}:{stored.Delivery.ChaseCount}",
                    $"Chase overdue {chase.Number}{For(customer)}, {Money.Show(stored, Receivables.Outstanding(stored))}", today);
        }
        foreach (var stored in all)
        {
            var doc = stored.Document;
            // The day it was made here, as today is (a draft made at 00:30 is that day's, not the day before in UTC).
            var created = DateOnly.FromDateTime(stored.Created.ToLocalTime().DateTime);
            if (stored.Status == DocumentStatus.Draft && created.AddDays(settings.StaleDraftDays) <= today)
                Add(stored, CustomerOf(stored), $"{StaleDraftKey}{stored.Id}",
                    $"Finish the draft {(doc.Kind == DocumentKind.Quote ? "quote" : "invoice")}{For(CustomerOf(stored))}", today);
        }
        return tasks;

        void Add(StoredDocument stored, string? customer, string key, string title, DateOnly due)
        {
            if (knownKeys.Contains(key))
                return;
            tasks.Add(new TaskItem
            {
                Id = TaskItem.NewId(),
                Title = title,
                Due = due,
                Source = TaskSource.Auto,
                DocumentId = stored.Id,
                Customer = customer,
                AutoKey = key,
                Created = now,
            });
        }
    }

    /// <summary>
    /// The automatic to-dos whose reason has gone, to tick off: a chase or follow-up for something paid, accepted,
    /// voided or deleted since, however that happened, and "Finish the draft" once it is finished or thrown away.
    /// </summary>
    public static IReadOnlyList<TaskItem> Over(IEnumerable<TaskItem> tasks, IEnumerable<StoredDocument> documents)
    {
        var byId = documents.ToDictionary(d => d.Id, StringComparer.Ordinal);
        return [.. tasks.Where(t => !t.Done && t.DocumentId is not null && t.AutoKey is not null && Gone(t, byId.GetValueOrDefault(t.DocumentId)))];

        static bool Gone(TaskItem task, StoredDocument? document) =>
            IsChase(task) ? document is null || document.Settled is not null
            : task.AutoKey!.StartsWith(StaleDraftKey, StringComparison.Ordinal) && document?.Status != DocumentStatus.Draft;
    }

    public const string StaleDraftKey = "stale-draft:";
    public const string FollowUpKey = "quote-follow-up:";
    public const string ReminderKey = "invoice-overdue:";

    /// <summary>Whether a to-do is an automatic follow-up or reminder, ticked off when the mail goes or it's settled.</summary>
    public static bool IsChase(TaskItem task) => !task.Done && task.AutoKey is { } key
        && (key.StartsWith(FollowUpKey, StringComparison.Ordinal) || key.StartsWith(ReminderKey, StringComparison.Ordinal));

    private static string? CustomerOf(StoredDocument stored) =>
        string.IsNullOrWhiteSpace(stored.Document.Customer.Name) ? null : stored.Document.Customer.Name.Trim();

    private static string For(string? customer) => customer is null ? "" : $" for {customer}";
}

using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.People;
using Webignite.Core.Renewals;
using Webignite.Core.Retainers;
using Webignite.Core.Tasks;

namespace Webignite.Data;

/// <summary>
/// What the calendar calls for, applied: automatic to-dos, monthly costs, retainer and renewal drafts. The rules
/// (what is due, and when) are in Core; this saves what they say, each item exactly once.
/// </summary>
public sealed partial class LocalStore
{
    /// <summary>
    /// Adds the reminders that quotes and invoices call for, and ticks off the ones whose reason has gone (the invoice
    /// was paid, the draft finished). Returns how many were added.
    /// </summary>
    public int RaiseAutomaticTasks(TaskSettings settings, DateOnly today)
    {
        var documents = List();
        foreach (var over in AutomaticTasks.Over(ListTasks(), documents))
            SaveTask(over with { Done = true, DoneAt = clock.GetUtcNow() });
        var added = AutomaticTasks.Suggest(documents, AutoTaskKeys(), settings, today, clock.GetUtcNow());
        foreach (var task in added)
            SaveTask(task);
        return added.Count;
    }

    /// <summary>Adds the expenses monthly items call for up to today. Returns how many were added.</summary>
    public int AddRecurringExpenses(DateOnly today)
    {
        var due = RecurringExpenses.Due(ListRecurring(), RecurringKeys(), today, clock.GetUtcNow(), CompanyBilling.Only(Companies())?.Id);
        foreach (var entry in due)
            SaveEntry(entry);
        return due.Count;
    }

    /// <summary>Every invoice the app has drafted by itself (retainer months, renewals), by key, with the draft it made.</summary>
    public IReadOnlyDictionary<string, string> DraftsMade()
    {
        using var command = Command("SELECT key, document_id FROM drafts_made");
        using var reader = command.ExecuteReader();
        var runs = new Dictionary<string, string>();
        while (reader.Read())
            runs[reader.GetString(0)] = reader.GetString(1);
        return runs;
    }

    /// <summary>
    /// Saves a draft the app made by itself, with its key, in one go: both land or neither does,
    /// so a deleted draft is never made again and a crash never makes two.
    /// </summary>
    // The same draft on both PCs (its id comes from its key): one made, or deleted, on the other PC already is left be.
    private StoredDocument? SaveAutomaticDraft(string key, Document invoice) => InOneGo(() =>
    {
        // Retainers and renewals name the client only; their VAT number and zero-rating come from the client.
        invoice = VatRules.ForClient(invoice, ClientDirectory.Find(ListClients(), invoice.Customer.Name));
        var id = StoredDocument.IdFor(key);
        var stored = Get(id) is null && GoneAt("document", id) is null ? Save(new StoredDocument { Id = id, Document = invoice }) : null;
        Run("INSERT INTO drafts_made (key, document_id) VALUES ($key, $id) ON CONFLICT DO NOTHING", ("$key", key), ("$id", id));
        return stored;
    });

    private CompanySettings Companies() => GetSetting<CompanySettings>("companies") ?? new CompanySettings();

    /// <summary>The company a client's quote, invoice or money belongs to when nobody picked one (<see cref="CompanyBilling.For"/>).</summary>
    public Company? CompanyFor(string? client, string? known = null) => CompanyLookup()(client, known);

    /// <summary>The same for many clients: what it goes by is read once.</summary>
    public Func<string?, string?, Company?> CompanyLookup()
    {
        if (Companies() is not { Companies.Count: > 0 } companies)
            return (_, _) => null;
        var (documents, clients) = (List(), ListClients());
        return (client, known) => CompanyBilling.For(companies, documents, ClientNames.All(clients, client ?? ""), known);
    }

    /// <summary>
    /// Drafts the invoices retainers call for up to today. They are drafts on this PC only;
    /// nothing goes to Xero until a person sends it. Returns how many were drafted.
    /// </summary>
    public int DraftRetainerInvoices(DocumentSettings settings, DateOnly today)
    {
        var due = RetainerSchedule.Due(ListRetainers(), DraftsMade().Keys.ToHashSet(), settings, today, client => CompanyFor(client));
        foreach (var (key, invoice) in due)
            SaveAutomaticDraft(key, invoice);
        return due.Count;
    }

    /// <summary>
    /// The invoices retainers would draft for these months, as they would be saved: from the company that bills the
    /// client, with its currency and VAT. Nothing is saved.
    /// </summary>
    public IReadOnlyList<Document> RetainerInvoices(IReadOnlyList<(Retainer Retainer, DateOnly Month)> turns, DocumentSettings settings)
    {
        if (turns.Count == 0)
            return [];
        var clients = ListClients();
        var companies = Companies();
        var known = companies.Companies.Count > 0 ? List() : [];
        return [.. turns.Select(t => VatRules.ForClient(
            RetainerSchedule.InvoiceFor(t.Retainer, t.Month, settings,
                companies.Companies.Count > 0 ? CompanyBilling.For(companies, known, ClientNames.All(clients, t.Retainer.ClientName), null) : null),
            ClientDirectory.Find(clients, t.Retainer.ClientName)))];
    }

    /// <summary>
    /// Drafts a retainer's next invoice today, ahead of its day (Send now), so it isn't drafted again on that day.
    /// Null, with nothing changed, when the next one is no longer <paramref name="month"/>'s, e.g. drafted on another page meanwhile.
    /// </summary>
    public StoredDocument? DraftRetainerNow(string retainerId, DateOnly month, DocumentSettings settings, DateOnly today) => InOneGo(() =>
    {
        if (GetRetainer(retainerId) is not { } retainer || RetainerSchedule.Next(retainer, DraftsMade().Keys.ToHashSet(), today) is not { } next || next.Month != month)
            return null;
        // Dated today on the retainer too, so the diary and the other PC have it on the day it went.
        var moved = SaveRetainer(RetainerSchedule.Move(retainer, month, today));
        return SaveAutomaticDraft(RetainerSchedule.Key(moved, month), RetainerInvoices([(moved, month)], settings)[0]);
    });

    /// <summary>
    /// Adds renewal reminders to the to-do list and drafts invoices for renewals clients pay for,
    /// once each is inside its reminder window. Returns how many of each were added.
    /// </summary>
    public (int Reminders, int Invoices) RaiseRenewals(DocumentSettings settings, DateOnly today)
    {
        var renewals = ListRenewals();
        var reminders = RenewalRules.Reminders(renewals, AutoTaskKeys(), today, clock.GetUtcNow());
        foreach (var task in reminders)
            SaveTask(task);
        var invoices = RenewalRules.InvoicesDue(renewals, DraftsMade().Keys.ToHashSet(), settings, today, r => CompanyFor(r.ClientName, r.CompanyId));
        foreach (var (key, invoice) in invoices)
            SaveAutomaticDraft(key, invoice);
        return (reminders.Count, invoices.Count);
    }

    /// <summary>
    /// Marks a renewal done: moves it to the next date and adds what it cost under Money, in one go, so a crash
    /// in between can't add the cost without moving the date (and add it again next time). Returns both, for
    /// <see cref="UndoRenewed"/>. The cost is for the renewal's company, or else <paramref name="companyId"/>.
    /// </summary>
    public (Renewal Next, MoneyEntry? Expense) MarkRenewed(Renewal renewal, DateOnly paidOn, string? companyId = null) => InOneGo(() =>
    {
        var (next, expense) = RenewalRules.Renewed(renewal, paidOn, clock.GetUtcNow(), companyId);
        if (expense is not null)
            SaveEntry(expense);
        return (SaveRenewal(next), expense);
    });

    /// <summary>Takes a change to a renewal back: what the change set, where it still is so. Anything changed on it since stays.</summary>
    public void UndoRenewalChange(Renewal before, Renewal after) => InOneGo(() =>
    {
        if (ListRenewals().FirstOrDefault(r => r.Id == before.Id) is { } now)
            SaveRenewal(RenewalRules.TakeBack(now, before, after));
        return true;
    });

    /// <summary>Takes a Renewed back: its date as it was, and what it cost off Money again. Anything else changed on it since stays.</summary>
    public void UndoRenewed(Renewal before, MoneyEntry? expense) => InOneGo(() =>
    {
        if (ListRenewals().FirstOrDefault(r => r.Id == before.Id) is { } now)
            SaveRenewal(now with { RenewsOn = before.RenewsOn, OnDay = before.OnDay });
        if (expense is not null)
            DeleteEntry(expense.Id);
        return true;
    });
}

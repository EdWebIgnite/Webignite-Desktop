using System.Globalization;

namespace Webignite.Core.Documents;

/// <summary>One unpaid invoice on a statement, as Xero has it.</summary>
public sealed record StatementLine(string Number, DateOnly? Date, DateOnly? Due, decimal Total, decimal AmountDue, string? Reference);

/// <summary>
/// One statement that is due: the customer, the company it comes from (null with no companies set up), what is open, and
/// whether the customer also owes another company, so the line has to say which.
/// </summary>
public sealed record StatementDue(string Customer, string? CompanyId, decimal Open, string OpenShown, bool OneOfSeveral);

/// <summary>Which clients get a statement this month, and what goes in it.</summary>
public static class Statements
{
    /// <summary>Statements are offered in the first week of the month.</summary>
    public const int OfferDays = 7;

    public static bool IsStatementWeek(DateOnly today) => today.Day <= OfferDays;

    /// <summary>
    /// Customers with invoices in Xero that still have money owing, who haven't had a statement this month.
    /// The amounts here are from this PC; the statement itself is built from Xero when it's drafted.
    /// </summary>
    /// <remarks>A statement comes from one company, so a customer owing two has two, each offered until it was sent.</remarks>
    /// <param name="clients">The clients, so invoices made out to a client's old name go on their statement.</param>
    public static IReadOnlyList<StatementDue> Due(IEnumerable<StoredDocument> documents, IReadOnlyDictionary<string, DateOnly> sent, DateOnly today,
        IReadOnlyCollection<Clients.Client>? clients = null)
    {
        var all = documents.ToList();
        var due = new List<StatementDue>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in all.Where(IsOwed).Select(d => d.Document.Customer.Name.Trim()))
        {
            var names = Clients.ClientNames.All(clients ?? [], name);
            if (done.Add(Key(names[0])))
                due.AddRange(ForOne(names, all, sent, today));
        }
        return [.. due.OrderByDescending(d => d.Open)];
    }

    /// <summary>One customer's statements still to go this month, the company they are usually billed by first.</summary>
    /// <param name="names">What the customer goes by, the name now first (<see cref="Clients.ClientNames.All"/>).</param>
    public static IReadOnlyList<StatementDue> ForOne(IReadOnlyList<string> names, IEnumerable<StoredDocument> documents, IReadOnlyDictionary<string, DateOnly> sent, DateOnly today)
    {
        var all = documents as IReadOnlyCollection<StoredDocument> ?? [.. documents];
        var keys = names.Select(Key).ToHashSet(StringComparer.Ordinal);
        var main = CompanyBilling.ForCustomer(all, names);
        // What names no company goes on the usual company's statement.
        var groups = all.Where(d => IsOwed(d) && keys.Contains(Key(d.Document.Customer.Name))).GroupBy(d => d.Document.CompanyId ?? main ?? "").ToList();
        return [.. groups.OrderBy(g => g.Key == (main ?? "") ? 0 : 1)
            .Where(g => !WasSent(names, g.Key.Length == 0 ? null : g.Key, groups.Count > 1, sent, today))
            .Select(g => new StatementDue(names[0].Trim(), g.Key.Length == 0 ? null : g.Key, g.Sum(Receivables.Outstanding), Money.ShowSum(g, Receivables.Outstanding), groups.Count > 1))];
    }

    private static bool IsOwed(StoredDocument d) => (d.Xero.Id is not null || d.Own is not null) && Receivables.Outstanding(d) > 0;

    // Sent this month, under any of their names. One noted without its company (from before each company had its own)
    // counts while they owe only one company.
    private static bool WasSent(IReadOnlyList<string> names, string? companyId, bool several, IReadOnlyDictionary<string, DateOnly> sent, DateOnly today)
    {
        var monthStart = Dates.MonthStart(today);
        bool Sent(string key) => sent.TryGetValue(key, out var last) && last >= monthStart;
        return names.Any(n => Sent(SentKey(n, companyId)) || !several && Sent(Key(n)));
    }

    /// <summary>How a statement sent is remembered: by the customer, and the company it came from when there is one.</summary>
    public static string SentKey(string customer, string? companyId) => Key(customer) + (companyId is null ? "" : "|" + companyId);

    /// <summary>
    /// The customer's unpaid invoices made final in Webignite, as statement lines: what is still due after the
    /// payments and credit notes recorded here.
    /// </summary>
    /// <remarks>
    /// With a company, only that company's invoices, as the statement goes out in its name; those with none go on the
    /// one from the company that usually bills them.
    /// </remarks>
    public static IReadOnlyList<StatementLine> OwnLines(string customer, IEnumerable<StoredDocument> documents, string? companyId = null) => OwnLines([customer], documents, companyId);

    /// <summary>The same for a client who goes by several names (<see cref="Clients.ClientNames.All"/>).</summary>
    public static IReadOnlyList<StatementLine> OwnLines(IReadOnlyList<string> names, IEnumerable<StoredDocument> documents, string? companyId = null)
    {
        var keys = names.Select(Key).ToHashSet(StringComparer.Ordinal);
        var all = documents as IReadOnlyCollection<StoredDocument> ?? [.. documents];
        var main = CompanyBilling.ForCustomer(all, names);
        return [.. all
            .Where(d => d.Own is { Voided: null } && d.Document.Kind == DocumentKind.Invoice && keys.Contains(Key(d.Document.Customer.Name)) && OwnInvoicing.Due(d) > 0
                && (companyId is null || (d.Document.CompanyId ?? main ?? companyId) == companyId))
            .Select(d => new StatementLine(OwnInvoicing.NumberOf(d) ?? "", d.Document.Date, d.Document.DueOrExpiryDate, d.Document.Total ?? 0, OwnInvoicing.Due(d), d.Document.Reference))];
    }

    /// <summary>
    /// What a client owes in Xero as last read from there, for a statement made while Xero can't be asked: "R 1 200.00 on 2
    /// invoices in Xero". Null when nothing is.
    /// </summary>
    public static string? OwedInXero(IReadOnlyList<string> names, IEnumerable<StoredDocument> documents, string? companyId = null)
    {
        var keys = names.Select(Key).ToHashSet(StringComparer.Ordinal);
        var all = documents as IReadOnlyCollection<StoredDocument> ?? [.. documents];
        var main = CompanyBilling.ForCustomer(all, names);
        var owed = all.Where(d => d.Own is null && d.Xero.Id is not null && d.Document.Kind == DocumentKind.Invoice && keys.Contains(Key(d.Document.Customer.Name))
            && Receivables.Outstanding(d) > 0 && (companyId is null || (d.Document.CompanyId ?? main ?? companyId) == companyId)).ToList();
        return owed.Count == 0 ? null : $"{Money.ShowSum(owed, Receivables.Outstanding)} on {(owed.Count == 1 ? "an invoice" : $"{owed.Count} invoices")} in Xero";
    }

    /// <summary>
    /// The lines of one statement: what is owed on invoices made here, then Xero's own, each invoice once. One taken over
    /// from Xero that Xero still has as approved is counted here, where its payments are recorded now.
    /// </summary>
    public static IReadOnlyList<StatementLine> Together(IReadOnlyList<StatementLine> own, IEnumerable<StatementLine> fromXero, IEnumerable<StoredDocument>? documents = null)
    {
        var here = own.Select(l => l.Number)
            .Concat((documents ?? []).Where(d => d.Own is not null && d.Document.Kind == DocumentKind.Invoice).Select(OwnInvoicing.NumberOf).OfType<string>())
            .Select(n => n.Trim()).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. own, .. fromXero.Where(l => !here.Contains(l.Number.Trim()))];
    }

    /// <summary>How a customer is remembered in the "statements sent" list.</summary>
    public static string Key(string customer) => Clients.ClientDirectory.Key(customer);

    /// <summary>The invoices as text for the mail, oldest first, with how late each one is.</summary>
    public static string Lines(IEnumerable<StatementLine> lines, DateOnly today, string? currency = null)
    {
        var text = new List<string>();
        foreach (var line in lines.Where(l => l.AmountDue > 0).OrderBy(l => l.Date))
        {
            var parts = new List<string> { line.Number };
            if (line.Date is { } date)
                parts.Add(date.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
            if (line.Reference is { Length: > 0 } reference)
                parts.Add(reference);
            var late = line.Due is { } due && due < today ? $", {Days(today.DayNumber - due.DayNumber)} overdue"
                : line.Due is { } d ? $", due {d.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}" : "";
            text.Add($"- {string.Join(", ", parts)}: {Money.Show(line.AmountDue, currency)}{late}");
        }
        return string.Join("\n", text);
    }

    /// <summary>The statement's lines, with a closing line for credit the client has with us (<see cref="ClientCredit"/>), when any.</summary>
    public static string WithCredit(string lines, decimal credit, string? currency = null) =>
        credit <= 0 ? lines
        : lines + (lines.Length > 0 ? "\n\n" : "") + $"You also have {Money.Show(credit, currency)} credit with us from paying more than was owed. It will be taken off your next invoice.";

    private static string Days(int days) => Wording.Days(days);

    /// <summary>The contact to build a statement for: one already linked to Xero on a client or invoice, if any.</summary>
    public static string? ContactIdFor(string customer, IEnumerable<StoredDocument> documents, IEnumerable<Clients.Client> clients)
    {
        var key = Key(customer);
        return clients.FirstOrDefault(c => Key(c.Name) == key && c.XeroContactId is { Length: > 0 })?.XeroContactId
            ?? documents.Where(d => Key(d.Document.Customer.Name) == key && d.Xero.ContactId is { Length: > 0 })
                .OrderByDescending(d => d.Updated).FirstOrDefault()?.Xero.ContactId;
    }

    /// <summary>Remembers that a customer had their statement, so it isn't offered again this month.</summary>
    public static IReadOnlyDictionary<string, DateOnly> MarkSent(IReadOnlyDictionary<string, DateOnly> sent, string customer, DateOnly today, string? companyId = null)
    {
        var copy = new Dictionary<string, DateOnly>(sent) { [SentKey(customer, companyId)] = today };
        // Nothing older than a year matters any more.
        foreach (var old in copy.Where(p => p.Value < today.AddYears(-1)).Select(p => p.Key).ToList())
            copy.Remove(old);
        return copy;
    }

    public static decimal TotalDue(IEnumerable<StatementLine> lines) => lines.Sum(l => Math.Max(0, l.AmountDue));
}

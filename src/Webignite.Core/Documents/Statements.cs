using System.Globalization;

namespace Webignite.Core.Documents;

/// <summary>One unpaid invoice on a statement, as Xero has it.</summary>
public sealed record StatementLine(string Number, DateOnly? Date, DateOnly? Due, decimal Total, decimal AmountDue, string? Reference);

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
    public static IReadOnlyList<(string Customer, decimal Open)> Due(IEnumerable<StoredDocument> documents, IReadOnlyDictionary<string, DateOnly> sent, DateOnly today)
    {
        var monthStart = Dates.MonthStart(today);
        return documents
            .Where(d => (d.Xero.Id is not null || d.Own is not null) && Receivables.Outstanding(d) > 0)
            .GroupBy(d => Key(d.Document.Customer.Name))
            .Where(g => !(sent.TryGetValue(g.Key, out var last) && last >= monthStart))
            .Select(g => (g.First().Document.Customer.Name.Trim(), g.Sum(Receivables.Outstanding)))
            .OrderByDescending(x => x.Item2)
            .ToList();
    }

    /// <summary>
    /// The customer's unpaid invoices made final in Webignite, as statement lines: what is still due after the
    /// payments and credit notes recorded here.
    /// </summary>
    /// <remarks>With a company, only that company's invoices (and those with none), as the statement goes out in its name.</remarks>
    public static IReadOnlyList<StatementLine> OwnLines(string customer, IEnumerable<StoredDocument> documents, string? companyId = null)
    {
        var key = Key(customer);
        return [.. documents
            .Where(d => d.Own is { Voided: null } && d.Document.Kind == DocumentKind.Invoice && Key(d.Document.Customer.Name) == key && OwnInvoicing.Due(d) > 0
                && (companyId is null || d.Document.CompanyId is null || d.Document.CompanyId == companyId))
            .Select(d => new StatementLine(OwnInvoicing.NumberOf(d) ?? "", d.Document.Date, d.Document.DueOrExpiryDate, d.Document.Total ?? 0, OwnInvoicing.Due(d), d.Document.Reference))];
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
    public static IReadOnlyDictionary<string, DateOnly> MarkSent(IReadOnlyDictionary<string, DateOnly> sent, string customer, DateOnly today)
    {
        var copy = new Dictionary<string, DateOnly>(sent) { [Key(customer)] = today };
        // Nothing older than a year matters any more.
        foreach (var old in copy.Where(p => p.Value < today.AddYears(-1)).Select(p => p.Key).ToList())
            copy.Remove(old);
        return copy;
    }

    public static decimal TotalDue(IEnumerable<StatementLine> lines) => lines.Sum(l => Math.Max(0, l.AmountDue));
}

using System.Globalization;
using Webignite.Core.Clients;
using Webignite.Core.Documents;

namespace Webignite.Core.Time;

/// <summary>
/// A draft invoice from a client's logged time over a period: a line per project (and one for time on no
/// project), hours to two decimals, priced so each line comes to exactly what the minutes are worth at the rate
/// that applies. Time with no rate can't be priced, so it is left out and said so. Time already billed on an invoice
/// that still stands is left out too, so nothing is billed twice.
/// </summary>
public static class TimeInvoice
{
    /// <summary>The lines for one month, and how much time had no rate and was left out.</summary>
    public static (IReadOnlyList<Line> Lines, int Unpriced) Lines(IEnumerable<TimeEntry> entries, Client client, DateOnly month) =>
        Lines(entries, client, Dates.MonthStart(month), Dates.MonthStart(month).AddMonths(1).AddDays(-1));

    /// <summary>The lines for the days from and to (both included), and how much time had no rate and was left out.</summary>
    public static (IReadOnlyList<Line> Lines, int Unpriced) Lines(IEnumerable<TimeEntry> entries, Client client, DateOnly from, DateOnly to)
    {
        var (lines, unpriced, _) = Build(entries, client, from, to);
        return (lines, unpriced);
    }

    /// <summary>
    /// Whether the entry is on an invoice that still stands: one that is still kept and hasn't been voided or deleted.
    /// </summary>
    public static bool Billed(TimeEntry entry, Func<string, StoredDocument?> find) =>
        entry.InvoiceId is { } id && find(id) is { } invoice
        && invoice.Own?.Voided is null && invoice.Settled?.As is not (Settlement.Voided or Settlement.Deleted);

    /// <summary>
    /// What to say when an entry is removed that is on an invoice still standing: "It is on INV-0042, which stays as it
    /// is." Empty when it isn't on one.
    /// </summary>
    public static string OnInvoice(TimeEntry entry, Func<string, StoredDocument?> find) =>
        Billed(entry, find) && find(entry.InvoiceId!) is { } invoice
            ? $"It is on {(OwnInvoicing.NumberOf(invoice) is { Length: > 0 } number ? number : "a draft invoice for " + invoice.Document.Customer.Name)}, which stays as it is." : "";

    /// <summary>The entries not yet billed on an invoice that still stands.</summary>
    public static IReadOnlyList<TimeEntry> Unbilled(IEnumerable<TimeEntry> entries, Func<string, StoredDocument?> find) =>
        [.. entries.Where(e => !Billed(e, find))];

    /// <summary>
    /// The draft invoice for the client's unbilled time from and to (both included), with the entries it bills so
    /// they can be marked. Null when nothing could be priced; <c>Unpriced</c> is then the minutes with no rate.
    /// <paramref name="company"/> is the one that bills the client, when known.
    /// </summary>
    public static (Document? Draft, IReadOnlyList<TimeEntry> Covers, int Unpriced) Bill(IEnumerable<TimeEntry> entries, Func<string, StoredDocument?> find,
        Client client, DateOnly from, DateOnly to, DocumentSettings settings, DateOnly today, People.Company? company = null)
    {
        var (lines, unpriced, covers) = Build(Unbilled(entries, find), client, from, to);
        if (lines.Count == 0)
            return (null, [], unpriced);
        var draft = DocumentDefaults.Complete(new Document
        {
            Kind = DocumentKind.Invoice,
            Origin = DocumentOrigin.New,
            Customer = VatRules.Stamp(new Customer { Name = client.Name, Email = client.Email }, client),
            Reference = "Time, " + Period(covers.Min(e => e.Date), covers.Max(e => e.Date), from, to),
            Lines = lines,
        }, settings, today, company);
        return (draft, covers, unpriced);
    }

    /// <summary>The entries marked as billed on the invoice, ready to save.</summary>
    public static IReadOnlyList<TimeEntry> Mark(IEnumerable<TimeEntry> entries, string invoiceId) => [.. entries.Select(e => e with { InvoiceId = invoiceId })];

    /// <summary>
    /// How the period reads on the invoice: the month ("November 2026") when the time is all in one month and that
    /// whole month was asked for, otherwise the first and last day with time ("3 Oct to 28 Nov 2026").
    /// </summary>
    public static string Period(DateOnly first, DateOnly last, DateOnly from, DateOnly to)
    {
        var month = Dates.MonthStart(first);
        if (month == Dates.MonthStart(last) && from == month && to == month.AddMonths(1).AddDays(-1))
            return month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        if (first == last)
            return first.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        var start = first.Year == last.Year ? first.ToString("d MMM", CultureInfo.InvariantCulture) : first.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        return start + " to " + last.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    }

    private static (List<Line> Lines, int Unpriced, List<TimeEntry> Covers) Build(IEnumerable<TimeEntry> entries, Client client, DateOnly from, DateOnly to)
    {
        var theirs = entries.Where(e => e.ClientId == client.Id && e.Date >= from && e.Date <= to && e.Minutes > 0).ToList();
        var lines = new List<Line>();
        var covers = new List<TimeEntry>();
        var unpriced = 0;
        foreach (var group in theirs.GroupBy(e => e.ProjectId).OrderBy(g => g.Key is null).ThenBy(g => ProjectName(client, g.Key)))
        {
            var minutes = group.Sum(e => e.Minutes);
            var project = group.Key is null ? null : client.Projects.FirstOrDefault(p => p.Id == group.Key);
            var rate = project?.HourlyRate ?? client.HourlyRate;
            if (rate is null)
            {
                unpriced += minutes;
                continue;
            }
            var what = project is null ? "Work" : project.Name;
            var period = Period(group.Min(e => e.Date), group.Max(e => e.Date), from, to);
            covers.AddRange(group);
            var hours = Math.Round(minutes / 60m, 2, MidpointRounding.AwayFromZero);
            lines.Add(new Line
            {
                Description = $"{what}, {period} ({TimeRules.Format(minutes)})",
                Quantity = hours,
                UnitPrice = PriceFor(hours, TimeRules.Value(minutes, rate.Value), rate.Value),
            });
        }
        return (lines, unpriced, covers);
    }

    /// <summary>The draft invoice for the client's time in one month, ready to open and check. Null when there is nothing to invoice.</summary>
    public static Document? Draft(IEnumerable<TimeEntry> entries, Client client, DateOnly month, DocumentSettings settings, DateOnly today) =>
        Bill(entries, _ => null, client, Dates.MonthStart(month), Dates.MonthStart(month).AddMonths(1).AddDays(-1), settings, today).Draft;

    /// <summary>
    /// The unit price (to four decimals, as Xero takes it) that makes the rounded hours come to exactly what the
    /// minutes are worth, so the invoice and the Time page agree: 3.92 h of 3 h 55 min at R 750 is R 2 937.50.
    /// When the rounded hours already come out right, it is simply the rate.
    /// </summary>
    public static decimal PriceFor(decimal hours, decimal worth, decimal rate)
    {
        if (hours <= 0 || Money.Cents(hours * rate) == worth)
            return rate;
        var price = Math.Round(worth / hours, 4, MidpointRounding.AwayFromZero);
        for (var step = 0; step < 100 && Money.Cents(hours * price) != worth; step++)
            price += Money.Cents(hours * price) < worth ? 0.0001m : -0.0001m;
        return price;
    }

    private static string ProjectName(Client client, string? id) => id is null ? "" : client.Projects.FirstOrDefault(p => p.Id == id)?.Name ?? "";
}

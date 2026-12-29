using Webignite.Core.Clients;
using Webignite.Core.Documents;

namespace Webignite.Core.Finance;

/// <summary>Money in and out for one calendar month.</summary>
public sealed record MonthTotals(int Year, int Month, decimal Received, decimal Expenses)
{
    public decimal LeftOver => Received - Expenses;
    public DateOnly First => new(Year, Month, 1);
}

public sealed record NamedTotal(string Name, decimal Amount);

/// <summary>One client's part of the money that came in: amount, percentage of the whole, and size next to the biggest.</summary>
public sealed record ClientShare(string Name, decimal Amount, string Percent, double OfBiggest);

public static class Ledger
{
    public static bool InMonth(DateOnly date, DateOnly month) => date.Year == month.Year && date.Month == month.Month;

    /// <summary>Totals for <paramref name="count"/> months ending with the month of <paramref name="last"/>, oldest first.</summary>
    public static IReadOnlyList<MonthTotals> Months(IEnumerable<MoneyEntry> entries, DateOnly last, int count)
    {
        var list = entries.ToList();
        var end = Dates.MonthStart(last);
        return Enumerable.Range(0, count)
            .Select(i => end.AddMonths(i - count + 1))
            .Select(m => new MonthTotals(m.Year, m.Month,
                Sum(list.Where(e => InMonth(e.Date, m)), EntryKind.Received),
                Sum(list.Where(e => InMonth(e.Date, m)), EntryKind.Expense)))
            .ToList();
    }

    /// <summary>
    /// "On average R 12 500.00 a month came in over the last 9 full months.", from monthly totals oldest first
    /// ending with this month. This month isn't full yet, and empty months don't count. Empty when there's nothing.
    /// </summary>
    public static string AverageReceived(IReadOnlyList<MonthTotals> months, string? currency = null)
    {
        var full = months.Take(months.Count - 1).Where(m => m.Received > 0 || m.Expenses > 0).ToList();
        return full.Count == 0 ? ""
            : $"On average {Webignite.Core.Documents.Money.Show(full.Average(m => m.Received), currency)} a month came in over the last {Wording.Count(full.Count, "full month")}.";
    }

    /// <summary>
    /// What came in, or what the business spent. Someone's own spend on a business card (<see cref="Cards.Personal"/>)
    /// isn't an expense: they pay it back. Credit held for a client isn't income, nor is paying it back an expense
    /// (<see cref="ClientCredit"/>): it was theirs all along.
    /// </summary>
    public static decimal Sum(IEnumerable<MoneyEntry> entries, EntryKind kind) =>
        entries.Where(e => e.Kind == kind && !IsPersonal(e) && !e.ClientCredit).Sum(e => e.Amount);

    public static bool IsPersonal(MoneyEntry entry) => entry.Kind == EntryKind.Expense && entry.Category == Cards.Personal;

    /// <summary>"R 120.00 of personal spending isn't counted, as it gets paid back." Empty when there is none.</summary>
    public static string PersonalLine(IEnumerable<MoneyEntry> entries, string? currency = null) =>
        entries.Where(IsPersonal).Sum(e => e.Amount) is > 0 and var personal
            ? $"{Money.Show(personal, currency)} of personal spending isn't counted, as it gets paid back." : "";

    /// <summary>"R 200.00 held as credit for clients isn't counted, as it is owed to them." Empty when there is none.</summary>
    public static string CreditLine(IEnumerable<MoneyEntry> entries, string? currency = null)
    {
        var credits = entries.Where(e => e.ClientCredit).ToList();
        var kept = credits.Where(e => e.Kind == EntryKind.Received).Sum(e => e.Amount);
        var back = credits.Where(e => e.Kind == EntryKind.Expense).Sum(e => e.Amount);
        return (kept, back) switch
        {
            ( > 0, > 0) => $"{Money.Show(kept, currency)} kept as credit for clients and {Money.Show(back, currency)} of credit paid back aren't counted, as it is their money.",
            ( > 0, _) => $"{Money.Show(kept, currency)} held as credit for clients isn't counted, as it is owed to them.",
            (_, > 0) => $"{Money.Show(back, currency)} of credit paid back to clients isn't counted, as it was theirs.",
            _ => "",
        };
    }

    /// <summary>Who paid the most between two dates, biggest first. Names are grouped the same way clients are matched.</summary>
    public static IReadOnlyList<NamedTotal> TopPayers(IEnumerable<MoneyEntry> entries, DateOnly from, DateOnly to, int take = 10) =>
        entries
            .Where(e => e.Kind == EntryKind.Received && !e.ClientCredit && e.Date >= from && e.Date <= to)
            .GroupBy(e => ClientDirectory.Key(e.Party))
            .Select(g => new NamedTotal(g.Key.Length == 0 ? "Not said" : g.First().Party!.Trim(), g.Sum(e => e.Amount)))
            .OrderByDescending(t => t.Amount)
            .Take(take)
            .ToList();

    /// <summary>
    /// What each client brought in between two dates, biggest first, every client: the amount, its part of the
    /// whole as a percentage ("38%"), and how it compares to the biggest (0 to 1) for the bar behind it.
    /// </summary>
    public static IReadOnlyList<ClientShare> ByClient(IEnumerable<MoneyEntry> entries, DateOnly from, DateOnly to)
    {
        var totals = TopPayers(entries, from, to, int.MaxValue);
        var whole = totals.Sum(t => t.Amount);
        var biggest = totals.Count == 0 ? 0 : totals[0].Amount;
        return totals.Select(t => new ClientShare(t.Name, t.Amount,
            whole == 0 ? "" : Math.Round(t.Amount / whole * 100, MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%",
            biggest == 0 ? 0 : (double)(t.Amount / biggest))).ToList();
    }

    /// <summary>Expenses between two dates by category, biggest first.</summary>
    public static IReadOnlyList<NamedTotal> ByCategory(IEnumerable<MoneyEntry> entries, DateOnly from, DateOnly to) =>
        entries
            .Where(e => e.Kind == EntryKind.Expense && !IsPersonal(e) && !e.ClientCredit && e.Date >= from && e.Date <= to)
            .GroupBy(e => string.IsNullOrWhiteSpace(e.Category) ? "Other" : e.Category.Trim())
            .Select(g => new NamedTotal(g.Key, g.Sum(e => e.Amount)))
            .OrderByDescending(t => t.Amount)
            .ToList();

    /// <summary>What is wrong with an entry before it can be saved, in plain English. Empty means fine.</summary>
    public static IReadOnlyList<string> Check(MoneyEntry entry, DateOnly today)
    {
        var problems = new List<string>();
        if (entry.Amount <= 0)
            problems.Add($"Type an amount more than {Money.Show(0)}.");
        else if (entry.Amount != Documents.Money.Cents(entry.Amount))
            problems.Add("Amounts go to cents, two decimals at most.");
        if (entry.Date > today.AddYears(1))
            problems.Add("That date is more than a year away.");
        if (entry.Kind == EntryKind.Expense && string.IsNullOrWhiteSpace(entry.Party) && string.IsNullOrWhiteSpace(entry.Note))
            problems.Add("Say who it was paid to.");
        return problems;
    }
}

using System.Globalization;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.Xero;

namespace Webignite.Core.Retainers;

/// <summary>A client paying the same every month, e.g. hosting or SEO. The app drafts the invoice each month.</summary>
public sealed record Retainer
{
    public required string Id { get; init; }
    public required string ClientName { get; init; }

    /// <summary>What it is, e.g. "Monthly SEO". Used as the invoice reference with the month added.</summary>
    public required string Title { get; init; }

    /// <summary>Invoice lines. "[Month]" in a description becomes the month, e.g. "Hosting, [Month]".</summary>
    public required IReadOnlyList<Line> Lines { get; init; }

    /// <summary>Day of the month the invoice is dated. 31 means the last day in shorter months.</summary>
    public int DayOfMonth { get; init; } = 1;

    public required DateOnly Starts { get; init; }
    public DateOnly? Ends { get; init; }
    public bool Paused { get; init; }

    /// <summary>
    /// Invoices moved to another day this once: the month each is for ("2026-11") and the day it is dated instead.
    /// The other months keep to <see cref="DayOfMonth"/>.
    /// </summary>
    public IReadOnlyDictionary<string, DateOnly> Moved { get; init; } = new Dictionary<string, DateOnly>();

    public DateTimeOffset Created { get; init; }

    /// <summary>When it was last changed on either PC, so the two PCs keep the later change when they sync.</summary>
    public DateTimeOffset Changed { get; init; }

    /// <summary>The Xero repeating invoice it was made from, so it isn't brought over twice.</summary>
    public string? FromXeroRepeating { get; init; }

    public decimal MonthlyAmount => Money.Cents(Lines.Sum(l => l.Amount()));

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>One of a retainer's invoices: the month it is for (its first day) and the day it is dated, which can be in another month.</summary>
public readonly record struct RetainerTurn(DateOnly Month, DateOnly Date);

public static class RetainerSchedule
{
    public const string MonthPlaceholder = "[Month]";

    public static string Key(Retainer retainer, DateOnly month) => string.Create(CultureInfo.InvariantCulture, $"retainer:{retainer.Id}:{month:yyyy-MM}");

    public static DateOnly DateIn(Retainer retainer, DateOnly month) => MonthlySchedule.DateIn(retainer.DayOfMonth, month);

    private static string MovedKey(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>The day one month's invoice is dated: the day it was moved to, else the usual one.</summary>
    public static DateOnly DateOf(Retainer retainer, DateOnly month) =>
        retainer.Moved.TryGetValue(MovedKey(month), out var moved) ? moved : DateIn(retainer, month);

    public static bool IsMoved(Retainer retainer, DateOnly month) => DateOf(retainer, month) != DateIn(retainer, month);

    /// <summary>Moves one month's invoice to another day, leaving the other months alone. Null puts it back on its usual day.</summary>
    public static Retainer Move(Retainer retainer, DateOnly month, DateOnly? to)
    {
        var moved = new Dictionary<string, DateOnly>(retainer.Moved);
        if (to is { } day && day != DateIn(retainer, month))
            moved[MovedKey(month)] = day;
        else
            moved.Remove(MovedKey(month));
        return retainer with { Moved = moved };
    }

    /// <summary>The last day one month's invoice can move to: the day before the one after it. Null when it is the last one.</summary>
    public static DateOnly? LatestFor(Retainer retainer, DateOnly month)
    {
        var after = Dates.MonthStart(month).AddMonths(1);
        return Runs(retainer, after) ? DateOf(retainer, after).AddDays(-1) : null;
    }

    /// <summary>Whether one month's invoice can move to a day: not in the past, and before the invoice after it.</summary>
    public static bool CanMoveTo(Retainer retainer, DateOnly month, DateOnly to, DateOnly today) =>
        to >= today && (LatestFor(retainer, month) is not { } latest || to <= latest);

    /// <summary>A new day of the month is for every invoice still to come, so ones moved by hand go to it too.</summary>
    public static Retainer SetDay(Retainer retainer, int day, DateOnly today) => day == retainer.DayOfMonth ? retainer : retainer with
    {
        DayOfMonth = day,
        Moved = retainer.Moved.Where(m => m.Value < today).ToDictionary(m => m.Key, m => m.Value),
    };

    private static bool Runs(Retainer retainer, DateOnly month) =>
        month >= Dates.MonthStart(retainer.Starts) && (retainer.Ends is not { } ends || month <= Dates.MonthStart(ends));

    // The months with an invoice moved by hand, which can be dated outside their own month.
    private static IEnumerable<DateOnly> MovedMonths(Retainer retainer) => retainer.Moved.Keys
        .Select(k => DateOnly.TryParseExact(k + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ? month : (DateOnly?)null)
        .OfType<DateOnly>().Where(m => Runs(retainer, m));

    /// <summary>The invoices dated between two days, drafted or not, soonest first. Pausing isn't looked at.</summary>
    public static IReadOnlyList<RetainerTurn> Between(Retainer retainer, DateOnly from, DateOnly to)
    {
        var months = MovedMonths(retainer).ToHashSet();
        for (var month = Dates.MonthStart(from); month <= to; month = month.AddMonths(1))
            if (Runs(retainer, month))
                months.Add(month);
        return [.. months.Select(m => new RetainerTurn(m, DateOf(retainer, m))).Where(t => t.Date >= from && t.Date <= to).OrderBy(t => t.Date)];
    }

    public static string MonthName(DateOnly month) => month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>The draft invoice for one month, with "[Month]" filled in and totals worked out, from its company when known.</summary>
    public static Document InvoiceFor(Retainer retainer, DateOnly month, DocumentSettings settings, People.Company? company = null) =>
        DocumentDefaults.Complete(new Document
        {
            Kind = DocumentKind.Invoice,
            Origin = DocumentOrigin.New,
            Customer = new Customer { Name = retainer.ClientName.Trim() },
            Reference = $"{retainer.Title.Trim()} {MonthName(month)}",
            Date = DateOf(retainer, month),
            Lines = retainer.Lines
                .Select(l => l with { Description = l.Description.Replace(MonthPlaceholder, MonthName(month), StringComparison.OrdinalIgnoreCase) })
                .ToList(),
        }, settings, DateOf(retainer, month), company);

    /// <summary>
    /// The invoices retainers call for up to today that haven't been drafted yet, as (key, document) pairs.
    /// <paramref name="drafted"/> holds every key ever drafted, so deleting a draft doesn't bring it back.
    /// <paramref name="companyFor"/> gives the company that bills a client.
    /// </summary>
    public static IReadOnlyList<(string Key, Document Invoice)> Due(IEnumerable<Retainer> retainers, IReadOnlySet<string> drafted,
        DocumentSettings settings, DateOnly today, Func<string, People.Company?>? companyFor = null)
    {
        var due = new List<(string, Document)>();
        foreach (var retainer in retainers.Where(r => !r.Paused))
        {
            foreach (var month in MonthlySchedule.MonthsSoFar(retainer.Starts, retainer.Ends, today).Union(MovedMonths(retainer)).Order())
            {
                var key = Key(retainer, month);
                if (DateOf(retainer, month) <= today && !drafted.Contains(key))
                    due.Add((key, InvoiceFor(retainer, month, settings, companyFor?.Invoke(retainer.ClientName))));
            }
        }
        return due;
    }

    /// <summary>The next date an invoice will be drafted, or null if it is paused or has ended.</summary>
    public static DateOnly? NextDate(Retainer retainer, IReadOnlySet<string> drafted, DateOnly today) => Next(retainer, drafted, today)?.Date;

    /// <summary>The next invoice to be drafted, with the month it is for, or null if it is paused or has ended.</summary>
    public static RetainerTurn? Next(Retainer retainer, IReadOnlySet<string> drafted, DateOnly today)
    {
        if (retainer.Paused)
            return null;
        // One moved out of its own month can come before (or be from before) this month's.
        var months = MovedMonths(retainer).Where(m => !drafted.Contains(Key(retainer, m))).ToList();
        var month = Dates.MonthStart(retainer.Starts > today ? retainer.Starts : today);
        for (var i = 0; i < 24 && Runs(retainer, month); i++, month = month.AddMonths(1))
        {
            if (drafted.Contains(Key(retainer, month)))
                continue;
            months.Add(month);
            break;
        }
        return months.Count == 0 ? null : months.Select(m => new RetainerTurn(m, DateOf(retainer, m))).MinBy(t => t.Date);
    }

    /// <summary>
    /// The newest invoice drafted for a retainer when it still waits to be sent, with the month it is for: Send now
    /// sends that one before it brings the next one forward. <paramref name="drafts"/> is every automatic draft made.
    /// </summary>
    public static (DateOnly Month, StoredDocument Draft)? Waiting(Retainer retainer, IReadOnlyDictionary<string, string> drafts, Func<string, StoredDocument?> find)
    {
        var start = $"retainer:{retainer.Id}:";
        if (drafts.Keys.Where(k => k.StartsWith(start, StringComparison.Ordinal)).Max(StringComparer.Ordinal) is not { } newest
            || !DateOnly.TryParseExact(newest[start.Length..] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)
            || find(drafts[newest]) is not { } draft)
            return null;
        var unsent = draft is { Own: null, Waiting: null, Settled: null, Delivery: { Approved: null, Emailed: null }, Xero.State: XeroWriteState.None or XeroWriteState.Verified };
        return unsent ? (month, draft) : null;
    }

    /// <summary>Resuming starts again from this month, so the months it was paused aren't drafted afterwards.</summary>
    public static Retainer SetPaused(Retainer retainer, bool paused, DateOnly today) => paused
        ? retainer with { Paused = true }
        : retainer with { Paused = false, Starts = MonthlySchedule.ResumeFrom(retainer.Starts, today) };

    /// <summary>
    /// The retainer with another end, or none. One that had ended and goes on again starts from this month, as resuming
    /// does, so the months it was off aren't drafted afterwards.
    /// </summary>
    public static Retainer WithEnd(Retainer retainer, DateOnly? ends, DateOnly today)
    {
        var month = Dates.MonthStart(today);
        bool Over(DateOnly? end) => end is { } e && Dates.MonthStart(e) < month;
        var changed = retainer with { Ends = ends };
        return Over(retainer.Ends) && !Over(ends) ? changed with { Starts = MonthlySchedule.ResumeFrom(retainer.Starts, today) } : changed;
    }

    public static decimal MonthlyTotal(IEnumerable<Retainer> retainers, DateOnly today) =>
        retainers.Where(r => MonthlySchedule.IsRunning(r.Paused, r.Ends, today)).Sum(r => r.MonthlyAmount);

    public static IReadOnlyList<string> Check(Retainer retainer)
    {
        var problems = new List<string>();
        if (ClientDirectory.Key(retainer.ClientName).Length == 0)
            problems.Add("Choose the client.");
        if (string.IsNullOrWhiteSpace(retainer.Title))
            problems.Add("Give it a name, like Monthly SEO.");
        if (retainer.DayOfMonth is < 1 or > 31)
            problems.Add("The day of the month is 1 to 31.");
        if (retainer.Lines.Count == 0)
            problems.Add("Add at least one line.");
        else if (retainer.MonthlyAmount <= 0)
            problems.Add($"The monthly amount must be more than {Money.Show(0)}.");
        if (retainer.Lines.Any(l => string.IsNullOrWhiteSpace(l.Description)))
            problems.Add("Every line needs a description.");
        if (retainer.Lines.Any(l => l.Quantity is null || l.UnitPrice is null))
            problems.Add("Every line needs a quantity and a price.");
        if (MonthlySchedule.EndsBeforeStart(retainer.Starts, retainer.Ends))
            problems.Add("It can't end before it starts.");
        return problems;
    }
}

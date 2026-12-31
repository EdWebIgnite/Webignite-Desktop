using System.Globalization;
using Webignite.Core.Documents;
using Webignite.Core.Finance;

namespace Webignite.Core.Alerts;

/// <summary>The Friday reconcile's day, time and steps. Kept on this PC.</summary>
public sealed record FridayReconcileSettings
{
    public bool On { get; init; } = true;

    /// <summary>The day it runs on: Friday unless changed.</summary>
    public DayOfWeek Day { get; init; } = DayOfWeek.Friday;

    /// <summary>When it runs, on this PC's clock.</summary>
    public TimeOnly At { get; init; } = new(15, 0);

    /// <summary>Matches receipts in the week's mail to card spends again, keeping the sure ones.</summary>
    public bool Receipts { get; init; } = true;

    /// <summary>Lists spends that look like the other company's.</summary>
    public bool Companies { get; init; } = true;

    /// <summary>Sets categories from past spends at the same shop when sure, and lists the rest.</summary>
    public bool Categories { get; init; } = true;

    /// <summary>Gets a receipt chase ready for each card holder.</summary>
    public bool Chase { get; init; } = true;

    /// <summary>Says how each budget stands for the month.</summary>
    public bool Budgets { get; init; } = true;

    /// <summary>Lists overdue invoices and the payments that came in this week.</summary>
    public bool MoneyIn { get; init; } = true;

    /// <summary>Gets the weekly summary ready, with a spends section.</summary>
    public bool Summary { get; init; } = true;
}

/// <summary>A card spend the reconcile covered, as it stood (refreshed from the money page when the card is shown).</summary>
public sealed record ReconcileSpend
{
    public required string EntryId { get; init; }
    public required DateOnly Date { get; init; }
    public string? Party { get; init; }
    /// <summary>The bank's own text when the spend was renamed at import (<see cref="MoneyEntry.Original"/>); null when the party is it.</summary>
    public string? Original { get; init; }
    public decimal Amount { get; init; }
    public string? CardId { get; init; }
    public string? CompanyId { get; init; }
    public string? Category { get; init; }
    public bool HasReceipt { get; init; }

    /// <summary>False for a Personal spend or one from a supplier's bill, which need no card receipt.</summary>
    public bool NeedsReceipt { get; init; } = true;

    public bool Missing => NeedsReceipt && !HasReceipt;
    public bool NeedsCategory => string.IsNullOrWhiteSpace(Category) || Category.Trim().Equals(CategorySuggestions.Other, StringComparison.OrdinalIgnoreCase);

    public static ReconcileSpend Of(MoneyEntry e) => new()
    {
        EntryId = e.Id, Date = e.Date, Party = e.Party, Original = e.Original, Amount = e.Amount, CardId = e.CardId, CompanyId = e.CompanyId, Category = e.Category,
        HasReceipt = e.Receipt is not null, NeedsReceipt = e.BillId is null && e.Category != Cards.Personal,
    };
}

/// <summary>A spend that looks like the other company's: which, where it would move, why, and whether it was moved.</summary>
public sealed record CompanyFlag
{
    public required string EntryId { get; init; }
    public required DateOnly Date { get; init; }
    public string? Party { get; init; }
    /// <summary>The bank's own text when the spend was renamed at import (<see cref="MoneyEntry.Original"/>); null when the party is it.</summary>
    public string? Original { get; init; }
    public decimal Amount { get; init; }
    public string? From { get; init; }
    public required string ShouldBe { get; init; }
    public string ShouldBeName { get; init; } = "";
    public string Why { get; init; } = "";
    public bool Moved { get; init; }
}

/// <summary>A category the reconcile set or suggests for a spend: what it was before (for Undo), the suggestion (null when none) and why.</summary>
public sealed record CategoryFix
{
    public required string EntryId { get; init; }
    public required DateOnly Date { get; init; }
    public string? Party { get; init; }
    /// <summary>The bank's own text when the spend was renamed at import (<see cref="MoneyEntry.Original"/>); null when the party is it.</summary>
    public string? Original { get; init; }
    public decimal Amount { get; init; }
    public string? Before { get; init; }
    public string? Category { get; init; }
    public string Why { get; init; } = "";
}

/// <summary>A budget for the month after this week: spent against what may be.</summary>
public sealed record BudgetLine(string? CardId, string Category, string Title, decimal Spent, decimal Monthly)
{
    /// <summary>The currency it is in (<see cref="BudgetState.Currency"/>).</summary>
    public string? Currency { get; init; }

    public bool Over => Spent > Monthly;

    /// <summary>Within 10% of the limit (90% spent or more) but not over.</summary>
    public bool Near => !Over && Monthly > 0 && Spent >= Monthly * FridayReconcile.NearShare;

    public bool Flagged => Over || Near;
}

/// <summary>An invoice overdue, for a chase to be drafted.</summary>
public sealed record OverdueInvoice(string DocumentId, string? CompanyId, string Company, string Customer, string Number, decimal Amount, string? Currency, int Days);

/// <summary>Money in recorded this week, such as a payment matched from a bank statement; <paramref name="Original"/> is the statement's own text when it was given another name.</summary>
public sealed record PaymentIn(string EntryId, DateOnly Date, string? Party, decimal Amount, string? Note, string? CompanyId, string? Original = null);

/// <summary>One card holder's spends still without a receipt, for one chase.</summary>
public sealed record ReceiptChaseGroup(string? Holder, string? Email, IReadOnlyList<ReconcileSpend> Spends);

/// <summary>What the Friday reconcile did and found for one week, for My day's card, Overview and the connector.</summary>
public sealed record FridayResult
{
    /// <summary>The day it ran on.</summary>
    public DateOnly Day { get; init; }
    public DateTimeOffset At { get; init; }

    /// <summary>The first day of spends it covered: the last reconcile's day, or a week back.</summary>
    public DateOnly From { get; init; }

    public bool Dismissed { get; init; }
    public bool Told { get; init; }

    public IReadOnlyList<ReconcileSpend> Spends { get; init; } = [];

    public bool ReceiptsChecked { get; init; }
    public IReadOnlyList<ReceiptFound> Kept { get; init; } = [];
    public bool KeptUndone { get; init; }
    public IReadOnlyList<ReceiptFound> ToCheck { get; init; } = [];

    public bool CompaniesChecked { get; init; }
    public IReadOnlyList<CompanyFlag> OtherCompany { get; init; } = [];

    public bool CategoriesChecked { get; init; }

    /// <summary>Categories set straight away (sure), undone together.</summary>
    public IReadOnlyList<CategoryFix> CategoriesSet { get; init; } = [];
    public bool CategoriesUndone { get; init; }

    /// <summary>Spends still wanting a category, with a suggestion when there is one.</summary>
    public IReadOnlyList<CategoryFix> CategoriesToChoose { get; init; } = [];

    public bool ChaseReady { get; init; }

    public bool BudgetsChecked { get; init; }
    public IReadOnlyList<BudgetLine> Budgets { get; init; } = [];

    public bool MoneyChecked { get; init; }
    public IReadOnlyList<OverdueInvoice> Overdue { get; init; } = [];
    public IReadOnlyList<PaymentIn> Payments { get; init; } = [];

    public bool SummaryReady { get; init; }

    public IReadOnlyList<string> Problems { get; init; } = [];
}

/// <summary>
/// When the Friday reconcile runs: once a week on the day and at the time chosen (Friday 15:00 unless changed), on this
/// PC's clock. If Webignite wasn't open then, it runs at the first start after it that day, or on the next working day
/// (Monday to Friday) after it; later than that it waits for next week. Never twice for the same week: the day of the
/// last run is kept as yyyy-MM-dd.
/// </summary>
public static class FridayReconcile
{
    /// <summary>A budget is near its limit from 90% spent.</summary>
    public const decimal NearShare = 0.9m;

    /// <summary>The latest time it was due at or before now.</summary>
    public static DateTimeOffset LastSlot(FridayReconcileSettings settings, DateTimeOffset now)
    {
        var local = now.ToLocalTime();
        var today = DateOnly.FromDateTime(local.DateTime);
        var day = today.AddDays(-(((int)today.DayOfWeek - (int)settings.Day + 7) % 7));
        var at = new DateTimeOffset(day.ToDateTime(settings.At), local.Offset);
        return at > local ? at.AddDays(-7) : at;
    }

    /// <summary>The working day (Monday to Friday) after a day.</summary>
    public static DateOnly NextWorkingDay(DateOnly day)
    {
        var next = day.AddDays(1);
        while (next.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            next = next.AddDays(1);
        return next;
    }

    /// <summary>Whether the reconcile should run now.</summary>
    /// <param name="last">The day it last ran, on this PC's clock.</param>
    public static bool Due(FridayReconcileSettings settings, DateOnly? last, DateTimeOffset now)
    {
        if (!settings.On)
            return false;
        var slot = DateOnly.FromDateTime(LastSlot(settings, now).DateTime);
        if (last >= slot)
            return false;
        var today = DateOnly.FromDateTime(now.ToLocalTime().DateTime);
        return today == slot || today == NextWorkingDay(slot);
    }

    /// <summary>The next time it runs after now, for Settings to say; null when it is off.</summary>
    public static DateTimeOffset? Next(FridayReconcileSettings settings, DateOnly? last, DateTimeOffset now) =>
        !settings.On ? null : LastSlot(settings, now).AddDays(7);

    /// <summary>The first day of spends a run covers: the last run's day when it was within two weeks, else six days back.</summary>
    public static DateOnly From(DateOnly? last, DateOnly today) =>
        last is { } day && day < today && day >= today.AddDays(-14) ? day : today.AddDays(-6);

    /// <summary>
    /// The card spends a run covers: dated from <paramref name="from"/> to the run's day, and any brought in since the
    /// last run (a statement read late) from the month before. Oldest first.
    /// </summary>
    public static IReadOnlyList<MoneyEntry> Covered(IEnumerable<MoneyEntry> entries, DateOnly from, DateTimeOffset? since, DateTimeOffset at)
    {
        var today = DateOnly.FromDateTime(at.ToLocalTime().DateTime);
        return [.. entries.Where(e => e.Kind == EntryKind.Expense && e.CardId is not null && e.Date <= today
                && (e.Date >= from || (since is { } s && e.Created > s && e.Created <= at && e.Date >= today.AddDays(-31))))
            .OrderBy(e => e.Date).ThenBy(e => e.Id, StringComparer.Ordinal)];
    }

    /// <summary>The budgets for the month of the run, the ones over or near first.</summary>
    public static IReadOnlyList<BudgetLine> Budgets(CardSettings cards, IEnumerable<MoneyEntry> entries, DateOnly day, People.CompanySettings companies) =>
        [.. Cards.Budgets(cards, entries, day, companies).Select(b => new BudgetLine(b.Budget.CardId, b.Budget.Category, b.Title, b.Spent, b.Budget.Monthly) { Currency = b.Currency })
            .OrderByDescending(b => b.Over).ThenByDescending(b => b.Near).ThenByDescending(b => b.Monthly <= 0 ? 1 : b.Spent / b.Monthly)];

    /// <summary>The spends still without a receipt, one group per card holder (by address, else name), the most first.</summary>
    public static IReadOnlyList<ReceiptChaseGroup> ChaseGroups(FridayResult result, CardSettings cards) => ChaseGroups(result.Spends, cards);

    /// <summary>The spends among these still without a receipt, one group per card holder (by address, else name), the most first.</summary>
    public static IReadOnlyList<ReceiptChaseGroup> ChaseGroups(IEnumerable<ReconcileSpend> spends, CardSettings cards) =>
        [.. spends.Where(s => s.Missing)
            .GroupBy(s => Cards.Of(cards, s.CardId) is { } card ? (card.HolderEmail ?? card.Holder ?? "")?.Trim().ToLowerInvariant() : "")
            .Select(g =>
            {
                var card = g.Select(s => Cards.Of(cards, s.CardId)).FirstOrDefault(c => c is not null);
                return new ReceiptChaseGroup(card?.Holder, card?.HolderEmail, [.. g.OrderBy(s => s.Date)]);
            })
            .OrderByDescending(g => g.Spends.Count).ThenBy(g => g.Holder, StringComparer.Ordinal)];

    /// <summary>The spends section of the weekly summary: totals per company and card, receipts missing, budgets over or near.</summary>
    public static IReadOnlyList<string> SummaryLines(FridayResult result, CardSettings cards, People.CompanySettings companies)
    {
        var lines = new List<string>();
        if (result.Spends.Count == 0)
            return ["No card spends this week."];
        foreach (var company in result.Spends.GroupBy(s => s.CompanyId).OrderByDescending(g => g.Sum(s => s.Amount)))
        {
            var name = People.WhoFor.Of(companies, company.Key)?.Name ?? (company.Key is null ? "No company" : company.Key);
            var byCard = company.GroupBy(s => s.CardId).Select(c => $"{Cards.Of(cards, c.Key)?.Name ?? "another card"} {Money.Show(c.Sum(s => s.Amount))}");
            lines.Add($"{name}: {Money.Show(company.Sum(s => s.Amount))} on {Wording.Count(company.Count(), "spend")} ({string.Join("; ", byCard)})");
        }
        var missing = result.Spends.Count(s => s.Missing);
        lines.Add(missing == 0 ? "Every receipt is in" : $"{Wording.Count(missing, "receipt")} still to get in");
        foreach (var budget in result.Budgets.Where(b => b.Flagged))
            lines.Add($"{(budget.Over ? "Over budget" : "Close to budget")}: {budget.Title}, {Money.Show(budget.Spent, budget.Currency)} of {Money.Show(budget.Monthly, budget.Currency)}");
        return lines;
    }

    /// <summary>The day kept as the last run, read back.</summary>
    public static DateOnly? ReadLast(string? kept) => MorningSweepSchedule.ReadLast(kept);

    public static string ShowLast(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The lines of the Your Friday reconcile card, from a run's result.</summary>
public static class FridayLines
{
    /// <summary>"34 spends this week: 30 have receipts, 4 missing; 2 look like the other company; 3 need a category".</summary>
    public static string Spends(FridayResult result)
    {
        var count = result.Spends.Count;
        if (count == 0)
            return "No card spends this week";
        var missing = result.Spends.Count(s => s.Missing);
        var parts = new List<string> { missing == 0 ? "all have receipts" : $"{count - missing} {(count - missing == 1 ? "has a receipt" : "have receipts")}, {missing} missing" };
        var other = OtherCompany(result).Count;
        if (other > 0)
            parts.Add(other == 1 ? "1 looks like the other company" : $"{other} look like the other company");
        var categories = result.Spends.Count(s => s.NeedsCategory);
        if (categories > 0)
            parts.Add(categories == 1 ? "1 needs a category" : $"{categories} need a category");
        return $"{Wording.Count(count, "spend")} this week: {string.Join("; ", parts)}";
    }

    /// <summary>The other-company flags still to see to: not moved, and the spend still on the company it was on.</summary>
    public static IReadOnlyList<CompanyFlag> OtherCompany(FridayResult result) =>
        [.. result.OtherCompany.Where(f => !f.Moved && (result.Spends.FirstOrDefault(s => s.EntryId == f.EntryId) is not { } spend || spend.CompanyId == f.From))];

    /// <summary>The spends still wanting a category, with what was suggested (the ones set and then undone included).</summary>
    public static IReadOnlyList<CategoryFix> ToChoose(FridayResult result)
    {
        var all = result.CategoriesUndone ? result.CategoriesToChoose.Concat(result.CategoriesSet) : result.CategoriesToChoose;
        return [.. all.Where(c => result.Spends.FirstOrDefault(s => s.EntryId == c.EntryId) is not { } s || s.NeedsCategory)];
    }

    /// <summary>"Matched 2 receipts in this week's mail, 1 to check", or null when the step was off or found none.</summary>
    public static string? Receipts(FridayResult result)
    {
        if (!result.ReceiptsChecked)
            return null;
        var kept = result.KeptUndone ? 0 : result.Kept.Count;
        var check = result.ToCheck.Count;
        if (kept + check == 0)
            return result.KeptUndone ? "The receipts kept were taken off again" : null;
        var line = kept > 0 ? $"Matched {Wording.Count(kept, "receipt")} in this week's mail" : $"Found {Wording.Count(check, "possible receipt")} in this week's mail";
        return kept > 0 && check > 0 ? $"{line}, {check} to check" : kept == 0 ? line + " to check" : line;
    }

    /// <summary>"2 look like the other company", or null.</summary>
    public static string? Companies(FridayResult result)
    {
        if (!result.CompaniesChecked)
            return null;
        var flags = OtherCompany(result).Count;
        return flags == 0 ? null : flags == 1 ? "1 spend looks like the other company's" : $"{flags} spends look like the other company's";
    }

    /// <summary>"Set 1 category from past spends, 2 to choose", or null.</summary>
    public static string? Categories(FridayResult result)
    {
        if (!result.CategoriesChecked)
            return null;
        var set = result.CategoriesUndone ? 0 : result.CategoriesSet.Count;
        var choose = ToChoose(result).Count;
        if (set + choose == 0)
            return result.CategoriesUndone ? "The categories set were put back" : null;
        if (set == 0)
            return choose == 1 ? "1 spend needs a category" : $"{choose} spends need a category";
        var line = $"Set {Wording.Count(set, "category", "categories")} from past spends";
        return choose > 0 ? $"{line}, {choose} to choose" : line;
    }

    /// <summary>"4 receipts still missing: Sam 3, Alex 1", or null.</summary>
    public static string? Chase(FridayResult result, CardSettings cards)
    {
        if (!result.ChaseReady)
            return null;
        var groups = FridayReconcile.ChaseGroups(result, cards);
        var missing = groups.Sum(g => g.Spends.Count);
        if (missing == 0)
            return null;
        var who = groups.Select(g => $"{g.Holder?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "no card holder"} {g.Spends.Count}");
        return $"{Wording.Count(missing, "receipt")} still missing: {string.Join(", ", who)}";
    }

    /// <summary>"Budgets: 1 over, 1 within 10% of its limit", or null when the step was off or there are none.</summary>
    public static string? Budgets(FridayResult result)
    {
        if (!result.BudgetsChecked || result.Budgets.Count == 0)
            return null;
        var over = result.Budgets.Count(b => b.Over);
        var near = result.Budgets.Count(b => b.Near);
        if (over + near == 0)
            return "Budgets: all well within their limits this month";
        var parts = new List<string>();
        if (over > 0)
            parts.Add($"{over} over");
        if (near > 0)
            parts.Add($"{near} within 10% of {(near == 1 ? "its" : "their")} limit");
        return "Budgets: " + string.Join(", ", parts);
    }

    /// <summary>"Money in: 1 invoice overdue, £3,850.00; 1 payment came in", or null when the step was off.</summary>
    public static string? MoneyIn(FridayResult result)
    {
        if (!result.MoneyChecked)
            return null;
        var parts = new List<string>
        {
            result.Overdue.Count == 0 ? "nothing overdue" : $"{Wording.Count(result.Overdue.Count, "invoice")} overdue, {Money.ShowSum(result.Overdue.Select(o => (o.Amount, o.Currency)))}",
        };
        if (result.Payments.Count > 0)
            parts.Add(result.Payments.Count == 1 ? "1 payment came in" : $"{result.Payments.Count} payments came in");
        return "Money in: " + string.Join("; ", parts);
    }

    /// <summary>Whether the card has anything to say.</summary>
    public static bool HasAnything(FridayResult result) => result.At != default;

    /// <summary>The lines in order, for Overview, the note and the connector.</summary>
    public static IReadOnlyList<string> All(FridayResult result, CardSettings cards) =>
        [.. new[] { Spends(result), Receipts(result), Companies(result), Categories(result), Chase(result, cards), Budgets(result), MoneyIn(result) }.OfType<string>()];

    /// <summary>The note when it ran by itself.</summary>
    public static string Note(FridayResult result, CardSettings cards) => string.Join(". ", All(result, cards).Take(3)) + ". Click to see it on My day.";
}

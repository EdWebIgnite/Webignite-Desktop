using System.Globalization;
using System.Text;
using Webignite.Core.Documents;

namespace Webignite.Core.Finance;

/// <summary>A card the spends are on: Capital on Tap for one company, a debit card for the other.</summary>
public sealed record Card(string Id, string Name)
{
    /// <summary>The company it is paid by (<see cref="People.Company"/>); its spends belong to it.</summary>
    public string? CompanyId { get; init; }

    /// <summary>Who holds it, asked for receipts.</summary>
    public string? Holder { get; init; }

    /// <summary>Their address, for a receipt chase.</summary>
    public string? HolderEmail { get; init; }
}

/// <summary>How much may go on a card in a category in a month. No card means all cards.</summary>
public sealed record Budget(string? CardId, string Category, decimal Monthly);

public sealed record CardSettings
{
    public IReadOnlyList<Card> Cards { get; init; } = [];
    public IReadOnlyList<Budget> Budgets { get; init; } = [];
}

/// <summary>A budget this month: spent against what may be, and whether it is over or close.</summary>
public sealed record BudgetState(Budget Budget, string Title, decimal Spent)
{
    /// <summary>The currency it is in: that of the card's company, or for all cards the one the companies share, else the app's.</summary>
    public string? Currency { get; init; }

    public decimal Left => Budget.Monthly - Spent;
    public bool Over => Spent > Budget.Monthly;

    /// <summary>Past 80%, so worth a look before it runs over.</summary>
    public bool Close => !Over && Budget.Monthly > 0 && Spent >= Budget.Monthly * 0.8m;

    public double Share => Budget.Monthly <= 0 ? 1 : (double)Math.Clamp(Spent / Budget.Monthly, 0m, 1m);
}

/// <summary>A spend still without its receipt, and how long is left of its 24 hours.</summary>
public sealed record ReceiptDue(MoneyEntry Entry, Card? Card, TimeSpan Left)
{
    public bool Late => Left <= TimeSpan.Zero;
}

/// <summary>A spend that looks as if it belongs to the other company.</summary>
public sealed record WrongCompany(MoneyEntry Entry, string ShouldBe, string Why);

/// <summary>
/// Card spends: which card and so which company, budgets per card and category, the 24 hour receipt clock with a
/// chase to draft, a flag when a spend looks like the other company's, and the personal spending sheet.
/// </summary>
public static class Cards
{
    /// <summary>How long a spend may go without its receipt.</summary>
    public static readonly TimeSpan ReceiptWithin = TimeSpan.FromHours(24);

    /// <summary>The category personal spends go under, put on the personal spending sheet to be paid back.</summary>
    public const string Personal = "Personal";

    public static Card? Of(CardSettings settings, string? id) => id is null ? null : settings.Cards.FirstOrDefault(c => c.Id == id);

    /// <summary>A spend brought in from a card's statement: the card's company comes with it.</summary>
    public static MoneyEntry OnCard(MoneyEntry entry, Card card) => entry with { CardId = card.Id, CompanyId = card.CompanyId ?? entry.CompanyId };

    /// <summary>Each budget this month, the ones over first, then the close ones. Only spends in a budget's own currency count against it.</summary>
    public static IReadOnlyList<BudgetState> Budgets(CardSettings settings, IEnumerable<MoneyEntry> entries, DateOnly month, People.CompanySettings companies)
    {
        var list = entries as IReadOnlyCollection<MoneyEntry> ?? [.. entries];
        return [.. settings.Budgets.Select(b => (Budget: b, Currency: CurrencyOf(b, settings, companies))).Select(b => new BudgetState(b.Budget,
                (Of(settings, b.Budget.CardId)?.Name is { } card ? card + ", " : "") + b.Budget.Category,
                Spends(b.Budget, MoneyCurrency.In(list, companies, b.Currency), month).Sum(e => e.Amount)) { Currency = b.Currency })
            .OrderByDescending(s => s.Over).ThenByDescending(s => s.Close).ThenBy(s => s.Title, StringComparer.CurrentCulture)];
    }

    private static string CurrencyOf(Budget budget, CardSettings settings, People.CompanySettings companies) =>
        Of(settings, budget.CardId) is { } card ? MoneyCurrency.OfCompany(companies, card.CompanyId) : MoneyCurrency.Page(companies, null);

    /// <summary>The spends that count against a budget in a month: on its card (any, for all cards) and in its category, newest first.</summary>
    public static IReadOnlyList<MoneyEntry> Spends(Budget budget, IEnumerable<MoneyEntry> entries, DateOnly month)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        return [.. entries.Where(e => e.Kind == EntryKind.Expense && e.Date >= first && e.Date < first.AddMonths(1)
                && (budget.CardId is null || e.CardId == budget.CardId) && string.Equals(e.Category, budget.Category, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Date)];
    }

    /// <summary>Card spends with no receipt, the latest-to-be-late last: the clock runs from the start of the day of the spend.</summary>
    public static IReadOnlyList<ReceiptDue> ReceiptsDue(CardSettings settings, IEnumerable<MoneyEntry> entries, DateTimeOffset now) =>
        [.. entries.Where(e => e.Kind == EntryKind.Expense && e.Amount > 0 && e.Receipt is null && e.BillId is null && e.CardId is not null && e.Category != Personal)
            .Select(e => new ReceiptDue(e, Of(settings, e.CardId), e.Date.ToDateTime(TimeOnly.MinValue) + ReceiptWithin - now.LocalDateTime))
            .OrderBy(d => d.Left)];

    /// <summary>"3 hours left", "Late by 2 days".</summary>
    public static string Clock(ReceiptDue due) => due.Left switch
    {
        { TotalHours: >= 1 } left => Wording.Count((int)left.TotalHours, "hour") + " left",
        { TotalMinutes: > 0 } => "Under an hour left",
        var late when -late.TotalHours < 24 => "Late by " + Wording.Count((int)Math.Max(1, -late.TotalHours), "hour"),
        var late => "Late by " + Wording.Count((int)(-late.TotalDays), "day"),
    };

    /// <summary>A short mail to the card holder for the receipt. Text to people uses the invariant culture.</summary>
    public static (string Subject, string Body) Chase(ReceiptDue due, string myName, People.CompanySettings companies)
    {
        var spend = due.Entry;
        var first = due.Card?.Holder?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "there";
        var what = $"{Money.Show(spend.Amount, MoneyCurrency.Of(spend, companies))} at {spend.Party ?? "a shop"} on {spend.Date.ToString("d MMMM", CultureInfo.InvariantCulture)}";
        return ($"Receipt for {spend.Party ?? "a card spend"}, {spend.Date.ToString("d MMM", CultureInfo.InvariantCulture)}",
            $"Hi {first},\n\nCould you send me the receipt for {what}{(due.Card is { } card ? " on the " + card.Name : "")}? A photo is fine.\n\nThank you,\n{myName}");
    }

    /// <summary>
    /// One mail to a card holder for every receipt still missing, listing each spend (shop, day and amount), the way
    /// <see cref="Chase"/> asks for one. A single spend reads as <see cref="Chase"/> does. The card is named once when
    /// all the spends are on one card, else beside each. Text to people uses the invariant culture.
    /// </summary>
    public static (string Subject, string Body) ChaseAll(IReadOnlyList<(MoneyEntry Spend, Card? Card)> spends, string? holder, string myName, People.CompanySettings companies)
    {
        if (spends.Count == 1)
            return Chase(new ReceiptDue(spends[0].Spend, spends[0].Card, TimeSpan.Zero), myName, companies);
        var first = holder?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "there";
        var cards = spends.Select(s => s.Card?.Name).Distinct().ToList();
        var oneCard = cards.Count == 1 ? cards[0] : null;
        var text = new StringBuilder().Append(CultureInfo.InvariantCulture, $"Hi {first},\n\nCould you send me the receipts for these {spends.Count} card spends{(oneCard is null ? "" : " on the " + oneCard)}? A photo of each is fine.\n\n");
        foreach (var (spend, card) in spends.OrderBy(s => s.Spend.Date).ThenBy(s => s.Spend.Party, StringComparer.Ordinal))
            text.Append(CultureInfo.InvariantCulture, $"- {spend.Party ?? "A shop"}, {spend.Date.ToString("d MMMM", CultureInfo.InvariantCulture)}, {Money.Show(spend.Amount, MoneyCurrency.Of(spend, companies))}{(oneCard is null && card is not null ? " (" + card.Name + ")" : "")}\n");
        text.Append(CultureInfo.InvariantCulture, $"\nThank you,\n{myName}");
        return ($"Receipts for {spends.Count} card spends", text.ToString());
    }

    /// <summary>
    /// Spends that look as if they are the other company's: the same shop has mostly been the other company's before
    /// (at least two of its spends, and more than this company's). Each spend is named once, with the company it
    /// would move to. Every spelling of a shop the person named counts as that shop (<see cref="Shops.Key"/>).
    /// </summary>
    public static IReadOnlyList<WrongCompany> WrongCompanies(IEnumerable<MoneyEntry> recent, IEnumerable<MoneyEntry> history, People.CompanySettings companies, ShopSettings? shops = null)
    {
        string Key(string party) => Shops.Key(party, shops);
        var byParty = history.Where(e => e.Kind == EntryKind.Expense && e.Party is not null && e.CompanyId is not null)
            .GroupBy(e => Key(e.Party!)).ToDictionary(g => g.Key, g => g.GroupBy(e => e.CompanyId!).ToDictionary(c => c.Key, c => c.Count()));
        var flags = new List<WrongCompany>();
        foreach (var spend in recent.Where(e => e.Kind == EntryKind.Expense && e.Amount > 0 && e.Party is not null && e.CompanyId is not null && e.Category != Personal))
        {
            if (!byParty.TryGetValue(Key(spend.Party!), out var counts))
                continue;
            var mine = counts.GetValueOrDefault(spend.CompanyId!);
            var other = counts.Where(c => c.Key != spend.CompanyId).OrderByDescending(c => c.Value).FirstOrDefault();
            if (other.Key is null || other.Value < 2 || other.Value <= mine)
                continue;
            var name = People.WhoFor.Of(companies, other.Key)?.Name ?? other.Key;
            flags.Add(new WrongCompany(spend, other.Key, $"{Shops.Show(spend.Party, shops)} is usually {name}'s ({other.Value} of {other.Value + mine} spends)"));
        }
        return flags;
    }

    /// <summary>
    /// A card statement's spends as money-page expenses on that card: each line of money out not already entered
    /// (the same amount within a few days) and not brought in before. The category and name come from what was
    /// learned for those words (<see cref="BankMatching"/>), else Other with the statement's words. When a rule gives
    /// the spend another name, the statement's words are kept as <see cref="MoneyEntry.Original"/>, never lost.
    /// A refund (<see cref="IsRefund"/>) comes in as an expense of less than nothing, so it comes off the spending and its
    /// budget; what was paid onto the card is left out.
    /// </summary>
    public static IReadOnlyList<MoneyEntry> FromStatement(IEnumerable<BankLine> lines, Card card, IReadOnlyList<BankRule> rules,
        IReadOnlyList<MoneyEntry> entered, DateTimeOffset now)
    {
        // Each spend already entered stands for one line only, so two equal spends a few days apart both come in.
        var made = new List<MoneyEntry>();
        var all = lines.ToList();
        foreach (var (line, match) in BankMatching.SuggestAll(all.Where(l => !l.IsIn), [], [], entered, rules))
        {
            if (match.Kind == BankMatchKind.AlreadyEntered)
                continue;
            made.Add(OnCard(new MoneyEntry
            {
                Id = MoneyEntry.NewId(), Kind = EntryKind.Expense, Date = line.Date, Amount = Math.Abs(line.Amount),
                Party = match.Party ?? line.Description, Original = MoneyEntry.OriginalFor(line.Description, match.Party ?? line.Description), Category = match.Category ?? "Other", Note = card.Name, Created = now,
            }, card));
        }
        // Against the spends of this statement and the ones already on the card, for the shop and its kind of expense.
        var spends = entered.Where(e => e.Kind == EntryKind.Expense && e.CardId == card.Id && e.Amount > 0).Concat(made).ToList();
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in all.Where(l => l.IsIn).OrderBy(l => l.Date))
        {
            if (!IsRefund(line, spends, out var of))
                continue;
            if (entered.FirstOrDefault(e => e.Kind == EntryKind.Expense && e.Amount == -line.Amount && Math.Abs(e.Date.DayNumber - line.Date.DayNumber) <= BankMatching.DaysApart
                    && !taken.Contains(e.Id)) is { } already)
            {
                taken.Add(already.Id);
                continue;
            }
            var party = of?.Party ?? line.Description;
            made.Add(OnCard(new MoneyEntry
            {
                Id = MoneyEntry.NewId(), Kind = EntryKind.Expense, Date = line.Date, Amount = -line.Amount, Party = party,
                Original = MoneyEntry.OriginalFor(line.Description, party), Category = of?.Category ?? "Other", Note = "Refund, " + card.Name, Created = now,
            }, card));
        }
        return made;
    }

    /// <summary>
    /// Whether money in on a card is a shop giving money back, not a payment onto the card: it says so (refund,
    /// reversal), or it is from a shop the card was used at. <paramref name="of"/> is the spend it is from, when known.
    /// </summary>
    public static bool IsRefund(BankLine line, IEnumerable<MoneyEntry> spends, out MoneyEntry? of)
    {
        of = null;
        if (!line.IsIn)
            return false;
        var shop = BankMatching.Key(line.Description);
        var words = shop.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var says = words.Any(w => w is "refund" or "refunds" or "refunded" or "reversal" or "reversed" or "chargeback");
        var named = string.Join(' ', words.Where(w => w is not ("refund" or "refunds" or "refunded" or "reversal" or "reversed" or "chargeback" or "from" or "for")));
        if (named.Length > 0)
            of = spends.Where(e => e.Date <= line.Date && BankMatching.Key(e.AsOnStatement ?? "") == named)
                .OrderByDescending(e => e.Amount == line.Amount).ThenByDescending(e => e.Date).FirstOrDefault();
        // "Payment received, thank you" is money put on the card, even when a spend was worded the same.
        return says || of is not null && !words.Any(w => w is "payment" or "repayment" or "transfer" or "thank");
    }

    /// <summary>A shop's name squashed to letters and digits, lower case, so "Pret A Manger" and "PRET A MANGER" are one shop.</summary>
    public static string ShopKey(string party) => new([.. party.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    /// <summary>How many days either side of a mail or file's date a spend may be, to be offered its receipt.</summary>
    public const int ReceiptDaysNear = 3;

    /// <summary>
    /// The card spends still wanting a receipt that a mail or file from <paramref name="around"/> could be the receipt
    /// for: within a few days of it, nearest first (then the larger), at most <paramref name="most"/>.
    /// </summary>
    public static IReadOnlyList<ReceiptDue> ReceiptsNear(CardSettings settings, IEnumerable<MoneyEntry> entries, DateOnly around, DateTimeOffset now, int most = 8) =>
        [.. ReceiptsDue(settings, entries, now)
            .Where(d => Math.Abs(d.Entry.Date.DayNumber - around.DayNumber) <= ReceiptDaysNear)
            .OrderBy(d => Math.Abs(d.Entry.Date.DayNumber - around.DayNumber)).ThenByDescending(d => d.Entry.Amount)
            .Take(most)];

    /// <summary>One line for a spend in a menu of receipts: "LNER, £42.80, 28 Nov".</summary>
    public static string ReceiptChoice(ReceiptDue due, IFormatProvider culture) =>
        $"{due.Entry.Party ?? due.Entry.Original ?? "A spend"}, {Money.Show(due.Entry.Amount)}, {due.Entry.Date.ToString("d MMM", culture)}";

    /// <summary>
    /// The personal spending sheet: every spend marked Personal in a month, as CSV for a spreadsheet, with a total to
    /// be paid back. Dates and amounts are written the invariant way so the sheet reads the same anywhere. Where is the
    /// shop's name (<see cref="Shops.Show"/>) and As on the statement the bank's own text (<see cref="MoneyEntry.AsOnStatement"/>,
    /// the original kept at import when a rule renamed it), kept so it can be explained.
    /// </summary>
    public static string PersonalSheet(CardSettings settings, IEnumerable<MoneyEntry> entries, DateOnly month, ShopSettings? shops = null)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var personal = entries.Where(e => e.Kind == EntryKind.Expense && e.Category == Personal && e.Date >= first && e.Date < first.AddMonths(1))
            .OrderBy(e => e.Date).ToList();
        var sheet = new StringBuilder("Date,Card,Where,As on the statement,Note,Amount\n");
        foreach (var e in personal)
            sheet.Append(CultureInfo.InvariantCulture, $"{e.Date:yyyy-MM-dd},{Csv(Of(settings, e.CardId)?.Name)},{Csv(Shops.Show(e.Party, shops))},{Csv(e.AsOnStatement)},{Csv(e.Note)},{e.Amount.ToString("0.00", CultureInfo.InvariantCulture)}\n");
        sheet.Append(CultureInfo.InvariantCulture, $",,,,Total to pay back,{personal.Sum(e => e.Amount).ToString("0.00", CultureInfo.InvariantCulture)}\n");
        return sheet.ToString();
    }

    private static string Csv(string? text) => text is null ? "" : text.AsSpan().IndexOfAny(",\"\n\r") >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
}

/// <summary>
/// A card statement file brought in on the Cards tab, kept as a copy on this PC (under its id) so the month-end pack
/// can include it: which card, the file's name, and the first and last day on it.
/// </summary>
public sealed record CardStatementFile
{
    public required string Id { get; init; }
    public required string CardId { get; init; }
    public required string FileName { get; init; }
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }
    public DateTimeOffset Kept { get; init; }

    /// <summary>Whether any day on it falls in the month.</summary>
    public bool Covers(DateOnly month)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        return From < first.AddMonths(1) && To >= first;
    }

    /// <summary>The statements kept, with this one added in place of any for the same card, name and days.</summary>
    public static IReadOnlyList<CardStatementFile> With(IReadOnlyList<CardStatementFile> kept, CardStatementFile file) =>
        [.. kept.Where(k => !(k.CardId == file.CardId && k.From == file.From && k.To == file.To && string.Equals(k.FileName, file.FileName, StringComparison.OrdinalIgnoreCase))), file];
}

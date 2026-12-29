using System.Globalization;
using System.Text;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core.People;

namespace Webignite.Core.Alerts;

/// <summary>Which day of the month the month-end runs on.</summary>
public enum MonthEndDay
{
    /// <summary>The first Monday to Friday of the month.</summary>
    FirstWorkingDay,

    /// <summary>A day of the month chosen in Settings (31 is the last day in shorter months).</summary>
    DayOfMonth,
}

/// <summary>The month-end's day, time and steps. Kept on this PC.</summary>
public sealed record MonthEndSettings
{
    public bool On { get; init; } = true;
    public MonthEndDay Rule { get; init; } = MonthEndDay.FirstWorkingDay;

    /// <summary>The day of the month, when <see cref="Rule"/> is <see cref="MonthEndDay.DayOfMonth"/>.</summary>
    public int DayOfMonth { get; init; } = 1;

    /// <summary>When it runs, on this PC's clock.</summary>
    public TimeOnly At { get; init; } = new(9, 0);

    /// <summary>Makes each company's pack: receipts, bills and statements copied in, the spends sheet and the summary.</summary>
    public bool Pack { get; init; } = true;

    /// <summary>Lists the spends still without a receipt, with a chase per card holder.</summary>
    public bool Missing { get; init; } = true;

    /// <summary>Sets categories its shop's past makes sure, lists the rest, and lists spends on the wrong company.</summary>
    public bool Tidy { get; init; } = true;

    /// <summary>Gets a mail to each company's accountant ready, with the summary and spends sheet attached.</summary>
    public bool Accountant { get; init; } = true;
}

/// <summary>One file the pack wants: the folder in the pack it goes in, its name there, and where it is now.</summary>
public sealed record PackItem(string Folder, string Name, string Source)
{
    /// <summary>"Receipts/2026-11-03 Adobe 18.99.pdf", the way the pack's own files are compared.</summary>
    public string Relative => Folder.Length == 0 ? Name : Folder + "/" + Name;
}

/// <summary>What copying the pack's files would do: the files to copy, and the ones already there (left alone).</summary>
public sealed record CopyPlan(IReadOnlyList<PackItem> Copy, IReadOnlyList<PackItem> Skip);

/// <summary>A total on the summary: a card's or a category's, and how many spends made it.</summary>
public sealed record PackTotal(string Name, decimal Amount, int Count);

/// <summary>One company's pack for the month, as made: where it is, what is in it, and who it goes to.</summary>
public sealed record MonthPack
{
    public string? CompanyId { get; init; }
    public required string Name { get; init; }

    /// <summary>The pack's own folder, e.g. "…\Mercer Studio Ltd\Month-end\2026-11 November".</summary>
    public required string Folder { get; init; }

    public int Spends { get; init; }
    public decimal Total { get; init; }
    public IReadOnlyList<PackTotal> Cards { get; init; } = [];
    public IReadOnlyList<PackTotal> Categories { get; init; } = [];

    /// <summary>Receipts in the pack, and the spends that need one but have none.</summary>
    public int Receipts { get; init; }
    public int Missing { get; init; }
    public int Bills { get; init; }
    public int Statements { get; init; }

    /// <summary>Personal spends, on the personal spending sheet, to be paid back.</summary>
    public int Personal { get; init; }
    public decimal PersonalTotal { get; init; }

    /// <summary>Files copied in this run, and ones already there from an earlier run.</summary>
    public int Copied { get; init; }
    public int Skipped { get; init; }

    public string Summary { get; init; } = "";
    public string Sheet { get; init; } = "";
    public string PersonalSheet { get; init; } = "";

    /// <summary>The receipts and bills zipped, small enough to attach; null when not made.</summary>
    public string? Zip { get; init; }

    /// <summary>The receipts and bills come to more than can go in one mail, so the mail says where the folder is.</summary>
    public bool TooBigToAttach { get; init; }
    public long Bytes { get; init; }

    /// <summary>The summary PDF is still to be made (the demo makes it when first opened, so nothing heavy loads at start).</summary>
    public bool SummaryToMake { get; init; }

    /// <summary>The files put in it, as "Receipts/name.pdf", so the next run knows which to take out again.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];
}

/// <summary>What the month-end did and found for one month, for My day's card, Overview and the connector.</summary>
public sealed record MonthEndResult
{
    /// <summary>The first of the month it covered.</summary>
    public DateOnly Month { get; init; }

    /// <summary>The day it ran on, and when.</summary>
    public DateOnly Day { get; init; }
    public DateTimeOffset At { get; init; }

    public bool Dismissed { get; init; }
    public bool Told { get; init; }

    public bool PackMade { get; init; }
    public IReadOnlyList<MonthPack> Packs { get; init; } = [];

    /// <summary>The month's card spends, as they stood (refreshed when the card is shown).</summary>
    public IReadOnlyList<ReconcileSpend> Spends { get; init; } = [];
    public bool MissingChecked { get; init; }

    public bool TidyChecked { get; init; }
    public IReadOnlyList<CompanyFlag> OtherCompany { get; init; } = [];
    public IReadOnlyList<CategoryFix> CategoriesSet { get; init; } = [];
    public bool CategoriesUndone { get; init; }
    public IReadOnlyList<CategoryFix> CategoriesToChoose { get; init; } = [];

    public bool AccountantReady { get; init; }

    public IReadOnlyList<string> Problems { get; init; } = [];
}

/// <summary>
/// The month-end: once a month, on the first working day (Monday to Friday) at 09:00 unless changed, for the month
/// just ended, on this PC's clock. If Webignite wasn't open then, it runs at the first start after it that month;
/// never twice for one month (the month done is kept as yyyy-MM). Each company gets a pack in its folder
/// (<c>Month-end/2026-11 November</c>): every card spend's receipt, the month's bills and card statements, copied in,
/// never moved, with a spends sheet, the personal spending sheet and a one-page summary. File and folder names are
/// written the invariant way, so a run on a PC set to another region finds the same files.
/// </summary>
public static class MonthEnd
{
    /// <summary>Receipts and bills up to this size go zipped in the accountant's mail; more, and the mail says where the folder is.</summary>
    public const long AttachLimit = 15L * 1024 * 1024;

    public const string ReceiptsFolder = "Receipts";
    public const string BillsFolder = "Bills";
    public const string StatementsFolder = "Statements";

    /// <summary>The day it runs in a month: the first working day, or the day chosen (the last day in a shorter month).</summary>
    public static DateOnly RunDay(MonthEndSettings settings, DateOnly month)
    {
        var first = Dates.MonthStart(month);
        if (settings.Rule == MonthEndDay.DayOfMonth)
            return MonthlySchedule.DateIn(settings.DayOfMonth, first);
        var day = first;
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            day = day.AddDays(1);
        return day;
    }

    /// <summary>When it runs in a month, on this PC's clock.</summary>
    public static DateTimeOffset Slot(MonthEndSettings settings, DateOnly month, TimeSpan offset) =>
        new(RunDay(settings, month).ToDateTime(settings.At), offset);

    /// <summary>
    /// The month to do now (its first day), or null: once this month's run time has passed, the month before it,
    /// unless that month was done already. Before the run time nothing is due, so a missed month is caught up at the
    /// first start after the run time in the same month and no later.
    /// </summary>
    /// <param name="last">The first of the last month done.</param>
    public static DateOnly? Covering(MonthEndSettings settings, DateOnly? last, DateTimeOffset now)
    {
        if (!settings.On)
            return null;
        var local = now.ToLocalTime();
        var thisMonth = Dates.MonthStart(DateOnly.FromDateTime(local.DateTime));
        if (local < Slot(settings, thisMonth, local.Offset))
            return null;
        var covered = thisMonth.AddMonths(-1);
        return last is { } done && Dates.MonthStart(done) >= covered ? null : covered;
    }

    public static bool Due(MonthEndSettings settings, DateOnly? last, DateTimeOffset now) => Covering(settings, last, now) is not null;

    /// <summary>The next time it runs after now, for Settings to say (a month already done, run by hand, is skipped); null when it is off.</summary>
    public static DateTimeOffset? Next(MonthEndSettings settings, DateTimeOffset now, DateOnly? last = null)
    {
        if (!settings.On)
            return null;
        var local = now.ToLocalTime();
        var month = Dates.MonthStart(DateOnly.FromDateTime(local.DateTime));
        if (Slot(settings, month, local.Offset) <= local)
            month = month.AddMonths(1);
        while (last is { } done && Dates.MonthStart(done) >= month.AddMonths(-1))
            month = month.AddMonths(1);
        return Slot(settings, month, local.Offset);
    }

    /// <summary>The month just ended, for Run now.</summary>
    public static DateOnly LastMonth(DateOnly today) => Dates.MonthStart(today).AddMonths(-1);

    /// <summary>The month kept as the last done ("2026-11"), read back; null when there is none or it can't be read.</summary>
    public static DateOnly? ReadLast(string? kept) =>
        DateOnly.TryParseExact(kept, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ? month : null;

    public static string ShowLast(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>The month's folder: "2026-11 November", the invariant way whatever the PC's region.</summary>
    public static string FolderName(DateOnly month) => month.ToString("yyyy-MM MMMM", CultureInfo.InvariantCulture);

    /// <summary>"November 2026", for the summary and the mail.</summary>
    public static string MonthName(DateOnly month) => month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>The pack's folder inside a company's folder: "Month-end/2026-11 November".</summary>
    public static string PackFolder(string companyFolder, DateOnly month) => Path.Combine(companyFolder, "Month-end", FolderName(month));

    /// <summary>Text made safe for a file name on Windows: no &lt;&gt;:"/\|?* or control characters, no dots or spaces at the ends, 60 characters at most.</summary>
    public static string SafeName(string? text, string fallback = "Spend")
    {
        var cleaned = new StringBuilder();
        foreach (var c in text ?? "")
            cleaned.Append(char.IsControl(c) || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) ? ' ' : c);
        var name = string.Join(' ', cleaned.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > 60)
            name = name[..60];
        name = name.Trim(' ', '.');
        return name.Length == 0 ? fallback : name;
    }

    /// <summary>A copied receipt's name: "2026-11-03 Adobe 18.99.pdf", keeping the original's extension.</summary>
    public static string ReceiptName(DateOnly date, string? shop, decimal amount, string original) =>
        string.Create(CultureInfo.InvariantCulture, $"{date:yyyy-MM-dd} {SafeName(shop)} {amount:0.00}{Extension(original)}");

    /// <summary>A copied bill's name: "2026-11-12 Wexford Print 145.00.pdf".</summary>
    public static string BillName(SupplierBill bill, string original) => ReceiptName(bill.Date, bill.Supplier, bill.Total, original);

    /// <summary>A copied statement's name: the card's name and the file's own, "Capital on Tap, Mercer Studio statement.csv".</summary>
    public static string StatementName(string? card, string original) =>
        card is null ? SafeName(Path.GetFileNameWithoutExtension(original), "Statement") + Extension(original)
            : SafeName(card + " " + Path.GetFileNameWithoutExtension(original), "Statement") + Extension(original);

    private static string Extension(string original)
    {
        var ext = Path.GetExtension(original);
        return ext.Length is > 1 and <= 6 && ext.Skip(1).All(char.IsLetterOrDigit) ? ext : "";
    }

    public static string SheetName(DateOnly month) => $"Spends {ShowLast(month)}.csv";
    public static string PersonalSheetName(DateOnly month) => $"Personal spending {ShowLast(month)}.csv";
    public static string SummaryName(DateOnly month) => $"Summary {ShowLast(month)}.pdf";
    public static string ZipName(DateOnly month) => $"Receipts and bills {ShowLast(month)}.zip";

    /// <summary>The card spends in a company's pack: money out on a card, dated in the month, on that company. Oldest first.</summary>
    public static IReadOnlyList<MoneyEntry> SpendsFor(IEnumerable<MoneyEntry> entries, string? companyId, DateOnly month)
    {
        var first = Dates.MonthStart(month);
        return [.. entries.Where(e => e.Kind == EntryKind.Expense && e.CardId is not null && e.CompanyId == companyId && e.Date >= first && e.Date < first.AddMonths(1))
            .OrderBy(e => e.Date).ThenBy(e => e.Party, StringComparer.Ordinal).ThenBy(e => e.Id, StringComparer.Ordinal)];
    }

    /// <summary>The supplier's bills in a company's pack: dated in the month, on that company. Oldest first.</summary>
    public static IReadOnlyList<SupplierBill> BillsFor(IEnumerable<SupplierBill> bills, string? companyId, DateOnly month)
    {
        var first = Dates.MonthStart(month);
        return [.. bills.Where(b => b.CompanyId == companyId && b.Date >= first && b.Date < first.AddMonths(1))
            .OrderBy(b => b.Date).ThenBy(b => b.Supplier, StringComparer.Ordinal).ThenBy(b => b.Id, StringComparer.Ordinal)];
    }

    /// <summary>The card statements in a company's pack: for its cards (a card with no company goes in every pack), covering a day of the month.</summary>
    public static IReadOnlyList<CardStatementFile> StatementsFor(IEnumerable<CardStatementFile> statements, CardSettings cards, string? companyId, DateOnly month) =>
        [.. statements.Where(s => s.Covers(month) && Cards.Of(cards, s.CardId) is { } card && (card.CompanyId is null || card.CompanyId == companyId))
            .OrderBy(s => s.From).ThenBy(s => s.FileName, StringComparer.Ordinal)];

    /// <summary>
    /// The pack's files with names made unique: a second file wanting a name already taken in its folder gets " 2"
    /// (then " 3") before its extension. The order given decides who keeps the plain name, so the same input always
    /// gives the same names, and a run again finds what it copied before.
    /// </summary>
    public static IReadOnlyList<PackItem> Unique(IEnumerable<PackItem> wanted)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<PackItem>();
        foreach (var item in wanted)
        {
            var name = item.Name;
            for (var n = 2; !taken.Add(item.Folder + "/" + name); n++)
                name = Path.GetFileNameWithoutExtension(item.Name) + " " + n.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(item.Name);
            items.Add(item with { Name = name });
        }
        return items;
    }

    /// <summary>What copying would do: a file already in the pack under its name is left as it is, so running again copies only what is new.</summary>
    /// <param name="existing">The files in the pack now, as "Receipts/name.pdf".</param>
    public static CopyPlan PlanCopies(IReadOnlyList<PackItem> items, IEnumerable<string> existing)
    {
        var there = new HashSet<string>(existing.Select(e => e.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
        return new CopyPlan([.. items.Where(i => !there.Contains(i.Relative))], [.. items.Where(i => there.Contains(i.Relative))]);
    }

    /// <summary>What an earlier run put in the pack that this month's spends and bills no longer want, as "Receipts/name.pdf".</summary>
    public static IReadOnlyList<string> NoLongerWanted(IReadOnlyList<PackItem> items, IEnumerable<string> earlier)
    {
        var wanted = items.Select(i => i.Relative).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. earlier.Where(e => !wanted.Contains(e) && !e.Contains("..", StringComparison.Ordinal) && !Path.IsPathRooted(e))];
    }

    /// <summary>Files among the pack's receipts and bills that Ignis didn't put there for this month's, such as one dropped in by hand.</summary>
    public static IReadOnlyList<string> NotTheirs(IReadOnlyList<PackItem> items, IEnumerable<string> existing)
    {
        var wanted = items.Select(i => i.Relative).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. existing.Select(e => e.Replace('\\', '/'))
            .Where(e => (e.StartsWith(ReceiptsFolder + "/", StringComparison.OrdinalIgnoreCase) || e.StartsWith(BillsFolder + "/", StringComparison.OrdinalIgnoreCase)) && !wanted.Contains(e))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>Totals per card, then per category, the largest first.</summary>
    public static (IReadOnlyList<PackTotal> Cards, IReadOnlyList<PackTotal> Categories) Totals(IReadOnlyList<MoneyEntry> spends, CardSettings cards) =>
        ([.. spends.GroupBy(s => Cards.Of(cards, s.CardId)?.Name ?? "Another card").Select(g => new PackTotal(g.Key, g.Sum(s => s.Amount), g.Count()))
            .OrderByDescending(t => t.Amount).ThenBy(t => t.Name, StringComparer.Ordinal)],
         [.. spends.GroupBy(s => string.IsNullOrWhiteSpace(s.Category) ? "No category" : s.Category!.Trim()).Select(g => new PackTotal(g.Key, g.Sum(s => s.Amount), g.Count()))
            .OrderByDescending(t => t.Amount).ThenBy(t => t.Name, StringComparer.Ordinal)]);

    /// <summary>
    /// The shop a spend is shown as in the pack and its receipt is named after: the name the person gave its shop
    /// (<see cref="Shops.NameFor"/>, Settings, Shops) when its text is one of the shop's spellings, else the stored name
    /// as it is. The one place the pack names a shop; the bank's words are never changed: <see cref="OriginalOf"/>
    /// keeps them beside it.
    /// </summary>
    public static string? ShopOf(MoneyEntry spend, ShopSettings? shops = null) =>
        Shops.NameFor(spend.Party, shops) ?? (string.IsNullOrWhiteSpace(spend.Party) ? spend.Original?.Trim() : spend.Party.Trim());

    /// <summary>
    /// The spend's bank or card text as the statement had it: the original kept at import when a rule renamed it
    /// (<see cref="MoneyEntry.Original"/>), else the stored words. Never rewritten.
    /// </summary>
    public static string OriginalOf(MoneyEntry spend) => spend.AsOnStatement?.Trim() ?? "";

    /// <summary>"Shop (original words)" when the two differ, else the one.</summary>
    public static string ShopAndOriginal(MoneyEntry spend, ShopSettings? shops = null)
    {
        var shop = ShopOf(spend, shops);
        var original = OriginalOf(spend);
        if (shop is { Length: > 0 })
            return original.Length > 0 && !string.Equals(shop, original, StringComparison.OrdinalIgnoreCase) ? $"{shop} ({original})" : shop;
        return original.Length > 0 ? original : "A spend";
    }

    /// <summary>A spend's receipt in the pack: named from its shop, the same way every time.</summary>
    public static string ReceiptName(MoneyEntry spend, string original, ShopSettings? shops = null) => ReceiptName(spend.Date, ShopOf(spend, shops), spend.Amount, original);

    /// <summary>Whether a spend needs a receipt in the pack: not a Personal one, and not paid against a supplier's bill (the bill is in the pack).</summary>
    public static bool NeedsReceipt(MoneyEntry spend) => spend.BillId is null && spend.Category != Cards.Personal;

    /// <summary>
    /// The spends sheet: every card spend in the pack, as CSV, with the shop (<see cref="ShopOf"/>), the bank's or card's
    /// own text (<see cref="OriginalOf"/>, kept so nothing is lost), the receipt's name in the pack (or Missing, or Not
    /// needed) and a total. Dates and amounts are written the invariant way.
    /// </summary>
    public static string SpendsSheet(IReadOnlyList<MoneyEntry> spends, CardSettings cards, IReadOnlyDictionary<string, string> receiptNames, ShopSettings? shops = null)
    {
        var sheet = new StringBuilder("Date,Card,Shop,Original text,Category,Amount,Receipt,Note\n");
        foreach (var e in spends)
        {
            var receipt = receiptNames.TryGetValue(e.Id, out var name) ? name : NeedsReceipt(e) ? "Missing" : "Not needed";
            sheet.Append(CultureInfo.InvariantCulture,
                $"{e.Date:yyyy-MM-dd},{Csv(Cards.Of(cards, e.CardId)?.Name)},{Csv(ShopOf(e, shops))},{Csv(OriginalOf(e))},{Csv(e.Category)},{e.Amount.ToString("0.00", CultureInfo.InvariantCulture)},{Csv(receipt)},{Csv(e.Note)}\n");
        }
        sheet.Append(CultureInfo.InvariantCulture, $",,,,Total,{spends.Sum(e => e.Amount).ToString("0.00", CultureInfo.InvariantCulture)},,\n");
        return sheet.ToString();
    }

    /// <summary>The one-page summary's title, line under it and sections, for the PDF.</summary>
    public static (string Title, string Subtitle, IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)> Sections) Summary(
        MonthPack pack, DateOnly month, IReadOnlyList<MoneyEntry> spends, CardSettings cards, IReadOnlyList<SupplierBill> bills, IReadOnlyList<string> statements, DateOnly made, ShopSettings? shops = null)
    {
        var sections = new List<(string, IReadOnlyList<string>)>
        {
            ("Totals per card", pack.Cards.Count == 0 ? ["No card spends this month."] : [.. pack.Cards.Select(t => $"{t.Name}: {Money.Show(t.Amount)} on {Wording.Count(t.Count, "spend")}")]),
            ("Totals per category", pack.Categories.Count == 0 ? ["None."] : [.. pack.Categories.Select(t => $"{t.Name}: {Money.Show(t.Amount)} on {Wording.Count(t.Count, "spend")}")]),
        };
        var missing = spends.Where(s => NeedsReceipt(s) && s.Receipt is null).ToList();
        sections.Add(("Receipts missing", missing.Count == 0 ? ["Every receipt is in."] : [.. missing.Select(s => SpendLine(s, shops))]));
        var personal = spends.Where(s => s.Category == Cards.Personal).ToList();
        sections.Add(("Personal spends", personal.Count == 0 ? ["None this month."]
            : [.. personal.Select(s => SpendLine(s, shops)), $"Total to pay back: {Money.Show(personal.Sum(p => p.Amount))}"]));
        if (bills.Count > 0)
            sections.Add(("Supplier bills", [.. bills.Select(b => $"{b.Supplier}{(b.Number is { Length: > 0 } n ? " " + n : "")}, {b.Date.ToString("d MMMM", CultureInfo.InvariantCulture)}, {Money.Show(b.Total)}")]));
        if (statements.Count > 0)
            sections.Add(("Card statements", statements));
        return ($"{pack.Name}: month-end for {MonthName(month)}",
            $"{Wording.Count(pack.Spends, "card spend")}, {Money.Show(pack.Total)}. {pack.Receipts} {(pack.Receipts == 1 ? "receipt" : "receipts")} in, {pack.Missing} missing. Made by Ignis on {made.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.",
            sections);
    }

    /// <summary>"LNER, 29 November, £42.80" (with the original words in brackets when the shop's name differs), for the summary.</summary>
    public static string SpendLine(MoneyEntry spend, ShopSettings? shops = null) =>
        $"{ShopAndOriginal(spend, shops)}, {spend.Date.ToString("d MMMM", CultureInfo.InvariantCulture)}, {Money.Show(spend.Amount)}";

    /// <summary>
    /// The mail to a company's accountant saying the month's pack is ready: the totals, what is still missing (being
    /// chased), what is attached, or where the folder is when the receipts are too big to attach. Text to people is
    /// written the invariant way.
    /// </summary>
    public static (string Subject, string Body) AccountantMail(MonthPack pack, DateOnly month, IReadOnlyList<ReconcileSpend> missing, string? accountant, string myName, ShopSettings? shops = null)
    {
        var first = accountant?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "there";
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Hi {first},\n\nThe month-end pack for {pack.Name} for {MonthName(month)} is ready.\n\n");
        text.Append(CultureInfo.InvariantCulture, $"- {Wording.Count(pack.Spends, "card spend")}, {Money.Show(pack.Total)}");
        if (pack.Cards.Count > 0)
            text.Append(": ").Append(string.Join("; ", pack.Cards.Select(c => $"{c.Name} {Money.Show(c.Amount)}")));
        text.Append('\n');
        text.Append(CultureInfo.InvariantCulture, $"- {pack.Receipts} {(pack.Receipts == 1 ? "receipt" : "receipts")} in");
        text.Append(missing.Count == 0 ? ", none missing\n" : $", {missing.Count} still missing, which I'm chasing:\n");
        foreach (var spend in missing)
            text.Append(CultureInfo.InvariantCulture, $"  - {Shops.Both(spend.Party, shops, spend.Original) ?? "A spend"}, {spend.Date.ToString("d MMMM", CultureInfo.InvariantCulture)}, {Money.Show(spend.Amount)}\n");
        if (pack.Bills + pack.Statements > 0)
            text.Append(CultureInfo.InvariantCulture, $"- {Wording.Count(pack.Bills, "supplier bill")} and {Wording.Count(pack.Statements, "card statement")}\n");
        text.Append(pack.Personal == 0 ? "- No personal spends this month\n"
            : $"- {Wording.Count(pack.Personal, "personal spend")} to be paid back, {Money.Show(pack.PersonalTotal)} (on the personal spending sheet)\n");
        text.Append('\n');
        if (pack.Zip is not null)
            text.Append("Attached are the summary (PDF), the spends sheet (CSV) and the receipts and bills in one zip file.\n");
        else if (pack.TooBigToAttach)
            text.Append(CultureInfo.InvariantCulture,
                $"Attached are the summary (PDF) and the spends sheet (CSV). The receipts and bills come to {Megabytes(pack.Bytes)}, too big to attach, so they are in the month's folder ({pack.Folder}); let me know how you'd like them.\n");
        else
            text.Append("Attached are the summary (PDF) and the spends sheet (CSV).\n");
        text.Append(CultureInfo.InvariantCulture, $"\nThank you,\n{myName}");
        return ($"{pack.Name}: receipts and statements for {MonthName(month)}", text.ToString());
    }

    /// <summary>"23.4 MB".</summary>
    public static string Megabytes(long bytes) => (bytes / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " MB";

    private static string Csv(string? text) => text is null ? "" : text.Contains(',', StringComparison.Ordinal) || text.Contains('"', StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal)
        ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
}

/// <summary>The lines of the Your month-end card, from a run's result.</summary>
public static class MonthEndLines
{
    /// <summary>"Packs ready for 2 companies for November: 31 receipts, 2 bills, 1 statement", or null when the step was off.</summary>
    public static string? Packs(MonthEndResult result)
    {
        if (!result.PackMade)
            return null;
        if (result.Packs.Count == 0)
            return "No companies to make a pack for";
        var month = result.Month.ToString("MMMM", CultureInfo.InvariantCulture);
        var who = result.Packs.Count == 1 ? $"Pack ready for {result.Packs[0].Name}" : $"Packs ready for {result.Packs.Count} companies";
        return $"{who} for {month}: {Wording.Count(result.Packs.Sum(p => p.Receipts), "receipt")}, {Wording.Count(result.Packs.Sum(p => p.Bills), "bill")}, {Wording.Count(result.Packs.Sum(p => p.Statements), "statement")}";
    }

    /// <summary>"3 receipts still missing: Sam 2, Alex 1", "Every receipt for November is in", or null when the step was off.</summary>
    public static string? Missing(MonthEndResult result, CardSettings cards)
    {
        if (!result.MissingChecked)
            return null;
        var groups = FridayReconcile.ChaseGroups(result.Spends, cards);
        var missing = groups.Sum(g => g.Spends.Count);
        if (missing == 0)
            return $"Every receipt for {result.Month.ToString("MMMM", CultureInfo.InvariantCulture)} is in";
        var who = groups.Select(g => $"{g.Holder?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "no card holder"} {g.Spends.Count}");
        return $"{Wording.Count(missing, "receipt")} still missing: {string.Join(", ", who)}";
    }

    /// <summary>The other-company flags still to see to: not moved, and the spend still on the company it was on.</summary>
    public static IReadOnlyList<CompanyFlag> OtherCompany(MonthEndResult result) =>
        [.. result.OtherCompany.Where(f => !f.Moved && (result.Spends.FirstOrDefault(s => s.EntryId == f.EntryId) is not { } spend || spend.CompanyId == f.From))];

    /// <summary>The spends still wanting a category, with what was suggested (the ones set and then undone included).</summary>
    public static IReadOnlyList<CategoryFix> ToChoose(MonthEndResult result)
    {
        var all = result.CategoriesUndone ? result.CategoriesToChoose.Concat(result.CategoriesSet) : result.CategoriesToChoose;
        return [.. all.Where(c => result.Spends.FirstOrDefault(s => s.EntryId == c.EntryId) is not { } s || s.NeedsCategory)];
    }

    /// <summary>"1 spend looks like the other company's", or null.</summary>
    public static string? Companies(MonthEndResult result)
    {
        if (!result.TidyChecked)
            return null;
        var flags = OtherCompany(result).Count;
        return flags == 0 ? null : flags == 1 ? "1 spend looks like the other company's" : $"{flags} spends look like the other company's";
    }

    /// <summary>"Set 1 category from past spends, 1 to choose", or null.</summary>
    public static string? Categories(MonthEndResult result)
    {
        if (!result.TidyChecked)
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

    /// <summary>"Accountant mails ready for 2 companies", naming any company with no accountant set, or null when the step was off.</summary>
    public static string? Accountant(MonthEndResult result, CompanySettings companies)
    {
        if (!result.AccountantReady || result.Packs.Count == 0)
            return null;
        var without = result.Packs.Where(p => WhoFor.Of(companies, p.CompanyId) is not { AccountantEmail.Length: > 0 }).Select(p => p.Name).ToList();
        var line = result.Packs.Count == 1 ? $"A mail to {result.Packs[0].Name}'s accountant is ready to check" : $"Mails to {result.Packs.Count} accountants are ready to check";
        return without.Count == 0 ? line : $"{line}; no accountant's address for {string.Join(" or ", without)}";
    }

    public static bool HasAnything(MonthEndResult result) => result.At != default;

    /// <summary>The lines in order, for Overview, the note and the connector.</summary>
    public static IReadOnlyList<string> All(MonthEndResult result, CardSettings cards, CompanySettings companies) =>
        [.. new[] { Packs(result), Missing(result, cards), Companies(result), Categories(result), Accountant(result, companies) }.OfType<string>()];

    /// <summary>The note when it ran by itself.</summary>
    public static string Note(MonthEndResult result, CardSettings cards, CompanySettings companies) =>
        string.Join(". ", All(result, cards, companies).Take(3)) + ". Click to see it on My day.";
}

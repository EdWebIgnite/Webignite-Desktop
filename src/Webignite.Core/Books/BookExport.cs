using System.Globalization;
using System.Text;
using Webignite.Core.Documents;
using Webignite.Core.Finance;

namespace Webignite.Core.Books;

/// <summary>
/// The books for one company over a period, made from what is kept in Webignite (invoices made here, money in and
/// out, supplier bills), and the files an accountant works from: the journal, trial balance, profit and loss and
/// balance sheet as CSV. Amounts in files are plain numbers with a full stop (InvariantCulture), as spreadsheets and
/// accounting software read them anywhere.
/// </summary>
public static class BookExport
{
    /// <summary>The setting with what was in each company's bank account at the start, by company id (<see cref="NoCompany"/> without companies). Shared with the other PC.</summary>
    public const string OpeningSetting = "book-openings";
    public const string NoCompany = "none";

    /// <summary>
    /// Every entry for one company: with <paramref name="companyId"/> null, what has no company; otherwise that
    /// company's and what has none (from before companies were set up), as the numbering does.
    /// <paramref name="inBankAtStart"/> is what was in its bank account before the first of them (<see cref="Journals.Opening"/>).
    /// </summary>
    public static IReadOnlyList<JournalEntry> For(string? companyId, IEnumerable<StoredDocument> documents, IEnumerable<MoneyEntry> money,
        IEnumerable<SupplierBill> bills, IReadOnlyCollection<Account> chart, decimal inBankAtStart = 0)
    {
        bool Mine(string? id) => id is null || id == companyId;
        var entries = Postings.Books(documents.Where(d => Mine(d.Document.CompanyId)), money.Where(m => Mine(m.CompanyId)), bills.Where(b => Mine(b.CompanyId)), chart);
        return entries.Count > 0 && Journals.Opening(inBankAtStart, entries[0].Date, chart) is { } opening ? [opening, .. entries] : entries;
    }

    /// <summary>The problems that stop the books being right: an entry that doesn't balance, or a trial balance that doesn't.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<JournalEntry> entries, IReadOnlyCollection<Account> chart, DateOnly asOf)
    {
        var problems = entries.Select(e => Journals.Problem(e, chart) is { } p ? $"{e.Date.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}, {e.Memo}: {p}" : null)
            .OfType<string>().ToList();
        if (problems.Count == 0 && !BookReports.Trial([.. chart], entries, asOf).Balances)
            problems.Add("The trial balance doesn't balance.");
        return problems;
    }

    public static string JournalCsv(IReadOnlyList<JournalEntry> entries, IReadOnlyCollection<Account> chart, DateOnly from, DateOnly to)
    {
        var names = chart.ToDictionary(a => a.Code, a => a.Name);
        var csv = new StringBuilder("Date,Entry,Memo,Source,Account code,Account,Party,Debit,Credit\n");
        foreach (var entry in entries.Where(e => e.Date >= from && e.Date <= to).OrderBy(e => e.Date).ThenBy(e => e.Id, StringComparer.Ordinal))
            foreach (var line in entry.Lines)
                csv.Append(Row(Day(entry.Date), entry.Id, entry.Memo, entry.Source.ToString(), line.Account,
                    names.GetValueOrDefault(line.Account, ""), line.Party, Amount(line.Debit), Amount(line.Credit)));
        return csv.ToString();
    }

    public static string TrialBalanceCsv(TrialBalance trial)
    {
        var csv = new StringBuilder($"Trial balance as at {Day(trial.AsOf)}\nAccount code,Account,Debit,Credit\n");
        foreach (var (account, debit, credit) in trial.Rows)
            csv.Append(Row(account.Code, account.Name, Amount(debit), Amount(credit)));
        csv.Append(Row("", "Total", Amount(trial.TotalDebit), Amount(trial.TotalCredit)));
        return csv.ToString();
    }

    public static string ProfitAndLossCsv(ProfitAndLoss report)
    {
        var csv = new StringBuilder($"Profit and loss, {Day(report.From)} to {Day(report.To)}\nSection,Account code,Account,Amount\n");
        foreach (var i in report.Income)
            csv.Append(Row("Income", i.Account.Code, i.Account.Name, Amount(i.Amount)));
        csv.Append(Row("Income", "", "Total income", Amount(report.TotalIncome)));
        foreach (var e in report.Expenses)
            csv.Append(Row("Expenses", e.Account.Code, e.Account.Name, Amount(e.Amount)));
        csv.Append(Row("Expenses", "", "Total expenses", Amount(report.TotalExpenses)));
        csv.Append(Row("", "", "Profit", Amount(report.Profit)));
        return csv.ToString();
    }

    public static string BalanceSheetCsv(BalanceSheet sheet)
    {
        var csv = new StringBuilder($"Balance sheet as at {Day(sheet.AsOf)}\nSection,Account code,Account,Amount\n");
        void Section(string name, IEnumerable<AccountTotal> rows)
        {
            foreach (var r in rows)
                csv.Append(Row(name, r.Account.Code, r.Account.Name, Amount(r.Amount)));
        }
        Section("Assets", sheet.Assets);
        csv.Append(Row("Assets", "", "Total assets", Amount(sheet.TotalAssets)));
        Section("Liabilities", sheet.Liabilities);
        csv.Append(Row("Liabilities", "", "Total liabilities", Amount(sheet.TotalLiabilities)));
        Section("Equity", sheet.Equity);
        csv.Append(Row("Equity", "", "Profit this tax year", Amount(sheet.ProfitThisYear)));
        csv.Append(Row("Equity", "", "Total equity", Amount(sheet.TotalEquity)));
        return csv.ToString();
    }

    /// <summary>The name of the folder the files go in: "Webignite books 2027 tax year", with the company's name when there is one.</summary>
    public static string FolderName(DateOnly asOf, string? company) =>
        Files.FileNames.Safe($"Webignite books {TaxYears.Name(asOf)}" + (string.IsNullOrWhiteSpace(company) ? "" : ", " + company.Trim()));

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Amount(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Row(params string?[] cells) => string.Join(",", cells.Select(Cell)) + "\n";

    private static string Cell(string? text) =>
        text is null ? "" : text.AsSpan().IndexOfAny(",\"\n\r") >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
}

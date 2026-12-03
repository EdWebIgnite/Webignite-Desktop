using Webignite.Core.Books;
using Webignite.Core.Finance;

namespace Webignite.Tests;

public sealed class BookExportTests
{
    private static readonly DateOnly Day = new(2026, 10, 1);

    private static StoredDocument Paid(string? company, decimal amount)
    {
        var at = new DateTimeOffset(Day.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(2));
        var issued = OwnInvoicing.Issue(Samples.Stored(Samples.Completed(Samples.NewInvoice(Samples.Priced("Website, \"phase 1\"", 1, amount)) with
            { CompanyId = company, Date = Day, Customer = new Customer { Name = "Karoo Coffee" } })), [], at)!;
        return OwnInvoicing.Record(issued, amount, Day.AddDays(5), null, at.AddDays(5))!;
    }

    [Fact]
    public void A_companys_books_hold_its_own_and_what_has_no_company()
    {
        var chart = ChartOfAccounts.Default;
        var docs = new[] { Paid("a", 1000m), Paid("b", 2000m), Paid(null, 300m) };
        var money = new[] { new MoneyEntry { Id = "m", Kind = EntryKind.Expense, Date = Day, Amount = 50m, Category = "Bank fees", CompanyId = "b" } };
        var profit = BookReports.Profit([.. chart], BookExport.For("a", docs, money, [], chart), TaxYears.Start(Day), Day.AddDays(30));
        Assert.Equal((1300m, 0m), (profit.TotalIncome, profit.TotalExpenses));
    }

    [Fact]
    public void The_files_for_the_accountant_are_plain_csv_that_add_up()
    {
        var chart = ChartOfAccounts.Default;
        var entries = BookExport.For(null, [Paid(null, 1234.5m)], [], [], chart);
        var asOf = Day.AddDays(30);

        var journal = BookExport.JournalCsv(entries, chart, TaxYears.Start(asOf), asOf);
        var rows = Webignite.Core.Files.Csv.Read(journal);
        Assert.Equal(["Date", "Entry", "Memo", "Source", "Account code", "Account", "Party", "Debit", "Credit"], rows[0]);
        Assert.Equal(rows.Skip(1).Sum(r => decimal.Parse(r[7], System.Globalization.CultureInfo.InvariantCulture)),
            rows.Skip(1).Sum(r => decimal.Parse(r[8], System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Contains("1234.50", journal, StringComparison.Ordinal);

        var trial = BookExport.TrialBalanceCsv(BookReports.Trial([.. chart], entries, asOf));
        Assert.Contains("Total,1234.50,1234.50", trial, StringComparison.Ordinal);
        Assert.Contains("Profit,1234.50", BookExport.ProfitAndLossCsv(BookReports.Profit([.. chart], entries, TaxYears.Start(asOf), asOf)), StringComparison.Ordinal);
        Assert.Contains("Total assets,1234.50", BookExport.BalanceSheetCsv(BookReports.Balances([.. chart], entries, asOf)), StringComparison.Ordinal);
        Assert.Empty(BookExport.Problems(entries, chart, asOf));
    }

    [Fact]
    public void The_folder_is_named_for_the_tax_year_and_company()
    {
        Assert.Equal("Webignite books 2027 tax year, Mercer Studio", BookExport.FolderName(Day, "Mercer Studio"));
        Assert.Equal("Webignite books 2027 tax year", BookExport.FolderName(Day, null));
    }
}

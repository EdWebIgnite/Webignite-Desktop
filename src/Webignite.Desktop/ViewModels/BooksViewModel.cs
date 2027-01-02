using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Books;
using Webignite.Core.Documents;

namespace Webignite.Desktop.ViewModels;

/// <summary>A line in one of the books' reports: the account and its amount, or a total in bold.</summary>
public sealed record BookRow(string Code, string Name, string Amount, bool Strong = false);

/// <summary>
/// The books under Money: profit and loss for the tax year, the balance sheet and trial balance on a day, worked out
/// from invoices made here, money in and out and supplier bills (<see cref="BookExport"/>), never typed or stored.
/// Export writes the files an accountant works from. Each company keeps its own books, so one has to be picked
/// when there are several.
/// </summary>
public partial class BooksViewModel : ViewModelBase, IRefreshable
{
    private readonly AppServices services;
    private readonly Func<string?> companyId;

    /// <param name="companyId">The company picked on the Money page, or null for all.</param>
    public BooksViewModel(AppServices services, Func<string?> companyId)
    {
        this.services = services;
        this.companyId = companyId;
        var today = DateOnly.FromDateTime(DateTime.Today);
        Years = [new(TaxYears.Name(today), today), new(TaxYears.Name(TaxYears.Start(today).AddDays(-1)), TaxYears.Start(today).AddDays(-1))];
        Year = Years[0];
        Refresh();
    }

    /// <summary>This tax year (to today) and last (to its end).</summary>
    public IReadOnlyList<Choice<DateOnly>> Years { get; }

    [ObservableProperty]
    public partial Choice<DateOnly> Year { get; set; }

    partial void OnYearChanged(Choice<DateOnly> value) => Refresh();

    public ObservableCollection<BookRow> Profit { get; } = [];
    public ObservableCollection<BookRow> Balances { get; } = [];
    public ObservableCollection<BookRow> Trial { get; } = [];

    [ObservableProperty] public partial string ProfitTitle { get; set; } = "";
    [ObservableProperty] public partial string BalanceTitle { get; set; } = "";
    [ObservableProperty] public partial string Problems { get; set; } = "";
    [ObservableProperty] public partial string Note { get; set; } = "";

    /// <summary>Several companies and none picked: each has its own books, so nothing is shown until one is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBooks))]
    public partial bool NeedsCompany { get; set; }

    public bool ShowsBooks => !NeedsCompany;

    private IReadOnlyList<JournalEntry> entries = [];

    // Whose opening balance is in the box, so a refresh doesn't undo what is being typed.
    private string? openingFor;

    /// <summary>What was in the bank before the first entry here, as typed.</summary>
    [ObservableProperty] public partial string Opening { get; set; } = "";
    [ObservableProperty] public partial string OpeningMessage { get; set; } = "";

    [RelayCommand]
    private void SaveOpening()
    {
        decimal amount = 0;
        if (Opening.Trim().Length > 0)
        {
            if (Money.Parse(Opening) is not { } typed)
            {
                OpeningMessage = "Type an amount, or leave it empty.";
                return;
            }
            amount = Money.Cents(typed);
        }
        var openings = new Dictionary<string, decimal>(services.Settings.BookOpenings) { [Company() ?? BookExport.NoCompany] = amount };
        if (amount == 0)
            openings.Remove(Company() ?? BookExport.NoCompany);
        services.Settings.BookOpenings = openings;
        Refresh();
        OpeningMessage = "Saved.";
    }

    // The company picked, or the only one when just one is set up.
    private string? Company()
    {
        var companies = services.Settings.Companies.Companies;
        return companyId() ?? (companies.Count == 1 ? companies[0].Id : null);
    }

    public void Refresh()
    {
        var companies = services.Settings.Companies.Companies;
        var id = Company();
        NeedsCompany = id is null && companies.Count > 1;
        Profit.Clear();
        Balances.Clear();
        Trial.Clear();
        if (NeedsCompany)
            return;
        var asOf = Year.Value;
        var chart = ChartOfAccounts.Default;
        var currency = companies.FirstOrDefault(c => c.Id == id)?.Currency is { Length: 3 } own ? own : null;
        string Show(decimal amount) => Money.Show(amount, currency);

        var documents = services.Documents.List();
        var money = services.Store.ListEntries(new DateOnly(2000, 1, 1), asOf);
        var bills = services.Store.ListSupplierBills();
        entries = BookExport.For(id, documents, money, bills, chart,
            services.Settings.BookOpenings.GetValueOrDefault(id ?? BookExport.NoCompany), CompanyBilling.HoldsTheRest(services.Settings.Companies, id),
            services.Settings.Companies, Money.CurrencyOf(currency));
        if (openingFor != (id ?? BookExport.NoCompany))
        {
            openingFor = id ?? BookExport.NoCompany;
            Opening = services.Settings.BookOpenings.TryGetValue(openingFor, out var kept) ? kept.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "";
            OpeningMessage = "";
        }
        var from = TaxYears.Start(asOf);
        var profit = BookReports.Profit([.. chart], entries, from, asOf);
        ProfitTitle = $"Profit and loss, {from:d MMM yyyy} to {asOf:d MMM yyyy}";
        foreach (var i in profit.Income)
            Profit.Add(new(i.Account.Code, i.Account.Name, Show(i.Amount)));
        Profit.Add(new("", "Total income", Show(profit.TotalIncome), true));
        foreach (var e in profit.Expenses)
            Profit.Add(new(e.Account.Code, e.Account.Name, Show(e.Amount)));
        Profit.Add(new("", "Total expenses", Show(profit.TotalExpenses), true));
        Profit.Add(new("", profit.Profit >= 0 ? "Profit" : "Loss", Show(Math.Abs(profit.Profit)), true));

        var sheet = BookReports.Balances([.. chart], entries, asOf);
        BalanceTitle = $"Balance sheet on {asOf:d MMM yyyy}";
        foreach (var a in sheet.Assets)
            Balances.Add(new(a.Account.Code, a.Account.Name, Show(a.Amount)));
        Balances.Add(new("", "Total assets", Show(sheet.TotalAssets), true));
        foreach (var l in sheet.Liabilities)
            Balances.Add(new(l.Account.Code, l.Account.Name, Show(l.Amount)));
        Balances.Add(new("", "Total liabilities", Show(sheet.TotalLiabilities), true));
        foreach (var e in sheet.Equity)
            Balances.Add(new(e.Account.Code, e.Account.Name, Show(e.Amount)));
        Balances.Add(new("", "Profit this tax year", Show(sheet.ProfitThisYear)));
        Balances.Add(new("", "Total equity", Show(sheet.TotalEquity), true));

        var trial = BookReports.Trial([.. chart], entries, asOf);
        foreach (var (account, debit, credit) in trial.Rows)
            Trial.Add(new(account.Code, account.Name, debit > 0 ? Show(debit) + " debit" : Show(credit) + " credit"));
        Trial.Add(new("", "Total debits and credits", $"{Show(trial.TotalDebit)} and {Show(trial.TotalCredit)}", true));

        var problems = BookExport.Problems(entries, chart, asOf);
        Problems = problems.Count == 0 ? "" : string.Join("\n", problems.Take(10));
        Note = entries.Count == 0
            ? "Nothing in the books yet. Invoices made final in Ignis, money in and out, and supplier bills all post here by themselves."
            : $"{entries.Count} entries, from invoices made final in Ignis, payments, credit notes, money in and out, and supplier bills. "
              + (trial.Balances && sheet.Balances ? "Everything balances." : "Something doesn't balance: see above.");
        if (BookExport.LeftOut(id, documents, money, bills, services.Settings.Companies, currency) is { Length: > 0 } leftOut)
            Note += " " + leftOut;
    }

    /// <summary>
    /// Writes the journal, trial balance, profit and loss and balance sheet as CSV files to a folder in Documents,
    /// then shows the folder, ready to send to the accountant.
    /// </summary>
    [RelayCommand]
    private void Export()
    {
        if (NeedsCompany)
            return;
        var asOf = Year.Value;
        var chart = ChartOfAccounts.Default;
        var company = services.Settings.Companies.Companies.FirstOrDefault(c => c.Id == Company())?.Name;
        try
        {
            var folder = Path.Combine(Webignite.Data.OwnPlaces.Folder(Environment.SpecialFolder.MyDocuments), "Webignite", BookExport.FolderName(asOf, company));
            Directory.CreateDirectory(folder);
            var from = TaxYears.Start(asOf);
            // With the mark that tells Excel it is UTF-8, or accents in names come out wrong.
            File.WriteAllText(Path.Combine(folder, "Journal.csv"), BookExport.JournalCsv(entries, chart, from, asOf), Encoding.UTF8);
            File.WriteAllText(Path.Combine(folder, "Trial balance.csv"), BookExport.TrialBalanceCsv(BookReports.Trial([.. chart], entries, asOf)), Encoding.UTF8);
            File.WriteAllText(Path.Combine(folder, "Profit and loss.csv"), BookExport.ProfitAndLossCsv(BookReports.Profit([.. chart], entries, from, asOf)), Encoding.UTF8);
            File.WriteAllText(Path.Combine(folder, "Balance sheet.csv"), BookExport.BalanceSheetCsv(BookReports.Balances([.. chart], entries, asOf)), Encoding.UTF8);
            Note = $"Saved to {folder}. Send the four files to your accountant.";
            services.Go.Folder(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Webignite.Data.AppLog.Write("Saving the books for the accountant", e);
            Note = "Couldn't save the files: " + e.Message;
        }
    }
}

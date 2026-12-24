using Webignite.Core.Clients;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core;

namespace Webignite.Desktop.ViewModels;

/// <summary>Reports from the money typed into the Money module: month by month, tax year, clients and costs.</summary>
public partial class ReportsViewModel : ViewModelBase, IRefreshable
{
    private const double BarWidth = 220;
    private readonly AppServices services;
    private readonly Action<DateOnly>? openMonth;

    private readonly Func<string?> company;

    /// <param name="openMonth">Opens a month under Money's Month tab, when a row is clicked.</param>
    /// <param name="company">The company picked on the page, or null for all of them.</param>
    public ReportsViewModel(AppServices services, Action<DateOnly>? openMonth = null, Func<string?>? company = null)
    {
        this.company = company ?? (() => null);
        this.services = services;
        this.openMonth = openMonth;
        Refresh();
    }

    /// <summary>A month's row clicked: that month under Month, to see what went in and out.</summary>
    public void OpenMonth(MonthRowViewModel row) => openMonth?.Invoke(row.First);

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public ObservableCollection<MonthRowViewModel> Months { get; } = [];
    public ObservableCollection<TotalRowViewModel> Categories { get; } = [];

    [ObservableProperty] public partial string TaxYearTitle { get; set; } = "";
    [ObservableProperty] public partial string TaxYearReceived { get; set; } = "";
    [ObservableProperty] public partial string TaxYearExpenses { get; set; } = "";
    [ObservableProperty] public partial string TaxYearLeftOver { get; set; } = "";
    [ObservableProperty] public partial bool TaxYearShort { get; set; }
    [ObservableProperty] public partial string AverageReceived { get; set; } = "";

    /// <summary>"R 12 000.00 more than by this date last tax year." Empty when there is nothing to compare.</summary>
    [ObservableProperty] public partial string TaxYearChange { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; }


    /// <summary>Clients by what they brought in, this tax year or the last 12 months.</summary>
    public ObservableCollection<ClientShareRowViewModel> ClientShares { get; } = [];
    public bool HasClientShares => ClientShares.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClientsTitle), nameof(ClientsLastYear))]
    public partial bool ClientsTaxYear { get; set; } = true;

    public bool ClientsLastYear => !ClientsTaxYear;
    public string ClientsTitle => ClientsTaxYear ? "Clients, this tax year" : "Clients, last 12 months";

    [RelayCommand]
    private void ShowTaxYear() => ClientsTaxYear = true;

    [RelayCommand]
    private void ShowLastYear() => ClientsTaxYear = false;

    partial void OnClientsTaxYearChanged(bool value) => Refresh();
    public bool HasCategories => Categories.Count > 0;

    public void Refresh()
    {
        services.CatchUp();
        var from = Dates.MonthStart(Today).AddMonths(-11);
        var taxStart = Dates.TaxYear(Today).From;
        // Back to the start of last tax year, so this tax year can be set against it.
        var start = taxStart.AddYears(-1) < from ? taxStart.AddYears(-1) : from;
        var picked = company();
        var entries = services.Store.ListEntries(start, Today.AddYears(1)).Where(e => CompanyBilling.Passes(e.CompanyId, picked)).ToList();
        var lastYear = entries.Where(e => e.Date >= from).ToList();
        IsEmpty = !entries.Any(e => e.Date >= from || e.Date >= taxStart);

        var months = Ledger.Months(lastYear, Today, 12);
        var max = Math.Max(1m, months.Max(m => Math.Max(m.Received, m.Expenses)));
        Months.Clear();
        foreach (var m in months.Reverse())
            Months.Add(new MonthRowViewModel(m, (double)(m.Received / max) * BarWidth, (double)(m.Expenses / max) * BarWidth));

        var taxYear = entries.Where(e => e.Date >= taxStart && e.Date <= Today).ToList();
        var received = Ledger.Sum(taxYear, EntryKind.Received);
        var expenses = Ledger.Sum(taxYear, EntryKind.Expense);
        TaxYearTitle = $"Tax year so far, 1 March {taxStart.Year} to today";
        TaxYearReceived = Money.Show(received);
        TaxYearExpenses = Money.Show(expenses);
        TaxYearLeftOver = Money.Show(received - expenses);
        TaxYearShort = received < expenses;
        TaxYearChange = Trends.AgainstLastTaxYear(entries, Today) ?? "";

        AverageReceived = Ledger.AverageReceived(months);

        ClientShares.Clear();
        var known = services.Clients.List();
        foreach (var share in Ledger.ByClient(entries, ClientsTaxYear ? taxStart : from, Today))
            ClientShares.Add(new ClientShareRowViewModel(share, ClientDirectory.Find(known, share.Name), services));
        Categories.Clear();
        var categories = Ledger.ByCategory(lastYear, from, Today);
        foreach (var c in categories)
            Categories.Add(new TotalRowViewModel(c, (double)(c.Amount / Math.Max(1m, categories[0].Amount))));
        OnPropertyChanged(nameof(HasClientShares));
        OnPropertyChanged(nameof(HasCategories));
    }
}

public sealed class MonthRowViewModel(MonthTotals totals, double receivedBar, double expensesBar)
{
    public DateOnly First => totals.First;
    public string Month => totals.First.ToString("MMM yyyy");
    public string Received => Money.Show(totals.Received);
    public string Expenses => Money.Show(totals.Expenses);
    public string LeftOver => Money.Show(totals.LeftOver);
    public bool IsShort => totals.LeftOver < 0;
    public double ReceivedBar => receivedBar;
    public double ExpensesBar => expensesBar;
}

/// <summary>A row in the clients or costs list. Share is this amount against the biggest in the list, 0 to 1.</summary>
public sealed class TotalRowViewModel(NamedTotal total, double share)
{
    public string Name => total.Name;
    public string Amount => Money.Show(total.Amount);
    public double Share => share;
}

/// <summary>One client in the Reports list: what they brought in, their share, and a way to open their page.</summary>
public sealed partial class ClientShareRowViewModel(ClientShare share, Client? client, AppServices services)
{
    public string Name => share.Name;
    public string Amount => Money.Show(share.Amount);
    public string Percent => share.Percent;
    public double Share => share.OfBiggest;
    public bool CanOpen => client is not null;

    [RelayCommand]
    private void Open()
    {
        if (client is not null)
            services.Go.Client(client);
    }
}

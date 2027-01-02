using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Documents;
using Webignite.Core.Finance;
using Webignite.Core;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// The Money module: what came in and went out in a month, and the expenses that repeat monthly.
/// Amounts are typed in here by hand. Nothing is sent to Xero.
/// </summary>
public partial class MoneyViewModel : ViewModelBase, IHasSpot, IRefreshable, IDisposable
{
    /// <summary>Let go: what was typed is saved first.</summary>
    public void Dispose()
    {
        planSave?.Stop();
        SaveTyped();
        GC.SuppressFinalize(this);
    }

    private readonly AppServices services;

    public MoneyViewModel(AppServices services)
    {
        this.services = services;
        Month = Dates.MonthStart(Today);
        OutCategory = ExpenseCategories.All[0];
        RecCategory = ExpenseCategories.All[0];
        Companies = new CompanySwitch(services, Refresh);
        Refresh();
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    // What the totals count: money in the currency of the company picked, or the one all of them use (MoneyCurrency.Page).
    internal string PageCurrency => MoneyCurrency.Page(services.Settings.Companies, Companies.CompanyId);

    internal string CurrencyOf(MoneyEntry entry) => MoneyCurrency.Of(entry, services.Settings.Companies);

    /// <summary>All companies or one: the month, the bills and what is added follow it.</summary>
    public CompanySwitch Companies { get; }

    /// <summary>Showing the reports (the tax year, month by month, clients and costs) in place of the month.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonth), nameof(Reports), nameof(Blurb))]
    public partial bool IsReports { get; set; }

    public bool IsMonth => !IsReports && !IsExpected && !IsCards && !IsBooks;

    public string Spot => IsReports ? "reports" : IsExpected ? "expected" : IsCards ? "cards" : IsBooks ? "books" : "month";

    public bool ShowSpot(string spot)
    {
        switch (spot)
        {
            case "reports": IsReports = true; break;
            case "expected": IsExpected = true; break;
            case "cards": IsCards = true; break;
            case "books": IsBooks = true; break;
            default: ShowMonth(); break;
        }
        return Spot == spot;
    }

    /// <summary>Showing the Books tab: profit and loss, balance sheet and trial balance, and the export for the accountant.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonth), nameof(Books), nameof(Blurb))]
    public partial bool IsBooks { get; set; }

    private BooksViewModel? books;

    /// <summary>The Books tab, built the first time it is asked for, for the company picked.</summary>
    public BooksViewModel? Books => IsBooks ? books ??= new BooksViewModel(services, () => Companies.CompanyId) : null;

    partial void OnIsBooksChanged(bool value)
    {
        if (value)
        {
            SaveTyped();
            IsReports = IsExpected = IsCards = false;
            books?.Refresh();
        }
    }

    [RelayCommand]
    private void ShowBooks() => IsBooks = true;

    /// <summary>Showing the Cards tab: cards, budgets, receipts due and spends that look like the other company's.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonth), nameof(CardsTab), nameof(Blurb))]
    public partial bool IsCards { get; set; }

    private CardsViewModel? cards;

    /// <summary>The Cards tab, built the first time it is asked for.</summary>
    /// <summary>The Cards tab: business card spends, budgets and the 24 hour receipt clock, for the books.</summary>
    public bool ShowsCards => true;

    public CardsViewModel? CardsTab => IsCards ? cards ??= new CardsViewModel(services) : null;

    partial void OnIsCardsChanged(bool value)
    {
        if (value)
        {
            SaveTyped();
            IsReports = IsExpected = IsBooks = false;
            cards?.Refresh();
        }
    }

    [RelayCommand]
    private void ShowCards() => IsCards = true;

    /// <summary>Showing the Expected tab: money that may come in, typed by hand and kept on this PC.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonth), nameof(Expected), nameof(Blurb))]
    public partial bool IsExpected { get; set; }

    private ExpectedIncomeViewModel? expected;

    /// <summary>The Expected tab, built the first time it is asked for.</summary>
    public ExpectedIncomeViewModel? Expected => IsExpected ? expected ??= new ExpectedIncomeViewModel(services) : null;

    partial void OnIsExpectedChanged(bool value)
    {
        if (value)
        {
            SaveTyped();
            IsReports = IsCards = IsBooks = false;
            expected?.Refresh();
        }
    }

    [RelayCommand]
    private void ShowExpected() => IsExpected = true;

    private ReportsViewModel? reports;

    /// <summary>The reports, built the first time they are asked for.</summary>
    public ReportsViewModel? Reports => IsReports ? reports ??= new ReportsViewModel(services, OpenMonth, () => Companies.CompanyId) : null;

    public string Blurb => IsBooks ? "The books, worked out from invoices made here, money in and out, and supplier bills."
        : IsCards ? "The cards, their budgets this month, receipts still to get in and spends on the wrong company."
        : IsExpected ? "What you think is coming, typed by hand. Only on this PC."
        : IsReports
        ? "Worked out from what you enter under Month."
        : "Money in and out this month, and the bills you owe.";

    partial void OnIsReportsChanged(bool value)
    {
        if (value)
        {
            SaveTyped();
            IsExpected = IsCards = IsBooks = false;
            reports?.Refresh();
        }
    }

    [RelayCommand]
    private void ShowMonth() => IsReports = IsExpected = IsCards = IsBooks = false;

    [RelayCommand]
    private void ShowReports() => IsReports = true;

    public IReadOnlyList<string> Categories => ExpenseCategories.All;
    public IReadOnlyList<string> ClientNames { get; private set; } = [];
    public ObservableCollection<EntryRowViewModel> ReceivedRows { get; } = [];
    public ObservableCollection<EntryRowViewModel> ExpenseRows { get; } = [];
    public ObservableCollection<RecurringRowViewModel> RecurringRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MonthTitle), nameof(IsThisMonth))]
    public partial DateOnly Month { get; set; }

    public string MonthTitle => Month.ToString("MMMM yyyy");
    public bool IsThisMonth => Month == Dates.MonthStart(Today);

    [ObservableProperty] public partial string Received { get; set; } = "";
    [ObservableProperty] public partial string Expenses { get; set; } = "";
    [ObservableProperty] public partial string LeftOver { get; set; } = "";
    [ObservableProperty] public partial bool IsShort { get; set; }
    [ObservableProperty] public partial string RecurringSummary { get; set; } = "";

    // Money received
    [ObservableProperty] public partial DateTime? InDate { get; set; }
    [ObservableProperty] public partial string InAmount { get; set; } = "";
    [ObservableProperty] public partial string InFrom { get; set; } = "";
    [ObservableProperty] public partial string InNote { get; set; } = "";
    [ObservableProperty] public partial string InMessage { get; set; } = "";

    // Expense
    [ObservableProperty] public partial DateTime? OutDate { get; set; }
    [ObservableProperty] public partial string OutAmount { get; set; } = "";
    [ObservableProperty] public partial string OutTo { get; set; } = "";
    [ObservableProperty] public partial string OutCategory { get; set; }
    [ObservableProperty] public partial string OutMessage { get; set; } = "";

    // Monthly expense
    [ObservableProperty] public partial string RecName { get; set; } = "";
    [ObservableProperty] public partial string RecAmount { get; set; } = "";
    [ObservableProperty] public partial string RecDay { get; set; } = "1";
    [ObservableProperty] public partial string RecCategory { get; set; }
    [ObservableProperty] public partial string RecMessage { get; set; } = "";

    public bool HasReceived => ReceivedRows.Count > 0;
    public bool HasExpenses => ExpenseRows.Count > 0;
    public bool HasRecurring => RecurringRows.Count > 0;

    [RelayCommand]
    private void PreviousMonth() => ShowMonth(Month.AddMonths(-1));

    [RelayCommand]
    private void NextMonth() => ShowMonth(Month.AddMonths(1));

    [RelayCommand]
    private void ThisMonth() => ShowMonth(Dates.MonthStart(Today));

    /// <summary>Shows a month under the Month tab, e.g. one clicked in the reports.</summary>
    public void OpenMonth(DateOnly month)
    {
        ShowMonth();
        ShowMonth(Dates.MonthStart(month));
    }

    private void ShowMonth(DateOnly month)
    {
        Month = month;
        Refresh();
    }

    [RelayCommand]
    private void AddReceived()
    {
        var entry = new MoneyEntry
        {
            Id = MoneyEntry.NewId(),
            Kind = EntryKind.Received,
            Date = InDate is { } d ? DateOnly.FromDateTime(d) : Today,
            Amount = Money.Parse(InAmount) ?? 0,
            Party = Blank(InFrom),
            Note = Blank(InNote),
            CompanyId = BankCompany,
            Created = DateTimeOffset.UtcNow,
        };
        if (Problem(entry) is { } problem)
        {
            InMessage = problem;
            return;
        }
        services.Store.SaveEntry(entry);
        InAmount = InFrom = InNote = InMessage = "";
        ShowMonth(Dates.MonthStart(entry.Date));
    }

    [RelayCommand]
    private void AddExpense()
    {
        var entry = new MoneyEntry
        {
            Id = MoneyEntry.NewId(),
            Kind = EntryKind.Expense,
            Date = OutDate is { } d ? DateOnly.FromDateTime(d) : Today,
            Amount = Money.Parse(OutAmount) ?? 0,
            Party = Blank(OutTo),
            Category = OutCategory,
            CompanyId = BankCompany,
            Created = DateTimeOffset.UtcNow,
        };
        if (Problem(entry) is { } problem)
        {
            OutMessage = problem;
            return;
        }
        if (WithReceipt(entry, OutReceiptPath, text => OutMessage = text) is not { } kept)
            return;
        services.Store.SaveEntry(kept);
        OutAmount = OutTo = OutMessage = "";
        OutReceiptPath = null;
        ShowMonth(Dates.MonthStart(entry.Date));
    }

    private static string? Problem(MoneyEntry entry) => Ledger.Check(entry, Today).FirstOrDefault();

    [RelayCommand]
    private void AddRecurring()
    {
        var recurring = new RecurringExpense
        {
            Id = RecurringExpense.NewId(),
            Name = RecName.Trim(),
            Amount = Money.Parse(RecAmount) ?? 0,
            DayOfMonth = int.TryParse(RecDay.Trim(), out var day) ? day : 0,
            Category = RecCategory,
            CompanyId = BankCompany,
            Starts = Dates.MonthStart(Today),
            Created = DateTimeOffset.UtcNow,
        };
        if (RecurringExpenses.Check(recurring).FirstOrDefault() is { } problem)
        {
            RecMessage = problem;
            return;
        }
        services.Store.SaveRecurring(recurring);
        services.CatchUpNow();
        RecName = RecAmount = RecMessage = "";
        RecDay = "1";
        Refresh();
    }

    /// <summary>How much the app moves, for the fade on a removed row.</summary>
    internal Motion Motion => services.Settings.Appearance.Motion;

    public void Delete(MoneyEntry entry)
    {
        var removed = services.Documents.RemoveMoney(entry);
        Refresh();
        // Said, as it changes more than this page: the invoice or bill it paid is owed again.
        var owed = removed.Invoice is { } invoice ? $". {Webignite.Core.Documents.OwnInvoicing.NumberOf(invoice) ?? "The invoice"} is owed again"
            : removed.Bill is { } bill ? $". The bill from {bill.Supplier} is owed again" : "";
        services.OfferUndo($"Removed {Money.Show(entry.Amount, CurrencyOf(entry))}{(entry.Party is { } p ? " " + (entry.Kind == EntryKind.Received ? "from " : "to ") + p : "")}{owed}", () =>
        {
            services.Documents.PutBackMoney(removed, DateTimeOffset.Now);
            Refresh();
        });
    }

    /// <summary>
    /// A received payment's or an expense's right-click menu: the invoice or bill it came from, the client, its
    /// receipt, the other company, Remove.
    /// </summary>
    public IReadOnlyList<MenuLine> EntryMenu(MoneyEntry entry)
    {
        var lines = new List<MenuLine>();
        if (entry.DocumentId is { } documentId && services.Documents.Get(documentId) is { } invoice)
            lines.Add(new("Open the invoice", () => services.Go.Document(services.Documents.Get(invoice.Id) ?? invoice)));
        if (entry.BillId is { } billId && services.Store.ListSupplierBills().FirstOrDefault(b => b.Id == billId) is { } bill)
            lines.Add(new("Open the bill", () => OpenBill(bill)));
        if (entry.Kind == EntryKind.Received && services.Clients.Find(entry.Party) is { } client)
            lines.Add(new($"Open {client.Name}", () => services.Go.Client(client)));
        if (entry.Kind == EntryKind.Expense)
        {
            if (entry.Receipt is not null)
                lines.Add(new("Open the receipt", () => OpenReceipt(entry)));
            else if (entry.BillId is null)
                lines.Add(new("Add receipt…", () => AddReceipt(entry).Forget("Adding a receipt", tell: true)));
            lines.AddRange(ShopEditing.MenuLines(services, entry.Party, Refresh, AskShopName));
        }
        lines.Add(MenuLine.Separator);
        lines.AddRange(MoneyMenus.MoveLines(services, entry, Refresh));
        lines.Add(MenuLine.Separator);
        lines.Add(new("Remove", () => Delete(entry)));
        return lines;
    }

    public void SetPaused(RecurringExpense recurring, bool paused)
    {
        // As it is stored now: its amount may have been changed on the other PC since this was shown.
        if (Stored(recurring) is not { } now)
        {
            Refresh();
            return;
        }
        services.Store.SaveRecurring(RecurringExpenses.SetPaused(now, paused, Today));
        services.CatchUpNow();
        Refresh();
    }

    private RecurringExpense? Stored(RecurringExpense recurring) => services.Store.ListRecurring().FirstOrDefault(r => r.Id == recurring.Id);

    public void Stop(RecurringExpense recurring)
    {
        recurring = Stored(recurring) ?? recurring;
        services.Store.DeleteRecurring(recurring.Id);
        Refresh();
        services.OfferUndo($"Stopped {recurring.Name}. Past months stay", () =>
        {
            services.Store.SaveRecurring(recurring);
            services.CatchUpNow();
            Refresh();
        });
    }

    private static string? Blank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // The day the two date boxes were last filled in with.
    private DateTime? datesFor;

    /// <summary>Shows the month. Monthly expenses that came round are added by <see cref="AppServices.CatchUp"/>.</summary>
    public void Refresh()
    {
        if (IsReports)
            reports?.Refresh();
        if (IsExpected)
            expected?.Refresh();
        if (IsBooks)
            books?.Refresh();
        if (IsCards)
            cards?.Refresh();
        services.CatchUp();
        var entries = services.Store.ListEntries(Month, Month.AddMonths(1).AddDays(-1)).Where(e => Companies.Passes(e.CompanyId)).ToList();
        ShopList = services.Settings.Shops;

        ReceivedRows.Clear();
        foreach (var e in entries.Where(e => e.Kind == EntryKind.Received).OrderByDescending(e => e.Date))
            ReceivedRows.Add(new EntryRowViewModel(e, this) { Badge = Companies.Badge(e.CompanyId) });
        ExpenseRows.Clear();
        foreach (var e in entries.Where(e => e.Kind == EntryKind.Expense).OrderByDescending(e => e.Date))
            ExpenseRows.Add(new EntryRowViewModel(e, this) { Badge = Companies.Badge(e.CompanyId) });

        var currency = PageCurrency;
        var companies = services.Settings.Companies;
        var counted = MoneyCurrency.In(entries, companies, currency);
        MissingReceipts = string.Join(" ", new[]
        {
            Ledger.PersonalLine(counted, currency), Ledger.CreditLine(counted, currency), MoneyCurrency.OtherLine(entries, companies, currency), Receipts.MissingLine(entries),
        }.Where(l => !string.IsNullOrEmpty(l)));
        var totals = Ledger.Months(counted, Month, 1)[0];
        Received = Money.Show(totals.Received, currency);
        Expenses = Money.Show(totals.Expenses, currency);
        LeftOver = Money.Show(totals.LeftOver, currency);
        IsShort = totals.LeftOver < 0;

        var recurring = services.Store.ListRecurring().Where(r => Companies.Passes(r.CompanyId)).ToList();
        RecurringRows.Clear();
        foreach (var r in recurring)
            RecurringRows.Add(new RecurringRowViewModel(r, this) { Badge = Companies.Badge(r.CompanyId), Currency = MoneyCurrency.OfCompany(companies, r.CompanyId) });
        var monthly = Money.ShowSum(recurring.GroupBy(r => MoneyCurrency.OfCompany(companies, r.CompanyId)).Select(g => (RecurringExpenses.MonthlyTotal(g, Today), (string?)g.Key)));
        RecurringSummary = recurring.Count == 0
            ? "Set up anything you pay every month once, and it is added to your expenses on its day."
            : $"{monthly} a month. Each one is added to your expenses on its day.";

        ClientNames = ClientPicker.Names(services.Clients.List());
        OnPropertyChanged(nameof(ClientNames));
        RefreshBills();

        var defaultDate = (IsThisMonth ? Today : Month).ToDateTime(TimeOnly.MinValue);
        // Only when another month is shown (or a day went by), so a day picked stays while something else changes.
        if (datesFor != defaultDate)
        {
            datesFor = defaultDate;
            InDate = defaultDate;
            OutDate = defaultDate;
        }

        OnPropertyChanged(nameof(HasReceived));
        OnPropertyChanged(nameof(HasExpenses));
        OnPropertyChanged(nameof(HasRecurring));
        LoadIncome();
    }
}

public partial class EntryRowViewModel(MoneyEntry entry, MoneyViewModel owner) : ViewModelBase
{
    public string Date => entry.Date.ToString("d MMM");
    public string Party => entry.Kind == EntryKind.Expense ? Shops.Show(entry.Party, owner.ShopList) : entry.Party ?? "Not said";

    /// <summary>
    /// The bank's own text under the name, when something else is shown: a spend at one of the named shops (Settings,
    /// Shops), or any line renamed at import (the statement's text kept as <see cref="MoneyEntry.Original"/>).
    /// </summary>
    public string? Raw => entry.Kind == EntryKind.Expense ? Shops.Raw(entry, owner.ShopList) : MoneyEntry.OriginalFor(entry.Original, entry.Party);
    public string Detail => string.Join("  ·  ", new[] { entry.Category, entry.Note, entry.RecurringKey is null ? null : "Monthly" }
        .Where(s => !string.IsNullOrWhiteSpace(s)));
    public bool HasDetail => Detail.Length > 0;
    public string Amount => Money.Show(entry.Amount, owner.CurrencyOf(entry));

    /// <summary>Which company it belongs to, while the page shows them all.</summary>
    public CompanyBadge? Badge { get; init; }

    public bool HasReceipt => entry.Receipt is not null;
    public bool NeedsReceipt => Receipts.IsMissing(entry);
    public string ReceiptTip => entry.Receipt is { } receipt ? $"Open the receipt, {receipt.FileName}" : "";

    /// <summary>Its right-click menu, made when asked for.</summary>
    public IReadOnlyList<MenuLine> Menu() => owner.EntryMenu(entry);

    [RelayCommand]
    private void OpenReceipt() => owner.OpenReceipt(entry);

    [RelayCommand]
    private Task AddReceipt() => owner.AddReceipt(entry);

    /// <summary>On its way out after Delete: the row fades before it is removed.</summary>
    [ObservableProperty]
    public partial bool IsLeaving { get; set; }

    [RelayCommand]
    private void Delete() => Feedback.Leave(owner.Motion, () => IsLeaving = true, () => owner.Delete(entry));
}

public partial class RecurringRowViewModel(RecurringExpense recurring, MoneyViewModel owner) : ViewModelBase
{
    public string Name => recurring.Name;
    public string Detail => recurring.Paused
        ? "Paused"
        : $"On the {Wording.DayOfMonth(recurring.DayOfMonth)} of the month" + (recurring.Category is { } c ? $"  ·  {c}" : "");
    public string Amount => Money.Show(recurring.Amount, Currency);

    /// <summary>Its company's currency.</summary>
    public string? Currency { get; init; }

    /// <summary>Which company pays it, while the page shows them all.</summary>
    public CompanyBadge? Badge { get; init; }

    public string PauseLabel => recurring.Paused ? "Resume" : "Pause";
    public bool IsPaused => recurring.Paused;

    [RelayCommand]
    private void TogglePause() => owner.SetPaused(recurring, !recurring.Paused);

    [RelayCommand]
    private void Stop() => owner.Stop(recurring);
}

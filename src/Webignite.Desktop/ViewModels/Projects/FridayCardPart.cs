using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Alerts;
using Webignite.Core.Documents;
using Webignite.Core.Finance;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// My day's Your Friday reconcile card: one line for each step of the week's reconcile (<see cref="FridayReconciler"/>),
/// each opening its list, made only when opened: the spends missing a receipt, receipts from mail (Undo, Use this, Not
/// this), spends that look like the other company's (Move), categories (Undo, Use this, Open in Money), a chase per card
/// holder, the budgets, overdue invoices (Draft a chase) and payments in, and Draft the weekly summary. Made only when
/// the reconcile ran in the last week; Dismiss hides it until the next.
/// </summary>
public sealed partial class FridayCardPart : ObservableObject
{
    private readonly AppServices services;
    private FridayResult result;

    public FridayCardPart(AppServices services, FridayResult result)
    {
        this.services = services;
        this.result = result;
    }

    /// <summary>The card to show, or null so nothing is built: not run in the last week, or dismissed.</summary>
    public static FridayCardPart? For(AppServices services)
    {
        var result = services.Settings.Friday;
        return services.Settings.PaTools && FridayReconciler.Shows(result, DateOnly.FromDateTime(DateTime.Today)) ? new FridayCardPart(services, result) : null;
    }

    /// <summary>The result changed: the lines are read again; open lists are made again.</summary>
    public void Reload(FridayResult changed)
    {
        result = changed;
        shops = null;
        OnPropertyChanged(string.Empty);
        foreach (var list in Lists)
            if (list.Open)
                list.Fill();
    }

    private IEnumerable<FridayList> Lists => [Spends, Receipts, Companies, Categories, Chase, Budgets, Money];

    public string When => $"{(result.Day == DateOnly.FromDateTime(DateTime.Today) ? "Today" : result.At.ToLocalTime().ToString("dddd", CultureInfo.CurrentCulture))} at {result.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}";

    public string SpendsLine => FridayLines.Spends(result);
    public bool CanOpenSpends => result.Spends.Any(s => s.Missing);

    public string? ReceiptsLine => FridayLines.Receipts(result);
    public bool HasReceiptsLine => ReceiptsLine is not null;
    public bool CanUndoReceipts => !result.KeptUndone && result.Kept.Count > 0;

    public string? CompaniesLine => FridayLines.Companies(result);
    public bool HasCompaniesLine => CompaniesLine is not null;

    public string? CategoriesLine => FridayLines.Categories(result);
    public bool HasCategoriesLine => CategoriesLine is not null;
    public bool CanUndoCategories => !result.CategoriesUndone && result.CategoriesSet.Count > 0;
    public bool CanOpenCategories => FridayLines.ToChoose(result).Count > 0 || CanUndoCategories;

    public string? ChaseLine => FridayLines.Chase(result, services.Settings.Cards);
    public bool HasChaseLine => ChaseLine is not null;

    public string? BudgetsLine => FridayLines.Budgets(result);
    public bool HasBudgetsLine => BudgetsLine is not null;

    public string? MoneyLine => FridayLines.MoneyIn(result);
    public bool HasMoneyLine => MoneyLine is not null;
    public bool CanOpenMoney => result.Overdue.Count + result.Payments.Count > 0;

    public bool HasSummary => result.SummaryReady;

    public string ProblemLine => string.Join(" ", result.Problems);
    public bool HasProblems => result.Problems.Count > 0;

    [ObservableProperty] public partial string Message { get; set; } = "";

    [RelayCommand]
    private void Dismiss() => services.FridayReconcile.Dismiss();

    [RelayCommand]
    private void UndoReceipts() => services.FridayReconcile.UndoReceipts();

    [RelayCommand]
    private void UndoCategories() => services.FridayReconcile.UndoCategories();

    [RelayCommand]
    private void DraftSummary() => Message = services.FridayReconcile.DraftSummary() ?? "The weekly summary is open in Mail. Nothing goes until you click Send.";

    // The lists, each made only when its line is opened.

    public FridayList Spends => field ??= new FridayList(() => result.Spends.Where(s => s.Missing)
        .Select(s => (object)new FridaySpendRow(s.Party, Line(s.Party, s.Original, s.Amount, s.Date), CardName(s.CardId) + (s.HasReceipt ? "" : ", no receipt yet"), s.Date, this)));

    public FridayList Receipts => field ??= new FridayList(() =>
        (result.KeptUndone ? [] : result.Kept.Select(k => (object)new FridayReceiptRow(k, true, this))).Concat(result.ToCheck.Select(c => new FridayReceiptRow(c, false, this))));

    public FridayList Companies => field ??= new FridayList(() => FridayLines.OtherCompany(result).Select(f => (object)new FridayCompanyRow(f, this)));

    public FridayList Categories => field ??= new FridayList(() =>
        (result.CategoriesUndone ? [] : result.CategoriesSet.Select(c => (object)new FridayCategoryRow(c, true, this)))
            .Concat(FridayLines.ToChoose(result).Select(c => new FridayCategoryRow(c, false, this))));

    public FridayList Chase => field ??= new FridayList(() => FridayReconcile.ChaseGroups(result, services.Settings.Cards).Select(g => (object)new FridayChaseRow(g, this)));

    public FridayList Budgets => field ??= new FridayList(() => result.Budgets.Select(b => (object)new FridayBudgetRow(b, this)));

    public FridayList Money => field ??= new FridayList(() =>
        result.Overdue.Select(o => (object)new FridayOverdueRow(o, this)).Concat(result.Payments.Select(p => new FridayPaymentRow(p))));

    /// <summary>
    /// "Pret A Manger · PRET*A*MANGER LDN, £12.60, 26 Nov": the shop's name and the bank's own text (the original kept
    /// at import when a rule renamed it) when they differ.
    /// </summary>
    internal string Line(string? party, string? original, decimal amount, DateOnly date) =>
        SpendLine(party, original, amount, date, shops ??= services.Settings.Shops);

    /// <summary>One spend for a card's list: the shop and the bank's text, the amount and the day.</summary>
    internal static string SpendLine(string? party, string? original, decimal amount, DateOnly date, Webignite.Core.Finance.ShopSettings? shops) =>
        $"{Webignite.Core.Finance.Shops.Both(party, shops, original) ?? "A spend"}, {Webignite.Core.Documents.Money.Show(amount)}, {date.ToString("d MMM", CultureInfo.CurrentCulture)}";

    // The shops, read once each time the lists are made again.
    private Webignite.Core.Finance.ShopSettings? shops;

    /// <summary>Set by the card: asks for a new shop's name next to the row, starting from the given text; null when cancelled.</summary>
    public Func<string, Task<string?>>? AskShopName { get; set; }

    /// <summary>A spend's right-click menu on the card: This is the same shop as…</summary>
    internal IReadOnlyList<MenuLine> SpendMenu(string? party) =>
        [.. ShopEditing.MenuLines(services, party, services.FridayReconcile.Refresh, AskShopName)];

    internal string CardName(string? id) => Webignite.Core.Finance.Cards.Of(services.Settings.Cards, id)?.Name ?? "No card";

    internal void UseThis(ReceiptFound found) => services.FridayReconcile.UseThis(found);
    internal void NotThis(ReceiptFound found) => services.FridayReconcile.NotThis(found);
    internal void Move(CompanyFlag flag) => services.FridayReconcile.Move(flag);
    internal void UseCategory(CategoryFix fix) => services.FridayReconcile.UseCategory(fix);
    internal void OpenInMoney(DateOnly date) => services.Go.MoneyMonth(date);
    internal void OpenCards() => services.Go.Cards();

    internal void DraftReceiptChase(ReceiptChaseGroup group) =>
        Message = services.FridayReconcile.DraftReceiptChase(group) ?? "The chase is open in Mail. Nothing goes until you click Send.";

    internal async Task DraftInvoiceChase(OverdueInvoice overdue) =>
        Message = await services.FridayReconcile.DraftInvoiceChaseAsync(overdue) ?? "The reminder is open in Mail. Nothing goes until you click Send.";
}

/// <summary>A line's list on the Friday card, made only while open.</summary>
public sealed partial class FridayList(Func<IEnumerable<object>> rows) : ObservableObject
{
    [ObservableProperty] public partial bool Open { get; private set; }

    public ObservableCollection<object> Rows { get; } = [];

    [RelayCommand]
    private void Toggle()
    {
        Open = !Open;
        if (Open)
            Fill();
        else
            Rows.Clear();
    }

    internal void Fill()
    {
        Rows.Clear();
        foreach (var row in rows())
            Rows.Add(row);
    }
}

/// <summary>A spend still without its receipt, with Open in Money.</summary>
public sealed partial class FridaySpendRow(string? party, string spend, string about, DateOnly date, FridayCardPart card)
{
    public IReadOnlyList<MenuLine> Menu() => card.SpendMenu(party);

    public string Spend => spend;
    public string About => about;

    [RelayCommand]
    private void OpenInMoney() => card.OpenInMoney(date);
}

/// <summary>A receipt from mail: kept (undone with the line's Undo), or to check with Use this or Not this.</summary>
public sealed partial class FridayReceiptRow(ReceiptFound found, bool kept, FridayCardPart card)
{
    public IReadOnlyList<MenuLine> Menu() => card.SpendMenu(found.Party);

    public string Spend => card.Line(found.Party, found.Original, found.Amount, found.EntryDate);
    public string About => $"{found.FileName} from {found.From}. {found.Why}.";
    public bool Kept => kept;
    public bool ToCheck => !kept;

    [RelayCommand]
    private void UseThis() => card.UseThis(found);

    [RelayCommand]
    private void NotThis() => card.NotThis(found);
}

/// <summary>A spend that looks like the other company's, with Move.</summary>
public sealed partial class FridayCompanyRow(CompanyFlag flag, FridayCardPart card)
{
    public IReadOnlyList<MenuLine> Menu() => card.SpendMenu(flag.Party);

    public string Spend => card.Line(flag.Party, flag.Original, flag.Amount, flag.Date);
    public string About => flag.Why;
    public string MoveText => "Move to " + flag.ShouldBeName;

    [RelayCommand]
    private void Move() => card.Move(flag);
}

/// <summary>A category set (undone with the line's Undo), or to choose: Use this when there is a suggestion, Open in Money always.</summary>
public sealed partial class FridayCategoryRow(CategoryFix fix, bool set, FridayCardPart card)
{
    public IReadOnlyList<MenuLine> Menu() => card.SpendMenu(fix.Party);

    public string Spend => card.Line(fix.Party, fix.Original, fix.Amount, fix.Date);
    public string About => set ? $"Set to {fix.Category}. {fix.Why}." : fix.Category is { } c ? $"Suggested: {c}. {fix.Why}." : fix.Why + ".";
    public bool Set => set;
    public bool CanUse => !set && fix.Category is not null;
    public string UseText => "Use " + fix.Category;

    [RelayCommand]
    private void Use() => card.UseCategory(fix);

    [RelayCommand]
    private void OpenInMoney() => card.OpenInMoney(fix.Date);
}

/// <summary>One card holder's missing receipts, with Draft a chase.</summary>
public sealed partial class FridayChaseRow(ReceiptChaseGroup group, FridayCardPart card)
{
    public string Who => group.Holder ?? "Spends on a card with no holder";
    public string About => string.Join("; ", group.Spends.Select(s => card.Line(s.Party, s.Original, s.Amount, s.Date)));

    [RelayCommand]
    private void DraftChase() => card.DraftReceiptChase(group);
}

/// <summary>A budget for the month: spent of the limit, flagged when over or near.</summary>
public sealed partial class FridayBudgetRow(BudgetLine budget, FridayCardPart card)
{
    public string Title => budget.Title;
    public string About => $"{Money.Show(budget.Spent, budget.Currency)} of {Money.Show(budget.Monthly, budget.Currency)} this month" + (budget.Over ? ", over" : budget.Near ? ", within 10% of the limit" : "");
    public bool Problem => budget.Flagged;
    public bool Fine => !budget.Flagged;

    [RelayCommand]
    private void Open() => card.OpenCards();
}

/// <summary>An overdue invoice, with Draft a chase (a reminder opened in Mail; Xero is only read).</summary>
public sealed partial class FridayOverdueRow(OverdueInvoice overdue, FridayCardPart card)
{
    public string Line => $"{overdue.Customer}, {overdue.Number}, {Money.Show(overdue.Amount, overdue.Currency)}";
    public string About => (overdue.Company.Length > 0 ? overdue.Company + ", " : "") + Wording.Days(overdue.Days) + " overdue";

    [RelayCommand]
    private Task DraftChase() => card.DraftInvoiceChase(overdue);
}

/// <summary>A payment that came in this week.</summary>
public sealed class FridayPaymentRow(PaymentIn payment)
{
    public string Line => $"{payment.Party ?? payment.Original ?? "A payment"}, {Money.Show(payment.Amount)}, {payment.Date.ToString("d MMM", CultureInfo.CurrentCulture)}";

    /// <summary>"Came in: NH-1088 · FPS GREENWAY LETTINGS REF NH1088", with the statement's own text when the payment was given another name.</summary>
    public string About => string.Join(" · ", new[] { payment.Note is { Length: > 0 } note ? "Came in: " + note : "Came in", MoneyEntry.OriginalFor(payment.Original, payment.Party) }.OfType<string>());
}

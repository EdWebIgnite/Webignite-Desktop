using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Alerts;
using Webignite.Core.Documents;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// My day's Your month-end card: one line for each step of the month-end (<see cref="MonthEndRunner"/>), each opening
/// its list, made only when opened: each company's pack (Open the folder), the receipts still missing (Draft a chase
/// per card holder), spends on the other company (Move), categories (Undo, Use this, Open in Money) and the accountant's
/// mails (Open the accountant draft). Made only after a run; Dismiss hides it until the next month's.
/// </summary>
public sealed partial class MonthEndCardPart : ObservableObject
{
    private readonly AppServices services;
    private MonthEndResult result;

    public MonthEndCardPart(AppServices services, MonthEndResult result)
    {
        this.services = services;
        this.result = result;
    }

    /// <summary>The card to show, or null so nothing is built: never run, or dismissed.</summary>
    public static MonthEndCardPart? For(AppServices services)
    {
        var result = services.Settings.MonthEndResult;
        return services.Settings.PaTools && MonthEndRunner.Shows(result) ? new MonthEndCardPart(services, result) : null;
    }

    /// <summary>The result changed: the lines are read again; open lists are made again.</summary>
    public void Reload(MonthEndResult changed)
    {
        result = changed;
        shops = null;
        OnPropertyChanged(string.Empty);
        foreach (var list in new[] { Packs, Missing, Companies, Categories, Accountant })
            if (list.Open)
                list.Fill();
    }

    public string Title => $"Your month-end for {result.Month.ToString("MMMM yyyy", CultureInfo.CurrentCulture)}";

    public string When => $"{(result.Day == DateOnly.FromDateTime(DateTime.Today) ? "Today" : result.At.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture))} at {result.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)}";

    public string? PacksLine => MonthEndLines.Packs(result);
    public bool HasPacksLine => PacksLine is not null;

    public string? MissingLine => MonthEndLines.Missing(result, services.Settings.Cards);
    public bool HasMissingLine => MissingLine is not null;
    public bool CanOpenMissing => result.Spends.Any(s => s.Missing);

    public string? CompaniesLine => MonthEndLines.Companies(result);
    public bool HasCompaniesLine => CompaniesLine is not null;

    public string? CategoriesLine => MonthEndLines.Categories(result);
    public bool HasCategoriesLine => CategoriesLine is not null;
    public bool CanUndoCategories => !result.CategoriesUndone && result.CategoriesSet.Count > 0;
    public bool CanOpenCategories => MonthEndLines.ToChoose(result).Count > 0 || CanUndoCategories;

    public string? AccountantLine => MonthEndLines.Accountant(result, services.Settings.Companies);
    public bool HasAccountantLine => AccountantLine is not null;

    public string ProblemLine => string.Join(" ", result.Problems);
    public bool HasProblems => result.Problems.Count > 0;

    [ObservableProperty] public partial string Message { get; set; } = "";

    [RelayCommand]
    private void Dismiss() => services.MonthEnd.Dismiss();

    [RelayCommand]
    private void UndoCategories() => services.MonthEnd.UndoCategories();

    // The lists, each made only when its line is opened.

    public FridayList Packs => field ??= new FridayList(() => result.Packs.Select(p => (object)new MonthPackRow(p, this)));

    public FridayList Missing => field ??= new FridayList(() => FridayReconcile.ChaseGroups(result.Spends, services.Settings.Cards).Select(g => (object)new MonthChaseRow(g, this)));

    public FridayList Companies => field ??= new FridayList(() => MonthEndLines.OtherCompany(result).Select(f => (object)new MonthCompanyRow(f, this)));

    public FridayList Categories => field ??= new FridayList(() =>
        (result.CategoriesUndone ? [] : result.CategoriesSet.Select(c => (object)new MonthCategoryRow(c, true, this)))
            .Concat(MonthEndLines.ToChoose(result).Select(c => new MonthCategoryRow(c, false, this))));

    public FridayList Accountant => field ??= new FridayList(() => result.Packs.Select(p => (object)new MonthAccountantRow(p, services.CompanyOf(p.CompanyId), this)));

    internal async Task OpenFolder(MonthPack pack) => Message = await services.MonthEnd.OpenFolderAsync(pack) ?? "";

    internal async Task DraftForAccountant(MonthPack pack) =>
        Message = await services.MonthEnd.DraftForAccountantAsync(pack) ?? $"The mail to {pack.Name}'s accountant is open in Mail. Nothing goes until you click Send.";

    internal void DraftReceiptChase(ReceiptChaseGroup group) =>
        Message = services.MonthEnd.DraftReceiptChase(group) ?? "The chase is open in Mail. Nothing goes until you click Send.";

    /// <summary>"Pret A Manger · PRET*A*MANGER LDN, £12.60, 26 Nov", with the shops as saved, read once per card.</summary>
    internal string Line(string? party, string? original, decimal amount, DateOnly date) =>
        FridayCardPart.SpendLine(party, original, amount, date, shops ??= services.Settings.Shops);

    private Webignite.Core.Finance.ShopSettings? shops;

    internal void Move(CompanyFlag flag) => services.MonthEnd.Move(flag);
    internal void UseCategory(CategoryFix fix) => services.MonthEnd.UseCategory(fix);
    internal void OpenInMoney(DateOnly date) => services.Go.MoneyMonth(date);
}

/// <summary>A company's pack, with Open the folder.</summary>
public sealed partial class MonthPackRow(MonthPack pack, MonthEndCardPart card)
{
    public string Name => pack.Name;
    public string About =>
        $"{Wording.Count(pack.Spends, "card spend")}, {Money.Show(pack.Total)}; {Wording.Count(pack.Receipts, "receipt")}, {Wording.Count(pack.Bills, "bill")}, {Wording.Count(pack.Statements, "statement")}"
        + (pack.Missing > 0 ? $", {pack.Missing} missing" : "") + (pack.Skipped > 0 ? $". {pack.Copied} copied now, {pack.Skipped} already there" : "");

    [RelayCommand]
    private Task OpenFolder() => card.OpenFolder(pack);
}

/// <summary>One card holder's missing receipts for the month, with Draft a chase.</summary>
public sealed partial class MonthChaseRow(ReceiptChaseGroup group, MonthEndCardPart card)
{
    public string Who => group.Holder ?? "Spends on a card with no holder";
    public string About => string.Join("; ", group.Spends.Select(s => card.Line(s.Party, s.Original, s.Amount, s.Date)));

    [RelayCommand]
    private void DraftChase() => card.DraftReceiptChase(group);
}

/// <summary>A spend that looks like the other company's, with Move (Undo puts it back).</summary>
public sealed partial class MonthCompanyRow(CompanyFlag flag, MonthEndCardPart card)
{
    public string Spend => card.Line(flag.Party, flag.Original, flag.Amount, flag.Date);
    public string About => flag.Why;
    public string MoveText => "Move to " + flag.ShouldBeName;

    [RelayCommand]
    private void Move() => card.Move(flag);
}

/// <summary>A category set (undone with the line's Undo), or to choose: Use this when there is a suggestion, Open in Money always.</summary>
public sealed partial class MonthCategoryRow(CategoryFix fix, bool set, MonthEndCardPart card)
{
    public string Spend => card.Line(fix.Party, fix.Original, fix.Amount, fix.Date);
    public string About => set ? $"Set to {fix.Category}. {fix.Why}." : fix.Category is { } c ? $"Suggested: {c}. {fix.Why}." : fix.Why + ".";
    public bool CanUse => !set && fix.Category is not null;
    public string UseText => "Use " + fix.Category;

    [RelayCommand]
    private void Use() => card.UseCategory(fix);

    [RelayCommand]
    private void OpenInMoney() => card.OpenInMoney(fix.Date);
}

/// <summary>A company's mail to its accountant, with Open the accountant draft.</summary>
public sealed partial class MonthAccountantRow(MonthPack pack, Webignite.Core.People.Company? company, MonthEndCardPart card)
{
    public string Name => pack.Name;
    public string About =>
        (company?.AccountantEmail is { Length: > 0 } email ? $"To {company.AccountantName ?? email}, {email}. " : "No accountant's address yet (Settings, People and companies, Billing). ")
        + (pack.Zip is not null ? "With the summary, the spends sheet and the receipts zipped." : pack.TooBigToAttach ? $"With the summary and the spends sheet; the receipts come to {MonthEnd.Megabytes(pack.Bytes)}, so the mail says where the folder is." : "With the summary and the spends sheet.");

    [RelayCommand]
    private Task OpenDraft() => card.DraftForAccountant(pack);
}

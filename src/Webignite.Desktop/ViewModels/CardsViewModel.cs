using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core;
using Webignite.Core.Documents;
using Webignite.Core.Finance;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Money's Cards tab: each card with its company and holder, this month's budgets, the receipts still due on the
/// 24 hour clock (with a chase to draft), spends that look like the other company's (with Move), bringing in a card
/// statement, and the personal spending sheet. Built the first time the tab opens.
/// </summary>
public sealed partial class CardsViewModel : ObservableObject
{
    public const int Shown = 8;
    private readonly AppServices services;

    public CardsViewModel(AppServices services)
    {
        this.services = services;
        Refresh();
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public ObservableCollection<CardRow> Cards { get; } = [];
    public ObservableCollection<BudgetRow> Budgets { get; } = [];
    public ObservableCollection<ReceiptRow> Receipts { get; } = [];
    public ObservableCollection<WrongCompanyRow> Wrong { get; } = [];

    public bool HasCards => Cards.Count > 0;
    public bool HasBudgets => Budgets.Count > 0;
    public bool HasReceipts => Receipts.Count > 0;
    public bool HasWrong => Wrong.Count > 0;

    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial string ReceiptsLine { get; private set; } = "";

    // Adding a card
    [ObservableProperty] public partial string NewName { get; set; } = "";
    [ObservableProperty] public partial string NewHolder { get; set; } = "";
    [ObservableProperty] public partial string NewHolderEmail { get; set; } = "";
    [ObservableProperty] public partial Choice<string?>? NewCompany { get; set; }
    public IReadOnlyList<Choice<string?>> CompanyChoices =>
        [new("No company", null), .. services.Settings.Companies.Companies.Select(c => new Choice<string?>(c.Name, c.Id))];

    // Adding a budget
    [ObservableProperty] public partial Choice<string?>? BudgetCard { get; set; }
    [ObservableProperty] public partial string BudgetCategory { get; set; } = "Travel";
    [ObservableProperty] public partial string BudgetAmount { get; set; } = "";
    public IReadOnlyList<Choice<string?>> CardChoices => [new("All cards", null), .. services.Settings.Cards.Cards.Select(c => new Choice<string?>(c.Name, c.Id))];
    public IReadOnlyList<string> Categories => ExpenseCategories.All;

    /// <summary>The card a statement is brought in for.</summary>
    [ObservableProperty] public partial Choice<string?>? StatementCard { get; set; }

    public void Refresh()
    {
        var settings = services.Settings.Cards;
        ShopList = services.Settings.Shops;
        var today = Today;
        var month = services.Store.ListEntries(new DateOnly(today.Year, today.Month, 1).AddDays(-60), today);
        Cards.Clear();
        foreach (var card in settings.Cards)
            Cards.Add(new CardRow(card, services.Settings.Companies, this));
        Budgets.Clear();
        foreach (var budget in Webignite.Core.Finance.Cards.Budgets(settings, month, today, services.Settings.Companies))
            Budgets.Add(new BudgetRow(budget, this, MoneyCurrency.In(month, services.Settings.Companies, budget.Currency ?? Money.Currency), ShopList));
        var due = Webignite.Core.Finance.Cards.ReceiptsDue(settings, month, DateTimeOffset.Now);
        Receipts.Clear();
        foreach (var d in due.Take(Shown))
            Receipts.Add(new ReceiptRow(d, this));
        ReceiptsLine = due.Count switch
        {
            0 => "Every card spend has its receipt.",
            _ => $"{Wording.Count(due.Count, "spend")} without a receipt, {due.Count(d => d.Late)} past the 24 hours." + (due.Count > Shown ? $" The first {Shown} are here." : ""),
        };
        Wrong.Clear();
        foreach (var w in Webignite.Core.Finance.Cards.WrongCompanies(month.Where(e => e.Date > today.AddDays(-31)), month, services.Settings.Companies, services.Settings.Shops).Take(Shown))
            Wrong.Add(new WrongCompanyRow(w, this));
        OnPropertyChanged(nameof(HasCards));
        OnPropertyChanged(nameof(HasBudgets));
        OnPropertyChanged(nameof(HasReceipts));
        OnPropertyChanged(nameof(HasWrong));
        OnPropertyChanged(nameof(CardChoices));
        BudgetCard ??= CardChoices[0];
        StatementCard ??= CardChoices.Skip(1).FirstOrDefault();
        NewCompany ??= CompanyChoices[0];
    }

    [RelayCommand]
    private void AddCard()
    {
        var name = NewName.Trim();
        if (name.Length == 0)
        {
            Message = "Give the card a name, e.g. Capital on Tap, Mercer Studio.";
            return;
        }
        var settings = services.Settings.Cards;
        var card = new Card(Webignite.Core.People.WhoFor.FreeId(name, settings.Cards.Select(c => c.Id)), name)
        {
            CompanyId = NewCompany?.Value,
            Holder = NewHolder.Trim() is { Length: > 0 } holder ? holder : null,
            HolderEmail = NewHolderEmail.Trim() is { Length: > 0 } email ? email : null,
        };
        services.Settings.Cards = settings with { Cards = [.. settings.Cards, card] };
        NewName = NewHolder = NewHolderEmail = Message = "";
        Refresh();
    }

    internal void RemoveCard(Card card)
    {
        var settings = services.Settings.Cards;
        var at = settings.Cards.ToList().FindIndex(c => c.Id == card.Id);
        var budgets = settings.Budgets.Where(b => b.CardId == card.Id).ToList();
        services.Settings.Cards = settings with { Cards = [.. settings.Cards.Where(c => c.Id != card.Id)], Budgets = [.. settings.Budgets.Where(b => b.CardId != card.Id)] };
        Refresh();
        services.OfferUndo($"Took the card {card.Name} off", () =>
        {
            // Only the card and its budgets go back: anything else changed on the cards meanwhile stays.
            var now = services.Settings.Cards;
            if (now.Cards.Any(c => c.Id == card.Id))
                return;
            var cards = now.Cards.ToList();
            cards.Insert(Math.Clamp(at, 0, cards.Count), card);
            services.Settings.Cards = now with { Cards = cards, Budgets = [.. now.Budgets.Where(b => b.CardId != card.Id), .. budgets] };
            Refresh();
        });
    }

    [RelayCommand]
    private void AddBudget()
    {
        if (Money.Parse(BudgetAmount) is not { } amount || amount <= 0)
        {
            Message = "Type how much may go on it a month, e.g. 150.";
            return;
        }
        var settings = services.Settings.Cards;
        var budget = new Budget(BudgetCard?.Value, BudgetCategory, Money.Cents(amount));
        services.Settings.Cards = settings with { Budgets = [.. settings.Budgets.Where(b => b.CardId != budget.CardId || b.Category != budget.Category), budget] };
        BudgetAmount = Message = "";
        Refresh();
    }

    internal void RemoveBudget(BudgetState state)
    {
        var settings = services.Settings.Cards;
        services.Settings.Cards = settings with { Budgets = [.. settings.Budgets.Where(b => b != state.Budget)] };
        Refresh();
        var budget = state.Budget;
        services.OfferUndo($"Took the budget {state.Title} off", () =>
        {
            var now = services.Settings.Cards;
            services.Settings.Cards = now with { Budgets = [.. now.Budgets.Where(b => b.CardId != budget.CardId || b.Category != budget.Category), budget] };
            Refresh();
        });
    }

    internal void Chase(ReceiptDue due)
    {
        if (services.Drafts.EverydayMailbox is not { } mailbox)
        {
            Message = MailDrafts.NoMailbox;
            return;
        }
        var (subject, body) = Webignite.Core.Finance.Cards.Chase(due, services.Me().Name, services.Settings.Companies);
        var opened = services.Drafts.Open(new MailDraft(mailbox, due.Card?.HolderEmail, subject, body)
        {
            NoAddress = "Type the card holder's address in To, or add it to the card on the Cards tab.",
        });
        Message = opened ? "The chase is open in Mail. Nothing goes until you press Send." : MailDrafts.AnotherOpen;
    }

    /// <summary>The shops as they were at the last refresh, so each spend shows its shop's name with the bank's text.</summary>
    internal ShopSettings ShopList { get; private set; } = new();

    /// <summary>Set by the page: asks for a new shop's name next to the row, starting from the given text; null when cancelled.</summary>
    public Func<string, Task<string?>>? AskShopName { get; set; }

    /// <summary>"Pret A Manger" for a spend at a named shop, else the bank's text.</summary>
    internal string ShopName(string? party) => party is null ? "A spend" : Shops.Show(party, ShopList);

    /// <summary>What a spend came to, in its company's currency.</summary>
    internal string AmountOf(MoneyEntry entry) => Money.Show(entry.Amount, MoneyCurrency.Of(entry, services.Settings.Companies));

    /// <summary>The bank's own text (kept at import when a rule renamed the spend) when the shop's name is shown instead, else null.</summary>
    internal string? Raw(MoneyEntry entry) => Shops.Raw(entry, ShopList);

    /// <summary>Set by the page: asks for a receipt file and gives its path, or null when none was picked.</summary>
    public Func<Task<string?>>? PickReceipt { get; set; }

    /// <summary>A spend waiting for its receipt: attach it, find it in Mail, move it to the other company, chase it.</summary>
    public IReadOnlyList<MenuLine> ReceiptMenu(ReceiptDue due)
    {
        var lines = new List<MenuLine> { new("Attach a receipt…", () => AttachReceipt(due.Entry).Forget("Attaching a receipt", tell: true)) };
        if (MoneyMenus.FindMail(services, due.Entry.Party) is { } mail)
            lines.Add(mail);
        lines.AddRange(MoneyMenus.MoveLines(services, due.Entry, Refresh));
        lines.AddRange(ShopEditing.MenuLines(services, due.Entry.Party, Refresh, AskShopName));
        lines.Add(MenuLine.Separator);
        lines.Add(new("Draft a chase", () => Chase(due)) { Tip = "A short mail to the card holder asking for it, opened in Mail for you to send" });
        return lines;
    }

    private async Task AttachReceipt(MoneyEntry entry)
    {
        if (PickReceipt is not null && await PickReceipt() is { } path)
            ReceiptKeeping.Attach(services, entry, path, Refresh);
    }

    internal void Move(WrongCompany wrong)
    {
        MoneyMenus.Move(services, wrong.Entry, wrong.ShouldBe, Refresh);
    }

    /// <summary>Brings in a card statement (CSV or OFX) for the card picked. Returns what to say.</summary>
    public string BringIn(string fileName, string text)
    {
        if (Webignite.Core.Finance.Cards.Of(services.Settings.Cards, StatementCard?.Value) is not { } card)
            return Message = "Add the card first, then pick it here.";
        var statement = BankStatements.Read(fileName, text);
        if (statement.Problem is { } problem)
            return Message = problem;
        var bank = services.Settings.Bank;
        var fresh = BankStatements.New(statement.Lines, bank.Seen.ToHashSet(StringComparer.Ordinal));
        var from = fresh.Count == 0 ? Today : fresh.Min(l => l.Date).AddDays(-BankMatching.DaysApart);
        var made = Webignite.Core.Finance.Cards.FromStatement(fresh, card, bank.Rules, services.Store.ListEntries(from, Today), DateTimeOffset.UtcNow);
        foreach (var entry in made)
            services.Store.SaveEntry(entry);
        services.Settings.Bank = bank.WithSeen(fresh.Select(l => l.Key));
        // A copy is kept for the month-end pack.
        CardStatementFile? copy = null;
        var copies = services.Settings.CardStatements.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        try
        {
            copy = CardStatementKeeping.Keep(services, card, fileName, text, statement.Lines);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Webignite.Data.AppLog.Write("Keeping a card statement for the month-end", e);
        }
        Refresh();
        if (made.Count > 0)
            services.OfferUndo($"Brought in {Path.GetFileName(fileName)}", () =>
            {
                foreach (var entry in made)
                    services.Store.DeleteEntry(entry.Id);
                // Its lines can come in again, for another card say.
                var keys = fresh.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
                var now = services.Settings.Bank;
                services.Settings.Bank = now with { Seen = [.. now.Seen.Where(k => !keys.Contains(k))] };
                if (copy is not null && !copies.Contains(copy.Id))
                    services.Settings.CardStatements = [.. services.Settings.CardStatements.Where(c => c.Id != copy.Id)];
                Message = "Took the statement's spends out again.";
                Refresh();
            });
        var refunds = made.Count(e => e.Amount < 0);
        var spends = made.Count - refunds;
        var said = made.Count == 0 ? "Nothing new on that statement."
            : spends == 0 ? $"Brought in {Wording.Count(refunds, "refund")} on {card.Name}."
            : $"Brought in {Wording.Count(spends, "spend")}{(refunds > 0 ? " and " + Wording.Count(refunds, "refund") : "")} on {card.Name}. Each spend has 24 hours to get its receipt.";
        return Message = statement.UnreadLine.Length > 0 ? said + " " + statement.UnreadLine : said;
    }

    /// <summary>The personal spending sheet for this month, as CSV.</summary>
    public string PersonalSheet() =>
        Webignite.Core.Finance.Cards.PersonalSheet(services.Settings.Cards, services.Store.ListEntries(new DateOnly(Today.Year, Today.Month, 1), Today), Today, services.Settings.Shops);

    public string PersonalSheetName => $"Personal spending {Today:yyyy-MM}.csv";
}

public sealed partial class BudgetRow(BudgetState state, CardsViewModel owner, IReadOnlyList<MoneyEntry> entries, ShopSettings shops) : ObservableObject
{
    public const int SpendsShown = 12;

    public string Title => state.Title;

    /// <summary>The spends that make up this month's total, listed under the budget once its name is clicked; null while folded.</summary>
    [ObservableProperty] public partial IReadOnlyList<string>? Spends { get; private set; }

    public string SpendsTip => Spends is null ? "Show what was spent" : "Hide what was spent";

    [RelayCommand]
    private void ToggleSpends()
    {
        if (Spends is not null)
            Spends = null;
        else
        {
            var spends = Webignite.Core.Finance.Cards.Spends(state.Budget, entries, DateOnly.FromDateTime(DateTime.Today));
            Spends = spends.Count == 0 ? ["Nothing spent on it this month."]
                : [.. spends.Take(SpendsShown).Select(e => $"{e.Date:d MMM}  {Shops.Both(e, shops) ?? "A spend"}, {owner.AmountOf(e)}"),
                    .. spends.Count > SpendsShown ? new[] { $"And {spends.Count - SpendsShown} more under Month." } : []];
        }
        OnPropertyChanged(nameof(SpendsTip));
    }
    public double Share => state.Share;
    public bool Over => state.Over;
    public string Spent => state.Over
        ? $"{Shown(state.Spent)} of {Shown(state.Budget.Monthly)}, {Shown(-state.Left)} over"
        : $"{Shown(state.Spent)} of {Shown(state.Budget.Monthly)}, {Shown(state.Left)} left";

    private string Shown(decimal amount) => Money.Show(amount, state.Currency);

    [RelayCommand]
    private void Remove() => owner.RemoveBudget(state);
}

public sealed partial class CardRow(Card card, Webignite.Core.People.CompanySettings companies, CardsViewModel owner)
{
    public string Name => card.Name;
    public string Detail => string.Join(" · ", new[] { Webignite.Core.People.WhoFor.Of(companies, card.CompanyId)?.Name, card.Holder, card.HolderEmail }.OfType<string>());
    public string Colour => Webignite.Core.People.WhoFor.Of(companies, card.CompanyId)?.Colour ?? "grey";

    [RelayCommand]
    private void Remove() => owner.RemoveCard(card);
}

public sealed partial class ReceiptRow(ReceiptDue due, CardsViewModel owner)
{
    public string What => $"{owner.ShopName(due.Entry.Party)}, {owner.AmountOf(due.Entry)}";
    public string Detail => string.Join(" · ", new[] { owner.Raw(due.Entry), due.Card?.Name, due.Entry.Date.ToString("d MMM") }.OfType<string>());
    public string Clock => Webignite.Core.Finance.Cards.Clock(due);
    public bool Late => due.Late;

    /// <summary>Its right-click menu, made when asked for.</summary>
    public IReadOnlyList<MenuLine> Menu() => owner.ReceiptMenu(due);

    [RelayCommand]
    private void Chase() => owner.Chase(due);
}

public sealed partial class WrongCompanyRow(WrongCompany wrong, CardsViewModel owner)
{
    public string What => $"{owner.ShopName(wrong.Entry.Party)}, {owner.AmountOf(wrong.Entry)} on {wrong.Entry.Date:d MMM}";
    public string Why => owner.Raw(wrong.Entry) is { } raw ? raw + " · " + wrong.Why : wrong.Why;

    [RelayCommand]
    private void Move() => owner.Move(wrong);
}

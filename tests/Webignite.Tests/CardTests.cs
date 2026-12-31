using Webignite.Core.Finance;
using Webignite.Core.People;

namespace Webignite.Tests;

/// <summary>Step 12: cards, budgets, the 24 hour receipt clock, the wrong-company flag and the personal spending sheet.</summary>
public sealed class CardTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private static readonly Card Studio = new("studio-cot", "Capital on Tap") { CompanyId = "studio", Holder = "Sam Mercer" };
    private static readonly Card Homes = new("homes-debit", "Debit card") { CompanyId = "homes", Holder = "Alex Mercer" };
    private static readonly CardSettings Settings = new()
    {
        Cards = [Studio, Homes],
        Budgets = [new Budget("studio-cot", "Travel", 200m), new Budget(null, "Equipment", 500m), new Budget("homes-debit", "Office", 100m)],
    };

    private static MoneyEntry Spend(string id, decimal amount, string party, string category, Card card, int daysAgo = 0, bool receipt = false) =>
        Cards.OnCard(new MoneyEntry
        {
            Id = id, Kind = EntryKind.Expense, Date = Today.AddDays(-daysAgo), Amount = amount, Party = party, Category = category,
            Receipt = receipt ? new EntryReceipt("r.pdf", 10) : null,
        }, Studio.Id == card.Id ? Studio : Homes);

    [Fact]
    public void A_spend_on_a_card_belongs_to_the_card_s_company()
    {
        var spend = Spend("a", 10m, "LNER", "Travel", Homes);
        Assert.Equal(("homes-debit", "homes"), (spend.CardId, spend.CompanyId));
    }

    [Fact]
    public void A_budget_lists_the_spends_that_make_up_its_total_newest_first()
    {
        var entries = new[]
        {
            Spend("a", 180m, "LNER", "Travel", Studio, daysAgo: 3), Spend("b", 50m, "Uber", "travel", Studio),
            Spend("c", 20m, "Bus", "Travel", Homes), Spend("d", 90m, "LNER", "Travel", Studio, daysAgo: 40), Spend("e", 10m, "Pens", "Office", Studio),
        };
        Assert.Equal(["b", "a"], Cards.Spends(Settings.Budgets[0], entries, Today).Select(e => e.Id));
        Assert.Equal(["c"], Cards.Spends(new Budget(null, "Travel", 0m), entries, Today).Where(e => e.CardId == Homes.Id).Select(e => e.Id));
        Assert.Equal(3, Cards.Spends(new Budget(null, "Travel", 0m), entries, Today).Count);
    }

    [Fact]
    public void Budgets_add_up_this_month_by_card_and_category_over_ones_first()
    {
        var states = Cards.Budgets(Settings, [Spend("a", 180m, "LNER", "Travel", Studio), Spend("b", 50m, "Uber", "Travel", Studio),
            Spend("c", 300m, "Screwfix", "Equipment", Homes), Spend("d", 150m, "Apple", "Equipment", Studio), Spend("e", 90m, "LNER", "Travel", Studio, daysAgo: 40)], Today, new());

        Assert.Equal("Capital on Tap, Travel", states[0].Title);
        Assert.True(states[0].Over);
        Assert.Equal(230m, states[0].Spent);
        Assert.True(states.Single(s => s.Budget.Category == "Equipment").Close);
        Assert.Equal(0m, states.Single(s => s.Budget.Category == "Office").Spent);
    }

    [Fact]
    public void The_receipt_clock_runs_24_hours_from_the_day_of_the_spend()
    {
        var now = new DateTimeOffset(Today.ToDateTime(new TimeOnly(15, 0)));
        var due = Cards.ReceiptsDue(Settings, [Spend("today", 10m, "Costa", "Office", Studio), Spend("old", 20m, "Shell", "Travel", Homes, daysAgo: 3),
            Spend("kept", 30m, "Zoom", "Software and subscriptions", Studio, receipt: true)], now);

        Assert.Equal(["old", "today"], due.Select(d => d.Entry.Id));
        Assert.True(due[0].Late);
        Assert.Equal("Late by 2 days", Cards.Clock(due[0]));
        Assert.Equal("9 hours left", Cards.Clock(due[1]));
    }

    [Fact]
    public void A_chase_asks_the_card_holder_for_the_receipt()
    {
        var due = Cards.ReceiptsDue(Settings, [Spend("a", 42.80m, "LNER", "Travel", Studio)], DateTimeOffset.Now)[0];
        var (subject, body) = Cards.Chase(due, "Eddie", new());
        Assert.StartsWith("Receipt for LNER", subject, StringComparison.Ordinal);
        Assert.StartsWith("Hi Sam,", body, StringComparison.Ordinal);
        Assert.Contains("on the Capital on Tap", body, StringComparison.Ordinal);
    }

    [Fact]
    public void A_spend_at_a_shop_that_is_usually_the_other_company_s_is_flagged()
    {
        var companies = new CompanySettings { Companies = [new("studio", "Mercer Studio Ltd", "purple"), new("homes", "Northfield Homes Ltd", "orange")] };
        var timber = Spend("t", 418.60m, "Travis Perkins", "Equipment", Studio);
        MoneyEntry[] history = [Spend("h1", 100m, "Travis Perkins", "Equipment", Homes, 20), Spend("h2", 90m, "Travis Perkins", "Equipment", Homes, 30), timber,
            Spend("s1", 12m, "Costa", "Office", Studio, 5)];

        var flag = Assert.Single(Cards.WrongCompanies([timber, history[3]], history, companies));
        Assert.Equal(("t", "homes"), (flag.Entry.Id, flag.ShouldBe));
        Assert.Contains("Northfield Homes Ltd", flag.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void The_personal_sheet_lists_personal_spends_with_a_total()
    {
        var sheet = Cards.PersonalSheet(Settings, [Spend("p", 25.50m, "Boots, Leeds", Cards.Personal, Studio), Spend("w", 10m, "Costa", "Office", Studio)], Today);
        var lines = sheet.TrimEnd().Split('\n');
        Assert.Equal("Date,Card,Where,As on the statement,Note,Amount", lines[0]);
        Assert.Equal("2026-11-30,Capital on Tap,\"Boots, Leeds\",\"Boots, Leeds\",,25.50", lines[1]);
        Assert.Equal(",,,,Total to pay back,25.50", lines[^1]);
        Assert.Equal(3, lines.Length);
    }
}

public sealed class CardStatementTests
{
    [Fact]
    public void A_card_export_with_a_type_column_reads_purchases_as_money_out()
    {
        var statement = BankStatements.ReadCsv("Transaction Date,Merchant Name,Amount,Type\n2026-11-28,LNER,42.80,Purchase\n2026-11-29,Repayment,500.00,Payment\n");
        Assert.Null(statement.Problem);
        Assert.Equal([-42.80m, 500m], statement.Lines.Select(l => l.Amount));
        Assert.Equal("LNER", statement.Lines[0].Description);
    }

    [Fact]
    public void A_card_statement_brings_in_its_spends_on_the_card_once()
    {
        var card = new Card("homes-debit", "Debit card") { CompanyId = "homes" };
        BankLine[] lines = [new(new DateOnly(2026, 11, 28), -42.80m, "LNER TICKETS", "k1"), new(new DateOnly(2026, 11, 29), 500m, "Repayment", "k2")];
        var rules = BankMatching.Learn([], lines[0], "Travel", "LNER");
        var made = Cards.FromStatement(lines, card, rules, [], DateTimeOffset.Now);
        var spend = Assert.Single(made);
        Assert.Equal(("LNER", "Travel", 42.80m, "homes-debit", "homes"), (spend.Party, spend.Category, spend.Amount, spend.CardId, spend.CompanyId));
        Assert.Empty(Cards.FromStatement(lines, card, rules, made, DateTimeOffset.Now));
    }

    [Fact]
    public void Two_equal_spends_a_few_days_apart_both_come_in()
    {
        var card = new Card("homes-debit", "Debit card");
        BankLine[] lines = [new(new DateOnly(2026, 11, 3), -85m, "UBER TRIP", "k1"), new(new DateOnly(2026, 11, 5), -85m, "UBER TRIP", "k2")];
        Assert.Equal(2, Cards.FromStatement(lines, card, [], [], DateTimeOffset.Now).Count);
        // One of them typed in already: only the other comes in.
        var typed = new MoneyEntry { Id = "t1", Kind = EntryKind.Expense, Date = new DateOnly(2026, 11, 3), Amount = 85m, Party = "Uber" };
        Assert.Single(Cards.FromStatement(lines, card, [], [typed], DateTimeOffset.Now));
    }

    [Fact]
    public void Two_lines_alike_on_a_card_export_are_two_spends_and_come_in_once()
    {
        const string csv = "Transaction Date,Merchant Name,Amount,Type\n2026-11-28,PRET,35.00,Purchase\n2026-11-28,PRET,35.00,Purchase\n";
        var first = BankStatements.ReadCsv(csv).Lines;
        Assert.Equal(2, BankStatements.New(first, new HashSet<string>(StringComparer.Ordinal)).Count);
        Assert.Empty(BankStatements.New(BankStatements.ReadCsv(csv).Lines, first.Select(l => l.Key).ToHashSet(StringComparer.Ordinal)));
    }
}

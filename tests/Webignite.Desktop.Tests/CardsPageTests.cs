using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 12: Money's Cards tab on the demo.</summary>
public sealed class CardsPageTests
{
    [Fact]
    public Task The_cards_tab_shows_receipts_due_and_flags_the_books_on_sam_s_card() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        var money = new MoneyViewModel(demo);
        money.ShowCardsCommand.Execute(null);
        var cards = money.CardsTab!;

        Assert.Equal(3, cards.Cards.Count); // a Capital on Tap card per company and the family card
        Assert.True(cards.HasReceipts);
        Assert.Contains(cards.Receipts, r => r.Late);
        var wrong = Assert.Single(cards.Wrong, w => w.What.StartsWith("Waterstones", StringComparison.Ordinal));
        Assert.Contains("Alex Mercer Books Ltd", wrong.Why, StringComparison.Ordinal);

        wrong.MoveCommand.Execute(null);
        Assert.DoesNotContain(cards.Wrong, w => w.What.StartsWith("Waterstones", StringComparison.Ordinal));
        Assert.True(demo.UndoLast());
        Assert.Contains(cards.Wrong, w => w.What.StartsWith("Waterstones", StringComparison.Ordinal));
        money.Dispose();
    });

    [Fact]
    public Task A_budget_is_added_and_shown_with_what_is_left() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        var cards = new CardsViewModel(demo) { BudgetCategory = "Office", BudgetAmount = "600" };
        cards.AddBudgetCommand.Execute(null);
        Assert.Contains(cards.Budgets, b => b.Title == "Office" && b.Spent.Contains("left", StringComparison.Ordinal));
    });

    [Fact]
    public Task Taking_a_budget_off_offers_undo_which_puts_it_back() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        var notes = new List<string>();
        demo.ShowNote = (title, _, _) => notes.Add(title);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        var cards = new CardsViewModel(demo) { BudgetCategory = "Office", BudgetAmount = "600" };
        cards.AddBudgetCommand.Execute(null);

        cards.Budgets.Single(b => b.Title == "Office").RemoveCommand.Execute(null);
        Assert.DoesNotContain(cards.Budgets, b => b.Title == "Office");
        Assert.Contains("Took the budget Office off", notes);
        Assert.True(demo.UndoLast());
        Assert.Contains(cards.Budgets, b => b.Title == "Office");
    });
}

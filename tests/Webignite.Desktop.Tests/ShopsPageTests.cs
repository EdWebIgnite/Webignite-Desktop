using Webignite.Core.Demo;
using Webignite.Core.Finance;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Shop names with several spellings: Settings, Shops, the right-click "This is the same shop as…", and the Friday card following a change.</summary>
public sealed class ShopsPageTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static AppServices Demo(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, Today);
        demo.Settings.PaTools = true; // card spends and receipts are personal assistant tools
        return demo;
    }

    private static MoneyEntry Spend(string id, string party, string category, int daysAgo) => new()
    {
        Id = id, Kind = EntryKind.Expense, Date = Today.AddDays(-daysAgo), Amount = 9.99m, Party = party, Category = category, CardId = DemoData.SalesCardId, CompanyId = DemoData.SalesId,
    };

    private static MoneyEntry Stored(AppServices demo, string id) => demo.Store.ListEntries(Today.AddDays(-60), Today).Single(e => e.Id == id);

    [Fact]
    public Task Settings_lists_the_shops_with_spellings_as_chips_and_each_change_has_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var notes = new List<string>();
        demo.ShowNote = (title, _, _) => notes.Add(title);
        var settings = new SettingsViewModel(demo);
        settings.Open("shops");
        Assert.True(settings.ShowShops);
        var shops = settings.Shops;
        var pret = shops.Shops.Single(s => s.Name == "Pret A Manger");
        Assert.Equal(["PRET A MANGER", "PRET*A*MANGER"], pret.Spellings.Select(c => c.Text));
        Assert.Equal("3 spends in the last year", pret.Matches);

        // A new shop, then a spelling typed into its box.
        shops.NewName = "Costa";
        shops.NewSpelling = "COSTA COFFEE";
        shops.AddShopCommand.Execute(null);
        var costa = shops.Shops.Single(s => s.Name == "Costa");
        Assert.Equal(["COSTA COFFEE"], costa.Spellings.Select(c => c.Text));
        costa.NewSpelling = "costa.co.uk";
        costa.AddSpellingCommand.Execute(null);
        costa = shops.Shops.Single(s => s.Name == "Costa");
        Assert.Equal(["COSTA COFFEE", "costa.co.uk"], costa.Spellings.Select(c => c.Text));
        Assert.Contains("Added costa.co.uk to Costa", notes);

        // × on a chip takes it off; Undo puts it back.
        costa.Spellings.Single(c => c.Text == "COSTA COFFEE").RemoveCommand.Execute(null);
        Assert.Equal(["costa.co.uk"], shops.Shops.Single(s => s.Name == "Costa").Spellings.Select(c => c.Text));
        Assert.True(demo.UndoLast());
        Assert.Equal(["COSTA COFFEE", "costa.co.uk"], shops.Shops.Single(s => s.Name == "Costa").Spellings.Select(c => c.Text));

        // Removing a shop leaves the spends' own text as it was, and Undo brings the shop back.
        var friday = demo.Store.ListEntries(Today.AddDays(-14), Today).Single(e => e.Party == "PRET*A*MANGER LDN");
        shops.Shops.Single(s => s.Name == "Pret A Manger").RemoveCommand.Execute(null);
        Assert.DoesNotContain(shops.Shops, s => s.Name == "Pret A Manger");
        Assert.Equal("PRET*A*MANGER LDN", Stored(demo, friday.Id).Party);
        Assert.Null(Shops.NameFor(friday.Party, demo.Settings.Shops));
        Assert.True(demo.UndoLast());
        Assert.Contains(shops.Shops, s => s.Name == "Pret A Manger");
        Assert.Equal("PRET*A*MANGER LDN", Stored(demo, friday.Id).Party);
        settings.Dispose();
    });

    [Fact]
    public Task Look_alike_bank_texts_are_offered_and_grouped_under_a_name() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        demo.Store.SaveEntry(Spend("c1", "COSTA 1234 LEEDS", "Office", 3));
        demo.Store.SaveEntry(Spend("c2", "COSTA COFFEE 0042", "Office", 5));
        var shops = new SettingsShopsViewModel(demo);
        shops.Refresh();
        var idea = Assert.Single(shops.Ideas, i => i.Spellings.Contains("COSTA 1234 LEEDS", StringComparison.Ordinal));
        Assert.Contains("Costa", idea.Spellings, StringComparison.Ordinal); // the demo's own Costa spend
        Assert.Equal("Costa", idea.Name);
        idea.GroupCommand.Execute(null);
        Assert.Contains(shops.Shops, s => s.Name == "Costa");
        Assert.DoesNotContain(shops.Ideas, i => i.Name == "Costa");
        Assert.Equal("COSTA 1234 LEEDS", Stored(demo, "c1").Party);
        Assert.True(demo.UndoLast());
        Assert.DoesNotContain(shops.Shops, s => s.Name == "Costa");
    });

    [Fact]
    public Task The_same_shop_as_on_a_spend_s_menu_adds_its_text_as_a_spelling() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Assert.IsType<FridayCardPart>(myDay.Friday);
        card.AskShopName = start =>
        {
            Assert.Equal("Hobbycraft", start);
            return Task.FromResult<string?>("Hobbycraft Stores");
        };
        card.Categories.ToggleCommand.Execute(null);
        var row = card.Categories.Rows.Cast<FridayCategoryRow>().Single(r => r.Spend.StartsWith("Hobbycraft", StringComparison.Ordinal));
        var same = Assert.Single(row.Menu(), l => l.Header == "This is the same shop as…");
        Assert.Equal(["Pret A Manger", "Waterstones", "-", "New shop name…"], same.Items.Select(i => i.Header));

        same.Items.Single(i => i.Header == "New shop name…").Run!();
        await Ui.Settle();
        var shop = Shops.Named(demo.Settings.Shops, "Hobbycraft Stores");
        Assert.NotNull(shop);
        Assert.Equal(["HOBBYCRAFT"], shop.Spellings);
        // The row shows the name with the bank's text beside it; the spend keeps its own text.
        row = card.Categories.Rows.Cast<FridayCategoryRow>().Single(r => r.Spend.StartsWith("Hobbycraft", StringComparison.Ordinal));
        Assert.StartsWith("Hobbycraft Stores · Hobbycraft, ", row.Spend, StringComparison.Ordinal);
        Assert.Contains(demo.Store.ListEntries(Today.AddDays(-14), Today), e => e.Party == "Hobbycraft");

        Assert.True(demo.UndoLast());
        Assert.Null(Shops.Named(demo.Settings.Shops, "Hobbycraft Stores"));
        myDay.Dispose();
    });

    [Fact]
    public Task A_new_spelling_sets_the_week_s_category_on_the_friday_card() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var friday = DemoData.ReconcileDaysAgo(Today);
        demo.Store.SaveEntry(Spend("h1", "HOBBY CRAFT LEEDS", "Office", friday + 20));
        demo.Store.SaveEntry(Spend("h2", "HOBBY CRAFT ONLINE", "Office", friday + 30));
        var myDay = new ProjectsViewModel(demo, myDay: true);
        var card = Assert.IsType<FridayCardPart>(myDay.Friday);
        Assert.Equal("Set 1 category from past spends, 1 to choose", card.CategoriesLine);

        ShopEditing.Save(demo, Shops.Add(demo.Settings.Shops, "Hobbycraft", ["HOBBY CRAFT"]), "Added the shop Hobbycraft");
        await demo.FridayReconcile.RematchAsync();
        await Ui.Settle();
        Assert.Equal("Set 2 categories from past spends", card.CategoriesLine);
        var hobbycraft = demo.Store.ListEntries(Today.AddDays(-14), Today).Single(e => e.Party == "Hobbycraft");
        Assert.Equal("Office", hobbycraft.Category);

        // The line's Undo puts back what the reconcile set, this one included.
        card.UndoCategoriesCommand.Execute(null);
        Assert.Equal("Other", demo.Store.ListEntries(Today.AddDays(-14), Today).Single(e => e.Party == "Hobbycraft").Category);
        myDay.Dispose();
    });

    [Fact]
    public Task Money_shows_the_shop_s_name_with_the_bank_s_text_under_it() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var money = new MoneyViewModel(demo);
        money.OpenMonth(Today.AddDays(-DemoData.ReconcileDaysAgo(Today) - 2));
        var row = money.ExpenseRows.Single(r => r.Raw == "PRET*A*MANGER LDN");
        Assert.Equal("Pret A Manger", row.Party);
        Assert.Contains(money.ExpenseRows, r => r.Party == "Ryman" && r.Raw is null);
        money.Dispose();
    });

    [Fact]
    public Task Money_shows_the_bank_s_own_text_under_a_spend_a_bank_rule_renamed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var money = new MoneyViewModel(demo);
        money.OpenMonth(Today.AddDays(-2));
        var clickUp = money.ExpenseRows.Single(r => r.Party == "ClickUp");
        Assert.Equal(DemoData.ClickUpText, clickUp.Raw);
        money.Dispose();
    });
}

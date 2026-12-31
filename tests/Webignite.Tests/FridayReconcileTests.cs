using Webignite.Core.Alerts;
using Webignite.Core.Finance;
using Webignite.Core.Overview;
using Webignite.Core.People;

namespace Webignite.Tests;

/// <summary>PA automation 2: the Friday reconcile's weekly schedule, category suggestions, the receipt chase and the card's sums.</summary>
public sealed class FridayReconcileTests
{
    // 27 November 2026 is a Friday, 30 November a Monday. Times are on this PC's clock.
    private static DateTimeOffset Local(int month, int day, int h, int m = 0)
    {
        var time = new DateTime(2026, month, day, h, m, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(time, TimeZoneInfo.Local.GetUtcOffset(time));
    }

    private static readonly FridayReconcileSettings Weekly = new();
    private static readonly DateOnly Friday = new(2026, 11, 27);

    private static MoneyEntry Spend(string id, int day, string party, string? category, decimal amount = 10m, string card = "c1", string company = "studio", bool receipt = false) => new()
    {
        Id = id, Kind = EntryKind.Expense, Date = new DateOnly(2026, 11, day), Amount = amount, Party = party, Category = category,
        CardId = card, CompanyId = company, Receipt = receipt ? new EntryReceipt("r.pdf", 10) : null,
    };

    [Fact]
    public void It_runs_once_a_week_on_the_day_at_the_time()
    {
        Assert.False(FridayReconcile.Due(Weekly, null, Local(11, 27, 14, 59)));
        Assert.True(FridayReconcile.Due(Weekly, null, Local(11, 27, 15, 0)));
        Assert.True(FridayReconcile.Due(Weekly, Friday.AddDays(-7), Local(11, 27, 16, 0)));
        Assert.False(FridayReconcile.Due(Weekly, Friday, Local(11, 27, 17, 0)), "never twice for the same week");
        Assert.False(FridayReconcile.Due(Weekly, null, Local(11, 26, 16, 0)), "Thursday is not the day");
        Assert.False(FridayReconcile.Due(Weekly with { On = false }, null, Local(11, 27, 16, 0)));
        Assert.True(FridayReconcile.Due(Weekly with { Day = DayOfWeek.Thursday, At = new(9, 30) }, null, Local(11, 26, 9, 30)));
    }

    [Fact]
    public void Missed_it_runs_on_the_next_start_that_day_or_the_next_working_day_then_waits_for_next_week()
    {
        Assert.True(FridayReconcile.Due(Weekly, null, Local(11, 27, 23, 0)), "later the same day");
        Assert.False(FridayReconcile.Due(Weekly, null, Local(11, 28, 10, 0)), "Saturday isn't a working day");
        Assert.True(FridayReconcile.Due(Weekly, null, Local(11, 30, 8, 0)), "Monday is the next working day");
        Assert.False(FridayReconcile.Due(Weekly, new DateOnly(2026, 11, 30), Local(11, 30, 9, 0)), "caught up already");
        Assert.False(FridayReconcile.Due(Weekly, null, Local(12, 1, 9, 0)), "Tuesday is too late: next Friday");
        Assert.True(FridayReconcile.Due(Weekly, new DateOnly(2026, 11, 30), Local(12, 4, 15, 0)), "the next Friday runs again");
        Assert.Equal(new DateOnly(2026, 11, 30), FridayReconcile.NextWorkingDay(Friday));
        Assert.Equal(new DateOnly(2026, 11, 26), FridayReconcile.NextWorkingDay(new DateOnly(2026, 11, 25)));
    }

    [Fact]
    public void Settings_says_when_it_runs_next_and_the_last_run_is_kept_the_invariant_way()
    {
        Assert.Equal(Local(11, 27, 15), FridayReconcile.Next(Weekly, null, Local(11, 25, 9)));
        Assert.Equal(Local(12, 4, 15), FridayReconcile.Next(Weekly, Friday, Local(11, 27, 16)));
        Assert.Null(FridayReconcile.Next(Weekly with { On = false }, null, Local(11, 25, 9)));
        Assert.Equal("2026-11-27", FridayReconcile.ShowLast(Friday));
        Assert.Equal(Friday, FridayReconcile.ReadLast("2026-11-27"));
        Assert.Null(FridayReconcile.ReadLast("27/11/2026"));
    }

    [Fact]
    public void A_run_covers_card_spends_since_the_last_one_and_any_brought_in_late()
    {
        Assert.Equal(new DateOnly(2026, 11, 20), FridayReconcile.From(new DateOnly(2026, 11, 20), Friday));
        Assert.Equal(new DateOnly(2026, 11, 21), FridayReconcile.From(null, Friday));
        Assert.Equal(new DateOnly(2026, 11, 21), FridayReconcile.From(new DateOnly(2026, 10, 1), Friday)); // too long ago: a week back
        var since = Local(11, 20, 15);
        var at = Local(11, 27, 15);
        var late = Spend("late", 10, "Shell", "Travel") with { Created = Local(11, 25, 9) };
        var old = Spend("old", 10, "Shell", "Travel") with { Created = Local(11, 11, 9) };
        var noCard = Spend("cash", 24, "Costa", "Office") with { CardId = null };
        var covered = FridayReconcile.Covered([Spend("a", 20, "LNER", "Travel"), Spend("b", 27, "Zoom", null), late, old, noCard, Spend("next", 28, "Uber", "Travel")],
            new DateOnly(2026, 11, 20), since, at);
        Assert.Equal(["late", "a", "b"], covered.Select(e => e.Id));
    }

    [Fact]
    public void A_category_is_suggested_from_past_spends_at_the_same_shop()
    {
        var history = new[]
        {
            Spend("p1", 2, "Pret A Manger", "Office"), Spend("p2", 9, "PRET A MANGER", "Office"),
            Spend("s1", 3, "Shell", "Travel"), Spend("s2", 5, "Shell", "Travel"), Spend("s3", 7, "Shell", "Equipment"),
            Spend("t1", 4, "Tesco", "Office"), Spend("t2", 6, "Tesco", "Marketing"),
            Spend("a1", 4, "Amazon", "Personal"), Spend("a2", 6, "Amazon", "Personal"),
            Spend("o1", 8, "Hobbycraft", "Other"),
        };
        var pret = CategorySuggestions.Suggest(Spend("x", 20, "Pret a Manger", "Other"), history)!;
        Assert.Equal(("Office", true), (pret.Category, pret.Sure));
        Assert.Equal("Pret a Manger has been Office 2 of 2 times", pret.Why);

        var shell = CategorySuggestions.Suggest(Spend("x", 20, "Shell", null), history)!;
        Assert.Equal(("Travel", false), (shell.Category, shell.Sure)); // 2 of 3: a suggestion to choose

        Assert.Null(CategorySuggestions.Suggest(Spend("x", 20, "Tesco", null), history)); // a tie
        Assert.Null(CategorySuggestions.Suggest(Spend("x", 20, "Hobbycraft", null), history)); // Other teaches nothing
        Assert.Null(CategorySuggestions.Suggest(Spend("x", 20, "Wickes", null), history));
        Assert.False(CategorySuggestions.Suggest(Spend("x", 20, "Amazon", null), history)!.Sure); // Personal is never set by itself

        var once = CategorySuggestions.Suggest(Spend("x", 20, "Screwfix", null), [Spend("f1", 1, "Screwfix", "Equipment")])!;
        Assert.Equal(("Equipment", false, "Screwfix was Equipment last time"), (once.Category, once.Sure, once.Why));
        Assert.True(CategorySuggestions.Needs(Spend("x", 1, "A", " other ")));
        Assert.False(CategorySuggestions.Needs(Spend("x", 1, "A", "Travel")));
    }

    private static readonly CardSettings TwoCards = new()
    {
        Cards =
        [
            new("c1", "Studio card") { CompanyId = "studio", Holder = "Sam Mercer", HolderEmail = "sam@example.test" },
            new("c2", "Homes card") { CompanyId = "homes", Holder = "Alex Mercer", HolderEmail = "alex@example.test" },
        ],
        Budgets = [new("c1", "Travel", 100m), new("c2", "Office", 100m), new("c2", "Equipment", 500m)],
    };

    private static readonly CompanySettings Companies = new()
    {
        Companies = [new("studio", "Mercer Studio Ltd", "blue"), new("homes", "Northfield Homes Ltd", "green")],
    };

    [Fact]
    public void The_card_line_sums_up_receipts_other_company_and_categories()
    {
        var spends = new List<ReconcileSpend>();
        for (var i = 0; i < 30; i++)
            spends.Add(ReconcileSpend.Of(Spend($"r{i}", 20 + (i % 7), "Shop", "Office", receipt: true)));
        spends.Add(ReconcileSpend.Of(Spend("m1", 24, "LNER", "Travel")));
        spends.Add(ReconcileSpend.Of(Spend("m2", 25, "Viking", null, card: "c2", company: "homes")));
        spends.Add(ReconcileSpend.Of(Spend("m3", 25, "Hobbycraft", "Other")));
        spends.Add(ReconcileSpend.Of(Spend("m4", 26, "Trainline", null)));
        var flags = new[]
        {
            new CompanyFlag { EntryId = "r1", Date = Friday, From = "studio", ShouldBe = "homes" },
            new CompanyFlag { EntryId = "r2", Date = Friday, From = "studio", ShouldBe = "homes" },
            new CompanyFlag { EntryId = "r3", Date = Friday, From = "studio", ShouldBe = "homes", Moved = true },
        };
        var result = new FridayResult { At = Local(11, 27, 15), Day = Friday, Spends = spends, CompaniesChecked = true, OtherCompany = flags };
        Assert.Equal("34 spends this week: 30 have receipts, 4 missing; 2 look like the other company; 3 need a category", FridayLines.Spends(result));
        Assert.Equal("2 spends look like the other company's", FridayLines.Companies(result));

        // Moved elsewhere (on the Cards tab): no longer flagged.
        var moved = result with { Spends = [.. spends.Select(s => s.EntryId == "r1" ? s with { CompanyId = "homes" } : s)] };
        Assert.Equal("1 spend looks like the other company's", FridayLines.Companies(moved));

        Assert.Equal("No card spends this week", FridayLines.Spends(new FridayResult()));
        Assert.Equal("1 spend this week: all have receipts", FridayLines.Spends(new FridayResult { Spends = [spends[0]] }));
        Assert.Equal("1 spend this week: 0 have receipts, 1 missing", FridayLines.Spends(new FridayResult { Spends = [spends[30]] }));
        var personal = ReconcileSpend.Of(Spend("p", 24, "Boots", Cards.Personal));
        Assert.False(personal.Missing);
    }

    [Fact]
    public void Categories_set_and_to_choose_follow_undo_and_what_was_chosen_since()
    {
        var set = new CategoryFix { EntryId = "a", Date = Friday, Party = "Pret", Before = "Other", Category = "Office" };
        var choose = new CategoryFix { EntryId = "b", Date = Friday, Party = "Hobbycraft" };
        var result = new FridayResult
        {
            CategoriesChecked = true, CategoriesSet = [set], CategoriesToChoose = [choose],
            Spends = [ReconcileSpend.Of(Spend("a", 26, "Pret", "Office")), ReconcileSpend.Of(Spend("b", 26, "Hobbycraft", "Other"))],
        };
        Assert.Equal("Set 1 category from past spends, 1 to choose", FridayLines.Categories(result));
        var undone = result with { CategoriesUndone = true, Spends = [ReconcileSpend.Of(Spend("a", 26, "Pret", "Other")), result.Spends[1]] };
        Assert.Equal("2 spends need a category", FridayLines.Categories(undone));
        Assert.Equal(["b", "a"], FridayLines.ToChoose(undone).Select(c => c.EntryId));
        var chosen = result with { Spends = [result.Spends[0], ReconcileSpend.Of(Spend("b", 26, "Hobbycraft", "Office"))] };
        Assert.Equal("Set 1 category from past spends", FridayLines.Categories(chosen));
    }

    [Fact]
    public void Budgets_over_or_within_ten_percent_are_flagged()
    {
        var entries = new[]
        {
            Spend("t", 24, "LNER", "Travel", 120m), Spend("o", 27, "Viking", "Office", 92.40m, "c2", "homes"),
            Spend("e", 20, "Jewson", "Equipment", 300m, "c2", "homes"), Spend("old", 1, "Viking", "Office", 50m, "c2", "homes") with { Date = new(2026, 10, 30) },
        };
        var budgets = FridayReconcile.Budgets(TwoCards, entries, Friday, new());
        Assert.Equal(["Studio card, Travel", "Homes card, Office", "Homes card, Equipment"], budgets.Select(b => b.Title));
        Assert.True(budgets[0].Over);
        Assert.True(budgets[1].Near);
        Assert.False(budgets[2].Flagged);
        Assert.False(new BudgetLine(null, "x", "x", 89.99m, 100m).Near);
        Assert.True(new BudgetLine(null, "x", "x", 90m, 100m).Near);
        Assert.Equal("Budgets: 1 over, 1 within 10% of its limit", FridayLines.Budgets(new FridayResult { BudgetsChecked = true, Budgets = budgets }));
        Assert.Equal("Budgets: all well within their limits this month", FridayLines.Budgets(new FridayResult { BudgetsChecked = true, Budgets = [budgets[2]] }));
    }

    [Fact]
    public void Each_card_holder_gets_one_chase_listing_their_missing_receipts()
    {
        var result = new FridayResult
        {
            ChaseReady = true,
            Spends =
            [
                ReconcileSpend.Of(Spend("a", 26, "LNER", "Travel", 42.80m)), ReconcileSpend.Of(Spend("b", 24, "Trainline", "Travel", 64.20m)),
                ReconcileSpend.Of(Spend("c", 27, "Viking", "Office", 92.40m, "c2", "homes")), ReconcileSpend.Of(Spend("d", 27, "Adobe", "Software", receipt: true)),
            ],
        };
        var groups = FridayReconcile.ChaseGroups(result, TwoCards);
        Assert.Equal(["Sam Mercer", "Alex Mercer"], groups.Select(g => g.Holder));
        Assert.Equal(["b", "a"], groups[0].Spends.Select(s => s.EntryId));
        Assert.Equal("3 receipts still missing: Sam 2, Alex 1", FridayLines.Chase(result, TwoCards));

        var sam = groups[0];
        var (subject, body) = Cards.ChaseAll([.. sam.Spends.Select(s => (new MoneyEntry { Id = s.EntryId, Kind = EntryKind.Expense, Date = s.Date, Amount = s.Amount, Party = s.Party }, Cards.Of(TwoCards, s.CardId)))], sam.Holder, "Jo", new());
        Assert.Equal("Receipts for 2 card spends", subject);
        Assert.StartsWith("Hi Sam,\n\nCould you send me the receipts for these 2 card spends on the Studio card?", body, StringComparison.Ordinal);
        Assert.Contains("- Trainline, 24 November, R\u00a064.20\n- LNER, 26 November, R\u00a042.80\n", body, StringComparison.Ordinal);
        Assert.EndsWith("Thank you,\nJo", body, StringComparison.Ordinal);

        // One spend reads as the single chase does.
        var one = Cards.ChaseAll([(Spend("c", 27, "Viking", "Office", 92.40m, "c2"), Cards.Of(TwoCards, "c2"))], "Alex Mercer", "Jo", new());
        Assert.Equal("Receipt for Viking, 27 Nov", one.Subject);
    }

    [Fact]
    public void Money_in_and_the_weekly_summary_s_spends_section()
    {
        var result = new FridayResult
        {
            MoneyChecked = true,
            Overdue = [new OverdueInvoice("d1", "studio", "Mercer Studio Ltd", "Ashby and Cole", "INV-0409", 3850m, null, 12)],
            Payments = [new PaymentIn("p", Friday, "Greenway Lettings", 2100m, "NH-1088", "homes")],
            Spends =
            [
                ReconcileSpend.Of(Spend("a", 26, "LNER", "Travel", 42.80m)), ReconcileSpend.Of(Spend("b", 24, "Adobe", "Software", 18.99m, receipt: true)),
                ReconcileSpend.Of(Spend("c", 27, "Viking", "Office", 92.40m, "c2", "homes")),
            ],
            BudgetsChecked = true,
            Budgets = [new BudgetLine("c2", "Office", "Homes card, Office", 92.40m, 100m), new BudgetLine("c1", "Travel", "Studio card, Travel", 42.80m, 100m)],
        };
        Assert.Equal("Money in: 1 invoice overdue, R\u00a03\u00a0850.00; 1 payment came in", FridayLines.MoneyIn(result));
        Assert.Equal("Money in: nothing overdue", FridayLines.MoneyIn(new FridayResult { MoneyChecked = true }));
        var lines = FridayReconcile.SummaryLines(result, TwoCards, Companies);
        Assert.Equal(
        [
            "Northfield Homes Ltd: R\u00a092.40 on 1 spend (Homes card R\u00a092.40)",
            "Mercer Studio Ltd: R\u00a061.79 on 2 spends (Studio card R\u00a061.79)",
            "2 receipts still to get in",
            "Close to budget: Homes card, Office, R\u00a092.40 of R\u00a0100.00",
        ], lines);

        var (_, body) = Briefs.Weekly(new BriefFacts { Today = Friday }, "Jo", new DateOnly(2026, 11, 30), lines);
        Assert.Contains("5. Card spends this week\n- Northfield Homes Ltd: R\u00a092.40 on 1 spend", body, StringComparison.Ordinal);
        Assert.Contains("6. Waiting on others", body, StringComparison.Ordinal);
        Assert.Contains("7. Anything else", body, StringComparison.Ordinal);
        var (_, plain) = Briefs.Weekly(new BriefFacts { Today = Friday }, "Jo", new DateOnly(2026, 11, 30));
        Assert.Contains("5. Waiting on others", plain, StringComparison.Ordinal);
        Assert.Contains("6. Anything else", plain, StringComparison.Ordinal);
    }
}

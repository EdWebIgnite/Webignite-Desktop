using Webignite.Core.Documents;
using Webignite.Core.Layout;

namespace Webignite.Tests;

public sealed class MenuRulesTests
{
    [Fact]
    public void The_dock_starts_with_the_usual_pages_and_keeps_only_ones_the_app_has()
    {
        string[] known = ["Overview", "Mail", "Billing", "Files", "Notes"];
        Assert.Equal(["Overview", "Mail", "Billing", "Files", "Notes"], DockPages.Shown(null, known));
        // Overview is always first, even on a dock saved without it or with it further along.
        Assert.Equal(["Overview", "Notes", "Mail"], DockPages.Shown(["Notes", "Gone", "Mail", "Notes"], known));
        Assert.Equal(["Overview", "Mail", "Notes"], DockPages.Shown(["Mail", "Overview", "Notes"], known));
        Assert.Equal(["Overview"], DockPages.Shown([], known));
        Assert.Empty(DockPages.Shown([], ["Mail"]));
        Assert.Equal(DockPages.Most, DockPages.Shown([.. Enumerable.Range(1, 30).Select(i => "P" + i)], [.. Enumerable.Range(1, 30).Select(i => "P" + i)]).Count);
    }

    [Fact]
    public void A_page_is_added_to_the_end_of_the_dock_once_while_there_is_room()
    {
        IReadOnlyList<string> dock = ["Overview", "Mail"];
        Assert.True(DockPages.CanAdd(dock, "Notes"));
        Assert.Equal(["Overview", "Mail", "Notes"], DockPages.Add(dock, "Notes"));
        Assert.False(DockPages.CanAdd(dock, "Mail"));
        Assert.Same(dock, DockPages.Add(dock, "Mail"));

        IReadOnlyList<string> full = [.. Enumerable.Range(1, DockPages.Most).Select(i => "P" + i)];
        Assert.False(DockPages.CanAdd(full, "Notes"));
        Assert.Same(full, DockPages.Add(full, "Notes"));
    }

    [Fact]
    public void A_page_comes_off_the_dock_but_never_Overview_or_the_last_one()
    {
        IReadOnlyList<string> dock = ["Overview", "Mail"];
        Assert.Equal(["Overview"], DockPages.Remove(dock, "Mail"));
        Assert.False(DockPages.CanRemove(dock, "Overview"));
        Assert.Same(dock, DockPages.Remove(dock, "Overview"));
        Assert.False(DockPages.CanRemove(dock, "Notes"));
        Assert.Same(dock, DockPages.Remove(dock, "Notes"));
        IReadOnlyList<string> one = ["Overview"];
        Assert.False(DockPages.CanRemove(one, "Overview"));
        Assert.Same(one, DockPages.Remove(one, "Overview"));
    }

    [Fact]
    public void With_nothing_owed_or_waiting_the_menu_says_nothing()
    {
        Assert.Empty(MenuFigures.For([], new DateOnly(2026, 11, 11)));
        Assert.Equal("3 unread", MenuFigures.For([], new DateOnly(2026, 11, 11), unreadMail: 3)["Mail"].Text);
    }

    [Fact]
    public void The_menu_says_what_is_owed_and_marks_it_late_when_any_of_it_is()
    {
        var today = Samples.Today;
        StoredDocument[] documents = [Samples.InXero("1", 2725m, today.AddDays(-14)), Samples.InXero("2", 4100.40m, today.AddDays(7))];
        var owed = Receivables.Owed(documents);
        Assert.Equal(6825.40m, owed);

        var figures = MenuFigures.For(documents, today);
        // Whole rands, spaced as every amount in the app is (Money.Show).
        Assert.Equal(new MenuFigure(Money.Show(6825m)[..^3] + " owed", Late: true), figures["Invoices"]);
        Assert.False(MenuFigures.For([documents[1]], today)["Invoices"].Late);
        Assert.Equal(Money.Show(4100m)[..^3] + " owed", MenuFigures.For([documents[1]], today)["Invoices"].Text);
        Assert.False(figures.ContainsKey("Quotes"));
    }

    [Fact]
    public void The_menu_counts_quotes_out_and_what_waits_for_approval_as_overview_does()
    {
        var today = Samples.Today;
        StoredDocument[] documents = [Samples.InXero("7", 17700m, today.AddDays(20), DocumentKind.Quote), Samples.Stored()];
        var figures = MenuFigures.For(documents, today, unreadMail: 2);

        var quotesOut = Receivables.QuotesOut(documents, today);
        Assert.Equal(quotesOut > 0, figures.ContainsKey("Quotes"));
        if (quotesOut > 0)
            Assert.Equal(Money.Show(17700m)[..^3] + " out", figures["Quotes"].Text);
        var waiting = Approvals.Waiting(documents).Count;
        Assert.Equal(waiting > 0, figures.ContainsKey("Overview"));
        if (waiting > 0)
            Assert.Equal($"{waiting} waiting", figures["Overview"].Text);
        Assert.Equal("2 unread", figures["Mail"].Text);
    }

    private static Webignite.Core.Renewals.Renewal Domain(string id, DateOnly renewsOn) => new()
    {
        Id = id, Name = id + ".co.za", ClientName = "Karoo Coffee Roasters", Provider = "domains.co.za", RenewsOn = renewsOn, Cost = 99m,
    };

    private static Webignite.Core.Retainers.Retainer Monthly(string id, int day, bool paused = false) => new()
    {
        Id = id, ClientName = "Fynbos Physio", Title = "Monthly care", Lines = [Samples.Priced("Care, [Month]", 1, 900m)], DayOfMonth = day,
        Starts = new DateOnly(2026, 1, 1), Paused = paused,
    };

    [Fact]
    public void Domains_say_what_is_past_its_date_first_then_what_renews_next()
    {
        var today = Samples.Today; // Saturday 31 Oct 2026
        var far = Domain("far", today.AddDays(200));
        var soon = Domain("soon", today.AddDays(2));
        var sooner = Domain("sooner", today.AddDays(1));
        var late = Domain("late", today.AddDays(-3));

        Assert.False(MenuFigures.For(new MenuFacts { Today = today, Renewals = [far] }).ContainsKey("Renewals"));
        Assert.Equal(new MenuFigure("1 renews Monday"), MenuFigures.For(new MenuFacts { Today = today, Renewals = [far, soon] })["Renewals"]);
        Assert.Equal(new MenuFigure("1 renews tomorrow"), MenuFigures.For(new MenuFacts { Today = today, Renewals = [sooner] })["Renewals"]);
        Assert.Equal(new MenuFigure("2 renew soon"), MenuFigures.For(new MenuFacts { Today = today, Renewals = [soon, sooner] })["Renewals"]);
        Assert.Equal(new MenuFigure("1 overdue", Late: true), MenuFigures.For(new MenuFacts { Today = today, Renewals = [soon, late, far] })["Renewals"]);
    }

    [Fact]
    public void Retainers_say_how_many_go_out_next_and_when()
    {
        var today = new DateOnly(2026, 11, 11);
        var facts = new MenuFacts { Today = today, Retainers = [Monthly("a", 25), Monthly("b", 25), Monthly("c", 28), Monthly("d", 25, paused: true)] };
        Assert.Equal(new MenuFigure("2 go out on the 25th"), MenuFigures.For(facts)["Retainers"]);
        Assert.Equal(new MenuFigure("1 goes out on the 28th"), MenuFigures.For(facts with { Retainers = [Monthly("c", 28)] })["Retainers"]);
        Assert.Equal(new MenuFigure("1 goes out today"), MenuFigures.For(facts with { Retainers = [Monthly("e", 11)] })["Retainers"]);
        // A retainer set for the 31st goes out on the last day of a shorter month, and the menu says that day.
        Assert.Equal(new MenuFigure("1 goes out on the 30th"), MenuFigures.For(facts with { Retainers = [Monthly("f", 31)] })["Retainers"]);
        Assert.Equal(new MenuFigure("1 goes out on the 31st"), MenuFigures.For(facts with { Today = new DateOnly(2026, 12, 3), Retainers = [Monthly("f", 31)] })["Retainers"]);
        Assert.False(MenuFigures.For(facts with { Retainers = [Monthly("d", 25, paused: true)] }).ContainsKey("Retainers"));

        // This month's already drafted: the next one is next month's, said by its date.
        var drafted = new HashSet<string> { Webignite.Core.Retainers.RetainerSchedule.Key(Monthly("a", 25), new DateOnly(2026, 11, 1)) };
        Assert.Equal(new MenuFigure("1 goes out 25 Dec"), MenuFigures.For(facts with { Retainers = [Monthly("a", 25)], Drafted = drafted })["Retainers"]);
    }

    [Fact]
    public void Money_and_clients_say_what_came_in_and_what_is_being_built()
    {
        var today = Samples.Today;
        Assert.False(MenuFigures.For(new MenuFacts { Today = today }).ContainsKey("Money"));
        Assert.Equal(Money.Show(10050m)[..^3] + " in", MenuFigures.For(new MenuFacts { Today = today, ReceivedThisMonth = 10049.60m })["Money"].Text);

        var building = Webignite.Core.Clients.Onboarding.Start(new Webignite.Core.Clients.Client { Id = "a", Name = "Bosveld Builders" }, today);
        var settled = new Webignite.Core.Clients.Client { Id = "b", Name = "Fynbos Physio" };
        Assert.True(Webignite.Core.Clients.Onboarding.InProgress(building));
        Assert.Equal("1 new site", MenuFigures.For(new MenuFacts { Today = today, Clients = [building, settled] })["Clients"].Text);
        Assert.Equal("2 new sites", MenuFigures.For(new MenuFacts { Today = today, Clients = [building, building with { Id = "c" }] })["Clients"].Text);
        Assert.False(MenuFigures.For(new MenuFacts { Today = today, Clients = [settled] }).ContainsKey("Clients"));
    }

    [Fact]
    public void A_tool_and_a_group_on_the_dock_are_told_from_a_page_by_their_name()
    {
        Assert.Equal("Qr", DockKeys.AsTool(DockKeys.Tool("Qr")));
        Assert.Equal("web-tools", DockKeys.AsGroup(DockKeys.Group("web-tools")));
        Assert.Null(DockKeys.AsTool("Mail"));
        Assert.Null(DockKeys.AsGroup("Mail"));
        Assert.Null(DockKeys.AsGroup(DockKeys.Tool("Qr")));

        // A dock saved before tools and groups could go on it reads as it did; one with them keeps what is still known.
        string[] known = ["Mail", "Notes", DockKeys.Tool("Qr"), DockKeys.Group("web-tools")];
        Assert.Equal(["Notes", "Mail"], DockPages.Shown(["Notes", "Mail"], known));
        Assert.Equal([DockKeys.Group("web-tools"), "Mail", DockKeys.Tool("Qr")],
            DockPages.Shown([DockKeys.Group("web-tools"), "Mail", DockKeys.Tool("Qr"), DockKeys.Tool("Gone"), DockKeys.Group("gone")], known));
    }

    [Fact]
    public void Beside_the_dock_starts_with_the_usual_and_keeps_what_was_saved()
    {
        Assert.Same(DockBar.Usual, DockBar.Shown(null, null));
        // The timer is tucked away: the usual bar has only the day on the left.
        Assert.Equal([BarWidget.Today], DockBar.Usual.Left);
        // Emptied on purpose stays empty: that is a bare dock.
        var bare = DockBar.Shown([], []);
        Assert.Empty(bare.All);

        var saved = DockBar.Shown(["Clock", "Gone", "Chat"], ["Chat", "Search", "Clock", "99"]);
        Assert.Equal([BarWidget.Clock, BarWidget.Chat], saved.Left);
        Assert.Equal([BarWidget.Search], saved.Right); // one saved on both sides stays where it comes first

        // A bar saved with the timer shows without it.
        Assert.Equal([BarWidget.Today], DockBar.Shown(["Today", "Timer"], ["Chat"]).Left);

        // Only one side saved: the other is empty, not the usual.
        Assert.Empty(DockBar.Shown(["Clock"], null).Right);
    }

    [Fact]
    public void Things_beside_the_dock_are_added_moved_across_and_taken_off()
    {
        var bar = DockBar.Usual;
        Assert.Equal([BarWidget.Search, BarWidget.QuickNote, BarWidget.Notifications, BarWidget.Browser], DockBar.Available(bar));

        bar = DockBar.Add(bar, BarWidget.Search, BarSide.Right);
        Assert.Equal([BarWidget.Sync, BarWidget.Chat, BarWidget.Clock, BarWidget.Search], bar.Right);

        // Adding one already there moves it, so it is never on the bar twice.
        bar = DockBar.Add(bar, BarWidget.Search, BarSide.Left);
        Assert.Equal([BarWidget.Today, BarWidget.Search], bar.Left);
        Assert.Equal([BarWidget.Sync, BarWidget.Chat, BarWidget.Clock], bar.Right);

        bar = DockBar.Across(bar, BarWidget.Search);
        Assert.Equal([BarWidget.Today], bar.Left);
        Assert.Equal([BarWidget.Sync, BarWidget.Chat, BarWidget.Clock, BarWidget.Search], bar.Right);
        Assert.Equal(bar, DockBar.Across(bar, BarWidget.QuickNote)); // not on the bar: nothing to move

        bar = DockBar.Remove(bar, BarWidget.Chat);
        Assert.DoesNotContain(BarWidget.Chat, bar.All);
        Assert.Equal(["Sync", "Clock", "Search"], DockBar.Saved(bar.Right));

        // What is saved reads back the same.
        var again = DockBar.Shown(DockBar.Saved(bar.Left), DockBar.Saved(bar.Right));
        Assert.Equal(bar.Left, again.Left);
        Assert.Equal(bar.Right, again.Right);

        Assert.All(Enum.GetValues<BarWidget>(), widget => Assert.NotEmpty(DockBar.Name(widget)));
    }

    [Fact]
    public void Something_on_the_dock_is_moved_to_just_before_or_after_another()
    {
        string[] dock = ["Overview", "Mail", "Clients", "Files"];
        Assert.Equal(["Overview", "Files", "Mail", "Clients"], DockPages.Move(dock, "Files", "Overview", after: true));
        Assert.Equal(["Overview", "Mail", "Files", "Clients"], DockPages.Move(dock, "Files", "Clients", after: false));
        Assert.Equal(["Overview", "Clients", "Files", "Mail"], DockPages.Move(dock, "Mail", "Files", after: true));
        // Overview stays first: it doesn't move, and nothing goes before it.
        Assert.Same(dock, DockPages.Move(dock, "Overview", "Clients", after: true));
        Assert.Same(dock, DockPages.Move(dock, "Files", "Overview", after: false));
        // Onto itself, or with one not on the dock: nothing moves.
        Assert.Same(dock, DockPages.Move(dock, "Mail", "Mail", after: true));
        Assert.Same(dock, DockPages.Move(dock, "Notes", "Mail", after: true));
        Assert.Same(dock, DockPages.Move(dock, "Mail", "Notes", after: true));
    }

    [Theory]
    [InlineData(MenuKind.Sidebar, MenuKind.Dock)]
    [InlineData(MenuKind.Dock, MenuKind.Dock)]
    [InlineData(MenuKind.Button, MenuKind.Dock)]
    public void Only_the_dock_is_offered_and_a_PC_that_saved_the_sidebar_or_button_gets_it(MenuKind saved, MenuKind shown) =>
        Assert.Equal(shown, MenuKinds.Offered(saved));

    [Fact]
    public void A_dock_saved_with_clients_quotes_invoices_and_money_on_it_has_billing_where_the_first_stood()
    {
        string[] known = ["Overview", "Mail", "Billing", "Files"];
        Assert.Equal(["Overview", "Billing", "Files"], DockPages.Shown(["Overview", "Invoices", "Clients", "Quotes", "Money", "Files", "Retainers"], known));
        Assert.Equal(["Billing"], DockPages.Moved(["Money"]));
        Assert.Equal(["Mail", "Billing"], DockPages.Moved(["Mail", "Clients"]));
        Assert.Equal(["Overview", "Mail"], DockPages.Moved(["Overview", "Mail"]));
    }

    [Fact]
    public void Billing_says_the_most_pressing_of_what_its_tabs_have_to_say()
    {
        var today = new DateOnly(2026, 11, 25);
        // Nothing owed, nothing out: nothing to say.
        Assert.False(MenuFigures.For(new MenuFacts { Today = today, Documents = [] }).ContainsKey("Billing"));
        // Money came in and nothing else: that is what it says.
        var came = MenuFigures.For(new MenuFacts { Today = today, Documents = [], ReceivedThisMonth = 1200m });
        Assert.Equal(came["Money"], came["Billing"]);
    }

    [Theory]
    [InlineData("Invoices", 0, "Invoices")]
    [InlineData("Invoices", 2, "Invoices · 2")]
    [InlineData("Quotes", 1, "Quotes · 1")]
    public void A_tab_says_how_many_wait_there(string name, int waiting, string title) => Assert.Equal(title, PageTabs.Title(name, waiting));
}

using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Search;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Links between pages: what a find, a row or a search hit points at opens where it lives.</summary>
public sealed class LinksBetweenPagesTests
{
    [Fact]
    public Task A_trip_gap_from_the_sweep_opens_that_trip() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        var main = new MainViewModel(demo);
        var trip = demo.Settings.Trips[0];

        main.Overview.OpenAlert(new SweepAlert($"trip:{trip.Id}:No hotel", AlertKind.Trip, trip.Name, "", false));

        Assert.Equal(Page.Trips, main.Selected.Key);
        Assert.Equal(trip.Id, main.PageOf<TripsViewModel>(Page.Trips).Open?.Id);
    });

    [Fact]
    public Task A_budget_or_receipt_find_opens_money_on_its_cards_tab() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);

        app.Services.Go.Alert(new SweepAlert("budget:c:Travel:2026-11", AlertKind.Budget, "Over budget", "", false));

        Assert.Equal(Page.Money, main.Selected.Key);
        var money = main.PageOf<MoneyViewModel>(Page.Money);
        Assert.True(money.IsCards);
        Assert.NotNull(money.CardsTab);
    });

    [Fact]
    public Task A_diary_problem_opens_the_diary_at_its_day() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        var day = DateOnly.FromDateTime(DateTime.Today).AddDays(1);

        app.Services.Go.Alert(new SweepAlert($"diary:Clash:{day:yyyy-MM-dd}:a,b", AlertKind.Diary, "Tomorrow: a clash", "", false));

        Assert.Equal(Page.Calendar, main.Selected.Key);
        Assert.True(main.PageOf<CalendarViewModel>(Page.Calendar).IsDiary);
    });

    [Fact]
    public Task A_meeting_with_nothing_linked_opens_the_diary_and_a_report_month_opens_money_there() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        var today = DateOnly.FromDateTime(DateTime.Today);

        AgendaLinks.Open(app.Services, new AgendaItem(today, AgendaKind.Event, "Call", null, "e1"));
        Assert.Equal(Page.Calendar, main.Selected.Key);

        var money = main.PageOf<MoneyViewModel>(Page.Money);
        money.IsReports = true;
        var row = money.Reports!.Months[0];
        money.Reports.OpenMonth(row);
        Assert.True(money.IsMonth);
        Assert.Equal(row.First, money.Month);
    });

    [Fact]
    public Task Typing_a_page_or_a_settings_section_in_search_goes_there() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.PaTools = true; // Trips is one of the personal assistant tools
        var main = new MainViewModel(app.Services);

        main.Search.Show();
        main.Search.Query = "trips";
        Assert.Equal(HitKind.Page, main.Search.Chosen?.Kind);
        main.Search.OpenChosen();
        Assert.Equal(Page.Trips, main.Selected.Key);

        main.Search.Show();
        main.Search.Query = "backups";
        Assert.Equal(HitKind.Setting, main.Search.Chosen?.Kind);
        main.Search.OpenChosen();
        Assert.Equal(Page.Settings, main.Selected.Key);
        Assert.True(main.PageOf<SettingsViewModel>(Page.Settings).ShowBackups);
    });
}

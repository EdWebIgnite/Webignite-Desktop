using Webignite.Core.Renewals;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The Planner picks on their pages: renewals, both times for someone abroad, and Time off the ribbon.</summary>
public sealed class PlannerPicksBPageTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static AppServices Demo(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes
        DemoLoader.LoadIfEmpty(demo, Today);
        return demo;
    }

    [Fact]
    public Task A_renewal_is_added_renewed_and_put_back_with_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var page = new RenewalsViewModel(app.Services);
        Assert.True(page.IsEmpty);

        page.Kind = RenewalsViewModel.Kinds.First(k => k.Value == RenewalKind.Mot);
        Assert.Equal("Vehicle licence", page.Name);
        Assert.Equal("30, 7", page.RemindDays);
        page.Date = DateTime.Today.AddDays(5);
        page.Cost = "54.85";
        page.Provider = "Kwik Fit";
        page.SaveCommand.Execute(null);

        var row = Assert.Single(page.Due);
        Assert.Equal("Renews in 5 days", row.DueWords);
        Assert.Contains("R\u00a054.85", row.Detail, StringComparison.Ordinal);

        row.RenewedCommand.Execute(null);
        var moved = Assert.Single(app.Store.ListRenewals());
        Assert.Equal(Today.AddDays(5).AddMonths(12), moved.RenewsOn);
        Assert.Empty(page.Due);
        Assert.Single(page.All);
        Assert.True(app.Services.UndoLast());
        Assert.Equal(Today.AddDays(5), Assert.Single(app.Store.ListRenewals()).RenewsOn);
        Assert.Single(page.Due);

        page.Due[0].MakeTaskCommand.Execute(null);
        var task = Assert.Single(app.Store.ListTasks());
        Assert.Equal("Sort the renewal of vehicle licence", task.Title);
        Assert.Equal(Today, task.Due);
        page.Due[0].MakeTaskCommand.Execute(null);
        Assert.Single(app.Store.ListTasks());
        Assert.Contains("already", page.Message, StringComparison.Ordinal);
        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Store.ListTasks());

        page.Due[0].PutInDiaryCommand.Execute(null);
        Assert.Contains(app.Store.ListEvents(Today, Today.AddDays(10)), e => e.Title == "Renews: Vehicle licence" && e.Start is null);
    });

    [Fact]
    public Task The_demo_has_renewals_with_one_due_soon() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var page = new RenewalsViewModel(demo);
        Assert.Contains(page.Due, r => r.Title == "Sam's car insurance (the Volvo)" && r.DueWords == "Renews in 6 days");
        Assert.True(page.All.Count >= 4);
        var alerts = demo.Sweep.Run(DateTimeOffset.Now, tellEvenIfQuiet: false);
        Assert.Contains(alerts, a => a.Kind == Webignite.Core.Alerts.AlertKind.Renewal && a.Title.StartsWith("Sam's car insurance", StringComparison.Ordinal));
    });

    [Fact]
    public Task Meetings_with_someone_abroad_show_both_times_and_a_3am_one_is_flagged() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var overview = new OverviewViewModel(demo);
        var call = overview.DiaryPart.Days.SelectMany(d => d.Rows).Single(r => r.Title == "Call with Hudson Lane Books");
        Assert.Contains("UK", call.Time, StringComparison.Ordinal);
        Assert.Contains("New York", call.Time, StringComparison.Ordinal);
        Assert.Contains(overview.DiaryPart.Flags, f => f.Kind == Webignite.Core.Calendar.DiaryFlagKind.OutsideTheirHours && f.Text.Contains("Mia Chen in Sydney", StringComparison.Ordinal));
        overview.Dispose();

        var calendar = new CalendarViewModel(demo);
        Assert.Contains(calendar.SelectedItems, i => i.Title == "Call with Hudson Lane Books" && i.TimeAndAbroad.Contains("New York", StringComparison.Ordinal));
    });

    private const string School = """
        BEGIN:VCALENDAR
        BEGIN:VEVENT
        UID:ht@school.example
        SUMMARY:February half term
        DTSTART;VALUE=DATE:{0}
        DTEND;VALUE=DATE:{1}
        END:VEVENT
        BEGIN:VEVENT
        UID:inset@school.example
        SUMMARY:INSET day
        DTSTART;VALUE=DATE:{2}
        END:VEVENT
        END:VCALENDAR
        """;

    [Fact]
    public Task Time_is_off_the_planner_ribbon_but_still_a_page() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var main = new MainViewModel(app.Services);
        var ribbon = main.DrawerPart.For(Webignite.Desktop.ViewModels.AppArea.Planner);
        Assert.DoesNotContain(ribbon, i => i.Page == Page.Time);
        Assert.Contains(ribbon, i => i.Page == Page.Renewals);
        Assert.Contains(main.Modules, m => m.Key == Page.Time);
        Assert.Contains(QuickSearchViewModel.Places, p => p.Key == "page:" + Page.Time);
    });
}

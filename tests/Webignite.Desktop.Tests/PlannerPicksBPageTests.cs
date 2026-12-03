using Webignite.Core.Renewals;
using Webignite.Core.Travel;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The Planner picks on their pages: renewals, travel profiles on a trip, both times, term dates and kit on My day.</summary>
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
        Assert.Equal("MOT", page.Name);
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
        Assert.Equal("Sort the renewal of MOT", task.Title);
        Assert.Equal(Today, task.Due);
        page.Due[0].MakeTaskCommand.Execute(null);
        Assert.Single(app.Store.ListTasks());
        Assert.Contains("already", page.Message, StringComparison.Ordinal);
        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Store.ListTasks());

        page.Due[0].PutInDiaryCommand.Execute(null);
        Assert.Contains(app.Store.ListEvents(Today, Today.AddDays(10)), e => e.Title == "Renews: MOT" && e.Start is null);
    });

    [Fact]
    public Task The_demo_has_renewals_with_one_due_soon_and_sam_s_passport_from_his_profile() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.PaTools = true; // the passport alert checks it against trips
        var demo = Demo(app);
        var page = new RenewalsViewModel(demo);
        Assert.Contains(page.Due, r => r.Title == "Sam's car insurance (the Volvo)" && r.DueWords == "Renews in 6 days");
        Assert.Contains(page.Due, r => r.Title == "Sam's passport");
        Assert.True(page.All.Count >= 4);
        var alerts = demo.Sweep.Run(DateTimeOffset.Now, tellEvenIfQuiet: false);
        Assert.Contains(alerts, a => a.Kind == Webignite.Core.Alerts.AlertKind.Renewal && a.Title.StartsWith("Sam's car insurance", StringComparison.Ordinal));
        Assert.Contains(alerts, a => a.Kind == Webignite.Core.Alerts.AlertKind.Passport);
    });

    [Fact]
    public Task A_trip_shows_its_travellers_and_warns_of_a_passport_and_copies_a_number_for_a_booking() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = Demo(app);
        var trips = new TripsViewModel(demo);
        trips.OpenTrip("demo-trip-manchester");

        var sam = Assert.Single(trips.Travellers);
        Assert.Equal("Sam", sam.Name);
        Assert.True(sam.HasWarning);
        Assert.Contains("within six months", sam.Warning, StringComparison.Ordinal);
        Assert.Contains(trips.Gaps, g => g.Contains("Sam's passport", StringComparison.Ordinal));

        var copied = new List<(string Text, bool Secret)>();
        trips.Copy = (text, secret) =>
        {
            copied.Add((text, secret));
            return Task.CompletedTask;
        };
        var menu = sam.CopyMenu();
        var number = menu.Single(l => l.Header.StartsWith("Passport number", StringComparison.Ordinal));
        Assert.Equal("Passport number: •••••• 345", number.Header);
        number.Run!();
        Assert.Equal(("548812345", true), Assert.Single(copied));

        // Alex is added to the trip, with Undo.
        trips.TravellerToAdd = trips.AddableTravellers.First(t => t.Label == "Alex");
        trips.AddTravellerCommand.Execute(null);
        Assert.Equal(["Sam", "Alex"], trips.Travellers.Select(t => t.Name));
        Assert.True(demo.UndoLast());
        Assert.Single(trips.Travellers);
    });

    [Fact]
    public Task A_travel_profile_keeps_its_number_in_the_password_store_and_its_passport_on_renewals() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var trips = new TripsViewModel(app.Services);
        trips.ToggleProfilesCommand.Execute(null);
        var profiles = trips.Profiles!;
        profiles.Name = "Noah";
        profiles.PassportNumber = "123456789";
        profiles.PassportExpires = DateTime.Today.AddYears(3);
        profiles.SaveCommand.Execute(null);

        var saved = Assert.Single(app.Services.Settings.TravelProfiles);
        Assert.Equal("123456789", app.Services.Secrets.Read(TravelProfiles.PassportSecret(saved)));
        Assert.DoesNotContain("123456789", System.Text.Json.JsonSerializer.Serialize(saved), StringComparison.Ordinal);
        var passport = Assert.Single(app.Store.ListRenewals());
        Assert.Equal((RenewalKind.Passport, "Noah's passport"), (passport.Kind, passport.Name));

        profiles.Edit(saved);
        Assert.Equal("•••••• 789", profiles.PassportKept);
        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Services.Settings.TravelProfiles);
        Assert.Empty(app.Store.ListRenewals());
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
    public Task Term_dates_are_imported_once_and_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var family = new FamilyViewModel(app.Services) { ImportWho = "Ella" };
        string D(int days) => Today.AddDays(days).ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var ics = School.Replace("{0}", D(20), StringComparison.Ordinal).Replace("{1}", D(25), StringComparison.Ordinal).Replace("{2}", D(10), StringComparison.Ordinal);

        family.Import(ics);
        Assert.Equal(2, app.Services.Settings.Family.Count);
        Assert.Contains(family.Coming, c => c.Title == "Ella: INSET day");
        Assert.StartsWith("Added 2 term dates", family.Message, StringComparison.Ordinal);

        family.Import(ics);
        Assert.Equal(2, app.Services.Settings.Family.Count);
        Assert.StartsWith("No new term dates", family.Message, StringComparison.Ordinal);

        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Services.Settings.Family);
        Assert.Empty(family.Coming);
    });

    [Fact]
    public Task Today_s_kit_shows_on_my_day_and_ticking_it_on_family_leaves_the_rest() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.PaTools = true; // kit lists come from Family, a personal assistant tool
        var demo = Demo(app);
        using (var myDay = new ProjectsViewModel(demo, myDay: true))
        {
            var kit = Assert.IsType<KitTodayRow>(myDay.KitToday);
            Assert.Contains("Noah: PE kit: Shorts, T-shirt, Trainers, Water bottle", kit.Lines);
        }

        var family = new FamilyViewModel(demo);
        var pe = family.Kits.Single(k => k.Title == "Noah: PE kit");
        pe.Items.Single(i => i.Text == "Trainers").IsTicked = true;
        Assert.True(family.Kits.Single(k => k.Title == "Noah: PE kit").Items.Single(i => i.Text == "Trainers").IsTicked);
        using var again = new ProjectsViewModel(demo, myDay: true);
        Assert.Contains("Noah: PE kit: Shorts, T-shirt, Water bottle", again.KitToday!.Lines);
    });

    [Fact]
    public Task A_kit_list_is_added_for_a_weekday_with_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var family = new FamilyViewModel(app.Services)
        {
            KitName = "Forest school", KitWho = "Noah", KitWhen = FamilyViewModel.KitFors[1], KitItems = "Wellies, waterproofs",
        };
        family.KitDay = FamilyViewModel.Weekdays.First(d => d.Value == DayOfWeek.Friday);
        family.AddKitCommand.Execute(null);
        var list = Assert.Single(family.Kits);
        Assert.Equal(("Noah: forest school", "Fridays"), (list.Title, list.When));
        Assert.True(app.Services.UndoLast());
        Assert.Empty(family.Kits);
    });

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

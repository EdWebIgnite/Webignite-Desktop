using Webignite.Core.Travel;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 15: the travel planner on the demo.</summary>
public sealed class TripsPageTests
{
    [Fact]
    public Task The_family_trip_flags_the_electric_drive_home_and_a_charge_fills_it() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        var trips = new TripsViewModel(demo);

        Assert.Equal("Sam to Manchester, quarterly client visits", trips.Open?.Name); // the next trip opens first
        Assert.DoesNotContain(trips.Gaps, g => g.Contains("Nowhere to stay", StringComparison.Ordinal)); // booked end to end
        trips.OpenTrip("demo-trip-cornwall");
        Assert.Equal("Christmas week in Cornwall", trips.Open?.Name);
        Assert.Contains(trips.Gaps, g => g.Contains("no charge planned", StringComparison.Ordinal));

        trips.LegKindPicked = TripsViewModel.Kinds.Single(k => k.Value == LegKind.EvCharging);
        trips.LegTitle = "Gridserve, Exeter services";
        trips.LegDate = trips.Open!.Ends.ToDateTime(TimeOnly.MinValue);
        trips.LegStarts = "08:00";
        trips.LegEnds = "08:25";
        trips.AddLegCommand.Execute(null);

        Assert.DoesNotContain(trips.Gaps, g => g.Contains("charge", StringComparison.Ordinal));
        Assert.Contains(demo.Settings.Trips.Single(t => t.Id == "demo-trip-cornwall").Legs, l => l.Title == "Gridserve, Exeter services");
    });

    [Fact]
    public Task The_travel_document_is_a_pdf() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        var pdf = new TripsViewModel(demo).MakeDocument()!;
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    });

    [Fact]
    public Task A_booking_mail_fills_the_boxes() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var trips = new TripsViewModel(app.Services) { NewName = "London", NewStarts = new DateTime(2026, 12, 8) };
        trips.AddTripCommand.Execute(null);
        trips.BookingText = "Your LNER e-tickets\nBooking reference: ABX7Q2P. Departs 8 December 09:00";
        trips.ReadBookingCommand.Execute(null);
        Assert.Equal((LegKind.Train, "ABX7Q2P", "09:00"), (trips.LegKindPicked.Value, trips.LegReference, trips.LegStarts));
    });

    [Fact]
    public Task A_trip_is_removed_from_its_right_click_menu() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var trips = new TripsViewModel(app.Services) { NewName = "London", NewStarts = new DateTime(2026, 12, 8) };
        trips.AddTripCommand.Execute(null);
        var row = Assert.Single(trips.Trips);
        var menu = row.Menu();
        Assert.Equal(["Open", "Remove the trip"], menu.Select(m => m.Header));
        menu[1].Run!();
        Assert.Empty(app.Services.Settings.Trips);
        Assert.Empty(trips.Trips);
    });
}

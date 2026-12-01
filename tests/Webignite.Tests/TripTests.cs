using Webignite.Core.Travel;

namespace Webignite.Tests;

/// <summary>Step 15: the travel planner's gaps, booking mails and travel document.</summary>
public sealed class TripTests
{
    private static readonly DateOnly Thu = new(2026, 12, 3);

    private static Leg L(LegKind kind, string title, DateOnly date, int? start = null, int? end = null, string? from = null, string? to = null, DateOnly? until = null, bool electric = false) => new()
    {
        Id = title, Kind = kind, Title = title, Date = date, Starts = start is { } s ? new TimeOnly(s / 100, s % 100) : null,
        Ends = end is { } e ? new TimeOnly(e / 100, e % 100) : null, From = from, To = to, EndDate = until, Electric = electric,
    };

    private static Trip Trip(params Leg[] legs) => new() { Id = "t", Name = "York", Starts = Thu, Ends = Thu.AddDays(2), Legs = legs };

    [Fact]
    public void A_night_with_nowhere_to_stay_is_a_gap()
    {
        var gaps = Trips.Gaps(Trip(L(LegKind.Hotel, "Premier Inn", Thu, until: Thu.AddDays(1))));
        var gap = Assert.Single(gaps);
        Assert.Equal("Nowhere to stay on the night of Friday 4 December", gap.Text);
    }

    [Fact]
    public void A_journey_that_starts_somewhere_nothing_reached_is_a_gap()
    {
        var gaps = Trips.Gaps(Trip(
            L(LegKind.Train, "LNER 09:00", Thu, 900, 1112, "King's Cross", "York"),
            L(LegKind.Taxi, "Taxi to site", Thu, 1130, 1150, "Leeds station", "Site"),
            L(LegKind.Hotel, "Hotel", Thu, until: Thu.AddDays(2))));
        Assert.Contains(gaps, g => g.Text == "Nothing gets from York to Leeds station");
    }

    [Fact]
    public void A_connection_that_leaves_before_the_last_arrives_is_a_gap()
    {
        var gaps = Trips.Gaps(Trip(
            L(LegKind.Train, "LNER", Thu, 900, 1112, "King's Cross", "York"),
            L(LegKind.Taxi, "Taxi", Thu, 1100, 1120, "York", "Site"),
            L(LegKind.Hotel, "Hotel", Thu, until: Thu.AddDays(2))));
        Assert.Contains(gaps, g => g.Text.StartsWith("Taxi leaves at 11:00, before LNER arrives", StringComparison.Ordinal));
    }

    [Fact]
    public void A_long_electric_drive_with_no_charge_is_a_gap_and_a_charge_fills_it()
    {
        var drive = L(LegKind.Car, "Drive to York", Thu, 800, 1130, "Leeds", "York", electric: true);
        var hotel = L(LegKind.Hotel, "Hotel", Thu, until: Thu.AddDays(2));
        Assert.Contains(Trips.Gaps(Trip(drive, hotel)), g => g.Text.Contains("no charge planned", StringComparison.Ordinal));
        Assert.DoesNotContain(Trips.Gaps(Trip(drive, hotel, L(LegKind.EvCharging, "Gridserve, Wetherby", Thu, 945, 1015))), g => g.Text.Contains("charge", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Your LNER e-tickets", "Booking reference: ABX7Q2P. Departs 3 December 09:00", "tickets@lner.co.uk", LegKind.Train, "ABX7Q2P")]
    [InlineData("Your stay at Premier Inn York", "Confirmation number 47821993. Check-in 4 Dec", "noreply@premierinn.com", LegKind.Hotel, "47821993")]
    [InlineData("Table for 4 confirmed", "Reservation code RT55A1 for dinner on 3 December at 19:30", "opentable", LegKind.Restaurant, "RT55A1")]
    public void A_booking_mail_is_read_for_its_kind_reference_and_date(string subject, string text, string from, LegKind kind, string reference)
    {
        var leg = Trips.FromBooking(subject, text, from, new DateOnly(2026, 11, 30));
        Assert.Equal((kind, reference), (leg.Kind, leg.Reference));
        Assert.Equal(12, leg.Date.Month);
    }

    [Fact]
    public void The_travel_document_lists_each_day_and_what_is_still_to_sort()
    {
        var doc = Trips.Document(Trip(L(LegKind.Train, "LNER", Thu, 900, 1112, "King's Cross", "York") with { Provider = "LNER", Reference = "ABX7Q2P" }));
        Assert.Equal("Thursday 3 December", doc[0].Heading);
        Assert.Equal("09:00 to 11:12, Train: LNER, King's Cross to York, LNER, ref ABX7Q2P", doc[0].Lines[0]);
        Assert.Equal("Still to sort", doc[^1].Heading);
    }
}

using Webignite.Core.Family;

namespace Webignite.Tests;

/// <summary>Step 16: family dates, what comes up, and the reminders due.</summary>
public sealed class FamilyTests
{
    private static readonly DateOnly Monday = new(2026, 11, 30);

    private static FamilyDate D(FamilyKind kind, string title, DateOnly date, DateOnly? until = null, string? who = null, string? gift = null, bool bought = false, int? hour = null) => new()
    {
        Id = title, Kind = kind, Title = title, Date = date, Until = until, Who = who, Gift = gift, GiftBought = bought,
        Time = hour is { } h ? new TimeOnly(h, 0) : null,
    };

    [Fact]
    public void A_club_comes_up_each_week_on_its_day_until_it_ends()
    {
        var swimming = D(FamilyKind.Club, "Swimming", new DateOnly(2026, 9, 9), until: new DateOnly(2026, 12, 16), who: "Ella", hour: 16);
        var on = FamilyDates.Between([swimming], Monday, Monday.AddDays(30)).Select(o => o.On).ToList();
        Assert.Equal([new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 16)], on);
    }

    [Fact]
    public void A_birthday_comes_up_each_year_with_the_age()
    {
        var birthday = D(FamilyKind.Birthday, "Ella's birthday", new DateOnly(2018, 12, 10));
        var occasion = Assert.Single(FamilyDates.Between([birthday], Monday, Monday.AddDays(30)));
        Assert.Equal((new DateOnly(2026, 12, 10), 8), (occasion.On, FamilyDates.Age(occasion)!.Value));
    }

    [Fact]
    public void A_birthday_two_weeks_away_reminds_until_the_gift_is_bought()
    {
        var birthday = D(FamilyKind.Birthday, "Ella's birthday", new DateOnly(2018, 12, 10), gift: "Lego set");
        var reminder = Assert.Single(FamilyDates.Due([birthday], Monday));
        Assert.Equal("Ella's birthday (8) is on 10 Dec", reminder.Title);
        Assert.Equal("Gift to get: Lego set.", reminder.Text);
        Assert.Empty(FamilyDates.Due([birthday with { GiftBought = true }], Monday));
    }

    [Fact]
    public void A_holiday_reminds_a_week_before_and_an_appointment_the_day_before()
    {
        var halfTerm = D(FamilyKind.Holiday, "Christmas holidays", new DateOnly(2026, 12, 19), until: new DateOnly(2027, 1, 4));
        var dentist = D(FamilyKind.Appointment, "Dentist", Monday.AddDays(1), who: "Noah", hour: 9);
        var due = FamilyDates.Due([halfTerm, dentist], Monday);
        Assert.Equal(["Noah's Dentist tomorrow at 09:00"], due.Select(r => r.Title));
        Assert.Contains(FamilyDates.Due([halfTerm], new DateOnly(2026, 12, 13)), r => r.Title == "Christmas holidays starts Saturday");
    }

    [Fact]
    public void An_occasion_becomes_a_family_diary_entry()
    {
        var swim = D(FamilyKind.Club, "Swimming", new DateOnly(2026, 12, 2), who: "Ella", hour: 16) with { Where = "Leeds Aquatics" };
        var e = FamilyDates.ToEvent(FamilyDates.Between([swim], Monday, Monday.AddDays(3))[0], "family");
        Assert.Equal(("Ella: Swimming", "family", new TimeOnly(16, 0), "Leeds Aquatics"), (e.Title, e.Calendar, e.Start!.Value, e.Location));
    }
}

using System.Globalization;
using Webignite.Core.Phone;

namespace Webignite.Tests;

public sealed class PhoneRulesTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("SAST", TimeSpan.FromHours(2), "SAST", "SAST");
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 15, 0, 0, TimeSpan.FromHours(2));

    [Fact]
    public void The_list_shows_the_time_today_the_day_this_week_and_the_date_before()
    {
        Assert.Equal("09:05", PhoneDates.ForList(new DateTimeOffset(2026, 12, 10, 7, 5, 0, TimeSpan.Zero), Now, Zone, Culture));
        Assert.Equal("Mon 08:00", PhoneDates.ForList(new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.FromHours(2)), Now, Zone, Culture));
        Assert.Equal("3 Nov", PhoneDates.ForList(new DateTimeOffset(2026, 11, 3, 8, 0, 0, TimeSpan.FromHours(2)), Now, Zone, Culture));
        Assert.Equal("3 Nov 2025", PhoneDates.ForList(new DateTimeOffset(2025, 11, 3, 8, 0, 0, TimeSpan.FromHours(2)), Now, Zone, Culture));
    }

    [Fact]
    public void The_app_locks_again_after_five_minutes_away()
    {
        Assert.False(PhoneLock.LocksAgain(Now, Now.AddMinutes(4)));
        Assert.True(PhoneLock.LocksAgain(Now, Now.AddMinutes(5)));
    }

    [Fact]
    public void A_new_mail_starts_with_room_to_type_and_the_signature()
    {
        Assert.Equal("", PhoneWriting.Starting(null));
        Assert.Equal("\n\nEddie\nWebignite", PhoneWriting.Starting("Eddie\r\nWebignite\r\n"));
    }

    [Fact]
    public void Only_something_typed_counts_as_a_change_worth_keeping()
    {
        var start = new WrittenMail("Lucy <lucy@fairfield.example>, ", "", "", "Re: Logo", PhoneWriting.Starting("Eddie"), 0);
        Assert.False(PhoneWriting.Changed(start, start with { Body = start.Body + "  ", To = "Lucy <lucy@fairfield.example>" }));
        Assert.True(PhoneWriting.Changed(start, start with { Body = "Hi" + start.Body }));
        Assert.True(PhoneWriting.Changed(start, start with { Cc = "leah@greenway.example" }));
        Assert.True(PhoneWriting.Changed(start, start with { Files = 1 }));
    }
}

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

    [Theory] // B7
    [InlineData("082 555 1234", "0825551234")]
    [InlineData("+27 82 555 1234", "+27825551234")]
    [InlineData("+27 (0)82 555 1234", "+27825551234")]
    [InlineData("+27(0)82-555-1234", "+27825551234")]
    [InlineData("+44 (0)20 7946 0018", "+442079460018")]
    [InlineData("(011) 555-1234", "0115551234")]
    [InlineData("011.555.1234", "0115551234")]
    [InlineData("011 555 1234 x12", "0115551234")]
    [InlineData("011 555 1234 ext. 12", "0115551234")]
    [InlineData("011 555 1234 / 082 555 1234", "0115551234")]
    [InlineData("011 555 1234; 082 555 1234", "0115551234")]
    [InlineData("011 555 1234, 082 555 1234", "0115551234")]
    [InlineData("Cell: 082 555 1234 (Thandi)", "0825551234")]
    [InlineData("0027 82 555 1234", "0027825551234")]
    public void A_number_is_dialled_as_far_as_its_first_number_without_the_nought_in_brackets(string written, string dialled) =>
        Assert.Equal(dialled, PhoneCalls.Dial(written));

    [Theory] // B7
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ask Thandi")]
    [InlineData("+")]
    [InlineData("12")]
    public void What_is_no_number_is_not_dialled(string? written) => Assert.Null(PhoneCalls.Dial(written));

    [Theory] // B15
    [InlineData("en-ZA", true)]
    [InlineData("en-GB", true)]
    [InlineData("de-DE", true)]
    [InlineData("en-US", false)]
    public void A_time_picker_shows_the_clock_the_region_tells_the_time_on(string region, bool twentyFour)
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        // The pattern is what counts, whatever this machine knows of the region.
        culture.DateTimeFormat.ShortTimePattern = region == "en-US" ? "h:mm tt" : "HH:mm";
        Assert.Equal(twentyFour, PhoneDates.Is24Hour(culture));
    }

    [Fact] // B15
    public void Words_in_quotes_in_a_time_pattern_are_not_the_hour()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.DateTimeFormat.ShortTimePattern = "H 'h' mm";
        Assert.True(PhoneDates.Is24Hour(culture));
        culture.DateTimeFormat.ShortTimePattern = "'H' h:mm tt";
        Assert.False(PhoneDates.Is24Hour(culture));
    }
}

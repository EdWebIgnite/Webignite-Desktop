using Webignite.Core.Calendar;
using Webignite.Services;

namespace Webignite.Tests;

/// <summary>The rules and services behind the third pass over Settings in docs/bug-review.md; each test names its finding.</summary>
public sealed class SettingsThirdPassTests
{
    private static DiarySettings Diaries(params DiaryCalendar[] calendars) => new() { Calendars = calendars };

    private static readonly DiaryCalendar Thandi = new("thandi", "Thandi", "red") { GoogleId = "thandi@group" };
    private static readonly DiaryCalendar Sam = new("sam", "Sam", "teal");

    private static DiarySettings Typed(string names, DiarySettings current)
    {
        var (_, diaries, problem) = BusinessDiaries.Read(new DiaryAnswers { MyName = "Eddie", Diaries = names, Start = "08:00", End = "16:00", Zone = ZoneChoices.Zones[0].Id }, current);
        Assert.Null(problem);
        return diaries!;
    }

    [Fact] // S49
    public void A_renamed_diary_keeps_all_that_goes_with_it()
    {
        var before = Diaries(Thandi, Sam);
        var longer = Typed("Thandi M, Sam", before);
        Assert.Equal([Thandi with { Name = "Thandi M" }, Sam], longer.Calendars);
        Assert.Equal("The diary Thandi is called Thandi M now.", BusinessDiaries.Changes(before, longer));

        // With another added at the same time, and in another order.
        var more = Typed("Lerato, Sam, Thandi M", before);
        Assert.Equal(["lerato", "sam", "thandi"], more.Calendars.Select(c => c.Key));
        Assert.Equal("thandi@group", more.Calendars[2].GoogleId);

        // Another name in the same place.
        Assert.Equal([Thandi, Sam with { Name = "Samuel" }], Typed("Thandi, Samuel", before).Calendars);
    }

    [Fact] // S49
    public void A_diary_taken_out_is_said_and_isnt_taken_for_another()
    {
        var before = Diaries(Thandi, Sam);
        var without = Typed("Sam", before);
        Assert.Equal([Sam], without.Calendars);
        Assert.Equal("The diary Thandi was taken out.", BusinessDiaries.Changes(before, without));
        Assert.Equal("", BusinessDiaries.Changes(before, Typed("sam, thandi, Lerato", before)));
    }

    [Fact] // S54
    public void What_only_the_own_phone_gets_isnt_said_to_go_to_the_partner()
    {
        Assert.Equal("Synced. Nothing new either way.", new SyncResult(0, 2) { SentQuietly = 2 }.Summary());
        Assert.Equal("Synced. One change went to your partner.", new SyncResult(0, 3) { SentQuietly = 2 }.Summary());
    }
}

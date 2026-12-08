using Webignite.Core.Calendar;

namespace Webignite.Tests;

public sealed class BusinessDiariesTests
{
    private static readonly DiaryAnswers Filled = new() { MyName = "Eddie", Diaries = "Eddie, Annelie", Start = "08:00", End = "16:00", Zone = "Africa/Johannesburg" };

    [Fact]
    public void Each_name_gets_a_diary_in_one_time_zone_with_no_family_diary()
    {
        var (name, diaries, problem) = BusinessDiaries.Read(Filled, new DiarySettings());

        Assert.Null(problem);
        Assert.Equal("Eddie", name);
        Assert.Equal([("eddie", "Eddie"), ("annelie", "Annelie")], diaries!.Calendars.Select(c => (c.Key, c.Name)));
        Assert.DoesNotContain(diaries.Calendars, c => c.Family);
        Assert.Equal(("Africa/Johannesburg", "Africa/Johannesburg"), (diaries.TheirZone, diaries.MyZone));
        Assert.Equal((new TimeOnly(8, 0), new TimeOnly(16, 0)), (diaries.WorkStart, diaries.WorkEnd));
    }

    [Fact]
    public void A_diary_that_keeps_its_name_keeps_its_google_calendar_and_colour()
    {
        var before = new DiarySettings { Calendars = [new DiaryCalendar("eddie", "Eddie", "teal") { GoogleId = "eddie@example.com" }] };

        var (_, diaries, _) = BusinessDiaries.Read(Filled with { Diaries = "Annelie, eddie" }, before);

        Assert.Equal(["annelie", "eddie"], diaries!.Calendars.Select(c => c.Key));
        Assert.Equal(("teal", "eddie@example.com"), (diaries.Calendars[1].Colour, diaries.Calendars[1].GoogleId));
    }

    [Fact]
    public void A_new_name_never_takes_the_key_of_a_diary_kept()
    {
        var before = new DiarySettings { Calendars = [new DiaryCalendar("eddie", "Eddie T", "teal")] };

        var (_, diaries, _) = BusinessDiaries.Read(Filled with { Diaries = "Eddie Smith, Eddie T" }, before);

        Assert.Equal(["eddie2", "eddie"], diaries!.Calendars.Select(c => c.Key));
    }

    [Fact]
    public void No_diaries_is_fine()
    {
        var (_, diaries, problem) = BusinessDiaries.Read(Filled with { Diaries = " " }, new DiarySettings());

        Assert.Null(problem);
        Assert.Empty(diaries!.Calendars);
    }

    [Fact]
    public void What_is_saved_fills_the_answers()
    {
        var saved = new DiarySettings { Calendars = [new DiaryCalendar("eddie", "Eddie", "teal")], WorkStart = new(8, 30), WorkEnd = new(17, 0), TheirZone = "Europe/London", MyZone = "Europe/London" };

        Assert.Equal(new DiaryAnswers { MyName = "Eddie", Diaries = "Eddie", Start = "08:30", End = "17:00", Zone = "Europe/London" }, BusinessDiaries.From("Eddie", saved, new DateOnly(2026, 12, 8)));
    }

    [Fact]
    public void Hours_kept_in_the_uk_by_the_assistant_card_show_in_your_own_zone()
    {
        var saved = new DiarySettings { WorkStart = new(11, 0), WorkEnd = new(15, 0), TheirZone = "Europe/London", MyZone = "Africa/Johannesburg" };

        var answers = BusinessDiaries.From("Eddie", saved, new DateOnly(2026, 12, 8));

        Assert.Equal(("13:00", "17:00", "Africa/Johannesburg"), (answers.Start, answers.End, answers.Zone));
    }

    [Theory]
    [InlineData("", "08:00", "16:00", "Africa/Johannesburg", "Write your name")]
    [InlineData("Eddie", "eight", "16:00", "Africa/Johannesburg", "Write your hours")]
    [InlineData("Eddie", "16:00", "08:00", "Africa/Johannesburg", "Your hours end before")]
    [InlineData("Eddie", "08:00", "16:00", "Mars/Olympus", "Pick your time zone")]
    public void What_is_wrong_is_said(string name, string start, string end, string zone, string says)
    {
        var (_, diaries, problem) = BusinessDiaries.Read(Filled with { MyName = name, Start = start, End = end, Zone = zone }, new DiarySettings());

        Assert.Null(diaries);
        Assert.StartsWith(says, problem);
    }
}

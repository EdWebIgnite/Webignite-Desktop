using Webignite.Core.Calendar;

namespace Webignite.Tests;

public sealed class FirstRunTests
{
    private static readonly FirstRunAnswers Filled = new()
    {
        MyName = "Jo", WorkFor = "Sam Mercer, Alex Mercer", FamilyDiary = true, Start = "11:00", End = "15:00",
        TheirZone = "Europe/London", MyZone = "Africa/Johannesburg",
    };

    [Fact]
    public void Each_person_gets_a_diary_then_the_family_one_with_the_hours_and_zones()
    {
        var (name, diaries, problem) = FirstRun.Read(Filled, new DiarySettings());

        Assert.Null(problem);
        Assert.Equal("Jo", name);
        Assert.Equal([("sam", "Sam"), ("alex", "Alex"), ("family", "Family")], diaries!.Calendars.Select(c => (c.Key, c.Name)));
        Assert.True(diaries.Calendars[2].Family);
        Assert.Equal((new TimeOnly(11, 0), new TimeOnly(15, 0)), (diaries.WorkStart, diaries.WorkEnd));
        Assert.Equal(("Europe/London", "Africa/Johannesburg"), (diaries.TheirZone, diaries.MyZone));
    }

    [Fact]
    public void Two_people_with_the_same_first_name_get_their_own_diaries()
    {
        var (_, diaries, _) = FirstRun.Read(Filled with { WorkFor = "Sam Mercer, Sam Jones", FamilyDiary = false }, new DiarySettings());

        Assert.Equal(["sam", "sam2"], diaries!.Calendars.Select(c => c.Key));
    }

    [Theory]
    [InlineData("", "Sam", "11:00", "15:00", "Write your name")]
    [InlineData("Jo", " ", "11:00", "15:00", "Write who you work for")]
    [InlineData("Jo", "Sam", "eleven", "15:00", "Write your hours")]
    [InlineData("Jo", "Sam", "15:00", "11:00", "Your hours end before")]
    public void What_is_missing_is_said(string name, string workFor, string start, string end, string says)
    {
        var (_, diaries, problem) = FirstRun.Read(Filled with { MyName = name, WorkFor = workFor, Start = start, End = end }, new DiarySettings());

        Assert.Null(diaries);
        Assert.StartsWith(says, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_diary_is_one_of_the_people_you_work_for_keeping_a_colour_already_picked()
    {
        var (_, diaries, _) = FirstRun.Read(Filled, new DiarySettings());

        var people = FirstRun.People(diaries!, [new Webignite.Core.Projects.Principal("sam", "Sam", "teal")]);

        Assert.Equal([("sam", "teal"), ("alex", "green"), ("family", "pink")], people.Select(p => (p.Id, p.Colour)));
        Assert.True(people[2].Family);
    }
}

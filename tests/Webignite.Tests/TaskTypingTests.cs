using Webignite.Core.Projects;

namespace Webignite.Tests;

public sealed class TaskTypingTests
{
    // A Wednesday.
    private static readonly DateOnly Today = new(2026, 11, 25);
    private static readonly (string, string)[] People = [("me", "Me"), ("sam", "Sam Mercer"), ("alex", "Alex Mercer")];
    private static readonly (string, string)[] Projects = [("fam", "Family"), ("ms", "Mercer Studio admin"), ("nh", "Northfield Homes admin")];

    private static TypedTask Read(string typed) => TaskTyping.Read(typed, Today, People, Projects);

    [Fact]
    public void The_example_reads_as_a_title_a_day_a_person_and_a_project()
    {
        var task = Read("Call the school Friday @Sam #Family");

        Assert.Equal("Call the school", task.Title);
        Assert.Equal(new DateOnly(2026, 11, 27), task.Due);
        Assert.Equal("sam", task.AssignedTo);
        Assert.Equal("fam", task.ProjectId);
    }

    [Theory]
    [InlineData("Book the train today", 0)]
    [InlineData("Book the train tomorrow", 1)]
    [InlineData("Book the train on Monday", 5)]
    [InlineData("Book the train wed", 7)]
    [InlineData("Book the train next week", 5)]
    [InlineData("Book the train in 3 days", 3)]
    [InlineData("Book the train in 2 weeks", 14)]
    public void Days_are_understood(string typed, int daysAhead)
    {
        var task = Read(typed);

        Assert.Equal("Book the train", task.Title);
        Assert.Equal(Today.AddDays(daysAhead), task.Due);
    }

    [Fact]
    public void A_date_and_a_time()
    {
        Assert.Equal(new DateOnly(2026, 12, 4), Read("Renew the passport 4 Dec").Due);
        Assert.Equal(new DateOnly(2027, 1, 9), Read("Dentist on Jan 9th").Due);
        Assert.Equal(new DateOnly(2027, 3, 1), Read("Pay the deposit 1 mar").Due);
        var call = Read("Call the accountant tomorrow at 3pm");
        Assert.Equal(("Call the accountant", new TimeOnly(15, 0), Today.AddDays(1)), (call.Title, call.DueTime, call.Due));
        Assert.Equal((Today, new TimeOnly(9, 30)), (Read("Standup 9:30").Due!.Value, Read("Standup 9:30").DueTime!.Value));
    }

    [Fact]
    public void Priority_and_names_that_match_nothing_are_kept_as_tags()
    {
        var task = Read("Chase the invoice ! @Hannah #receipts");

        Assert.Equal(TaskPriority.High, task.Priority);
        Assert.Null(task.AssignedTo);
        Assert.Null(task.ProjectId);
        Assert.Equal(["Hannah", "receipts"], task.Tags);
        Assert.Equal(TaskPriority.Low, Read("Tidy the drive !low").Priority);
    }

    [Fact]
    public void Projects_match_by_whole_name_first_word_or_start_and_ordinary_words_stay()
    {
        Assert.Equal("ms", Read("File receipts #mercer").ProjectId);
        Assert.Equal("nh", Read("Site visit #NorthfieldHomesAdmin").ProjectId);
        Assert.Equal("ms", Read("Ring #mer").ProjectId); // the only one starting so
        Assert.Null(Read("Ring #no").ProjectId); // too short to be sure
        var plain = Read("Send the 3 quotes to Alex");
        Assert.Equal(("Send the 3 quotes to Alex", (DateOnly?)null), (plain.Title, plain.Due));
    }

    [Fact]
    public void At_a_person_you_work_for_is_who_it_is_for_and_hash_a_company_with_no_project_is_its_company()
    {
        (string, string)[] principals = [("sam", "Sam"), ("alex", "Alex"), ("family", "Family")];
        (string, string)[] companies = [("studio", "Mercer Studio Ltd"), ("homes", "Thornbury Homes Ltd")];

        var task = TaskTyping.Read("Book the train Friday @Sam #Thornbury", Today, People, Projects, principals, companies);

        Assert.Equal(("Book the train", "sam", "homes", (string?)null, (string?)null), (task.Title, task.For, task.CompanyId, task.AssignedTo, task.ProjectId));
        var both = TaskTyping.Read("Pay the deposit @Alex @me #Family", Today, People, Projects, principals, companies);
        Assert.Equal(("alex", "me", "fam"), (both.For, both.AssignedTo, both.ProjectId));
    }

    [Theory]
    [InlineData("Write 2 marketing emails")]
    [InlineData("Order 3 decks")]
    [InlineData("Book 2 junior tickets")]
    [InlineData("Buy sun cream")]
    [InlineData("Fix sat nav")]
    public void Everyday_words_that_start_like_a_month_or_day_are_not_dates(string typed)
    {
        var task = Read(typed);
        Assert.Null(task.Due);
        Assert.Equal(typed, task.Title);
    }

    [Theory]
    [InlineData("Send invoice by Friday", "Send invoice")]
    [InlineData("Call school next Friday", "Call school")]
    [InlineData("Pay rates due on 4 Dec", "Pay rates")]
    [InlineData("Finish this by Friday", "Finish this")]
    [InlineData("Braai on sat", "Braai")]
    [InlineData("Renew licence 2 september", "Renew licence")]
    public void The_word_saying_when_goes_with_the_day(string typed, string title)
    {
        var task = Read(typed);
        Assert.NotNull(task.Due);
        Assert.Equal(title, task.Title);
    }

    [Theory] // B14: the phone's add box cuts only the day and the time out of the words
    [InlineData("Call @Pieter about #website Friday", "Call @Pieter about #website", 2, null)]
    [InlineData("Phone the bank tomorrow 10:00 !", "Phone the bank !", 1, "10:00")]
    [InlineData("Send the pack by the 12th @Sam", "Send the pack @Sam", 17, null)]
    [InlineData("Meet Thandi at 3pm", "Meet Thandi", 0, "15:00")]
    [InlineData("Meet Thandi at 14h30 #Family", "Meet Thandi #Family", 0, "14:30")]
    public void The_phones_add_box_reads_the_day_and_time_and_leaves_the_rest_where_it_was(string typed, string title, int daysOn, string? time)
    {
        var task = TaskTyping.ReadWhen(typed, Today);
        Assert.Equal(title, task.Title);
        Assert.Equal(Today.AddDays(daysOn), task.Due);
        Assert.Equal(time is null ? null : TimeOnly.ParseExact(time, "HH:mm", System.Globalization.CultureInfo.InvariantCulture), task.DueTime);
        Assert.Empty(task.Tags);
        Assert.Null(task.AssignedTo);
        Assert.Null(task.ProjectId);
        Assert.Equal(TaskPriority.Normal, task.Priority);
    }

    [Theory] // B14
    [InlineData("Look at 5 options")]
    [InlineData("Sell at 20 percent")]
    public void On_the_phone_a_bare_number_after_at_is_not_a_time(string typed)
    {
        var task = TaskTyping.ReadWhen(typed, Today);
        Assert.Equal(typed, task.Title);
        Assert.Null(task.Due);
        Assert.Null(task.DueTime);
        // The PC's own add box reads it as it always has.
        Assert.NotNull(Read(typed).DueTime);
    }
}

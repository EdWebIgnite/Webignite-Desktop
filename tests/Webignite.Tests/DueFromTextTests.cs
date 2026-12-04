using System.Globalization;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

/// <summary>Dates in a mail become a task's due date: "by Friday", "before the 12th", "end of the month", counted from the mail's day.</summary>
public sealed class DueFromTextTests
{
    // A Monday.
    private static readonly DateOnly Monday = new(2026, 11, 30);

    private static DateOnly? Due(string text, DateOnly? written = null, bool? dayFirst = true) =>
        DueFromText.Find(text, written ?? Monday, dayFirst)?.Due;

    [Theory]
    [InlineData("I need a decision by Friday to hold the slot.", 2026, 12, 4)]
    [InlineData("Could you sort it before Friday?", 2026, 12, 3)]
    [InlineData("By Monday please.", 2026, 11, 30)] // written on a Monday: today
    [InlineData("Can it be done by Thurs?", 2026, 12, 3)]
    [InlineData("before the 12th", 2026, 12, 11)]
    [InlineData("by the 12th", 2026, 12, 12)]
    [InlineData("send it by the 3rd", 2026, 12, 3)]
    [InlineData("by the 31st", 2026, 12, 31)] // November has no 31st
    [InlineData("by 3 Dec", 2026, 12, 3)]
    [InlineData("no later than 3rd December", 2026, 12, 3)]
    [InlineData("by December 3", 2026, 12, 3)]
    [InlineData("on the 14th of January", 2027, 1, 14)]
    [InlineData("by 3 March", 2027, 3, 3)] // well past this year: next year's
    [InlineData("by the end of the month", 2026, 11, 30)]
    [InlineData("end of next month", 2026, 12, 31)]
    [InlineData("Can you send it tomorrow?", 2026, 12, 1)]
    [InlineData("before tomorrow", 2026, 11, 30)]
    [InlineData("some time next week", 2026, 12, 11)]
    [InlineData("by the end of the week", 2026, 12, 4)]
    [InlineData("by the end of next week", 2026, 12, 11)]
    [InlineData("EOD please", 2026, 11, 30)]
    [InlineData("by close of play", 2026, 11, 30)]
    [InlineData("Can you send it over by end of the day?", 2026, 11, 30)]
    [InlineData("within 2 days", 2026, 12, 2)]
    [InlineData("within 48 hours", 2026, 12, 2)]
    [InlineData("in 3 days' time", 2026, 12, 3)]
    [InlineData("within a week", 2026, 12, 7)]
    [InlineData("by 2026-12-09", 2026, 12, 9)]
    public void Due_phrases_are_read_from_the_day_written(string text, int y, int m, int d) =>
        Assert.Equal(new DateOnly(y, m, d), Due(text));

    [Theory]
    [InlineData("Let's meet next Friday.")] // this week's to some, next week's to others
    [InlineData("Friday's meeting went well.")] // a weekday with nothing to say it's wanted by then
    [InlineData("by 3 Nov")] // just passed: a date already gone, not one a year away
    [InlineData("Thanks for the quote.")]
    [InlineData("")]
    public void Nothing_is_guessed_when_it_could_mean_two_days(string text) => Assert.Null(Due(text));

    [Fact]
    public void Working_days_skip_the_weekend() =>
        Assert.Equal(new DateOnly(2026, 12, 8), Due("within two working days", new DateOnly(2026, 12, 4)));

    [Fact]
    public void Dates_in_figures_follow_the_PC_s_order_and_are_left_alone_without_it()
    {
        Assert.Equal(new DateOnly(2026, 12, 3), Due("by 3/12", dayFirst: true));   // the UK: 3 December
        Assert.Equal(new DateOnly(2027, 3, 12), Due("by 3/12", dayFirst: false));  // the US: 12 March, next year's
        Assert.Null(Due("by 3/12", dayFirst: null));
        Assert.Null(Due("by 13/12", dayFirst: false)); // no thirteenth month
    }

    [Theory]
    [InlineData("dd/MM/yyyy", true)]
    [InlineData("d/M/yyyy", true)]
    [InlineData("M/d/yyyy", false)]
    [InlineData("yyyy-MM-dd", false)]
    public void The_PC_s_short_date_says_which_comes_first(string pattern, bool dayFirst) =>
        Assert.Equal(dayFirst, DueFromText.DayFirst(pattern));

    [Fact]
    public void The_soonest_date_named_wins() =>
        Assert.Equal(Monday, Due("The report by Friday, and the code by EOD."));

    [Fact]
    public void A_mail_s_quoted_words_are_left_out()
    {
        var found = DueFromText.FromMail("Re: Gate code", "Thanks, that's done.\n\nOn Mon, 30 Nov 2026, Daniel wrote:\n> Can you send it tomorrow?", Monday, true);
        Assert.Null(found);
        Assert.Equal(new DateOnly(2026, 12, 4), DueFromText.FromMail("Kitchen supplier: need a decision by Friday", "Tom", Monday, true)?.Due);
    }

    [Fact]
    public void The_region_of_the_PC_doesn_t_change_what_words_mean()
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal(new DateOnly(2026, 12, 3), Due("by 3 Dec"));
            Assert.Equal(new DateOnly(2026, 12, 4), Due("by Friday"));
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
    }

    [Fact]
    public void The_phrase_comes_out_of_a_title()
    {
        var text = "Send the pack by the 12th";
        Assert.Equal("Send the pack", DueFromText.Without(text, DueFromText.Find(text, Monday, true)!));
    }

    [Fact]
    public void The_add_box_reads_a_mail_s_due_words_too()
    {
        var task = TaskTyping.Read("Send the pack by the 12th", Monday, [], []);
        Assert.Equal(new DateOnly(2026, 12, 12), task.Due);
        Assert.Equal("Send the pack", task.Title);
        Assert.Equal(Monday, TaskTyping.Read("Pay the invoice end of the month", Monday, [], []).Due);
        Assert.Equal("Call the school", TaskTyping.Read("Call the school Friday", Monday, [], []).Title);
    }

    [Theory]
    [InlineData("Hope you had a good weekend.")]
    [InlineData("I'm asking for the 3rd time now.")]
    [InlineData("We're in the lobby 2nd floor.")]
    [InlineData("Please quote for 1.5 days of work.")]
    [InlineData("Allow for 2.5 hours on site.")]
    public void Ordinary_words_and_amounts_are_not_deadlines(string text) => Assert.Null(Due(text));

    [Theory]
    [InlineData("Can you have it done by the weekend?", 2026, 12, 4)]
    [InlineData("by the 3rd please", 2026, 12, 3)]
    [InlineData("by 5.12 please", 2026, 12, 5)]
    public void The_deadlines_beside_them_still_are(string text, int year, int month, int day) =>
        Assert.Equal(new DateOnly(year, month, day), Due(text));
}

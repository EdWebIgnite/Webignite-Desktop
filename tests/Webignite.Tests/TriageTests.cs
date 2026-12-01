using Webignite.Core.Calendar;
using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>Step 11: inbox triage groups that learn from corrections, and the meeting request matrix.</summary>
public sealed class TriageTests
{
    private static MailSummary Mail(string subject, string from = "leah@greenway.example", string preview = "", bool flagged = false, params string[] keywords) => new()
    {
        AccountId = "a", Folder = "INBOX", Uid = 1, Subject = subject, Preview = preview, From = new MailPerson("Leah Patel", from), Flagged = flagged, Keywords = keywords,
    };

    private static readonly TriageLearning Nothing = new();

    [Theory]
    [InlineData("Could we find time for a call next week?", TriageGroup.WantsTime)]
    [InlineData("Invoice 1088 is overdue", TriageGroup.WantsMoney)]
    [InlineData("Can you approve the new kitchen layout?", TriageGroup.Decision)]
    [InlineData("Half term club dates", TriageGroup.Family)]
    [InlineData("Our newsletter for December", TriageGroup.Fyi)]
    public void Words_suggest_a_group(string subject, TriageGroup expected) =>
        Assert.Equal(expected, Triage.Suggest(Mail(subject), Nothing, []));

    [Fact]
    public void Family_addresses_go_to_family_whatever_the_words()
    {
        Assert.Equal(TriageGroup.Family, Triage.Suggest(Mail("Invoice for swimming", "office@stannes.example"), Nothing, ["office@stannes.example"]));
    }

    [Fact]
    public void A_correction_is_learned_for_the_sender_and_after_two_for_the_domain()
    {
        var learned = Triage.Learn(Nothing, Mail("Newsletter", "a@northfield.example"), TriageGroup.Decision);
        Assert.Equal(TriageGroup.Decision, Triage.Suggest(Mail("Anything at all", "a@northfield.example"), learned, []));
        Assert.Equal(TriageGroup.Fyi, Triage.Suggest(Mail("Anything at all", "c@northfield.example"), learned, []));

        learned = Triage.Learn(learned, Mail("Another", "b@northfield.example"), TriageGroup.Decision);
        Assert.Equal(TriageGroup.Decision, Triage.Suggest(Mail("Anything at all", "c@northfield.example"), learned, []));
    }

    [Fact]
    public void Big_mail_providers_are_never_learned_as_one_business()
    {
        var learned = Triage.Learn(Nothing, Mail("x", "a@gmail.com"), TriageGroup.Family);
        learned = Triage.Learn(learned, Mail("y", "b@gmail.com"), TriageGroup.Family);
        Assert.Empty(learned.Domains);
    }

    [Fact]
    public void Only_mail_not_yet_in_a_group_is_sorted_and_the_groups_are_added_as_categories()
    {
        var toSort = Triage.ToSort([Mail("A call?"), Mail("FYI", keywords: "fyi")], Nothing, []);
        Assert.Equal(TriageGroup.WantsTime, Assert.Single(toSort).Group);
        var categories = Triage.WithGroups([new MailCategory("fyi", "For info", "teal")]);
        Assert.Equal(5, categories.Count);
        Assert.Equal("For info", categories.Single(c => c.Keyword == "fyi").Name);
    }

    [Theory]
    [InlineData("Quick call tomorrow?", true, MeetingAnswer.Accept)]
    [InlineData("Coffee sometime?", true, MeetingAnswer.SuggestTime)]
    [InlineData("Urgent: call today", false, MeetingAnswer.Delegate)]
    [InlineData("Coffee sometime?", false, MeetingAnswer.Decline)]
    public void Who_is_asking_and_how_soon_give_the_answer(string subject, bool important, MeetingAnswer expected)
    {
        var ask = MeetingRequests.Sort(Mail(subject), important ? ["leah@greenway.example"] : []);
        Assert.Equal(expected, ask.Answer);
    }

    [Fact]
    public void Free_times_skip_weekends_full_days_and_meetings()
    {
        var monday = new DateOnly(2026, 11, 30);
        CalendarEvent[] events =
        [
            new() { Id = "m", Title = "Board", Date = monday, Start = new(9, 0), End = new(12, 0), Calendar = "sam" },
            new() { Id = "h", Title = "Holiday", Date = monday.AddDays(1), Calendar = "sam" },
        ];
        var free = MeetingRequests.FreeTimes(events, "sam", monday);
        Assert.Equal((monday, new TimeOnly(12, 0)), free[0]);
        Assert.DoesNotContain(free, f => f.Day == monday.AddDays(1));
        Assert.Equal(3, free.Count);
    }

    [Fact]
    public void A_suggest_a_time_reply_offers_the_free_times_and_signs_for_the_person()
    {
        var ask = MeetingRequests.Sort(Mail("Coffee sometime?"), ["leah@greenway.example"]);
        var (subject, body) = MeetingRequests.Reply(ask, MeetingAnswer.SuggestTime, "Eddie", "Sam", [(new DateOnly(2026, 12, 1), new TimeOnly(10, 0))], "UK");
        Assert.Equal("Re: Coffee sometime?", subject);
        Assert.StartsWith("Hi Leah,", body, StringComparison.Ordinal);
        Assert.Contains("Tuesday 1 December at 10:00 UK", body, StringComparison.Ordinal);
        Assert.EndsWith("Eddie\nfor Sam", body, StringComparison.Ordinal);
    }
}

using Webignite.Core.Calendar;
using Webignite.Core.Finance;
using Webignite.Core.Mail;
using Webignite.Core.Overview;

namespace Webignite.Tests;

public sealed class AssistantCardsTests
{
    private static readonly DateOnly Today = new(2027, 1, 12);
    private static readonly DateTimeOffset Now = new(Today.ToDateTime(new TimeOnly(14, 0)), TimeSpan.Zero);

    private static MoneyEntry Spend(int daysAgo, bool receipt = false) => new()
    {
        Id = "m" + daysAgo, Kind = EntryKind.Expense, Date = Today.AddDays(-daysAgo), Amount = 10m,
        Receipt = receipt ? new EntryReceipt("r.pdf", 10) : null,
    };

    [Fact]
    public void Receipts_count_the_spends_without_one_and_the_late_ones_make_it_a_problem()
    {
        var card = AssistantCards.Receipts([Spend(0), Spend(3), Spend(9), Spend(5, receipt: true), Spend(90)], Now);

        Assert.Equal("3", card.Figure);
        Assert.Equal("2 are past the 24 hours; the oldest is 9 days old.", card.Line);
        Assert.True(card.Problem);
    }

    [Fact]
    public void A_spend_from_today_is_still_in_its_24_hours()
    {
        var card = AssistantCards.Receipts([Spend(0)], Now);

        Assert.Equal("1 spend is still in the 24 hours.", card.Line);
        Assert.False(card.Problem);
        Assert.Equal("Every spend has its receipt.", AssistantCards.Receipts([Spend(2, receipt: true)], Now).Line);
    }

    [Fact]
    public void Decisions_count_unanswered_mail_in_the_decision_group_newest_first()
    {
        MailSummary Mail(uint uid, string subject, int hoursAgo, bool answered = false, string keyword = "decision") => new()
        {
            AccountId = "a", Folder = "INBOX", Uid = uid, Subject = subject, Date = Now.AddHours(-hoursAgo), Answered = answered,
            From = new MailPerson("Tom Reid", "tom@example.example"), Keywords = [keyword],
        };
        var card = AssistantCards.Decisions([Mail(1, "Kitchen supplier", 3), Mail(2, "Council talk", 20), Mail(3, "Done already", 1, answered: true), Mail(4, "FYI", 1, keyword: "fyi")], "decision");

        Assert.Equal("2", card.Figure);
        Assert.Equal("Tom Reid: Kitchen supplier and 1 more.", card.Line);
        Assert.Equal("decision", AssistantCards.DecisionKeyword([new MailCategory("fyi", "FYI", "grey"), new MailCategory("decision", "Needs a decision", "purple")]));
    }

    [Fact]
    public void The_diary_card_counts_what_needs_doing_and_names_each_kind()
    {
        CalendarEvent E(string id) => new() { Id = id, Title = id, Date = Today, Start = new TimeOnly(9, 0) };
        var flags = new[]
        {
            new DiaryFlag(DiaryFlagKind.Clash, Today, "a and b overlap", [E("a"), E("b")]),
            new DiaryFlag(DiaryFlagKind.NoJoinLink, Today, "c", [E("c")]),
            new DiaryFlag(DiaryFlagKind.NoAgenda, Today, "d", [E("d")]),
        };

        var card = AssistantCards.Diary(flags, 14);

        Assert.Equal("2", card.Figure);
        Assert.Equal("1 clash, 1 call with no link, 1 meeting with no agenda, next 14 days.", card.Line);
        Assert.Equal("Nothing to fix in the next 14 days.", AssistantCards.Diary([], 14).Line);
    }
}

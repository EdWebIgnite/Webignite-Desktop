using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Finance;
using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>PA automation 1: the morning sweep's schedule, mail gone quiet, and receipts matched from mail.</summary>
public sealed class MorningSweepTests
{
    // 30 November 2026 is a Monday. Times are on this PC's clock, and the diaries are kept in its zone here.
    private static DateTimeOffset Local(int day, int h, int m = 0)
    {
        var time = new DateTime(2026, 11, day, h, m, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(time, TimeZoneInfo.Local.GetUtcOffset(time));
    }

    private static readonly DiarySettings Hours = new() { TheirZone = TimeZoneInfo.Local.Id, WorkStart = new(9, 0), WorkEnd = new(17, 30) };
    private static readonly SweepSettings Quiet = new();
    private static readonly MorningSweepSettings Morning = new();
    private static readonly DateOnly Monday = new(2026, 11, 30);

    [Fact]
    public void It_runs_once_a_day_at_the_time_on_the_days_chosen()
    {
        Assert.False(MorningSweepSchedule.Due(Morning, null, Local(30, 7, 59), Quiet, Hours));
        Assert.True(MorningSweepSchedule.Due(Morning, null, Local(30, 8, 0), Quiet, Hours));
        Assert.True(MorningSweepSchedule.Due(Morning, Monday.AddDays(-3), Local(30, 8, 1), Quiet, Hours));
        Assert.False(MorningSweepSchedule.Due(Morning, Monday, Local(30, 9, 0), Quiet, Hours), "never twice a day");
        Assert.False(MorningSweepSchedule.Due(Morning, null, Local(29, 9, 0), Quiet, Hours), "Sunday is not one of the days");
        Assert.True(MorningSweepSchedule.Due(Morning with { Days = [DayOfWeek.Sunday] }, null, Local(29, 9, 0), Quiet, Hours));
        Assert.False(MorningSweepSchedule.Due(Morning with { On = false }, null, Local(30, 9, 0), Quiet, Hours));
    }

    [Fact]
    public void A_late_start_runs_it_that_day_unless_the_working_day_is_over()
    {
        Assert.True(MorningSweepSchedule.Due(Morning, null, Local(30, 14, 0), Quiet, Hours), "opened after lunch: it still runs");
        Assert.False(MorningSweepSchedule.Due(Morning, null, Local(30, 18, 0), Quiet, Hours), "the day is over");
        Assert.True(MorningSweepSchedule.Due(Morning, null, Local(30, 18, 0), Quiet with { QuietOutsideHours = false }, Hours),
            "without quiet hours it runs until midnight");
    }

    [Fact]
    public void Settings_says_when_it_runs_next_and_the_last_run_is_kept_the_invariant_way()
    {
        Assert.Equal(Local(30, 8), MorningSweepSchedule.Next(Morning, null, Local(30, 7)));
        Assert.Equal(Local(30, 8).AddDays(1), MorningSweepSchedule.Next(Morning, Monday, Local(30, 9)));
        Assert.Equal(new DateTime(2026, 12, 7, 8, 0, 0), MorningSweepSchedule.Next(Morning, null, Local(30, 7).AddDays(4).AddHours(2))!.Value.DateTime);
        Assert.Null(MorningSweepSchedule.Next(Morning with { On = false }, null, Local(30, 7)));
        Assert.Equal("2026-11-30", MorningSweepSchedule.ShowLast(Monday));
        Assert.Equal(Monday, MorningSweepSchedule.ReadLast("2026-11-30"));
        Assert.Null(MorningSweepSchedule.ReadLast("30/11/2026"));
        Assert.Equal(new TimeOnly(7, 30), MorningSweepSchedule.ReadTime("7:30"));
        Assert.Null(MorningSweepSchedule.ReadTime("half seven"));
    }

    [Fact]
    public void The_card_s_lines_say_what_each_step_did()
    {
        var result = new MorningResult
        {
            Day = Monday, Sorted = true, Groups = [new("decision", 3), new("wants-time", 4), new("wants-money", 2)],
            QuietChecked = true, Quiet = [Quiet1(), Quiet1(), Quiet1()],
            DiaryChecked = true, Diary = [Problem(Monday), Problem(Monday), Problem(Monday.AddDays(1))],
            ReceiptsChecked = true, Kept = [Found(), Found()], ToCheck = [Found()],
        };
        Assert.Equal("Sorted 9 mails: 2 invoices and payments, 4 meetings and calls, 3 need a decision", MorningLines.Sorting(result));
        Assert.Equal("3 mails have gone quiet", MorningLines.Quiet(result));
        Assert.Equal("2 diary problems today, 1 tomorrow", MorningLines.Diary(result));
        Assert.Equal("Matched 2 receipts to card spends, 1 to check", MorningLines.Receipts(result));
        Assert.Equal("The sorting was undone", MorningLines.Sorting(result with { SortUndone = true }));
        Assert.Null(MorningLines.Quiet(result with { QuietChecked = false }));
        Assert.False(MorningLines.HasAnything(new MorningResult { Day = Monday }));
    }

    private static QuietMail Quiet1() => new("a", "Sent", 1, "x@y", "Daniel", "daniel@a.example", "Dates", DateTimeOffset.UnixEpoch, 4, false);
    private static DiaryProblem Problem(DateOnly day) => new(DiaryFlagKind.Clash, day, "A and B overlap", ["1", "2"]);
    private static ReceiptFound Found() => new() { EntryId = "e", EntryDate = Monday, AccountId = "a", Folder = "INBOX" };

    // Gone quiet

    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly MailPerson Me = new("Eddie", "eddie@mercerstudio.example");
    private static readonly MailPerson Daniel = new("Daniel Ashby", "daniel@ashbycole.example");

    private static MailSummary Sent(uint uid, string subject, string preview, int daysAgo, MailPerson? to = null, string? id = null) => new()
    {
        AccountId = "a", Folder = "Sent", Uid = uid, MessageId = id ?? $"sent-{uid}@mercer", Date = Now.AddDays(-daysAgo), From = Me,
        To = [to ?? Daniel], Subject = subject, Preview = preview,
    };

    private static MailSummary Reply(uint uid, string subject, int daysAgo, MailPerson from, string? inReplyTo = null) => new()
    {
        AccountId = "a", Folder = "INBOX", Uid = uid, Date = Now.AddDays(-daysAgo), From = from, To = [Me], Subject = subject, InReplyTo = inReplyTo,
    };

    private static IReadOnlyList<UnansweredMail> Find(IEnumerable<MailSummary> sent, IEnumerable<MailSummary> received, WaitingSettings? waiting = null) =>
        Unanswered.Find(sent, received, [Me.Address], waiting ?? new WaitingSettings(), Now);

    [Theory]
    [InlineData("Snagging dates", "Could you send me two dates for the walk-round?", true)]
    [InlineData("Snagging dates", "Which day suits you", false)]
    [InlineData("Snagging dates?", "", true)]
    [InlineData("Invoice attached", "Please let me know if anything is wrong.", true)]
    [InlineData("Thanks", "Thanks for today, see you Tuesday.", false)]
    public void A_mail_expects_a_reply_when_it_asks_something(string subject, string text, bool expects) =>
        Assert.Equal(expects, Unanswered.ExpectsReply(subject, text));

    [Fact]
    public void A_sent_question_with_no_answer_after_three_days_has_gone_quiet()
    {
        var asked = Sent(1, "Snagging dates", "Could you send me two dates?", 4);
        var found = Assert.Single(Find([asked], []));
        Assert.Equal(4, found.Days);
        Assert.Equal("Daniel Ashby, 4 days: Snagging dates", Unanswered.Line(found));
        Assert.Empty(Find([Sent(1, "Snagging dates", "Could you send me two dates?", 2)], []));
    }

    [Fact]
    public void An_answer_from_anyone_it_went_to_in_the_conversation_ends_the_wait()
    {
        var asked = Sent(1, "Snagging dates", "Could you send me two dates?", 5);
        Assert.Empty(Find([asked], [Reply(9, "Re: Snagging dates", 2, Daniel)]));
        Assert.Empty(Find([asked], [Reply(9, "Something else", 2, Daniel, inReplyTo: asked.MessageId)]));
        Assert.Single(Find([asked], [Reply(9, "Re: Snagging dates", 2, new MailPerson("Someone", "someone@else.example"))]));
        Assert.Single(Find([asked], [Reply(9, "Re: Snagging dates", 6, Daniel)]));
        Assert.Single(Find([asked], [Reply(9, "Lunch", 1, Daniel)]));
    }

    [Fact]
    public void An_out_of_office_answer_doesnt_end_the_wait()
    {
        var asked = Sent(1, "Snagging dates", "Could you send me two dates?", 5);
        Assert.Single(Find([asked], [Reply(9, "Automatic reply: Snagging dates", 4, Daniel, inReplyTo: asked.MessageId)]));
        Assert.Single(Find([asked], [Reply(9, "Out of Office: Snagging dates", 4, Daniel)]));
    }

    [Fact]
    public void A_later_chase_in_the_same_conversation_is_the_one_waited_on()
    {
        var first = Sent(1, "Snagging dates", "Could you send me two dates?", 10);
        var chase = Sent(2, "Re: Snagging dates", "Just following up. Could you let me know?", 4);
        var found = Assert.Single(Find([first, chase], []));
        Assert.Equal(2u, found.Mail.Uid);
    }

    [Fact]
    public void Automatic_mail_mailings_mail_to_yourself_and_old_mail_are_left_out()
    {
        Assert.Empty(Find([Sent(1, "Question?", "Can you?", 4, new MailPerson(null, "noreply@shop.example"))], []));
        Assert.Empty(Find([Sent(1, "Question?", "Can you?", 4, Me)], []));
        Assert.Empty(Find([Sent(1, "Our news", "Can you come? Unsubscribe here.", 4)], []));
        Assert.Empty(Find([Sent(1, "Question?", "Can you?", 20)], []));
        var many = Sent(1, "Question?", "Can you?", 4) with { To = [.. Enumerable.Range(0, 10).Select(i => new MailPerson(null, $"p{i}@x.example"))] };
        Assert.Empty(Find([many], []));
    }

    [Fact]
    public void A_nudge_always_counts_after_its_own_days_and_stop_waiting_sticks()
    {
        var statement = Sent(1, "Statement", "Here is this month's statement.", 2, id: "n1@mercer");
        Assert.Empty(Find([statement], []));
        var nudged = Unanswered.Nudge(new WaitingSettings(), "n1@mercer", 2, statement.Date);
        Assert.True(Assert.Single(Find([statement], [], nudged)).Nudged);

        var asked = Sent(2, "Snagging dates", "Could you send me two dates?", 4);
        var stopped = Unanswered.Stop(new WaitingSettings(), asked);
        Assert.Empty(Find([asked], [], stopped));
        Assert.Single(Find([asked], [], Unanswered.Resume(stopped, asked)));
    }

    [Fact]
    public void The_chase_is_a_short_polite_reply()
    {
        var found = Assert.Single(Find([Sent(1, "Snagging dates", "Could you send me two dates?", 4)], []));
        var (subject, body) = Unanswered.Chase(found, "Eddie");
        Assert.Equal("Re: Snagging dates", subject);
        Assert.StartsWith("Hi Daniel,", body, StringComparison.Ordinal);
        Assert.Contains("Could you let me know", body, StringComparison.Ordinal);
        Assert.EndsWith("Eddie", body, StringComparison.Ordinal);
    }

    // Receipts from mail

    private static MoneyEntry Spend(string id, string party, decimal amount, int daysAgo) => new()
    {
        Id = id, Kind = EntryKind.Expense, Date = Monday.AddDays(-daysAgo), Amount = amount, Party = party, CardId = "studio-cot",
    };

    private static ReceiptCandidate Mail(string key, string name, string address, string subject, string text, int daysAgo) =>
        new(key, name, address, subject, text, Monday.AddDays(-daysAgo), "receipt.pdf");

    [Fact]
    public void Amounts_are_read_with_their_pence()
    {
        Assert.Equal([64.50m, 1250.00m, 42.80m], ReceiptMatching.AmountsIn("Total £64.50, was GBP 1,250.00 and 42.80 today"));
        Assert.Empty(ReceiptMatching.AmountsIn("Booking 4471 on 28/11/2026, table for 4"));
        Assert.Equal([1234.56m, 12500.00m], ReceiptMatching.AmountsIn("Total paid R 1 234.56, deposit R\u00a012\u00a0500.00"));
    }

    [Theory]
    [InlineData("receipt.pdf", "application/pdf", true)]
    [InlineData("IMG_2041.JPG", "image/jpeg", true)]
    [InlineData("scan", "image/png", true)]
    [InlineData("terms.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", false)]
    public void Receipts_come_as_pdfs_or_pictures(string name, string type, bool receipt) =>
        Assert.Equal(receipt, ReceiptMatching.IsReceiptFile(name, type));

    [Fact]
    public void The_shop_is_matched_by_the_sender_s_name_its_domain_or_the_words()
    {
        Assert.NotNull(ReceiptMatching.ShopMatch(Mail("1", "The Ivy Leeds", "receipts@restaurant.example", "", "", 0), "The Ivy Leeds"));
        Assert.NotNull(ReceiptMatching.ShopMatch(Mail("1", "Tickets", "tickets@lner.example", "", "", 0), "LNER"));
        Assert.NotNull(ReceiptMatching.ShopMatch(Mail("1", "Bookings", "hello@premierinn.example", "", "", 0), "Premier Inn"));
        Assert.NotNull(ReceiptMatching.ShopMatch(Mail("1", "Accounts", "accounts@group.example", "Your stay", "Thank you for staying at Premier Inn.", 0), "Premier Inn"));
        Assert.Null(ReceiptMatching.ShopMatch(Mail("1", "TP Online", "noreply@tp-online.example", "Your order", "", 0), "Travis Perkins"));
    }

    [Fact]
    public void Same_amount_close_date_and_the_shop_is_sure()
    {
        var match = ReceiptMatching.Score(Mail("1", "The Ivy Leeds", "receipts@theivyleeds.example", "Your receipt", "Total paid £64.50", 2), Spend("ivy", "The Ivy Leeds", 64.50m, 3));
        Assert.NotNull(match);
        Assert.True(match.Confident);
        Assert.Equal("The same amount, from The Ivy Leeds, 1 day apart", match.Why);
    }

    [Fact]
    public void Two_signs_and_the_date_are_listed_to_check_and_one_is_not_enough()
    {
        var tp = Spend("tp", "Travis Perkins", 418.60m, 1);
        var unsure = ReceiptMatching.Score(Mail("1", "TP Online", "noreply@tp-online.example", "Your order confirmation", "Order total £418.60", 1), tp);
        Assert.NotNull(unsure);
        Assert.False(unsure.Confident);
        Assert.Null(ReceiptMatching.Score(Mail("1", "TP Online", "noreply@tp-online.example", "Hello", "We owe you £418.60", 1), tp));
        Assert.Null(ReceiptMatching.Score(Mail("1", "Travis Perkins", "orders@travisperkins.example", "Your receipt", "£418.60", 6), tp)); // too far from the spend
        Assert.False(ReceiptMatching.Score(Mail("1", "Travis Perkins", "orders@travisperkins.example", "Your receipt", "£418.00", 1), tp)!.Confident, "a penny out is not sure");
    }

    [Fact]
    public void Each_mail_and_each_spend_is_matched_once_surest_first_and_not_this_sticks()
    {
        var ivy = Spend("ivy", "The Ivy Leeds", 64.50m, 3);
        var lner = Spend("lner", "LNER", 42.80m, 1);
        var receipt = Mail("m1", "The Ivy Leeds", "receipts@theivyleeds.example", "Your receipt", "Total £64.50", 3);
        var vague = Mail("m2", "Ivy Group", "noreply@ivygroup.example", "Your receipt", "Thank you for dining at The Ivy Leeds", 3);
        var matches = ReceiptMatching.Match([vague, receipt], [lner, ivy]);
        var only = Assert.Single(matches);
        Assert.Equal("m1", only.Mail.Key);
        Assert.True(only.Confident);

        var turned = new ReceiptMatchSettings().Turn(ReceiptMatching.Pair(only));
        var again = ReceiptMatching.Match([vague, receipt], [lner, ivy], turned.NotThis);
        Assert.Equal("m2", Assert.Single(again).Mail.Key);
    }
}

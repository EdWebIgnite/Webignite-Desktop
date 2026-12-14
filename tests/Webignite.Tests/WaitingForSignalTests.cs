using Webignite.Core.Documents;

namespace Webignite.Tests;

public sealed class WaitingForSignalTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 14, 5, 0, TimeSpan.FromHours(2));

    private static StoredDocument Draft(DocumentKind kind = DocumentKind.Invoice) => new()
    {
        Id = StoredDocument.NewId(),
        Document = new Document { Kind = kind, Origin = DocumentOrigin.New, Customer = new Customer { Name = "Karoo Coffee Roasters" }, Lines = [] },
    };

    [Fact]
    public void The_copies_wait_with_it_but_only_when_there_is_someone_in_To()
    {
        Assert.Equal("pm@karoo.co.za", WaitingForSignal.Start(Draft(), "LAPTOP", true, "accounts@karoo.co.za", Now, " pm@karoo.co.za ")!.Waiting!.Cc);
        Assert.Null(WaitingForSignal.Start(Draft(), "LAPTOP", true, null, Now, "pm@karoo.co.za")!.Waiting!.Cc);
    }

    [Fact]
    public void Only_a_draft_can_wait_and_stop_puts_it_back()
    {
        var waiting = WaitingForSignal.Start(Draft(), "LAPTOP", email: true, to: " accounts@karoo.co.za ", Now)!;
        Assert.True(WaitingForSignal.IsWaiting(waiting));
        Assert.Equal(("LAPTOP", true, "accounts@karoo.co.za"), (waiting.Waiting!.By, waiting.Waiting.Email, waiting.Waiting.To));
        Assert.Null(WaitingForSignal.Start(Draft() with { Status = DocumentStatus.Issued }, "LAPTOP", false, null, Now));

        var back = WaitingForSignal.Stop(waiting, Now)!;
        Assert.False(WaitingForSignal.IsWaiting(back));
        Assert.Null(WaitingForSignal.Stop(back, Now));
    }

    [Fact]
    public void Each_pc_sends_only_its_own_oldest_first()
    {
        var later = WaitingForSignal.Start(Draft(), "LAPTOP", false, null, Now.AddMinutes(5))!;
        var first = WaitingForSignal.Start(Draft(), "laptop", false, null, Now)!;
        var other = WaitingForSignal.Start(Draft(), "OFFICE-PC", false, null, Now)!;
        Assert.Equal([first.Id, later.Id], WaitingForSignal.MineToSend([later, Draft(), other, first], "LAPTOP").Select(s => s.Id));
    }

    [Fact]
    public void Tried_every_minute_for_an_hour_then_every_five()
    {
        var wait = new SignalWait { Since = Now, By = "LAPTOP" };
        Assert.True(WaitingForSignal.Due(wait, Now));
        Assert.False(WaitingForSignal.Due(wait with { Tried = Now }, Now.AddSeconds(30)));
        Assert.True(WaitingForSignal.Due(wait with { Tried = Now }, Now.AddMinutes(1)));
        Assert.False(WaitingForSignal.Due(wait with { Tried = Now.AddHours(2) }, Now.AddHours(2).AddMinutes(2)));
        Assert.True(WaitingForSignal.Due(wait with { Tried = Now.AddHours(2) }, Now.AddHours(2).AddMinutes(5)));
    }

    [Fact]
    public void It_says_where_it_will_go_and_shows_in_the_list_as_waiting()
    {
        var mailed = WaitingForSignal.Start(Draft(), "LAPTOP", true, "accounts@karoo.co.za", Now)!;
        Assert.Contains("emailed to accounts@karoo.co.za", WaitingForSignal.Line(mailed, "LAPTOP", Now), StringComparison.Ordinal);
        Assert.StartsWith("Waiting for signal on LAPTOP", WaitingForSignal.Line(mailed, "OFFICE-PC", Now), StringComparison.Ordinal);
        Assert.Contains("goes to accounts@karoo.co.za by itself", WaitingForSignal.Started(mailed, true, "accounts@karoo.co.za"), StringComparison.Ordinal);
        Assert.Equal(WaitingForSignal.Label, Receivables.StatusText(mailed, DateOnly.FromDateTime(Now.DateTime)));
        Assert.Equal(("INV-0042 went to Thandi", "It waited for signal from 14:05, then got its number and was emailed."),
            WaitingForSignal.Went("INV-0042", "Thandi", Now, Now.AddHours(1)));
    }

    [Fact]
    public void Claude_and_ChatGPT_cant_change_one_that_waits()
    {
        var waiting = WaitingForSignal.Start(Draft(), "LAPTOP", false, null, Now)!;
        Assert.True(Approvals.AssistantMayChangeHere(Draft()));
        Assert.False(Approvals.AssistantMayChangeHere(waiting));
    }
}

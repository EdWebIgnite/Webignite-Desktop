using Webignite.Core.Assistants;
using Webignite.Core.Mail;

namespace Webignite.Tests;

/// <summary>Mail's From Claude and ChatGPT: mail proposals and assistants' drafts together, newest first; tasks and moves stay on Overview.</summary>
public sealed class AssistantMailboxTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static AssistantProposal Proposal(string id, ProposalKind kind, int minutes) => new()
    {
        Id = id, Kind = kind, From = "Claude", Title = id, Created = Noon.AddMinutes(minutes), Body = "Hi", TaskLine = "x",
    };

    private static AssistantDraft Draft(uint uid, int minutes, string who = "ChatGPT") => new(new MailSummary
    {
        AccountId = "work", Folder = "Drafts", Uid = uid, Date = Noon.AddMinutes(minutes), Subject = "Draft " + uid,
    }, who);

    [Fact]
    public void Mail_proposals_and_drafts_show_together_newest_first_and_tasks_and_moves_stay_on_Overview()
    {
        var proposals = new[]
        {
            Proposal("reply", ProposalKind.Reply, 10), Proposal("task", ProposalKind.Task, 50),
            Proposal("move", ProposalKind.MoveMeeting, 40), Proposal("chase", ProposalKind.Chase, 30), Proposal("summary", ProposalKind.Summary, 5),
        };
        var drafts = new[] { Draft(7, 20), Draft(8, 60, "Claude") };

        var entries = AssistantMailbox.Entries(proposals, drafts);

        Assert.Equal(["Draft 8", "chase", "Draft 7", "reply", "summary"], entries.Select(e => e.Title));
        Assert.Equal(5, AssistantMailbox.Count(proposals, drafts));
        Assert.Equal("Draft in eddie@x.co.za, from Claude", entries[0].What("eddie@x.co.za"));
        Assert.Equal("Chase, from Claude", entries[1].What());
        Assert.True(entries[0].IsDraft);
        Assert.Equal("d:work/Drafts/8", entries[0].Key);
    }

    [Fact]
    public void Nothing_waiting_counts_nought()
    {
        Assert.Equal(0, AssistantMailbox.Count([Proposal("task", ProposalKind.Task, 0)], []));
        Assert.Empty(AssistantMailbox.Entries([], []));
    }
}

using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Tests;

/// <summary>What a project still needs from its client: the order, what's late, the mail's words, and two PCs' changes.</summary>
public sealed class ClientNeedsTests
{
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static ProjectTask Need(string title, int? askedAgo = null, int? dueIn = null, bool done = false, string? who = "Thandi Nkosi") => new()
    {
        Id = title, ProjectId = "p", Title = title, ClientNeed = true, Done = done, WaitingFor = who,
        WaitingSince = askedAgo is { } a ? Today.AddDays(-a) : null, Due = dueIn is { } d ? Today.AddDays(d) : null,
    };

    [Fact]
    public void The_longest_asked_comes_first_and_ordinary_tasks_stay_out()
    {
        ProjectTask[] tasks =
        [
            Need("Logo", askedAgo: 2), Need("Policy", askedAgo: 9, dueIn: -1), Need("Photos"), Need("Contract", askedAgo: 12, done: true),
            new() { Id = "x", ProjectId = "p", Title = "Print proof", WaitingFor = "The printer", WaitingSince = Today.AddDays(-20) },
            Need("Gone", askedAgo: 30) with { Deleted = new Stamp("eddie", DateTimeOffset.UtcNow) },
        ];

        Assert.Equal(["Policy", "Logo", "Photos"], ClientNeeds.Outstanding(tasks).Select(t => t.Title));
        Assert.Equal(["Contract"], ClientNeeds.CameIn(tasks).Select(t => t.Title));
        Assert.Equal("3 outstanding, 1 late", ClientNeeds.Count(tasks, Today));
        Assert.Equal("Nothing outstanding", ClientNeeds.Count([tasks[3]], Today));
        Assert.Equal("Thandi Nkosi, asked 2 days ago", ClientNeeds.AskedLine(tasks[0], Today));
        Assert.Equal("Not asked for yet", ClientNeeds.AskedLine(Need("Photos", who: null), Today));
    }

    [Fact]
    public void A_late_one_is_due_a_nudge_at_once_and_is_done_once_it_came()
    {
        var late = Need("Policy", askedAgo: 1, dueIn: -1);
        Assert.True(Waiting.DueANudge(late, Today));
        Assert.False(Waiting.DueANudge(Need("Logo", askedAgo: 1, dueIn: 3), Today));
        Assert.True(Waiting.Came(late).Done);
        // Any other task only stops waiting: the work on it still has to be done.
        var other = Waiting.Came(late with { ClientNeed = false });
        Assert.Equal((false, (string?)null), (other.Done, other.WaitingFor));
    }

    [Fact]
    public void The_mail_lists_each_with_its_day_and_names_what_it_could_not_fill()
    {
        var lines = ClientNeeds.MailLines([Need("Logo", dueIn: 3), Need("Photos ")]);
        Assert.Equal("- Logo (by 15 January 2027)\n- Photos", lines);

        var mail = ProjectMails.Fill(new ProjectMails().Needs, new Dictionary<string, string>
        {
            ["Contact First Name"] = "Thandi", ["Project"] = "Strategy review", ["List"] = lines, ["your name"] = "Eddie",
        });
        Assert.Equal("What we still need for Strategy review", mail.Subject);
        Assert.Contains("Hi Thandi,", mail.Body, StringComparison.Ordinal);
        Assert.Contains(lines, mail.Body, StringComparison.Ordinal);
        Assert.Empty(mail.Unfilled);
        Assert.Equal(["[Phase]"], ProjectMails.Fill(new("About [Phase]", "[Phase]"), new Dictionary<string, string>()).Unfilled);
    }

    [Fact]
    public void Mailing_the_list_asks_for_what_had_not_been_asked_and_leaves_the_rest()
    {
        var fresh = ClientNeeds.Asked(Need("Photos", who: null), Today, "Thandi Nkosi");
        Assert.Equal((Today, "Thandi Nkosi"), (fresh.WaitingSince, fresh.WaitingFor));
        var asked = Need("Logo", askedAgo: 5);
        Assert.Same(asked, ClientNeeds.Asked(asked, Today, "Pieter"));
    }

    [Fact]
    public void Ticking_it_on_one_pc_and_moving_its_day_on_the_other_keeps_both()
    {
        var t0 = new DateTimeOffset(2027, 1, 12, 8, 0, 0, TimeSpan.Zero);
        var start = ProjectRules.Stamped(null, Need("Logo", askedAgo: 2), new Stamp("eddie", t0));
        var ticked = ProjectRules.Stamped(start, start with { Done = true }, new Stamp("eddie", t0.AddMinutes(1)));
        var moved = ProjectRules.Stamped(start, start with { Due = Today.AddDays(7), ClientNeed = true }, new Stamp("partner", t0.AddMinutes(2)));

        foreach (var merged in new[] { RecordMerge.Merge(ticked, moved), RecordMerge.Merge(moved, ticked) })
            Assert.Equal((true, true, Today.AddDays(7)), (merged.Done, merged.ClientNeed, merged.Due));
    }

    [Fact]
    public void A_template_keeps_which_tasks_are_from_the_client()
    {
        var template = ProjectRules.TemplateOf("Rollout", [], [Need("Logo", askedAgo: 2)]);
        Assert.True(Assert.Single(template.Tasks).ClientNeed);
    }
}

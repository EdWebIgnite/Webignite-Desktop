using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Tests;

/// <summary>Asking the client how it went: when it's offered, what it can be about, and the replies and ratings.</summary>
public sealed class ProjectFeedbackTests
{
    private static readonly DateOnly Today = new(2027, 1, 12);
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly Project Site = new() { Id = "p", Name = "New website", ClientId = "c" };
    private static readonly Heading Design = new() { Id = "h1", ProjectId = "p", Name = "Design" };

    private static ProjectTask Task(string title, bool done, string? heading = "h1", bool milestone = false) =>
        new() { Id = title, ProjectId = "p", Title = title, HeadingId = heading, Done = done, Milestone = milestone };

    private static FeedbackPoint? Finished(ProjectTask ticked, Project project, params ProjectTask[] others) =>
        ProjectFeedback.JustFinished(ticked with { Done = false }, ticked, project, [Design], [ticked, .. others]);

    private static FeedbackAsk Asked(string id, string about, int daysAgo, int? rating = null) => new() { Id = id, About = about, AboutId = about, Asked = Now.AddDays(-daysAgo), AskedOf = "Thandi Nkosi", Rating = rating };

    [Fact]
    public void It_is_offered_for_a_milestone_and_the_last_task_of_a_phase_once()
    {
        Assert.Equal("Designs approved", Finished(Task("Designs approved", true, milestone: true), Site, Task("Other", false))!.Name);
        Assert.Equal(new FeedbackPoint("h1", "Design"), Finished(Task("Mock-ups", true), Site, Task("Colours", true)));
        Assert.Null(Finished(Task("Mock-ups", true), Site, Task("Colours", false)));
        // One task alone isn't a phase, and a task under no heading belongs to none.
        Assert.Null(Finished(Task("Mock-ups", true), Site));
        Assert.Null(Finished(Task("Loose", true, heading: null), Site, Task("Loose 2", true, heading: null)));
        Assert.Null(Finished(Task("Mock-ups", true), ProjectFeedback.Ask(Site, Asked("1", "Design", 3) with { AboutId = "h1" }), Task("Colours", true)));
        // What came in from the client, and a form, aren't phases of the work.
        Assert.Null(Finished(Task("Logo", true) with { ClientNeed = true }, Site, Task("Photos", true) with { ClientNeed = true }));
        Assert.Null(ProjectFeedback.JustFinished(Task("Mock-ups", true), Task("Mock-ups", true), Site, [Design], [Task("Mock-ups", true), Task("Colours", true)]));
        Assert.Equal(["Designs approved", "New website"], ProjectFeedback.Points(Site, [Design], [Task("Designs approved", true, milestone: true), Task("Mock-ups", false)]).Select(p => p.Name));
    }

    [Fact]
    public void The_latest_rating_counts_and_what_waits_is_said()
    {
        Assert.Equal("Not asked yet", ProjectFeedback.Summary(Site));
        var project = Site with { Feedback = [Asked("1", "Design", 30, 3), Asked("2", "Build", 9, 5), Asked("3", "Launch", 2)] };
        Assert.Equal(("Latest 5 of 5, 1 waiting for a reply", 5), (ProjectFeedback.Summary(project), ProjectFeedback.Latest(project)));
        Assert.Equal(["Launch", "Build", "Design"], ProjectFeedback.Listed(project).Select(f => f.About));
        Assert.Equal("Thandi Nkosi, asked 2 days ago, no reply yet", ProjectFeedback.Line(project.Feedback[2], Today));
        var rated = ProjectFeedback.WithRating(project.Feedback[2], 4, Now);
        Assert.Equal(("Thandi Nkosi, asked 2 days ago, answered today", 4), (ProjectFeedback.Line(rated, Today), rated.Rating));
        Assert.Null(ProjectFeedback.WithRating(rated, 9, Now).Rating);
        Assert.Null(ProjectFeedback.WithRating(rated, null, Now).Answered);
    }

    [Fact]
    public void A_reply_goes_to_what_waits_with_the_senders_own_project_first_and_two_PCs_keep_both_changes()
    {
        var other = new Project { Id = "q", Name = "Brochure", ClientId = "d", Feedback = [Asked("9", "Draft", 1)] };
        var site = Site with { Feedback = [Asked("1", "Design", 30), Asked("2", "Build", 9)] };
        Assert.Equal(["Build", "Design", "Draft"], ProjectFeedback.Waiting([other, site], "c").Select(w => w.Ask.About));
        var reply = new MailSummary { AccountId = "a", Folder = "INBOX", Uid = 7, MessageId = "<r1>", Subject = "Re: how did it go", Date = Now };
        var made = ProjectRules.Stamped(null, site, new("eddie", Now));
        var here = ProjectRules.Stamped(made, ProjectFeedback.Change(made, "1", f => ProjectFeedback.WithReply(f, reply)), new("eddie", Now.AddMinutes(1)));
        var there = ProjectRules.Stamped(made, ProjectFeedback.Change(made, "2", f => ProjectFeedback.WithRating(f, 5, Now)), new("partner", Now.AddMinutes(2)));
        var merged = RecordMerge.Merge(here, there);
        Assert.Equal(("<r1>", 5), (merged.Feedback.Single(f => f.Id == "1").Reply!.MessageId, merged.Feedback.Single(f => f.Id == "2").Rating));
        Assert.DoesNotContain(ProjectFeedback.Waiting([merged], null), w => w.Ask.Id == "1");
    }
}

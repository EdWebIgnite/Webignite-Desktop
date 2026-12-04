using Webignite.Core.Projects;
using Webignite.Core.Sync;

namespace Webignite.Tests;

/// <summary>Planner bugs found in the bug run, each pinned by the case that showed it.</summary>
public sealed class PlannerBugRunTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 5, 7, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_change_to_only_the_time_or_how_often_reaches_the_other_pc()
    {
        var made = ProjectRules.Stamped(null, new ProjectTask
        {
            Id = "t", ProjectId = "p", Title = "Call Thandi", Due = new DateOnly(2026, 11, 9), DueTime = new TimeOnly(14, 0), Repeat = TaskRepeat.Weekly,
        }, new Stamp("eddie", Start));
        var mine = ProjectRules.Stamped(made, made with { DueTime = new TimeOnly(16, 0), RepeatEvery = 2, Urgent = true }, new Stamp("eddie", Start.AddMinutes(2)));
        var hers = ProjectRules.Stamped(made, made with { Title = "Call Thandi back" }, new Stamp("lize", Start.AddMinutes(3)));

        foreach (var merged in new[] { RecordMerge.Merge(hers, mine), RecordMerge.Merge(mine, hers) })
        {
            Assert.Equal(new TimeOnly(16, 0), merged.DueTime);
            Assert.Equal(2, merged.RepeatEvery);
            Assert.True(merged.Urgent);
            Assert.Equal("Call Thandi back", merged.Title);
        }
        // Her PC, still holding the task as made, takes the change.
        Assert.Equal(new TimeOnly(16, 0), RecordMerge.Merge(made, mine).DueTime);
    }

    [Fact]
    public void A_project_s_rate_and_end_client_reach_the_other_pc()
    {
        var made = ProjectRules.Stamped(null, new Project { Id = "p", Name = "Site" }, new Stamp("eddie", Start));
        var mine = ProjectRules.Stamped(made, made with { HourlyRate = 650m, For = "Karoo Coffee" }, new Stamp("eddie", Start.AddMinutes(2)));

        var merged = RecordMerge.Merge(made, mine);

        Assert.Equal(650m, merged.HourlyRate);
        Assert.Equal("Karoo Coffee", merged.For);
    }

    [Theory]
    [InlineData(TaskRepeat.Daily, 3, 5)]   // due the 3rd, done the 4th: next the 5th, not the 4th
    [InlineData(TaskRepeat.Weekly, -3, 11)] // due 27 Nov, done 4 Dec (a step lands on today): next 11 Dec
    public void A_repeating_task_ticked_off_late_is_next_due_after_today(TaskRepeat repeat, int dueDay, int nextDay)
    {
        var today = new DateOnly(2026, 12, 4);
        var due = dueDay > 0 ? new DateOnly(2026, 12, dueDay) : new DateOnly(2026, 11, 30 + dueDay);
        var task = new ProjectTask { Id = "t", ProjectId = "p", Title = "Backups", Due = due, Repeat = repeat };

        var next = ProjectRules.ForNextTime(task, [], today)[0];

        Assert.Equal(new DateOnly(2026, 12, nextDay), next.Due);
        Assert.True(next.BackOn > today);
        Assert.True(next.BackOn <= next.Due);
    }

    [Fact]
    public void Clickup_knows_a_task_moved_to_another_project_and_leaves_one_deleted_here_deleted()
    {
        var moved = new ProjectTask { Id = "a", ProjectId = "website", Title = "Survey", ClickUpId = "86a", Start = new DateOnly(2026, 12, 10) };
        var deleted = new ProjectTask { Id = "b", ProjectId = "cu", Title = "Old", ClickUpId = "86b", Deleted = new Stamp("eddie", Start) };
        ClickUpTask[] read =
        [
            new("86a", "Site survey", null, new DateOnly(2026, 12, 8), false, "https://app.clickup.com/t/86a", null),
            new("86b", "Old", null, null, false, "https://app.clickup.com/t/86b", null),
        ];

        var changed = ClickUp.Merge([moved, deleted], read, "cu", () => "new");

        var only = Assert.Single(changed);
        Assert.Equal(("a", "website", "Site survey"), (only.Id, only.ProjectId, only.Title));
        // Due moved before the start: the start comes with it, so the Planner doesn't turn the change down.
        Assert.Equal(new DateOnly(2026, 12, 8), only.Due);
        Assert.Equal(new DateOnly(2026, 12, 8), only.Start);
        Assert.Empty(ProjectRules.Check(only, null));
    }

    [Theory]
    [InlineData(16, 0, true)]
    [InlineData(16, 31, false)]
    [InlineData(23, 45, false)] // not taken for 00:15
    public void Plan_my_day_plans_today_only_while_working_time_is_left(int hour, int minute, bool today) =>
        Assert.Equal(today, Webignite.Core.Calendar.DayPlan.TimeLeftToday(new TimeOnly(hour, minute), new TimeOnly(17, 0)));
}

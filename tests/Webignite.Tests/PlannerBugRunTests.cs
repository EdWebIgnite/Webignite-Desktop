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

    // The ones left over from that run.

    private static ProjectTask Waits(string id, params string[] on) => new() { Id = id, ProjectId = "p", Title = id, BlockedBy = on };

    [Fact]
    public void Two_tasks_made_to_wait_on_each_other_on_two_pcs_dont_both_wait_for_ever()
    {
        // Each PC allowed its own link, as neither had heard of the other's; put together they go round in a circle.
        var tasks = new[] { Waits("a", "b"), Waits("b", "a"), Waits("c", "b") };

        // One link of the circle is left out, the same one whichever task is asked: a waits on b, b on nothing.
        Assert.Equal(["b"], TaskDependencies.BlockedBy(tasks[0], tasks).Select(t => t.Id));
        Assert.Empty(TaskDependencies.BlockedBy(tasks[1], tasks));
        Assert.False(TaskDependencies.IsWaiting(tasks[1], tasks));
        Assert.Equal(["a", "c"], TaskDependencies.Blocking(tasks[1], tasks).Select(t => t.Id).Order());
        Assert.Empty(TaskDependencies.Blocking(tasks[0], tasks));

        // Taking the counted link off brings the other back, so nothing stays hidden.
        var undone = new[] { TaskDependencies.Remove(tasks[0], "b"), tasks[1], tasks[2] };
        Assert.Equal(["a"], TaskDependencies.BlockedBy(undone[1], undone).Select(t => t.Id));

        // A longer circle loses one link too, and what merely leads into it is untouched.
        var round = new[] { Waits("a", "c"), Waits("b", "a"), Waits("c", "b"), Waits("d", "a") };
        Assert.Equal(2, round.Take(3).Sum(t => TaskDependencies.BlockedBy(t, round).Count));
        Assert.Equal(["a"], TaskDependencies.BlockedBy(round[3], round).Select(t => t.Id));
    }

    [Theory]
    [InlineData(2026, 12, 13, "29 feb", 2028, 2, 29)] // no 29 Feb this year or next: the next one there is
    [InlineData(2028, 3, 1, "29 feb", 2032, 2, 29)]   // just passed: not the 28th a year on
    [InlineData(2028, 2, 1, "feb 29", 2028, 2, 29)]
    [InlineData(2026, 12, 13, "4 dec", 2027, 12, 4)]
    [InlineData(2026, 12, 13, "24 dec", 2026, 12, 24)]
    public void A_typed_day_and_month_is_the_next_time_that_day_comes(int year, int month, int day, string typed, int dueYear, int dueMonth, int dueDay) =>
        Assert.Equal(new DateOnly(dueYear, dueMonth, dueDay), TaskTyping.Read("Renew the licence " + typed, new DateOnly(year, month, day), [], []).Due);

    [Fact]
    public void A_day_its_month_never_has_is_not_read_as_a_date() =>
        Assert.Null(TaskTyping.Read("Renew the licence 31 apr", new DateOnly(2026, 12, 13), [], []).Due);

    [Fact]
    public void A_yearly_task_from_29_february_comes_back_on_the_29th_in_the_next_leap_year()
    {
        var task = new ProjectTask { Id = "t", ProjectId = "p", Title = "Leap day", Due = new DateOnly(2028, 2, 29), Repeat = TaskRepeat.Yearly };
        var years = new List<DateOnly>();
        for (var i = 0; i < 4; i++)
        {
            task = ProjectRules.Next(task with { Done = true }, task.Due!.Value, 1)!;
            years.Add(task.Due!.Value);
        }
        Assert.Equal([new DateOnly(2029, 2, 28), new DateOnly(2030, 2, 28), new DateOnly(2031, 2, 28), new DateOnly(2032, 2, 29)], years);
    }

    [Fact]
    public void The_timeline_s_days_follow_only_what_it_draws()
    {
        var today = new DateOnly(2026, 11, 6);
        var empty = ProjectTimeline.Range([], today);
        // A start with no due date and a subtask's dates draw no bar, so they don't stretch the days out by months.
        var undated = new[]
        {
            new ProjectTask { Id = "a", ProjectId = "p", Title = "Some day", Start = new DateOnly(2026, 3, 2) },
            new ProjectTask { Id = "b", ProjectId = "p", Title = "Step", ParentId = "a", Due = new DateOnly(2027, 9, 1) },
        };
        Assert.Equal(empty, ProjectTimeline.Range(undated, today));
        // A start after the due date is drawn as the due date, so it doesn't count either.
        var late = new ProjectTask { Id = "c", ProjectId = "p", Title = "Launch", Start = new DateOnly(2027, 6, 1), Due = new DateOnly(2026, 11, 20) };
        Assert.Equal(empty, ProjectTimeline.Range([late], today));
        var early = late with { Start = new DateOnly(2026, 10, 1) };
        Assert.Equal(new DateOnly(2026, 9, 21), ProjectTimeline.Range([early], today).From);
    }

    [Fact]
    public void A_template_whose_fields_share_an_option_id_still_makes_a_project_with_each_option_its_own()
    {
        var stage = new CustomField("f1", "Stage", FieldKind.Choice) { Options = [new FieldOption("1", "Draft", "#888888"), new FieldOption("2", "Live", "#888888")] };
        var size = new CustomField("f2", "Size", FieldKind.Choice) { Options = [new FieldOption("1", "Small", "#888888"), new FieldOption("2", "Big", "#888888")] };
        var note = new CustomField("f3", "Pages", FieldKind.Text);
        var template = new ProjectTemplate
        {
            Id = "t", Name = "Site", Fields = [stage, size, note],
            Tasks = [new TemplateTask { Title = "Build", Values = new Dictionary<string, string> { ["f1"] = "2", ["f2"] = "1", ["f3"] = "2" } }],
        };

        var (project, _, tasks) = ProjectRules.FromTemplate(template, "", new DateOnly(2027, 1, 4), 1);

        var options = project.CustomFields.SelectMany(f => f.Options).ToList();
        Assert.Equal(4, options.Select(o => o.Id).Distinct().Count());
        var build = Assert.Single(tasks);
        Assert.Equal("Live", CustomFields.Option(project.CustomFields[0], build.Values[project.CustomFields[0].Id])?.Name);
        Assert.Equal("Small", CustomFields.Option(project.CustomFields[1], build.Values[project.CustomFields[1].Id])?.Name);
        // "2" typed in a text field is the text 2, not another field's option.
        Assert.Equal("2", build.Values[project.CustomFields[2].Id]);
    }
}

using Webignite.Core.Calendar;
using Webignite.Core.Overview;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

/// <summary>Step 14: the daily summary and the weekly agenda.</summary>
public sealed class BriefTests
{
    private static readonly DateOnly Monday = new(2026, 11, 30);

    private static BriefFacts Facts() => new()
    {
        Today = Monday,
        Tasks =
        [
            new ProjectTask { Id = "a", ProjectId = "p", Title = "Booked the train", Done = true, Changed = new Stamp("me", new DateTimeOffset(Monday.ToDateTime(new TimeOnly(10, 0)))) },
            new ProjectTask { Id = "b", ProjectId = "p", Title = "Send the survey", Due = Monday.AddDays(1) },
            new ProjectTask { Id = "c", ProjectId = "p", Title = "Signed lease", WaitingFor = "Leah", WaitingSince = Monday.AddDays(-4) },
        ],
        Todos = [new TaskItem { Id = "t", Title = "Ordered ink", Done = true, DoneAt = new DateTimeOffset(Monday.ToDateTime(new TimeOnly(11, 0))) }],
        Events = [new CalendarEvent { Id = "e", Title = "Board", Date = Monday.AddDays(1), Start = new TimeOnly(9, 30), End = new TimeOnly(10, 30), Location = "Leeds" }],
    };

    [Fact]
    public void The_daily_summary_has_what_was_done_tomorrow_and_decisions()
    {
        var (subject, body) = Briefs.Daily(Facts(), "Eddie");
        Assert.Equal("Summary for Monday 30 November", subject);
        Assert.Contains("Done today\n- Booked the train\n- Ordered ink\n", body, StringComparison.Ordinal);
        Assert.Contains("Tomorrow, Tuesday 1 December\n- 09:30 Board, Leeds\n- Due: Send the survey\n", body, StringComparison.Ordinal);
        Assert.Contains("Needs a decision\n- Nothing waiting on you.", body, StringComparison.Ordinal);
        Assert.EndsWith("Kind regards,\nEddie", body, StringComparison.Ordinal);
    }

    [Fact]
    public void The_weekly_agenda_covers_the_week_ahead_money_and_who_is_waited_on()
    {
        var (subject, body) = Briefs.Weekly(Facts() with { Today = Monday }, "Eddie", Monday.AddDays(1));
        Assert.Equal("Agenda for Tuesday 1 December", subject);
        Assert.Contains("1. Last week: 2 things done", body, StringComparison.Ordinal);
        Assert.Contains("Tuesday 1 December: 09:30 Board, Leeds", body, StringComparison.Ordinal);
        Assert.Contains("4. Money\n- Owed to us:", body, StringComparison.Ordinal);
        Assert.Contains("5. Waiting on others\n- Leah: Signed lease", body, StringComparison.Ordinal);
        Assert.Contains("6. Anything else", body, StringComparison.Ordinal);
    }
    [Fact]
    public void A_task_ticked_yesterday_and_changed_today_isnt_done_today()
    {
        var task = new ProjectTask
        {
            Id = "d", ProjectId = "p", Title = "Filed the return", Done = true,
            Changed = new Stamp("me", new DateTimeOffset(Monday.ToDateTime(new TimeOnly(9, 0)))),
            Fields = new Dictionary<string, Stamp> { ["done"] = new("me", new DateTimeOffset(Monday.AddDays(-1).ToDateTime(new TimeOnly(16, 0)))) },
        };

        var (_, body) = Briefs.Daily(Facts() with { Tasks = [task] }, "Eddie");

        Assert.DoesNotContain("Filed the return", body, StringComparison.Ordinal);
    }
}

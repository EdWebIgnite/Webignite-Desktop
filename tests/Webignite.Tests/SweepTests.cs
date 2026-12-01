using Webignite.Core.Alerts;
using Webignite.Core.Calendar;
using Webignite.Core.Finance;
using Webignite.Core.Projects;

namespace Webignite.Tests;

/// <summary>Step 9: the sweep at the times chosen, urgent things at once, told once, and quiet outside the working day.</summary>
public sealed class SweepTests
{
    private static readonly TimeSpan Utc = TimeSpan.Zero;
    private static DateTimeOffset At(int day, int h, int m = 0) => new(2026, 11, day, h, m, 0, Utc);
    private static readonly SweepSettings Times = new();

    [Fact]
    public void A_sweep_is_due_once_a_chosen_time_has_passed_since_the_last()
    {
        Assert.True(Sweeps.Due(Times, At(30, 6, 0), At(30, 7, 1)));
        Assert.False(Sweeps.Due(Times, At(30, 7, 1), At(30, 11, 59)));
        Assert.True(Sweeps.Due(Times, At(30, 7, 1), At(30, 12, 0)));
        Assert.True(Sweeps.Due(Times, At(29, 16, 5), At(30, 9, 0)), "the morning's 07:00 was missed while the PC was off");
        Assert.False(Sweeps.Due(Times with { On = false }, null, At(30, 13, 0)));
    }

    [Fact]
    public void The_first_sweep_only_counts_a_time_already_passed_today()
    {
        Assert.False(Sweeps.Due(Times, null, At(30, 6, 30)));
        Assert.True(Sweeps.Due(Times, null, At(30, 7, 30)));
    }

    [Fact]
    public void The_next_sweep_is_the_next_time_today_or_tomorrow_s_first()
    {
        Assert.Equal(At(30, 12), Sweeps.Next(Times, At(30, 9)));
        Assert.Equal(At(30, 7).AddDays(1), Sweeps.Next(Times, At(30, 17)));
        Assert.Null(Sweeps.Next(Times with { On = false }, At(30, 9)));
    }

    [Fact]
    public void It_keeps_quiet_outside_the_working_day_in_the_diaries_time()
    {
        var diaries = new DiarySettings { TheirZone = "Etc/UTC", WorkStart = new(11, 0), WorkEnd = new(15, 0) };
        Assert.True(Sweeps.IsQuiet(Times, diaries, At(30, 9)));
        Assert.False(Sweeps.IsQuiet(Times, diaries, At(30, 12)));
        Assert.True(Sweeps.IsQuiet(Times, diaries, At(30, 15)));
        Assert.False(Sweeps.IsQuiet(Times with { QuietOutsideHours = false }, diaries, At(30, 9)));
    }

    private static CalendarEvent Meeting(string id, int h, DateOnly on, string? link = "https://zoom.us/j/1") => new()
    {
        Id = id, Title = id, Date = on, Start = new TimeOnly(h, 0), End = new TimeOnly(h, 0).AddMinutes(60), Calendar = "sam",
        JoinLink = link, Attendees = ["someone@example.example"], Notes = "Agenda: the usual.",
    };

    [Fact]
    public void A_clash_today_is_urgent_and_one_tomorrow_waits_for_the_sweep()
    {
        var now = new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero).ToLocalTime();
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var found = Sweeps.Check(new SweepFacts
        {
            Events = [Meeting("a", 10, today), Meeting("b", 10, today), Meeting("c", 14, today.AddDays(1)), Meeting("d", 14, today.AddDays(1))],
        }, now);

        var urgent = Assert.Single(found, a => a.Urgent);
        Assert.Equal(AlertKind.Diary, urgent.Kind);
        Assert.StartsWith("Today", urgent.Title, StringComparison.Ordinal);
        Assert.Contains(found, a => !a.Urgent && a.Title.StartsWith("Tomorrow", StringComparison.Ordinal));
        Assert.Same(urgent, found[0]);
    }

    [Fact]
    public void Late_receipts_overdue_tasks_and_chases_are_found()
    {
        var now = DateTimeOffset.Now;
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var found = Sweeps.Check(new SweepFacts
        {
            Entries = [new MoneyEntry { Id = "e", Kind = EntryKind.Expense, Date = today.AddDays(-3), Amount = 40m, Party = "LNER" }],
            Tasks =
            [
                new ProjectTask { Id = "t", ProjectId = "p", Title = "Send the forms", Due = today.AddDays(-1) },
                new ProjectTask { Id = "w", ProjectId = "p", Title = "Signed lease", WaitingFor = "Leah", WaitingSince = today.AddDays(-5) },
            ],
        }, now);

        Assert.Contains(found, a => a.Kind == AlertKind.Receipt && a.Text.Contains("LNER", StringComparison.Ordinal));
        Assert.Contains(found, a => a.Kind == AlertKind.Task && a.Text.Contains("Send the forms", StringComparison.Ordinal));
        Assert.Contains(found, a => a.Kind == AlertKind.Waiting && a.Title == "Chase Leah");
        Assert.DoesNotContain(found, a => a.Urgent);
    }

    [Fact]
    public void Each_thing_is_told_once_urgent_ones_at_once_and_nothing_while_quiet()
    {
        SweepAlert urgent = new("u", AlertKind.Diary, "Today: a clash", "", true), plain = new("p", AlertKind.Task, "1 task overdue", "", false);
        IReadOnlyList<SweepAlert> found = [urgent, plain];

        Assert.Equal([urgent], Sweeps.ToTell(found, [], sweeping: false, quiet: false));
        Assert.Equal([plain], Sweeps.ToTell(found, ["u"], sweeping: true, quiet: false));
        Assert.Empty(Sweeps.ToTell(found, ["u", "p"], sweeping: true, quiet: false));
        Assert.Empty(Sweeps.ToTell(found, [], sweeping: true, quiet: true));
    }

    [Fact]
    public void A_thing_no_longer_found_is_forgotten_so_it_is_told_again_if_it_comes_back()
    {
        SweepAlert plain = new("p", AlertKind.Task, "1 task overdue", "", false);
        Assert.Equal(["p"], Sweeps.Remember([plain], ["gone", "p"], []));
        Assert.Equal(["p"], Sweeps.Remember([plain], [], [plain]));
    }

    [Fact]
    public void Times_are_read_as_typed_and_shown_back_in_order()
    {
        Assert.Equal([new TimeOnly(7, 0), new TimeOnly(12, 30), new TimeOnly(16, 0)], Sweeps.ReadTimes("16:00, 7:00 12:30"));
        Assert.Null(Sweeps.ReadTimes("noon"));
        Assert.Equal("07:00, 12:00, 16:00", Sweeps.ShowTimes(Times.Times));
    }

    [Fact]
    public void Several_things_at_once_make_one_note()
    {
        var (title, text) = Sweeps.Note([new("a", AlertKind.Task, "2 tasks overdue", "", false), new("b", AlertKind.Receipt, "1 receipt to get in", "", false)]);
        Assert.Equal("The sweep found 2 things", title);
        Assert.Equal("2 tasks overdue. 1 receipt to get in.", text);
    }

    [Fact]
    public void Each_find_knows_where_it_opens()
    {
        Assert.Equal(new AlertLink(AlertKind.Trip, "trip-1", null), Sweeps.Link(new("trip:trip-1:No hotel|No train", AlertKind.Trip, "", "", false)));
        Assert.Equal(new AlertLink(AlertKind.Task, "t1", null), Sweeps.Link(new("tasks:t1,t2", AlertKind.Task, "", "", false)));
        Assert.Equal(new AlertLink(AlertKind.Waiting, "t3", null), Sweeps.Link(new("waiting:t3:1", AlertKind.Waiting, "", "", false)));
        Assert.Equal(new AlertLink(AlertKind.Diary, null, new DateOnly(2026, 12, 1)), Sweeps.Link(new("diary:Clash:2026-12-01:e1,e2", AlertKind.Diary, "", "", false)));
        Assert.Equal(new AlertLink(AlertKind.Budget, null, null), Sweeps.Link(new("budget::Travel:2026-11", AlertKind.Budget, "", "", false)));
        Assert.Equal(new AlertLink(AlertKind.Receipt, null, null), Sweeps.Link(new("receipts:2:2026-11-29", AlertKind.Receipt, "", "", false)));
    }

    [Fact]
    public void The_keys_the_sweep_makes_read_back_to_the_trip_and_the_task()
    {
        var now = DateTimeOffset.Now;
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var found = Sweeps.Check(new SweepFacts
        {
            Tasks = [new ProjectTask { Id = "late", ProjectId = "p", Title = "Book the venue", Due = today.AddDays(-2) }],
        }, now);
        Assert.Equal("late", Sweeps.Link(found.Single(a => a.Kind == AlertKind.Task)).Id);
    }

    [Fact]
    public void A_budget_run_over_this_month_is_found()
    {
        var now = DateTimeOffset.Now;
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var card = new Card("c", "Capital on Tap");
        var found = Sweeps.Check(new SweepFacts
        {
            Cards = new CardSettings { Cards = [card], Budgets = [new Budget("c", "Travel", 50m)] },
            Entries = [new MoneyEntry { Id = "e", Kind = EntryKind.Expense, Date = today, Amount = 80m, Party = "LNER", Category = "Travel", CardId = "c", Receipt = new EntryReceipt("r", 1) }],
        }, now);
        Assert.Contains(found, a => a.Kind == AlertKind.Budget && a.Title == "Over budget: Capital on Tap, Travel");
    }
}

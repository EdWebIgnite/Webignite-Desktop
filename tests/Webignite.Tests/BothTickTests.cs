using Webignite.Core.Calendar;
using Webignite.Core.Projects;
using Webignite.Core.Sync;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

/// <summary>Both-tick to-dos: in both lists, the maker ticks, the other confirms or sends back, and reminders till then.</summary>
public sealed class BothTickTests
{
    // Thursday 10 December 2026, 10:00 in Johannesburg.
    private static readonly DateTimeOffset Thursday = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);
    private static readonly DiarySettings Hours = new() { TheirZone = "Africa/Johannesburg", MyZone = "Africa/Johannesburg", WorkStart = new(8, 0), WorkEnd = new(17, 0) };

    private static string Name(string? id) => id switch { "eddie" => "Eddie", "jaco" => "Jaco", _ => "someone" };

    private static ProjectTask Made(int every = 30) =>
        BothTick.Make(new TaskItem { Id = "t", Title = "Send the logo files" }, "jaco", every, null, "both") with { Created = new Stamp("eddie", Thursday.AddHours(-2)) };

    [Fact]
    public void It_is_in_both_lists_and_checked_by_the_partner()
    {
        var task = Made();

        Assert.True(BothTick.Is(task));
        Assert.Null(task.AssignedTo);
        Assert.True(ProjectRules.IsMine(task, "eddie"));
        Assert.True(ProjectRules.IsMine(task, "jaco"));
        Assert.Equal("jaco", task.CheckBy);
        Assert.Contains("jaco", task.Followers);
    }

    [Fact]
    public void It_waits_on_the_maker_then_the_checker_then_nobody()
    {
        var open = Made();
        Assert.Equal((BothTickStage.Open, "eddie"), (BothTick.Stage(open), BothTick.WaitsOn(open)));

        var ticked = open with { Done = true };
        Assert.Equal((BothTickStage.ToCheck, "jaco"), (BothTick.Stage(ticked), BothTick.WaitsOn(ticked)));
        Assert.Single(BothTick.ToCheck([ticked], "jaco"));
        Assert.Single(BothTick.WaitingOnCheck([ticked], "eddie"));
        Assert.Empty(BothTick.ToCheck([ticked], "eddie"));

        var confirmed = BothTick.Confirm(ticked);
        Assert.Equal((BothTickStage.Finished, null), (BothTick.Stage(confirmed), BothTick.WaitsOn(confirmed)));
        Assert.Empty(BothTick.ToCheck([confirmed], "jaco"));
    }

    [Fact]
    public void Sent_back_it_is_open_for_the_maker_again_with_why()
    {
        var back = BothTick.SendBack(Made() with { Done = true }, "The PNGs are missing");

        Assert.Equal((BothTickStage.Open, "eddie"), (BothTick.Stage(back), BothTick.WaitsOn(back)));
        Assert.Equal("Jaco sent it back: The PNGs are missing", BothTick.Reminder(back, Name).Text);
        Assert.Equal("Sent back by Jaco: The PNGs are missing", BothTick.Line(back, "eddie", Name));
        Assert.Equal("Not done yet.", BothTick.SendBack(Made(), "  ").SentBack);
    }

    [Fact]
    public void Reminders_come_at_the_interval_to_whoever_it_waits_on()
    {
        var task = Made(every: 30);
        Dictionary<string, DateTimeOffset> said = [];

        Assert.Single(BothTick.Due([task], "eddie", Thursday, true, said));
        Assert.Empty(BothTick.Due([task], "jaco", Thursday, true, said));

        said[task.Id] = Thursday;
        Assert.Empty(BothTick.Due([task], "eddie", Thursday.AddMinutes(29), true, said));
        Assert.Single(BothTick.Due([task], "eddie", Thursday.AddMinutes(30), true, said));
        Assert.Empty(BothTick.Due([task], "eddie", Thursday.AddMinutes(30), inWorkingHours: false, said));

        var ticked = task with { Done = true };
        Assert.Empty(BothTick.Due([ticked], "eddie", Thursday.AddHours(1), true, said));
        Assert.Single(BothTick.Due([ticked], "jaco", Thursday.AddHours(1), true, said));
        Assert.Equal(("Eddie says it's done: Send the logo files", "Check it, then confirm it or send it back."), BothTick.Reminder(ticked, Name));
        Assert.Empty(BothTick.Due([BothTick.Confirm(ticked)], "jaco", Thursday.AddHours(2), true, said));
    }

    [Fact]
    public void Working_hours_are_weekdays_between_start_and_end()
    {
        Assert.True(BothTick.InWorkingHours(Hours, Thursday));
        Assert.False(BothTick.InWorkingHours(Hours, Thursday.AddHours(10)));
        Assert.False(BothTick.InWorkingHours(Hours, Thursday.AddDays(2)));
        Assert.False(BothTick.InWorkingHours(Hours, Thursday.AddHours(-3)));
    }

    [Fact]
    public void Being_checked_and_sent_back_reach_the_other_PC()
    {
        var mine = Made() with { Done = true };
        var stamped = ProjectRules.Stamped(null, mine, new Stamp("eddie", Thursday));
        var his = ProjectRules.Stamped(stamped, BothTick.Confirm(stamped), new Stamp("jaco", Thursday.AddMinutes(5)));

        Assert.True(RecordMerge.Merge(stamped, his).Checked);

        var back = ProjectRules.Stamped(stamped, BothTick.SendBack(stamped, "Not yet"), new Stamp("jaco", Thursday.AddMinutes(5)));
        var merged = RecordMerge.Merge(stamped, back);
        Assert.Equal(("Not yet", false), (merged.SentBack, merged.Done));
    }
}

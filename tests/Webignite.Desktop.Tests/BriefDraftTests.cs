using Webignite.Core.Overview;

namespace Webignite.Desktop.Tests;

/// <summary>Step 14: the daily summary and weekly agenda written from the demo.</summary>
public sealed class BriefDraftTests
{
    [Fact]
    public Task The_demo_s_summary_and_agenda_are_written_from_what_is_in_the_app() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, DateOnly.FromDateTime(DateTime.Today));
        var facts = BriefDrafts.Facts(demo);

        var (_, daily) = Briefs.Daily(facts, "Eddie");
        Assert.Contains("Needs a decision", daily, StringComparison.Ordinal);
        Assert.Contains("Approve the invoice for Pipeline Partners LLP", daily, StringComparison.Ordinal);

        var (_, weekly) = Briefs.Weekly(facts, "Eddie", BriefDrafts.NextCall(facts.Today));
        // The demo's companies bill in pounds, so what is owed is said in pounds.
        Assert.Contains("Owed to us: £", weekly, StringComparison.Ordinal);
        Assert.Contains("5. Waiting on others", weekly, StringComparison.Ordinal);
    });

    [Theory]
    [InlineData(2026, 11, 30, 30)] // a Monday: today
    [InlineData(2026, 12, 2, 7)]   // a Wednesday: next Monday
    public void The_weekly_call_is_the_next_monday(int y, int m, int d, int callDay) =>
        Assert.Equal(callDay, BriefDrafts.NextCall(new DateOnly(y, m, d)).Day);
}

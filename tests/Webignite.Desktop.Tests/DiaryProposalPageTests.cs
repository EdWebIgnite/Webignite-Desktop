using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 10: a change proposed on Overview is made only when clicked, and Undo puts it back.</summary>
public sealed class DiaryProposalPageTests
{
    [Fact]
    public Task Making_a_proposed_change_moves_the_meeting_and_undo_puts_it_back() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        var today = DateOnly.FromDateTime(DateTime.Today);
        DemoLoader.LoadIfEmpty(demo, today);
        var overview = new OverviewViewModel(demo);

        var row = overview.DiaryPart.Proposals.First();
        var before = demo.Store.ListEvents(today, today.AddDays(14)).Count;
        var flags = overview.DiaryPart.Flags.Count;
        await row.MakeCommand.ExecuteAsync(null);

        Assert.True(overview.DiaryPart.Flags.Count < flags);
        Assert.Equal(before, demo.Store.ListEvents(today, today.AddDays(14)).Count);
        Assert.True(demo.UndoLast());
        overview.DiaryPart.Refresh();
        Assert.Equal(flags, overview.DiaryPart.Flags.Count);
        overview.Dispose();
    });
}

using Webignite.Core.Assistants;
using Webignite.Core.Calendar;
using Webignite.Desktop.ViewModels;
using Webignite.Services;

namespace Webignite.Desktop.Tests;

/// <summary>Step 17: what an assistant prepared, confirmed or declined on Overview.</summary>
public sealed class ProposalsPageTests
{
    [Fact]
    public Task Confirm_adds_the_task_and_moves_the_meeting_and_decline_lets_it_go() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var today = DateOnly.FromDateTime(DateTime.Today);
        app.Store.SaveEvent(new CalendarEvent { Id = "m", Title = "Supplier", Date = today, Start = new(10, 0), End = new(10, 30) });
        var pa = new AssistantPa(app.Store);
        pa.ProposeTask("Order more printer ink", null);
        pa.ProposeMove("m", today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), "14:00", null, "Clash");
        pa.DraftChase("leah@greenway.example", "Signed lease", "Hi Leah,\n\nCould you send the signed lease?\n\nThanks", null);

        var overview = new OverviewViewModel(app.Services);
        Assert.Equal(3, overview.Proposals.Count);

        await overview.Proposals[0].ConfirmCommand.ExecuteAsync(null);
        Assert.Contains(app.Store.ListTasks(), t => t.Title == "Order more printer ink");

        await overview.Proposals[0].ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(new TimeOnly(14, 0), app.Store.ListEvents(today, today).Single(e => e.Id == "m").Start);

        overview.Proposals[0].DeclineCommand.Execute(null);
        Assert.False(overview.HasProposals);
        Assert.Empty(app.Services.Proposals.Waiting);

        // Undo puts the declined one back, on Overview straight away.
        Assert.True(app.Services.UndoLast());
        Assert.True(overview.HasProposals);
        Assert.Single(app.Services.Proposals.Waiting);
        overview.Dispose();
    });
}

using Webignite.Core.Calendar;
using Webignite.Core.Demo;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Overview for an assistant: the three headline cards, and every diary changed from the page.</summary>
public sealed class OverviewDiaryTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public Task With_the_demo_the_cards_count_diary_problems_late_receipts_and_decisions() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store); // shares the test's store, which the test app closes
        DemoLoader.LoadIfEmpty(demo, Today);

        var overview = new OverviewViewModel(demo);

        Assert.Equal("5", overview.DecisionsCard.Figure);
        overview.ToggleFigureCommand.Execute("Decisions");
        Assert.True(overview.DecisionsOpen && overview.HasFigureList);
        Assert.Equal(5, overview.FigureRows.Count);
        Assert.Equal(["Decided", "Not a decision", "No reply needed"], overview.FigureRows[0].Actions.Select(a => a.Label));
        overview.ToggleFigureCommand.Execute("Decisions");
        Assert.False(overview.HasFigureList);
        Assert.Empty(overview.FigureRows);
        Assert.True(overview.DiaryPart.HasCalendars && overview.DiaryPart.Days.Count > 0);
        Assert.Contains(overview.DiaryPart.Days[0].Rows, r => r.HasProblems && r.Time.Contains("UK", StringComparison.Ordinal));
        overview.Dispose();
    });

    [Fact]
    public Task No_reply_needed_takes_a_mail_out_of_Needs_a_decision_and_Undo_puts_it_back() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, Today);
        Action? undo = null;
        demo.ShowNote = (_, _, action) => undo = action;
        var overview = new OverviewViewModel(demo);
        overview.ToggleFigureCommand.Execute("Decisions");
        var title = overview.FigureRows[0].Title;

        await overview.FigureRows[0].Actions.Single(a => a.Label == "No reply needed").RunCommand.ExecuteAsync(null);

        Assert.Equal("4", overview.DecisionsCard.Figure);
        Assert.DoesNotContain(overview.FigureRows, r => r.Title == title);
        Assert.NotNull(undo);
        undo!();
        for (var i = 0; i < 20 && overview.FigureRows.All(r => r.Title != title); i++)
            await Task.Delay(25);
        Assert.Equal("5", overview.DecisionsCard.Figure);
        Assert.Contains(overview.FigureRows, r => r.Title == title);
        overview.Dispose();
    });

    [Fact]
    public Task An_appointment_is_added_changed_and_taken_out_from_Overview_with_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Diaries = DemoData.DiarySetup;
        Action? undo = null;
        app.Services.ShowNote = (_, _, action) => undo = action;
        var part = new OverviewDiaryPart(app.Services, () => { });
        part.Refresh();

        part.AddCommand.Execute(null);
        var editor = part.Editor!;
        editor.Calendar = editor.Calendars.Single(c => c.Key == "alex");
        editor.Title = "Call with the accountant";
        editor.Start = "14:30";
        editor.Minutes = "30";
        editor.Where = "Zoom";
        editor.Who = "Hannah Lowe, Alex Mercer";
        editor.SaveCommand.Execute(null);

        var saved = Assert.Single(app.Store.ListEvents(Today, Today));
        Assert.Equal(("alex", new TimeOnly(14, 30), new TimeOnly(15, 0)), (saved.Calendar, saved.Start, saved.End));
        Assert.Equal(["Hannah Lowe", "Alex Mercer"], saved.Attendees);
        Assert.Null(part.Editor);
        Assert.Contains(part.Flags, f => f.Kind == DiaryFlagKind.NoJoinLink);

        part.Days[0].Rows[0].EditCommand.Execute(null);
        part.Editor!.Link = "https://zoom.us/j/123";
        part.Editor.SaveCommand.Execute(null);
        Assert.Equal("https://zoom.us/j/123", app.Store.ListEvents(Today, Today).Single().JoinLink);
        Assert.DoesNotContain(part.Flags, f => f.Kind == DiaryFlagKind.NoJoinLink);
        // A change can be undone, back to how it was.
        undo!();
        Assert.Null(app.Store.ListEvents(Today, Today).Single().JoinLink);

        part.Days[0].Rows[0].EditCommand.Execute(null);
        part.Editor!.RemoveCommand.Execute(null);
        Assert.Empty(app.Store.ListEvents(Today, Today));
        undo!();
        Assert.Single(app.Store.ListEvents(Today, Today));
    });

    [Fact]
    public Task A_start_that_isnt_a_time_is_refused_with_a_reason() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Diaries = DemoData.DiarySetup;
        var part = new OverviewDiaryPart(app.Services, () => { });
        part.AddCommand.Execute(null);
        part.Editor!.Title = "Something";
        part.Editor.Start = "half past";
        part.Editor.SaveCommand.Execute(null);

        Assert.Equal("Write the start like 14:30, or leave it empty for all day.", part.Editor.Message);
        Assert.Empty(app.Store.ListEvents(Today, Today));
    });
}

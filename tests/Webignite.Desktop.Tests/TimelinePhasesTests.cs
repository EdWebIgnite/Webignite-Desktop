using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The Timeline for a long project: phases that fold, milestones as diamonds, and the zoom, kept per project.</summary>
public sealed class TimelinePhasesTests
{
    private static (ProjectsViewModel Page, Project Project) Programme(TestApp app)
    {
        var template = BuiltInTemplates.Find("builtin-client-programme")!.Template;
        var project = app.Services.Projects.AddFromTemplate(template, "Programme", DateOnly.FromDateTime(DateTime.Today));
        var page = new ProjectsViewModel(app.Services);
        page.OpenTaskById(app.Services.Projects.AllTasks(project.Id)[0].Id);
        page.CloseTaskCommand.Execute(null);
        page.TimelineViewCommand.Execute(null);
        return (page, project);
    }

    [Fact]
    public Task Phases_fold_to_one_bar_with_their_milestones_and_stay_folded() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, _) = Programme(app);
        var part = page.TimelinePart;
        Assert.Equal(["Set up", "Find out", "Plan", "Deliver", "Hand over", "Look back"], part.TimelineLanes.Select(l => l.Title));
        var deliver = part.TimelineLanes[3];
        Assert.Equal("0 of 6 done", deliver.Count);
        Assert.Equal(6, deliver.Bars.Count);
        Assert.Equal(3, deliver.Bars.Count(b => b.IsMilestone));

        deliver.FoldCommand.Execute(null);
        deliver = part.TimelineLanes[3];
        Assert.True(deliver.IsFolded);
        Assert.Empty(deliver.Bars);
        Assert.Equal(3, deliver.Milestones.Count);
        Assert.Equal(4, part.TimelineLanes[0].Bars.Count);

        Assert.Equal("Fold all phases", part.FoldAllText);
        part.FoldAllCommand.Execute(null);
        Assert.All(part.TimelineLanes, l => Assert.True(l.IsFolded));
        Assert.Equal("Open all phases", part.FoldAllText);
        part.FoldAllCommand.Execute(null);
        Assert.All(part.TimelineLanes, l => Assert.False(l.IsFolded));
    });

    [Fact]
    public Task The_zoom_is_kept_for_the_project_and_switching_the_feature_off_shows_days_again() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, project) = Programme(app);
        var part = page.TimelinePart;
        var wide = part.TimelineWidth;
        part.ZoomToCommand.Execute(TimelineZoom.Quarters);
        Assert.True(part.TimelineWidth < wide / 5);
        Assert.Equal(TimelineZoom.Quarters, app.Services.Settings.ProjectLayouts[project.Id].Zoom);
        Assert.Equal(6, part.TimelineLanes.SelectMany(l => l.Bars).Count(b => b.Row.Title.EndsWith("the client", StringComparison.Ordinal) && b.IsMilestone) + 3);

        app.Services.Settings.Features = app.Services.Settings.Features.With(Feature.TimelinePhases, false);
        page.ShowTasks();
        Assert.Equal(wide, part.TimelineWidth);
        Assert.All(part.TimelineLanes, l => Assert.False(l.HasPhase));
        Assert.DoesNotContain(part.TimelineLanes.SelectMany(l => l.Bars), b => b.IsMilestone);
        Assert.Equal(TimelineZoom.Quarters, app.Services.Settings.ProjectLayouts[project.Id].Zoom);
    });

    [Fact]
    public Task A_bar_dragged_in_months_moves_by_the_days_under_the_pointer() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, project) = Programme(app);
        page.TimelinePart.ZoomToCommand.Execute(TimelineZoom.Months);
        var window = new Window { Width = 1700, Height = 1400, Content = new ProjectsView { DataContext = page } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        ProjectTask Survey() => app.Services.Projects.AllTasks(project.Id).Single(t => t.Title == "Survey");
        var before = Survey();
        var bar = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("timelinebar") && b.DataContext is TimelineBarRow { Title: "Survey" } && b.IsEffectivelyVisible);
        var at = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, bar.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseMove(at + new Point(21, 0), RawInputModifiers.LeftMouseButton);
        window.MouseUp(at + new Point(21, 0), MouseButton.Left);
        Assert.Equal(before.Due!.Value.AddDays(3), Survey().Due);
        Assert.Equal(before.Start!.Value.AddDays(3), Survey().Start);
        window.Close();
    });
}

using Avalonia.Controls;
using Avalonia.VisualTree;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>A task waiting on one in another project: found by typing, shown with its project, and opened from the timeline's marker.</summary>
public sealed class ProjectLinksTests
{
    private static ProjectTask Add(TestApp app, Project project, string title, int dueIn) => app.Services.Projects.AddTask(new ProjectTask
    {
        Id = ProjectRules.NewId(), ProjectId = project.Id, Title = title, Due = DateOnly.FromDateTime(DateTime.Today.AddDays(dueIn)),
    }).Saved!;

    private static Project AddProject(TestApp app, string name, bool shared = false) => app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = name, Shared = shared }).Saved!;

    [Fact]
    public Task A_task_in_another_project_is_found_waited_on_and_opened_from_the_timeline() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var site = AddProject(app, "Website");
        var brochure = AddProject(app, "Brochure");
        var build = Add(app, site, "Build pages", 6);
        Add(app, site, "Wireframes", 2);
        var copy = Add(app, brochure, "Copy", 3);
        var page = new ProjectsViewModel(app.Services);
        page.OpenTaskById(build.Id);
        var detail = page.Detail!;
        detail.FindDependencies();
        Assert.Equal([("Wireframes", ""), ("Copy", "Brochure")], detail.DependencyChoices.Select(c => (c.Title, c.Project)));
        var first = new Window { Width = 1500, Height = 1200, Content = new ProjectsView { DataContext = page } };
        first.Show();
        first.UpdateLayout();
        var add = first.GetVisualDescendants().OfType<Button>().Single(b => b.Flyout is Flyout { Content: DockPanel } && b.IsEffectivelyVisible && ToolTip.GetTip(b) is "Pick a task that has to be done first");
        add.Flyout!.ShowAt(add);
        var list = (DockPanel)((Flyout)add.Flyout).Content!;
        list.Children.OfType<TextBox>().Single().Text = "broch";
        Assert.Equal("Copy", Assert.Single(detail.DependencyChoices).Title);
        list.UpdateLayout();
        list.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is DependencyChoice).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.False(add.Flyout.IsOpen);
        first.Close();
        Assert.Equal("Copy (Brochure)", Assert.Single(detail.WaitingOn).Title);
        Assert.Equal("Copy (Brochure)", page.Rows.OfType<TaskRow>().Single(r => r.Title == "Build pages").WaitingTip);

        page.TimelineViewCommand.Execute(null);
        var bar = page.TimelinePart.TimelineLanes.SelectMany(l => l.Bars).Single(b => b.Title == "Build pages");
        Assert.Equal("Waits on Copy (Brochure)", bar.ElsewhereText);
        var window = new Window { Width = 1500, Height = 800, Content = new ProjectsView { DataContext = page } };
        window.Show();
        window.UpdateLayout();
        var marker = Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => b is { DataContext: TimelineBarRow { HasElsewhere: true }, IsEffectivelyVisible: true });
        marker.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(("Copy", brochure.Id), (page.Detail!.Task.Title, page.Detail.Task.ProjectId));
        Assert.Equal("Holding up: Build pages (Website)", page.Detail.BlockingText);
        window.Close();

        // Switched off, only its own project's tasks are offered and the link is out of sight, but kept.
        app.Services.Settings.Features = app.Services.Settings.Features.With(Feature.ProjectLinks, false);
        page.OpenTaskById(build.Id);
        page.Detail!.FindDependencies();
        Assert.Empty(page.Detail.WaitingOn);
        Assert.Equal(["Wireframes"], page.Detail.DependencyChoices.Select(c => c.Title));
        Assert.Equal([copy.Id], app.Services.Projects.GetTask(build.Id)!.BlockedBy);
    });
}

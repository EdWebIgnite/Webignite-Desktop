using System.ComponentModel;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// Planner's list on the menus: each running project by name under Projects, and the templates, each opening that
// part of the Projects page. My tasks are My day, a Planner page of their own (Page.Home). The entry for what the page shows is the one marked.
public partial class MainViewModel
{
    private readonly SectionLink plannerSection = new("planner", "Planner", "Planner");

    /// <summary>Planner's entry on the menus, for its count on the dock.</summary>
    public SectionLink PlannerSection => plannerSection;

    private readonly ProjectLink allLink = new(ProjectLinkKind.All, null, "All projects", "Projects");
    private readonly ProjectLink templatesLink = new(ProjectLinkKind.Templates, null, "Templates", "Clipboard");
    private readonly Dictionary<string, ProjectLink> projectLinks = [];
    private ProjectsViewModel? watchedProjects;

    /// <summary>Lists the running projects under Projects on the menus, keeping the entries already there.</summary>
    private void ListProjects()
    {
        var running = SidebarProjects();
        var links = new List<ProjectLink>();
        foreach (var project in running)
        {
            if (!projectLinks.TryGetValue(project.Id, out var link))
                projectLinks[project.Id] = link = new ProjectLink(ProjectLinkKind.Project, project.Id, project.Name, "");
            link.Title = project.Name;
            link.TileColour = ProjectLooks.ColourOf(project);
            link.TileIcon = ProjectLooks.IconOf(project);
            links.Add(link);
        }
        foreach (var gone in projectLinks.Keys.Except(running.Select(p => p.Id)).ToList())
            projectLinks.Remove(gone);
        // All projects first, while it's switched on (Settings, Features).
        Sidebar.ShowLinks(Page.Projects, [], services.Settings.Features.Has(Webignite.Core.Layout.Feature.ProjectGlance) ? [allLink, .. links, templatesLink] : [.. links, templatesLink]);
        OnPropertyChanged(nameof(SelectedNav));
    }

    private IReadOnlyList<Project> SidebarProjects() =>
        ProjectLooks.SidebarOrder(ProjectRules.Listed(services.Projects.Projects(), showDone: false));

    /// <summary>The menu entry for what the Projects page on screen shows, if it is one of the links.</summary>
    private ProjectLink? ShownProjectLink()
    {
        if (Selected?.Key != Page.Projects || Current?.Page is not ProjectsViewModel { Showing: { } showing })
            return null;
        var link = showing switch
        {
            ProjectsViewModel.ShowingTemplates => templatesLink,
            ProjectsViewModel.ShowingAll => allLink,
            _ => projectLinks.GetValueOrDefault(showing),
        };
        // Under a heading folded on the side menu it isn't there to mark, so Projects is.
        var listed = MenuPart.IsSidebarMenu ? Sidebar.PlannerShown : Sidebar.PlannerItems;
        return link is not null && listed.Contains(link) ? link : null;
    }

    private void OpenProjectLink(ProjectLink link)
    {
        Selected = this[Page.Projects];
        if (Current.Page is not ProjectsViewModel projects)
            return;
        switch (link.Kind)
        {
            case ProjectLinkKind.MyTasks:
                Selected = this[Page.Home];
                break;
            case ProjectLinkKind.Templates:
                projects.ShowTemplates();
                break;
            case ProjectLinkKind.All:
                projects.ShowAll();
                break;
            default:
                projects.OpenProject(link.Id!);
                break;
        }
    }

    /// <summary>Follows what the Projects page on screen shows, to mark its entry; called whenever the page changes.</summary>
    private void WatchProjects(PageHost host)
    {
        if (watchedProjects is not null)
            watchedProjects.PropertyChanged -= ProjectsShowingChanged;
        watchedProjects = host.Module.Key == Page.Projects ? host.Page as ProjectsViewModel : null;
        if (watchedProjects is not null)
            watchedProjects.PropertyChanged += ProjectsShowingChanged;
    }

    private void ProjectsShowingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectsViewModel.Showing))
            OnPropertyChanged(nameof(SelectedNav));
    }
}

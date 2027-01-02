using System.ComponentModel;

namespace Webignite.Desktop.ViewModels;

// My pages on the menus: each page the person made, by name, and an entry to make a new one. The entry for
// the page on screen is the one marked.
public partial class MainViewModel
{
    private readonly MyPageLink newPageLink = new(null, "New page", "Plus");
    private readonly Dictionary<string, MyPageLink> myPageLinks = [];
    private MyPagesViewModel? watchedMyPages;

    private readonly Dictionary<string, MyPageGroupLink> myPageGroups = [];
    private int? myPagesListed;

    /// <summary>
    /// Lists the person's pages under My pages on the menus, keeping the entries already there: first the pages
    /// for no client or project, then each client and project that has pages, as a heading with its pages under it.
    /// </summary>
    private void ListMyPages()
    {
        var pages = services.Settings.MyPages;
        // A page the person has just made goes on the menus, even when My pages was left on its area's page.
        if (myPagesListed is { } before && pages.Count > before)
            Sidebar.ShowOnMenus(SidebarViewModel.KeyOf(Page.MyPages), true);
        myPagesListed = pages.Count;
        var links = new List<SubLink>();
        var groupsSeen = new HashSet<string>();
        var anyGrouped = pages.Any(p => p.ClientId is not null || p.ProjectId is not null);
        var groups = anyGrouped
            ? Webignite.Core.Layout.MyPages.Grouped(pages, id => services.Clients.Get(id)?.Name, id => services.Projects.Get(id)?.Name)
            : [new Webignite.Core.Layout.PageGroup(Webignite.Core.Layout.PageGroupKind.None, null, "", pages)];
        foreach (var group in groups)
        {
            if (group.Kind != Webignite.Core.Layout.PageGroupKind.None)
            {
                var key = $"{group.Kind}:{group.Id}";
                groupsSeen.Add(key);
                if (!myPageGroups.TryGetValue(key, out var heading))
                    myPageGroups[key] = heading = new MyPageGroupLink(group.Kind, group.Id!, group.Name);
                heading.Title = group.Name;
                links.Add(heading);
            }
            foreach (var page in group.Pages)
            {
                if (!myPageLinks.TryGetValue(page.Id, out var link))
                    myPageLinks[page.Id] = link = new MyPageLink(page.Id, page.Name, "");
                link.Title = page.Name;
                links.Add(link);
            }
        }
        foreach (var gone in myPageLinks.Keys.Except(pages.Select(p => p.Id)).ToList())
            myPageLinks.Remove(gone);
        foreach (var gone in myPageGroups.Keys.Where(k => !groupsSeen.Contains(k)).ToList())
            myPageGroups.Remove(gone);
        links.Add(newPageLink);
        Sidebar.ShowLinks(Page.MyPages, [], links);
        OnPropertyChanged(nameof(SelectedNav));
    }

    // A client's or project's heading among My pages: opens the client or the project.
    private void OpenMyPageGroup(MyPageGroupLink group)
    {
        if (group.Kind == Webignite.Core.Layout.PageGroupKind.Client && services.Clients.Get(group.Id!) is { } client)
            services.Go.Client(client);
        else if (group.Kind == Webignite.Core.Layout.PageGroupKind.Project)
            services.Go.Project(group.Id!);
    }

    /// <summary>The menu entry for the page of the person's own on screen, if there is one.</summary>
    private MyPageLink? ShownMyPageLink()
    {
        if (Selected?.Key != Page.MyPages || Current?.Page is not MyPagesViewModel { Showing: { } showing })
            return null;
        var link = myPageLinks.GetValueOrDefault(showing);
        return link is not null && Sidebar.Items.Contains(link) ? link : null;
    }

    private void OpenMyPageLink(MyPageLink link) => OpenMyPage(link.Id);

    /// <summary>Follows which page the My pages page on screen shows, to mark its entry.</summary>
    private void WatchMyPages(PageHost host)
    {
        if (watchedMyPages is not null)
            watchedMyPages.PropertyChanged -= MyPagesShowingChanged;
        watchedMyPages = host.Module.Key == Page.MyPages ? host.Page as MyPagesViewModel : null;
        if (watchedMyPages is not null)
            watchedMyPages.PropertyChanged += MyPagesShowingChanged;
    }

    private void MyPagesShowingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MyPagesViewModel.Showing))
            OnPropertyChanged(nameof(SelectedNav));
    }
}

// My pages on the bar along the top, now there is no sidebar: each page the person made, those for a client or a project
// under its name. Made each time it opens, so it is as the pages are now.
public partial class MainViewModel
{
    /// <summary>The list My pages opens, made for <paramref name="close"/> to be called once something in it is picked.</summary>
    public MyPagesMenu MyPagesMenu(Action close)
    {
        var showing = Selected?.Key == Page.MyPages ? (Current?.Page as MyPagesViewModel)?.Showing : null;
        var rows = new List<object>();
        foreach (var group in Webignite.Core.Layout.MyPages.Grouped(services.Settings.MyPages, id => services.Clients.Get(id)?.Name, id => services.Projects.Get(id)?.Name))
        {
            if (group.Kind != Webignite.Core.Layout.PageGroupKind.None)
                rows.Add(group.Name);
            foreach (var page in group.Pages)
                rows.Add(new DrawerItem(page.Name, "Tiles", () => OpenMyPage(page.Id), close) { IsCurrent = page.Id == showing });
        }
        return new MyPagesMenu(rows, new DrawerItem("New page", "Plus", () => OpenMyPage(null), close));
    }

    /// <summary>Opens one of the person's pages, or a new one when the id is null.</summary>
    public void OpenMyPage(string? id)
    {
        Selected = this[Page.MyPages];
        if (Current.Page is not MyPagesViewModel pages)
            return;
        if (id is null)
            pages.NewPage();
        else
            pages.OpenPage(id);
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenSettings() => GoTo(Page.Settings);
}

/// <summary>The list My pages on the top bar opens: the pages, with a client's or project's name as a heading over its own, and a new one.</summary>
public sealed record MyPagesMenu(IReadOnlyList<object> Rows, DrawerItem New);

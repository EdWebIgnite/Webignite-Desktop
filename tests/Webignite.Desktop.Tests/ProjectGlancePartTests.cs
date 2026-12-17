using Webignite.Core.Clients;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>All projects at a glance on the Projects page: the table, its sorting and filters, and its switch.</summary>
public sealed class ProjectGlancePartTests
{
    private static (Project Site, Project Shop) Setup(TestApp app)
    {
        var services = app.Services;
        var acme = services.Clients.Add("Acme");
        var bramble = services.Clients.Add("Bramble");
        var peter = services.Contacts.Save(new Person { Id = Person.NewId(), Name = "Peter Ashby", ClientId = acme.Id }).Saved!;
        var site = services.Projects.Add(new Project
        {
            Id = ProjectRules.NewId(), Name = "New website", ClientId = acme.Id,
            People = [new ProjectPerson { Id = ProjectPeople.NewId(), ContactId = peter.Id, Role = "Decision maker" }],
        }).Saved!;
        var shop = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Online shop", ClientId = bramble.Id }).Saved!;
        services.Projects.PostStatus(shop.Id, ProjectHealth.OffTrack, "Waiting on stock photos");
        var today = DateOnly.FromDateTime(DateTime.Today);
        services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = shop.Id, Title = "Product pages", Due = today.AddDays(-2) });
        services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = site.Id, Title = "Launch", Due = today.AddDays(5), Milestone = true });
        return (site, shop);
    }

    private static string[] Names(ProjectGlancePart part) => [.. part.Groups.SelectMany(g => g.Items).Select(i => i.Name)];

    [Fact]
    public Task The_table_shows_while_nothing_is_open_and_sorts_by_a_heading() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (site, _) = Setup(app);
        var page = new ProjectsViewModel(app.Services);
        var part = page.GlancePart;

        Assert.True(part.Shows);
        Assert.False(part.ShowsPick);
        Assert.Equal(ProjectsViewModel.ShowingAll, page.Showing);
        // Worst first: the shop is off track.
        Assert.Equal(["Online shop", "New website"], Names(part));
        Assert.True(part.StatusHead.IsUp);
        var shop = part.Groups[0].Items[0];
        Assert.Equal(("Bramble", "Off track", "0 of 1", "1"), (shop.Client, shop.StatusText, shop.Progress, shop.OverdueText));
        var website = part.Groups[0].Items[1];
        Assert.Equal("Launch", website.Milestone);
        // Who's on it: whoever made it, then the client's people.
        Assert.Equal([app.Services.Me().Name, "Peter Ashby"], website.Faces);

        part.NameHead.SortCommand.Execute(null);
        Assert.Equal(["New website", "Online shop"], Names(part));
        part.NameHead.SortCommand.Execute(null);
        Assert.True(part.NameHead.IsDown);
        Assert.Equal(["Online shop", "New website"], Names(part));
        Assert.Equal(GlanceSort.Name, app.Services.Settings.ProjectGlanceView.Sort);

        part.OpenCommand.Execute(website);
        Assert.False(part.Shows);
        Assert.Equal(site.Id, page.Showing);
        part.ShowAllCommand.Execute(null);
        Assert.True(part.Shows);
    });

    [Fact]
    public Task Filters_are_kept_on_this_pc_and_cleared_in_one_go() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Setup(app);
        var part = new ProjectsViewModel(app.Services).GlancePart;

        part.Client = part.ClientChoices.Single(c => c.Label == "Acme");
        Assert.Equal(["New website"], Names(part));
        Assert.Equal("1 of 2 projects", part.CountLine);
        Assert.True(part.IsFiltered);

        // A new page picks up where this one was left.
        var again = new ProjectsViewModel(app.Services).GlancePart;
        Assert.Equal("Acme", again.Client?.Label);
        again.OverdueOnly = true;
        Assert.True(again.NoMatches);

        again.ClearFiltersCommand.Execute(null);
        Assert.Equal(2, Names(again).Length);
        Assert.False(again.IsFiltered);

        again.Group = again.GroupChoices.Single(g => g.Value == GlanceGroup.Client);
        Assert.Equal(["Acme", "Bramble"], again.Groups.Select(g => g.Title));
    });

    [Fact]
    public Task Switched_off_the_page_says_pick_a_project_and_the_clients_people_leave_with_their_switch() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Setup(app);
        var settings = app.Services.Settings;

        settings.Features = settings.Features.With(Feature.ProjectPeople, false);
        var part = new ProjectsViewModel(app.Services).GlancePart;
        Assert.Equal([app.Services.Me().Name], part.Groups[0].Items.Single(i => i.Name == "New website").Faces);

        settings.Features = settings.Features.With(Feature.ProjectGlance, false);
        var page = new ProjectsViewModel(app.Services);
        Assert.False(page.GlancePart.Shows);
        Assert.True(page.GlancePart.ShowsPick);
        Assert.Empty(page.GlancePart.Groups);
        Assert.Null(page.Showing);
    });
}

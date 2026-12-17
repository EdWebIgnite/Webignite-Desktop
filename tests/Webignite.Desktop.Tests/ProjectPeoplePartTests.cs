using Webignite.Core.Clients;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The People section on a project's Overview: the client's people, their roles and who gets updates.</summary>
public sealed class ProjectPeoplePartTests
{
    private static (ProjectsViewModel Page, Project Project, Person Thandi, Person Pieter) Setup(TestApp app)
    {
        var services = app.Services;
        var client = services.Clients.Add("Example Co");
        var thandi = services.Contacts.Save(new Person { Id = Person.NewId(), Name = "Thandi Nkosi", ClientId = client.Id, Emails = [new ContactWay("Work", "thandi@example.com")] }).Saved!;
        var pieter = services.Contacts.Save(new Person { Id = Person.NewId(), Name = "Pieter Botha", Role = "Accounts", Emails = [new ContactWay("Work", "pieter@example.com")] }).Saved!;
        var project = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Strategy review", ClientId = client.Id, People = ProjectPeople.Slots(["Finance"]) }).Saved!;
        var page = new ProjectsViewModel(services);
        page.OpenProject(project.Id);
        page.OverviewViewCommand.Execute(null);
        return (page, project, thandi, pieter);
    }

    [Fact]
    public Task Someone_is_added_with_a_role_and_mail_goes_to_whoever_gets_updates() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, project, thandi, _) = Setup(app);
        var part = page.PeoplePart;

        Assert.True(part.Shows);
        var waiting = Assert.Single(part.People);
        Assert.True(waiting.IsWaiting);

        part.StartAddCommand.Execute(null);
        // The client's people come first.
        Assert.Equal("Thandi Nkosi", part.PersonChoices[0]);
        Assert.Contains("Accounts", part.RoleChoices);
        part.NewPerson = "Thandi Nkosi";
        part.NewRole = "Decision maker";
        part.AddCommand.Execute(null);

        Assert.False(part.IsAdding);
        Assert.Equal(["Finance", "Decision maker"], part.People.Select(p => p.Role));
        Assert.Equal("Updates go to Thandi Nkosi.", part.UpdatesLine);
        Assert.Equal(("thandi@example.com", (string?)null), app.Services.Contacts.SendTo(app.Services.Projects.Get(project.Id)!, ownPeople: true));
    });

    [Fact]
    public Task A_waiting_role_is_filled_and_someone_taken_off_comes_back_with_undo() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, project, _, pieter) = Setup(app);
        var part = page.PeoplePart;

        part.People[0].FillCommand.Execute(null);
        Assert.Equal("Finance", part.NewRole);
        part.NewPerson = "Pieter Botha";
        part.NewGetsUpdates = false;
        part.AddCommand.Execute(null);

        var row = Assert.Single(part.People);
        Assert.Equal(("Pieter Botha", "Finance", false), (row.Name, row.Role, row.GetsUpdates));
        Assert.Equal(pieter.Id, app.Services.Projects.Get(project.Id)!.People.Single().ContactId);

        row.RemoveCommand.Execute(null);
        Assert.Empty(part.People);
        Assert.True(app.Services.UndoLast());
        page.OpenProject(project.Id);
        Assert.Equal("Pieter Botha", Assert.Single(page.PeoplePart.People).Name);
    });

    [Fact]
    public Task Someone_new_is_added_to_contacts_under_the_client_and_to_the_project() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, project, _, _) = Setup(app);
        var part = page.PeoplePart;
        part.StartAddCommand.Execute(null);
        part.NewPerson = "Thandi Nkosi";
        Assert.False(part.IsNewContact);
        part.NewPerson = "Sipho Mokoena";
        Assert.True(part.IsNewContact);
        Assert.Equal("Add to Contacts and the project", part.AddText);
        part.NewEmail = "sipho@example.com";
        part.NewRole = "Day-to-day contact";
        part.AddCommand.Execute(null);

        var sipho = Assert.Single(app.Services.Contacts.List(), c => c.Name == "Sipho Mokoena");
        Assert.Equal((project.ClientId, "sipho@example.com"), (sipho.ClientId, sipho.Email));
        Assert.Equal(("Sipho Mokoena", "Day-to-day contact"), (part.People[^1].Name, part.People[^1].Role));
        Assert.False(part.IsAdding);
    });

    [Fact]
    public Task Nothing_typed_adds_nobody() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, _, _, _) = Setup(app);
        page.PeoplePart.StartAddCommand.Execute(null);
        page.PeoplePart.AddCommand.Execute(null);

        Assert.True(page.PeoplePart.IsAdding);
        Assert.Contains("Contacts", page.Message);
        Assert.Single(page.PeoplePart.People);
    });

    [Fact]
    public Task Switched_off_the_section_is_hidden_and_the_people_are_kept() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, project, _, _) = Setup(app);
        app.Services.Settings.Features = app.Services.Settings.Features.With(Feature.ProjectPeople, on: false);
        page.OpenProject(project.Id);

        Assert.False(page.PeoplePart.Shows);
        Assert.Empty(page.PeoplePart.People);
        Assert.Single(app.Services.Projects.Get(project.Id)!.People);
    });
}

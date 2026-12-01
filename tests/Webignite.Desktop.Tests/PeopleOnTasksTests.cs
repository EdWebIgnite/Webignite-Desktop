using Webignite.Core.People;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>Step 5: a task is for a person and belongs to a company; My day can show one person's or one company's.</summary>
public sealed class PeopleOnTasksTests
{
    private static void SetUp(TestApp app)
    {
        app.Services.ShowNote = (_, _, _) => { };
        app.Services.Settings.Team = app.Services.Team() with { People = [new("sam", "Sam", "blue"), new("alex", "Alex", "green")] };
        app.Services.Settings.Companies = new CompanySettings { Companies = [new("studio", "Mercer Studio Ltd", "purple"), new("homes", "Thornbury Homes Ltd", "orange")] };
    }

    [Fact]
    public Task The_add_box_fills_who_and_which_company_and_My_day_filters_by_them() => Ui.Run(() =>
    {
        using var app = new TestApp();
        SetUp(app);
        var errands = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Errands" }).Saved!;
        using var page = new ProjectsViewModel(app.Services, myDay: true);

        page.MyTodosPart.NewTodo = "Book the train tomorrow @Sam #Errands";
        page.MyTodosPart.AddTodoCommand.Execute(null);
        page.MyTodosPart.NewTodo = "Answer the kitchen query tomorrow @Alex #Thornbury #Errands";
        page.MyTodosPart.AddTodoCommand.Execute(null);

        var tasks = app.Services.Projects.AllTasks(errands.Id);
        Assert.Equal("sam", tasks.Single(t => t.Title == "Book the train").For);
        var kitchen = tasks.Single(t => t.Title == "Answer the kitchen query");
        Assert.Equal(("alex", "homes"), (kitchen.For, kitchen.CompanyId));

        page.FilterFor = page.ForFilters.Single(f => f.Label == "Sam");
        var shown = page.MyRows.OfType<TaskRow>().Select(r => r.Task.Title).ToList();
        Assert.Equal(["Book the train"], shown);
        Assert.Equal(("Sam", "blue"), (page.MyRows.OfType<TaskRow>().Single().ForName, page.MyRows.OfType<TaskRow>().Single().ForColour));

        page.FilterFor = page.ForFilters[0];
        page.FilterCompany = page.CompanyFilters.Single(f => f.Label == "Thornbury Homes Ltd");
        Assert.Equal(["Answer the kitchen query"], page.MyRows.OfType<TaskRow>().Select(r => r.Task.Title));
    });

    [Fact]
    public Task People_and_companies_are_added_renamed_and_taken_off_with_undo_in_Settings() => Ui.Run(() =>
    {
        using var app = new TestApp();
        Action? undo = null;
        app.Services.ShowNote = (_, _, action) => undo = action;
        var people = new SettingsPeopleViewModel(app.Services);

        people.NewPerson = "Sam";
        people.AddPersonCommand.Execute(null);
        people.NewPerson = "Ruby";
        people.AddPersonCommand.Execute(null);
        people.NewCompany = "Mercer Studio Ltd";
        people.AddCompanyCommand.Execute(null);
        people.People[1].Family = true;
        people.Companies[0].Name = "Mercer Studio";

        Assert.Equal([("sam", "blue"), ("ruby", "green")], app.Services.Team().People.Select(p => (p.Id, p.Colour)));
        Assert.True(app.Services.Team().People[1].Family);
        Assert.Equal("Mercer Studio", app.Services.Settings.Companies.Companies.Single().Name);

        people.People[0].RemoveCommand.Execute(null);
        Assert.Equal(["Ruby"], app.Services.Team().People.Select(p => p.Name));
        undo!();
        Assert.Contains(app.Services.Team().People, p => p.Name == "Sam");
    });
}

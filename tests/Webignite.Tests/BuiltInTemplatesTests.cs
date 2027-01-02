using Webignite.Core.Projects;

namespace Webignite.Tests;

/// <summary>The templates that come with the app, for the gallery.</summary>
public sealed class BuiltInTemplatesTests
{
    [Fact]
    public void Every_template_is_whole_and_files_its_tasks_under_its_own_headings()
    {
        Assert.Equal(20, BuiltInTemplates.All.Count);
        Assert.Equal(BuiltInTemplates.Websites, BuiltInTemplates.Categories[0]); // the website boards first, the business's own work
        Assert.Equal(BuiltInTemplates.All.Count, BuiltInTemplates.All.Select(t => t.Id).Distinct().Count());
        foreach (var template in BuiltInTemplates.All)
        {
            Assert.NotEmpty(template.Template.Headings);
            Assert.NotEmpty(template.Template.Tasks);
            Assert.All(template.Template.Tasks, t => Assert.Contains(t.Heading, template.Template.Headings));
            Assert.Contains(template.Icon, ProjectLooks.Icons);
            Assert.Contains(template.Colour, ProjectLooks.Colours);
            Assert.Contains(template.Category, BuiltInTemplates.Categories);
            Assert.False(string.IsNullOrWhiteSpace(template.Description));
            Assert.DoesNotContain('—', template.Description);
        }
    }

    [Fact]
    public void A_project_from_a_built_in_template_dates_its_tasks_from_the_start()
    {
        var web = BuiltInTemplates.Find("builtin-web-design")!;
        var start = new DateOnly(2026, 11, 9);
        var (project, headings, tasks) = ProjectRules.FromTemplate(web.Template, "Karoo Coffee website", start, 3);
        Assert.Equal("Karoo Coffee website", project.Name);
        Assert.Equal(web.Template.Headings, headings.OrderBy(h => h.Order).Select(h => h.Name));
        var kickOff = tasks.Single(t => t.Title == "Kick-off call with the client");
        Assert.Equal(start.AddDays(2), kickOff.Due);
        Assert.Contains(tasks, t => t.ParentId is not null);
        Assert.All(tasks, t => Assert.False(t.Done));
        Assert.Equal(["Design", "Marketing", "Operations"], BuiltInTemplates.Categories.Where(c => c is "Design" or "Marketing" or "Operations").Order());
        Assert.Equal(4, BuiltInTemplates.In(BuiltInTemplates.Operations).Count);
    }

    [Fact]
    public void The_year_long_programme_has_phases_milestones_and_tasks_that_wait_and_saving_it_again_keeps_them()
    {
        var made = BuiltInTemplates.Find("builtin-client-programme")!.Template;
        Assert.Equal(364, made.Tasks.Max(t => t.DueDay));
        Assert.All(made.Headings, h => Assert.Contains(made.Tasks, t => t.Heading == h && t.Milestone));
        Assert.All(made.Tasks.SelectMany((t, i) => t.WaitsOn.Select(w => (t, i, w))), x => Assert.InRange(x.w, 0, x.i - 1));
        Assert.All(made.Tasks, t => Assert.True(t.StartDay is null || t.DueDay >= t.StartDay));

        var start = new DateOnly(2027, 1, 4);
        var (project, headings, tasks) = ProjectRules.FromTemplate(made, "Programme", start, 1);
        var second = tasks.Single(t => t.Title == "Stage 2");
        Assert.Equal(tasks.Single(t => t.Title == "Stage 1 review with the client").Id, Assert.Single(second.BlockedBy));
        var again = ProjectRules.TemplateOf(project.Name, headings, tasks);
        Assert.Equal(made.Tasks.Count(t => t.Milestone), again.Tasks.Count(t => t.Milestone));
        Assert.Equal(made.Tasks.Sum(t => t.WaitsOn.Count), again.Waits.Count);
    }

    [Fact]
    public void The_website_templates_are_boards_with_the_same_last_stages_and_a_deposit_and_final_invoice()
    {
        var websites = BuiltInTemplates.In(BuiltInTemplates.Websites);
        Assert.Equal(["Website build", "Website design and build", "Website copy, design and build"], websites.Select(t => t.Name));
        Assert.Equal(BuiltInTemplates.Websites, BuiltInTemplates.Categories[0]);
        foreach (var site in websites)
        {
            Assert.True(site.Board);
            Assert.Equal(["Check and test", "Launch", "Aftercare"], site.Template.Headings.TakeLast(3));
            Assert.Contains(site.Template.Tasks, t => t.Title == "Deposit invoice sent and paid");
            Assert.Contains(site.Template.Tasks, t => t.Title == "Final invoice");
            Assert.Contains(site.Template.Tasks, t => t.Title.Contains("POPIA", StringComparison.Ordinal));
            // Every task sits under one of the template's columns, and none is due before it can start.
            Assert.All(site.Template.Tasks, t => Assert.Contains(t.Heading, site.Template.Headings));
            Assert.All(site.Template.Tasks, t => Assert.True(t.StartDay is null || t.DueDay >= t.StartDay));
            Assert.All(site.Template.Tasks, t => Assert.DoesNotContain('—', t.Title + t.Notes));
        }
        Assert.Contains("Copy", BuiltInTemplates.Find("builtin-website-copy-design-build")!.Template.Headings);
        Assert.DoesNotContain("Design", BuiltInTemplates.Find("builtin-website-build")!.Template.Headings);
    }
}

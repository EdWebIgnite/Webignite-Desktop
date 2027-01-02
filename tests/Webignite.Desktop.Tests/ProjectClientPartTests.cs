using Avalonia.Controls;
using Avalonia.VisualTree;
using Webignite.Core.Clients;
using Webignite.Core.Layout;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>A project's Client tab: what is needed from the client, asked for, mailed and ticked as it comes in.</summary>
public sealed class ProjectClientPartTests
{
    private static (ProjectsViewModel Page, Project Project) Setup(TestApp app, bool client = true)
    {
        var services = app.Services;
        var company = client ? services.Clients.Add("Example Co") : null;
        var thandi = services.Contacts.Save(new Person { Id = Person.NewId(), Name = "Thandi Nkosi", ClientId = company?.Id, Emails = [new ContactWay("Work", "thandi@example.com")] }).Saved!;
        var project = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Strategy review", ClientId = company?.Id }).Saved!;
        if (client)
            services.Projects.Change(project.Id, p => ProjectPeople.Add(p, thandi.Id, "Decision maker", getsUpdates: true));
        var page = new ProjectsViewModel(services);
        page.OpenProject(project.Id);
        return (page, project);
    }

    private static List<(OutgoingMail Mail, Func<IReadOnlyList<MailPerson>, Task>? Sent)> CatchMail(TestApp app)
    {
        app.Store.SaveMailAccount(new MailAccount { Id = "a", DisplayName = "Me", Address = "me@example.com", ImapHost = "mail.invalid", SmtpHost = "smtp.invalid" });
        var opened = new List<(OutgoingMail, Func<IReadOnlyList<MailPerson>, Task>?)>();
        app.Services.Go.ComposeMailAction = (mail, _, afterSent, _) =>
        {
            opened.Add((mail, afterSent));
            return true;
        };
        return opened;
    }

    private static void Need(ProjectsViewModel page, string what, int? by = null)
    {
        var needs = page.ClientPart.Needs;
        needs.NewWhat = what;
        needs.NewBy = by is { } days ? DateTime.Today.AddDays(days) : null;
        needs.AddCommand.Execute(null);
    }

    [Fact]
    public Task What_is_needed_is_added_listed_and_ticked_as_it_comes_in() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, project) = Setup(app);
        page.ClientViewCommand.Execute(null);
        var needs = page.ClientPart.Needs;
        Assert.True(page.IsClient && page.ClientPart.Shows && needs.NothingYet);
        Assert.NotNull(page.ClientPart.OnScreen);
        Assert.Equal("Thandi Nkosi", needs.NewWho);

        needs.AddCommand.Execute(null);
        Assert.Equal("Type what you need from the client.", page.Message);
        Need(page, "Logo files", by: -1);
        Need(page, "Staff photos");
        Assert.Equal(["Logo files", "Staff photos"], needs.Outstanding.Select(r => r.Title));
        Assert.Equal("2 outstanding, 1 late", needs.CountText);
        Assert.Equal(("Thandi Nkosi, asked today", true), (needs.Outstanding[0].Line, needs.Outstanding[0].IsLate));
        // Both are tasks under one heading, and the late one waits on My day already.
        Assert.Equal(ClientNeeds.HeadingName, Assert.Single(app.Services.Projects.Headings(project.Id)).Name);
        Assert.True(Waiting.DueANudge(needs.Outstanding[0].Task, DateOnly.FromDateTime(DateTime.Today)));

        needs.Outstanding[0].Came = true;
        Assert.Equal("Came in today", Assert.Single(needs.CameIn).Line);
        Assert.Equal("1 outstanding", needs.CountText);
        needs.CameIn[0].Came = false;
        Assert.Equal(2, needs.Outstanding.Count);

        needs.Outstanding[0].RemoveCommand.Execute(null);
        Assert.Single(needs.Outstanding);
        Assert.True(app.Services.UndoLast());

        page.OverviewViewCommand.Execute(null);
        Assert.Null(page.ClientPart.OnScreen);
        Assert.Equal("2 outstanding, 1 late", page.ClientPart.Lines[0].Text);
    });

    [Fact]
    public Task The_list_opens_as_a_mail_and_is_only_marked_as_mailed_once_it_goes() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var opened = CatchMail(app);
        var (page, project) = Setup(app);
        page.ClientViewCommand.Execute(null);
        Need(page, "Logo files");
        app.Services.Settings.ProjectMails = new ProjectMails { Needs = new("Outstanding: [Project]", "Hi [Contact First Name]\n[List]\n[Your Name]") };

        page.ClientPart.Needs.MailListCommand.Execute(null);
        var (mail, sent) = Assert.Single(opened);
        Assert.Equal("thandi@example.com", Assert.Single(mail.To).Address);
        Assert.Equal("Outstanding: Strategy review", mail.Subject);
        Assert.Contains("Hi Thandi", mail.Body, StringComparison.Ordinal);
        Assert.Contains("- Logo files", mail.Body, StringComparison.Ordinal);
        Assert.Null(app.Services.Projects.Get(project.Id)!.NeedsMailed);

        await sent!(mail.To);
        Assert.NotNull(app.Services.Projects.Get(project.Id)!.NeedsMailed);
        page.OpenProject(project.Id);
        Assert.Equal("List mailed today", page.ClientPart.Needs.MailedText);
    });

    [Fact]
    public Task A_form_is_added_mailed_and_closed_and_its_results_file_becomes_a_summary() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var opened = CatchMail(app);
        var (page, project) = Setup(app);
        page.ClientViewCommand.Execute(null);
        var forms = page.ClientPart.Forms;
        Assert.True(forms.Shows && forms.NothingYet && !forms.IsEditing);

        forms.StartAddCommand.Execute(null);
        forms.Name = "Staff survey";
        forms.Link = "not a link";
        forms.SaveCommand.Execute(null);
        Assert.StartsWith("That link isn't a web address", page.Message, StringComparison.Ordinal);
        forms.Link = "forms.gle/abc";
        forms.For = "staff";
        forms.Closes = DateTime.Today.AddDays(4);
        forms.SaveCommand.Execute(null);
        var row = Assert.Single(forms.Forms);
        Assert.Equal(("Staff survey", 0, false, "1 draft"), (row.Title, row.StatusIndex, forms.IsEditing, forms.CountText));

        row.MailCommand.Execute(null);
        var (mail, sent) = Assert.Single(opened);
        Assert.Equal("Staff survey, for Strategy review", mail.Subject);
        Assert.Contains("https://forms.gle/abc", mail.Body, StringComparison.Ordinal);
        Assert.Contains("fill in this form by ", mail.Body, StringComparison.Ordinal);
        Assert.Equal(FormStatus.Draft, ProjectForms.Status(app.Services.Projects.GetTask(row.Task.Id)!));
        await sent!(mail.To);
        Assert.Equal((1, "Mailed today"), (forms.Forms[0].StatusIndex, forms.Forms[0].MailedText));

        var file = Path.Combine(Path.GetTempPath(), $"results-{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(file, "Timestamp,Happy?,Why?\n1,Yes,Quick\n2,Yes,\n3,No,Slow\n", TestContext.Current.CancellationToken);
        await forms.Forms[0].Attach(file);
        File.Delete(file);
        row = forms.Forms[0];
        await row.Reading;
        Assert.True(row.ShowsResults && row.HasResults);
        Assert.Equal(3, row.Task.FormResponses);
        Assert.Equal(["Happy?", "Why?"], row.Questions.Select(q => q.Title));
        Assert.Equal(["2 (67%)", "1 (33%)"], row.Questions[0].Answers.Select(a => a.Count));

        row.EditCommand.Execute(null);
        Assert.Equal(("Staff survey", "3", "Save"), (forms.Name, forms.Responses, forms.SaveText));
        forms.Responses = "20";
        forms.SaveCommand.Execute(null);
        forms.Forms[0].StatusIndex = 2;
        Assert.Equal((20, true, "All closed"), (forms.Forms[0].Task.FormResponses, forms.Forms[0].Task.Done, forms.CountText));

        page.OverviewViewCommand.Execute(null);
        Assert.Contains(page.ClientPart.Lines, l => l is { Title: "Forms and surveys", Text: "All closed" });
        Assert.Equal(ProjectForms.HeadingName, Assert.Single(app.Services.Projects.Headings(project.Id)).Name);
    });

    [Fact]
    public Task The_tab_is_there_for_a_client_and_gone_when_switched_off_with_the_list_kept() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (own, _) = Setup(app, client: false);
        Assert.False(own.ClientPart.Shows);

        var (page, project) = Setup(app);
        page.ClientViewCommand.Execute(null);
        Need(page, "Logo files");
        app.Services.Settings.Features = app.Services.Settings.Features.With(Feature.ClientNeeds, false).With(Feature.Forms, false);
        var again = new ProjectsViewModel(app.Services);
        again.OpenProject(project.Id);
        // Left on the Client tab, it opens on the list instead.
        Assert.False(again.ClientPart.Shows);
        Assert.False(again.IsClient);
        Assert.Single(app.Services.Projects.AllTasks(project.Id), t => t.ClientNeed);
    });

    [Fact]
    public Task The_tab_draws_and_All_projects_counts_what_is_outstanding() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, _) = Setup(app);
        page.ClientViewCommand.Execute(null);
        Need(page, "Logo files", by: -2);
        var window = new Window { Width = 1300, Height = 800, Content = new ProjectsView { DataContext = page } };
        window.Show();
        window.UpdateLayout();
        var view = Assert.Single(window.GetVisualDescendants().OfType<ProjectClientView>());
        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Logo files" && t.IsEffectivelyVisible);

        page.GlancePart.ShowAllCommand.Execute(null);
        window.UpdateLayout();
        Assert.True(page.GlancePart.ShowsNeeded);
        Assert.Equal("1, 1 late", Assert.Single(page.GlancePart.Groups.SelectMany(g => g.Items)).NeededText);
        Assert.Empty(window.GetVisualDescendants().OfType<ProjectClientView>());
        window.Close();
    });

    [Fact]
    public Task The_wording_is_kept_as_a_box_is_left_and_goes_back_to_standard() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var mails = new ProjectMailsViewModel(app.Services);
        var row = mails.Rows[0];
        row.Subject = "Still to come";
        Assert.Equal("Still to come", app.Services.Settings.ProjectMails.Needs.Subject);
        Assert.True(row.IsChanged);
        row.Body = "  ";
        Assert.Equal(new ProjectMails().Needs.Body, row.Body);
        row.ResetCommand.Execute(null);
        Assert.Equal(new ProjectMails().Needs, app.Services.Settings.ProjectMails.Needs);
    });
}

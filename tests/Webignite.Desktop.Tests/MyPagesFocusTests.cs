using Webignite.Core.Layout;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>On a page for a project, the mail and task widgets keep to that project until switched to everything.</summary>
public sealed class MyPagesFocusTests
{
    private static MyPagesViewModel Pages(MainViewModel main)
    {
        main.Selected = main[Page.MyPages];
        return (MyPagesViewModel)main.Current.Page;
    }

    private static MailSummary Mail(uint uid, string subject, params string[] keywords) => new()
    {
        AccountId = "work", Folder = "INBOX", Uid = uid, Subject = subject, Date = DateTimeOffset.Now.AddMinutes(-uid),
        From = new MailPerson("Someone", "someone@example.com"), Keywords = keywords,
    };

    [Fact]
    public Task A_mailbox_on_a_project_page_starts_on_the_projects_mail_and_can_show_another() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Store.SaveMailAccount(new MailAccount { Id = "work", DisplayName = "Work", Address = "me@example.com", ImapHost = "mail.example", SmtpHost = "mail.example" });
        app.Store.SaveMailFolder(new MailFolder { AccountId = "work", Path = "INBOX", Name = "Inbox", Role = FolderRole.Inbox });
        var vivant = app.Services.Clients.Add("Vivant");
        app.Services.Clients.Change(vivant.Id, c => c with { Email = "someone@example.com" });
        var site = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Black Orange Website", ClientId = vivant.Id }).Saved!;
        app.Store.SaveMailSummaries([
            Mail(1, "Homepage copy", MailProjects.Keyword(site.Id)),
            Mail(2, "Your electricity bill"),
            Mail(3, "Logo files", MailProjects.Keyword(site.Id), "wi_fyi"),
        ]);
        app.Services.MailBeyond.Asking = (_, asks, _, _) => Task.FromResult<IReadOnlyList<IReadOnlyList<MailSummary>>>([.. asks.Select(_ => (IReadOnlyList<MailSummary>)[])]);
        var main = new MainViewModel(app.Services);
        var pages = Pages(main);
        pages.NewPage();
        pages.SetProject(site.Id);
        pages.AddWidget(WidgetKind.Mail);

        WidgetViewModel Widget() => pages.Widgets.Single();
        MailboxViewModel Box() => ((ViewModels.MailBody)Widget().Body).Box;
        async Task<string[]> Subjects()
        {
            await Box().Loaded;
            return [.. Box().Mail.Messages.Select(m => m.Subject)];
        }
        Assert.Equal(["Homepage copy", "Logo files"], await Subjects());
        Assert.Equal("Mail, Black Orange Website, 2 unread", Widget().Title);
        Assert.Equal("This project's mail", Box().PickText);
        Assert.False(Widget().CanKeepTo);

        // Switched to the whole inbox, and kept with the page.
        var picks = Box().Picks!();
        Assert.Equal(["Whole inbox", "This project's mail", "This client's mail", "-", "A project's mail", "A client's mail", "-", "Open in Mail"], picks.Select(p => p.Header));
        Assert.Equal([false, true, false], picks.Take(3).Select(p => p.Checked));
        await picks[0].Run!();
        Assert.Equal(3, (await Subjects()).Length);
        Assert.Equal("Whole inbox", Box().PickText);
        Assert.Equal("inbox", app.Services.Settings.MyPages.Single(p => p.ProjectId == site.Id).Widgets.Single().MailOf);

        // The client's own mail, on the project's page.
        await Box().Picks!()[2].Run!();
        await Subjects();
        Assert.Equal("Mail, Vivant, 3 unread", Widget().Title);
        pages.Dispose();
    });

    [Fact]
    public Task My_tasks_on_a_project_page_lists_only_that_projects_tasks() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var me = app.Services.Me().Id;
        var site = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Black Orange Website" }).Saved!;
        var other = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Something else" }).Saved!;
        app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = site.Id, Title = "Homepage", AssignedTo = me });
        app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = other.Id, Title = "Not this one", AssignedTo = me });
        var main = new MainViewModel(app.Services);
        var pages = Pages(main);
        pages.NewPage();
        pages.SetProject(site.Id);
        pages.AddWidget(WidgetKind.MyTasks);

        var tasks = (TasksBody)pages.Widgets.Single().Body;
        Assert.Equal(["Homepage"], tasks.Lines.OfType<TaskLine>().Select(l => l.Task.Title));
        Assert.Equal("My tasks, Black Orange Website", pages.Widgets.Single().Title);
    });

    [Fact]
    public Task On_a_project_page_its_project_and_client_come_first_when_picking_one_for_a_widget() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Clients.Add("Aardvark Plumbing");
        var vivant = app.Services.Clients.Add("Vivant");
        app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Another site" });
        var site = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Black Orange Website", ClientId = vivant.Id }).Saved!;
        var main = new MainViewModel(app.Services);
        var pages = Pages(main);
        pages.NewPage();
        pages.SetProject(site.Id);

        Assert.Equal(site.Id, pages.ProjectChoices()[0].Id);
        Assert.Equal(vivant.Id, pages.ClientChoices()[0].Id);
    });

    [Fact]
    public Task Today_on_a_project_page_lists_the_projects_tasks_due_today_and_not_the_rest() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var me = app.Services.Me().Id;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var site = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Black Orange Website" }).Saved!;
        var other = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Something else" }).Saved!;
        app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = site.Id, Title = "Send the homepage", AssignedTo = me, Due = today });
        app.Services.Projects.AddTask(new ProjectTask { Id = ProjectRules.NewId(), ProjectId = other.Id, Title = "Not this one", AssignedTo = me, Due = today });
        var main = new MainViewModel(app.Services);
        var pages = Pages(main);
        pages.NewPage();
        pages.SetProject(site.Id);
        pages.AddWidget(WidgetKind.Today);

        var widget = pages.Widgets.Single();
        Assert.Contains("Send the homepage", ((TodayBody)widget.Body).Items.Single().Title, StringComparison.Ordinal);
        Assert.Equal("Today, Black Orange Website", widget.Title);

        widget.ToggleKeepToCommand.Execute(null);
        Assert.Equal(2, ((TodayBody)pages.Widgets.Single().Body).Items.Count);
    });
}

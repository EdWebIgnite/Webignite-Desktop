using Avalonia.VisualTree;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Layout;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Writing;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>Meetings on a project: added with the diary, linked from the calendar, notes, actions into tasks and the mail.</summary>
public sealed class ProjectSessionsPartTests
{
    private static (ProjectsViewModel Page, Project Project, ProjectSessionsPart Part) Setup(TestApp app, bool client = true)
    {
        var services = app.Services;
        var company = client ? services.Clients.Add("Example Co") : null;
        var thandi = services.Contacts.Save(new Person { Id = Person.NewId(), Name = "Thandi Nkosi", ClientId = company?.Id, Emails = [new ContactWay("Work", "thandi@example.com")] }).Saved!;
        var project = services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Strategy review", ClientId = company?.Id }).Saved!;
        if (client)
            services.Projects.Change(project.Id, p => ProjectPeople.Add(p, thandi.Id, "Decision maker", getsUpdates: true));
        var page = new ProjectsViewModel(services);
        page.OpenProject(project.Id);
        return (page, project, page.ClientPart.Sessions);
    }

    private static async Task<SessionRow> Add(ProjectsViewModel page, string title, int days, string from = "10:00", bool diary = true)
    {
        var part = page.ClientPart.Sessions;
        part.StartAddCommand.Execute(null);
        part.Title = title;
        part.Day = DateTime.Today.AddDays(days);
        part.From = from;
        part.InDiary = diary;
        part.SaveCommand.Execute(null);
        await part.Saving;
        return part.Ahead.Concat(part.Past).First(r => r.Title == title);
    }

    [Fact]
    public Task A_meeting_goes_on_the_project_and_in_the_diary_and_one_Undo_takes_it_off_both() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (page, project, part) = Setup(app);
        page.ClientViewCommand.Execute(null);
        Assert.True(part.Shows && part.NothingYet);

        part.StartAddCommand.Execute(null);
        Assert.Equal("Thandi Nkosi", part.Who);
        part.SaveCommand.Execute(null);
        Assert.Equal("Type what the meeting is called.", page.Message);
        part.Title = "Kick-off";
        part.Day = DateTime.Today.AddDays(1);
        part.From = "10:00";
        part.To = "9:00";
        part.SaveCommand.Execute(null);
        Assert.StartsWith("The end has to be", page.Message, StringComparison.Ordinal);
        part.To = "11:30";
        part.SaveCommand.Execute(null);
        await part.Saving;

        var row = Assert.Single(part.Ahead);
        var entry = Assert.Single(app.Store.ListEvents(row.Session.Date, row.Session.Date));
        Assert.Equal(("Kick-off", new TimeOnly(11, 30), "Example Co"), (entry.Title, entry.End, entry.Customer));
        Assert.Equal(["Thandi Nkosi"], entry.Attendees);
        Assert.Equal(("Kick-off tomorrow at 10:00", true, false), (part.SummaryText, row.IsInDiary, part.IsEditing));

        // Moved in the diary, it moves here.
        app.Store.SaveEvent(entry with { Date = entry.Date.AddDays(1), Start = new(14, 0), End = new(15, 0) });
        part.Load();
        Assert.Equal(entry.Date.AddDays(1), app.Services.Projects.Get(project.Id)!.Sessions[0].Date);
        page.OverviewViewCommand.Execute(null);
        Assert.Contains(page.ClientPart.Lines, l => l.Title == "Meetings" && l.Text.EndsWith("at 14:00", StringComparison.Ordinal));

        // Gone from the diary, it still reads well.
        app.Store.DeleteEvent(entry.Id);
        page.ClientViewCommand.Execute(null);
        Assert.Equal(("Kick-off", false), (part.Ahead[0].Title, part.Ahead[0].IsInDiary));
        app.Store.SaveEvent(entry);

        Assert.True(app.Services.UndoLast());
        await Task.Yield();
        Assert.Empty(app.Services.Projects.Get(project.Id)!.Sessions);
        Assert.Empty(app.Store.ListEvents(entry.Date, entry.Date));
    });

    [Fact]
    public Task Actions_in_the_notes_become_tasks_in_one_step_and_the_notes_go_as_a_mail() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Store.SaveMailAccount(new MailAccount { Id = "a", DisplayName = "Me", Address = "me@example.com", ImapHost = "mail.invalid", SmtpHost = "smtp.invalid" });
        var opened = new List<(OutgoingMail Mail, Func<IReadOnlyList<MailPerson>, Task>? Sent)>();
        app.Services.Go.ComposeMailAction = (mail, _, afterSent, _) =>
        {
            opened.Add((mail, afterSent));
            return true;
        };
        var (page, project, part) = Setup(app);
        page.ClientViewCommand.Execute(null);
        await Add(page, "First call", -1, diary: false);
        var row = await Add(page, "Kick-off", -2, diary: false);
        Assert.Equal(["First call", "Kick-off"], part.Past.Select(r => r.Title));

        row.ToggleCommand.Execute(null);
        Assert.Same(row, row.Opened);
        row.Document = RichText.FromText("We start in March.\n[ ] Order the signs\n[ ] Send the logo files\n[x] Book the room");
        row.Revision = 1;
        Assert.True(page.HoldsWork);
        page.Keep();
        Assert.Equal(["Order the signs", "Send the logo files"], row.Actions.Select(a => a.Text));
        Assert.Contains("We start in March.", app.Services.Projects.Get(project.Id)!.Sessions.Single(s => s.Title == "Kick-off").Notes, StringComparison.Ordinal);

        row.Actions[0].Due = DateTime.Today.AddDays(3);
        row.Actions[1].For = row.Actions[1].Takers.Single(t => t.Label == "Thandi Nkosi");
        row.MakeTasksCommand.Execute(null);
        var tasks = app.Services.Projects.AllTasks(project.Id);
        var (signs, logo) = (tasks.Single(t => t.Title == "Order the signs"), tasks.Single(t => t.Title == "Send the logo files"));
        Assert.Equal((app.Services.Me().Id, row.Session.Id, false), (signs.AssignedTo, signs.SessionId, signs.ClientNeed));
        Assert.Equal(("Thandi Nkosi", row.Session.Id, true), (logo.WaitingFor, logo.SessionId, logo.ClientNeed));
        row = part.Past.Single(r => r.Title == "Kick-off");
        Assert.Equal((false, 2, "0 of 2 tasks done"), (row.HasActions, row.Made.Count, row.About));
        page.OpenTaskById(signs.Id);
        Assert.True(page.Detail!.HasMeeting);
        Assert.StartsWith("From Kick-off, ", page.Detail.MeetingText, StringComparison.Ordinal);

        row.MailCommand.Execute(null);
        var (mail, sent) = Assert.Single(opened);
        Assert.Equal("thandi@example.com", Assert.Single(mail.To).Address);
        Assert.StartsWith("Notes from Kick-off, ", mail.Subject, StringComparison.Ordinal);
        Assert.Contains("We start in March.", mail.Body, StringComparison.Ordinal);
        Assert.Contains("- Send the logo files (Thandi Nkosi)", mail.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("[", mail.Body, StringComparison.Ordinal);
        await sent!(mail.To);
        Assert.Contains("notes mailed today", part.Past.Single(r => r.Title == "Kick-off").About, StringComparison.Ordinal);

        Assert.True(app.Services.UndoLast());
        Assert.Empty(app.Services.Projects.AllTasks(project.Id));
        Assert.Equal(2, part.Past.Single(r => r.Title == "Kick-off").Actions.Count);
    });

    [Fact]
    public Task A_diary_entry_is_linked_from_its_right_click_menu_on_a_project_without_a_client_too() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (page, project, part) = Setup(app, client: false);
        Assert.False(page.ClientPart.Shows);
        var today = DateOnly.FromDateTime(DateTime.Today);
        app.Store.SaveEvent(new CalendarEvent { Id = "e", Title = "Planning", Date = today, Start = new(9, 0), End = new(10, 0), Attendees = ["thandi@example.com"] });
        var item = new AgendaItem(today, AgendaKind.Event, "Planning", new TimeOnly(9, 0), "e");
        IReadOnlyList<MenuLine> Lines() => AgendaMenu.For(app.Services, item, () => { });
        string? opened = null;
        app.Services.Go.OpenProjectClientAction = (id, session) => opened = id + "/" + session;

        Lines().Single(l => l.Header == "Link to a project").Items.Single(l => l.Header == "Strategy review").Run!();
        var session = Assert.Single(app.Services.Projects.Get(project.Id)!.Sessions);
        Assert.Equal(("Thandi Nkosi", "e"), (session.Who, session.EventId));
        page.Refresh();
        Assert.True(page.ClientPart.Shows);
        Lines().Single(l => l.Header == "Open the notes").Run!();
        Assert.Equal($"{project.Id}/{session.Id}", opened);

        Lines().Single(l => l.Header == "Take it off Strategy review").Run!();
        Assert.Empty(app.Services.Projects.Get(project.Id)!.Sessions);
        Assert.NotNull(app.Store.GetEvent("e"));
        Assert.True(app.Services.UndoLast());
        Assert.Single(app.Services.Projects.Get(project.Id)!.Sessions);

        app.Services.Settings.Features = app.Services.Settings.Features.With(Feature.Sessions, false);
        Assert.DoesNotContain(Lines(), l => l.Header is "Open the notes" or "Link to a project");
        page.Refresh();
        Assert.False(page.ClientPart.Shows || page.HasMeetings);
    });

    [Fact]
    public Task The_notes_are_written_in_the_card_and_the_Action_button_marks_the_line() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (page, project, part) = Setup(app);
        page.ClientViewCommand.Execute(null);
        var row = await Add(page, "Kick-off", -1, diary: false);
        var window = new Avalonia.Controls.Window { Width = 1200, Height = 900, Content = new ProjectsView { DataContext = page } };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<RichTextEditor>(), e => e.DataContext is SessionRow);
        row.ToggleCommand.Execute(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var editor = window.GetVisualDescendants().OfType<RichTextEditor>().Single(e => e.DataContext is SessionRow);
        editor.Focus();
        editor.InsertText("Call the venue");
        var action = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Single(b => b.Classes.Contains("format") && Avalonia.Controls.ToolTip.GetTip(b) is string tip && tip.StartsWith("Mark the line", StringComparison.Ordinal));
        action.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        page.Keep();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("Call the venue", Assert.Single(row.Actions).Text);
        Assert.Same(editor, window.GetVisualDescendants().OfType<RichTextEditor>().Single(e => e.DataContext is SessionRow));
        window.Close();
    });
}

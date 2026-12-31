using Avalonia.Threading;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Tests;

/// <summary>The shell's part of the third pass of docs/bug-review.md, on its windows and pages.</summary>
public sealed class ShellThirdPassPageTests
{
    private static MainViewModel Open(TestApp app)
    {
        app.Services.ShowNote = (_, _, _) => { };
        app.Services.ShowWindowsNote = (_, _, _) => { };
        return new MainViewModel(app.Services);
    }

    [Fact] // X88
    public Task A_tab_with_a_client_a_project_or_settings_only_open_can_be_closed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveClient(new Client { Id = "c1", Name = "Karoo Coffee" });
        var main = Open(app);

        var settings = main.OpenInNewTab(main[Page.Settings]);
        Assert.False(settings.IsMain && main.Tabs.Count == 1);
        settings = main.OpenInNewTab(main[Page.Settings]);
        Assert.False(settings.IsMain);
        var page = (SettingsViewModel)settings.Page;
        page.Account.MyName = "Somebody";
        Assert.False(main.CloseTab(settings)); // typed and not saved
        page.Account.MyName = "";
        page.LoadShared();

        main.OpenInNewTab(main[Page.Clients]);
        var clients = main.OpenInNewTab(main[Page.Clients]);
        Assert.False(clients.IsMain);
        var list = (ClientsViewModel)clients.Page;
        list.OpenClient(app.Store.GetClient("c1")!);
        list.Detail!.Phone = "021 555 0100";
        Assert.True(main.CloseTab(clients));
        Assert.False(clients.IsBuilt);
        Assert.Equal("021 555 0100", app.Store.GetClient("c1")!.Phone); // what was typed is saved

        // In a window of its own, closing doesn't bring it back as a tab.
        clients = main.OpenInNewTab(main[Page.Clients]);
        ((ClientsViewModel)clients.Page).OpenClient(app.Store.GetClient("c1")!);
        Assert.True(main.PopOut(clients));
        main.PoppedOutClosed(clients);
        Assert.DoesNotContain(clients, main.Tabs);
        Assert.False(clients.IsBuilt);
        Dispatcher.UIThread.RunJobs();
    });

    [Fact] // X88: only a person closing it closes it
    public Task Another_page_coming_on_screen_leaves_a_second_copy_with_a_client_open_alone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveClient(new Client { Id = "c1", Name = "Karoo Coffee" });
        var main = Open(app);
        var second = main.OpenAnother(Page.Clients);
        ((ClientsViewModel)second.Page).OpenClient(app.Store.GetClient("c1")!);
        main.GoTo(Page.Overview);
        main.GoTo(Page.Clients);
        Assert.Same(second, main.Current);
        Assert.NotNull(((ClientsViewModel)second.Page).Detail);
        Assert.True(main.Close(second));
        Dispatcher.UIThread.RunJobs();
    });

    [Fact] // X91
    public Task An_appointment_half_typed_on_overview_stays_when_another_is_clicked() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var part = new OverviewDiaryPart(app.Services, () => { });
        part.AddCommand.Execute(null);
        var first = part.Editor!;
        first.Title = "Phone the bank";
        part.AddCommand.Execute(null);
        Assert.Same(first, part.Editor);
        Assert.Equal("Save or cancel this one first.", first.Message);
        first.Title = "";
        part.AddCommand.Execute(null);
        Assert.NotSame(first, part.Editor);
    });

    [Fact] // X92
    public Task Search_opens_a_task_in_a_project() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var project = app.Services.Projects.Projects().FirstOrDefault() ?? new Project { Id = "p", Name = "Karoo website" };
        app.Store.SaveProject(project);
        Assert.NotNull(app.Services.Projects.AddTask(new ProjectTask { Id = "t", ProjectId = project.Id, Title = "Resize the zebra banner" }).Saved);
        var main = Open(app);
        main.Search.Show();
        main.Search.Query = "zebra banner";
        var hit = Assert.Single(main.Search.Results);
        Assert.Equal("t", hit.ProjectTask!.Id);
        main.Search.OpenChosen();
        Assert.Equal("t", main.PageOf<ProjectsViewModel>(Page.Projects).Detail?.Task.Id);
        Dispatcher.UIThread.RunJobs();
    });

    [Fact] // X99
    public Task A_moved_meetings_card_goes_and_all_go_when_reminders_go_off() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.Settings.Diaries = app.Services.Settings.Diaries with { TheirZone = TimeZones.Pc };
        var now = new DateTime(2026, 11, 16, 13, 55, 0);
        var meeting = new CalendarEvent { Id = "e", Title = "Board", Date = DateOnly.FromDateTime(now), Start = new TimeOnly(14, 0) };
        app.Store.SaveEvent(meeting);
        var main = Open(app);
        main.Remind(now);
        Assert.Single(main.ReminderCards);
        app.Store.SaveEvent(meeting with { Start = new TimeOnly(16, 0) });
        main.Remind(now.AddMinutes(1));
        Assert.Empty(main.ReminderCards);
        app.Store.SaveEvent(meeting with { Start = new TimeOnly(14, 2) });
        main.Remind(now.AddMinutes(2));
        Assert.Single(main.ReminderCards);
        app.Services.Settings.Reminders = app.Services.Settings.Reminders with { On = false };
        main.Remind(now.AddMinutes(3));
        Assert.Empty(main.ReminderCards);
        Dispatcher.UIThread.RunJobs();
    });
}

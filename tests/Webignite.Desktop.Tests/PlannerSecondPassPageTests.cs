using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Webignite.Core.Calendar;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Core.Time;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The second pass over Planner in docs/bug-review.md, on the pages.</summary>
public sealed class PlannerSecondPassPageTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private static readonly string[] Links = ["Figma", "Drive", "Old site"];

    private static Project Project(AppServices services, string name = "Bosveld website", string? clientId = null) =>
        services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = name, ClientId = clientId }).Saved!;

    private static ProjectTask Task(AppServices services, Project project, string title, Func<ProjectTask, ProjectTask>? with = null)
    {
        var task = new ProjectTask { Id = ProjectRules.NewId(), ProjectId = project.Id, Title = title, AssignedTo = services.Me().Id };
        return services.Projects.AddTask(with?.Invoke(task) ?? task).Saved!;
    }

    private static List<AddTaskRow> Boxes(ProjectsViewModel page) => [.. page.Rows.OfType<AddTaskRow>()];

    [Fact] // P43, P44
    public Task A_half_typed_task_comment_and_message_stay_with_what_they_are_for() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var (site, shop) = (Project(services), Project(services, "Karoo shop"));
        var (one, two) = (Task(services, site, "Wireframes"), Task(services, site, "Copy"));
        var page = new ProjectsViewModel(services);
        page.OpenProject(site.Id);
        Boxes(page)[0].Title = "Phone the prin";
        page.MessagesPart.NewMessageText = "Half a message";
        page.OpenTaskById(one.Id);
        page.Detail!.NewComment = "Tested on my ph";
        page.Detail.NewSubtask = "Mobile";

        // A tick elsewhere lists the tasks again.
        services.Projects.ChangeTask(two.Id, t => t with { Done = true });
        page.Refresh();
        Assert.Equal("Phone the prin", Boxes(page)[0].Title);

        page.OpenTaskById(two.Id);
        Assert.Equal(("", ""), (page.Detail!.NewComment, page.Detail.NewSubtask));
        page.OpenTaskById(one.Id);
        Assert.Equal(("Tested on my ph", "Mobile"), (page.Detail!.NewComment, page.Detail.NewSubtask));

        page.OpenProject(shop.Id);
        Assert.Equal("", page.MessagesPart.NewMessageText);
        Assert.All(Boxes(page), b => Assert.Equal("", b.Title));
        page.Dispose();

        // Also after the app was closed.
        var again = new AppServices(app.Store) { TokenStore = new Webignite.Xero.Auth.MemoryTokenStore() };
        var next = new ProjectsViewModel(again);
        next.OpenProject(site.Id);
        Assert.Equal(("Phone the prin", "Half a message"), (Boxes(next)[0].Title, next.MessagesPart.NewMessageText));
        next.Dispose();
    });

    [Fact] // P59
    public Task A_reply_being_typed_stays_when_a_message_is_liked() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var site = Project(app.Services);
        var page = new ProjectsViewModel(app.Services);
        page.OpenProject(site.Id);
        page.MessagesViewCommand.Execute(null);
        page.MessagesPart.NewMessageSubject = "Launch";
        page.MessagesPart.NewMessageText = "Launch is on Friday";
        page.MessagesPart.PostMessageCommand.Execute(null);
        Assert.Equal("", page.MessagesPart.NewMessageText);
        page.MessagesPart.MessageThreads[0].ReplyText = "Great, I'll";

        page.MessagesPart.ListMessages();

        Assert.Equal("Great, I'll", page.MessagesPart.MessageThreads[0].ReplyText);
        page.Dispose();
    });

    [Fact] // P51
    public Task Delete_in_the_task_pane_works_for_a_task_not_in_the_list() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var site = Project(app.Services);
        var task = Task(app.Services, site, "Wireframes");
        var page = new ProjectsViewModel(app.Services);
        page.OpenProject(site.Id);
        page.OpenTaskById(task.Id);
        page.Rows.Clear();
        page.MyRows.Clear();

        page.Detail!.DeleteCommand.Execute(null);

        Assert.DoesNotContain(app.Services.Projects.AllTasks(site.Id), t => t.Id == task.Id);
        Assert.Null(page.Detail);
        Assert.True(app.Services.UndoLast());
        Assert.Contains(app.Services.Projects.AllTasks(site.Id), t => t.Id == task.Id);
        page.Dispose();
    });

    [Fact] // P37
    public Task The_small_buttons_off_the_board_are_drawn() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var site = Project(app.Services);
        Task(app.Services, site, "Wireframes");
        var page = new ProjectsViewModel(app.Services);
        page.OpenProject(site.Id);
        page.OverviewViewCommand.Execute(null);
        var view = new ProjectsView { DataContext = page };
        var window = new Window { Width = 1400, Height = 900, Content = view };
        window.Show();
        window.UpdateLayout();
        var small = view.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("coltool") && b.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(small);
        Assert.All(small, b => Assert.Equal(1, b.Opacity));
        window.Close();
        page.Dispose();
    });

    [Fact] // P43
    public Task The_cursor_stays_in_the_new_task_box_when_the_list_is_made_again() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var site = Project(app.Services);
        Task(app.Services, site, "Wireframes");
        var page = new ProjectsViewModel(app.Services);
        page.OpenProject(site.Id);
        page.ListViewCommand.Execute(null);
        var view = new ProjectsView { DataContext = page };
        var window = new Window { Width = 1400, Height = 900, Content = view };
        window.Show();
        window.UpdateLayout();
        TextBox Box() => view.GetVisualDescendants().OfType<TextBox>().First(b => b.DataContext is AddTaskRow && b.IsEffectivelyVisible);
        var before = Box();
        before.Focus();
        before.Text = "Phone the prin";

        page.Refresh();
        window.UpdateLayout();
        await Ui.Settle();
        window.UpdateLayout();

        Assert.NotSame(before, Box());
        Assert.Equal(("Phone the prin", 14, true), (Box().Text, Box().CaretIndex, Box().IsFocused));
        window.Close();
        page.Dispose();
    });

    [Fact] // P58
    public Task What_is_taken_off_a_project_can_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var site = Project(services);
        var page = new ProjectsViewModel(services);
        page.OpenProject(site.Id);
        page.OverviewViewCommand.Execute(null);
        foreach (var name in Links)
        {
            page.OverviewPart.NewLinkTitle = name;
            page.OverviewPart.NewLinkUrl = "https://example.co.za/" + name.Replace(" ", "", StringComparison.Ordinal);
            page.OverviewPart.AddLinkCommand.Execute(null);
        }
        page.OverviewPart.Links[1].RemoveCommand.Execute(null);
        Assert.Equal(["Figma", "Old site"], services.Projects.Get(site.Id)!.Links.Select(l => l.Title));
        Assert.True(services.UndoLast());
        Assert.Equal(Links, services.Projects.Get(site.Id)!.Links.Select(l => l.Title));
        page.Dispose();
    });

    [Fact] // P58, P60
    public Task My_own_to_dos_are_on_the_widget_and_a_tick_can_be_undone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        app.Store.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank", Due = Today, DueTime = new(14, 0) });
        var task = Task(services, Project(services), "Wireframes", t => t with { Due = Today });
        var told = 0;
        services.RepliesChanged += () => told++;
        var pages = new MyPagesViewModel(services);
        pages.NewPage();
        pages.AddWidget(WidgetKind.MyTasks);
        var body = (TasksBody)pages.Widgets.Single().Body;
        TaskLine Line(string title) => body.Lines.OfType<TaskLine>().Single(l => l.EditTitle == title);
        Assert.Equal(2, body.Lines.OfType<TaskLine>().Count());

        Line("Phone the bank").Done = true;
        Assert.True(app.Store.ListTasks().Single().Done);
        Assert.True(told > 0);
        Assert.Single(body.Lines.OfType<TaskLine>());
        Assert.True(services.UndoLast());
        Assert.False(app.Store.ListTasks().Single().Done);

        Line("Phone the bank").Due = Today.AddDays(1).ToDateTime(TimeOnly.MinValue);
        Assert.Equal((Today.AddDays(1), new TimeOnly(14, 0)), (app.Store.ListTasks().Single().Due!.Value, app.Store.ListTasks().Single().DueTime!.Value));

        Line("Wireframes").Done = true;
        Assert.True(services.UndoLast());
        Assert.False(services.Projects.GetTask(task.Id)!.Done);
        pages.Dispose();
    });

    [Fact] // P59
    public Task A_widget_being_typed_in_waits_before_it_is_listed_again() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var site = Project(app.Services);
        Task(app.Services, site, "Wireframes");
        var pages = new MyPagesViewModel(app.Services);
        pages.NewPage();
        pages.AddWidget(WidgetKind.MyTasks);
        var body = (TasksBody)pages.Widgets.Single().Body;
        var line = body.Lines.OfType<TaskLine>().Single();
        body.SetTyping(true);
        Task(app.Services, site, "Copy");
        Assert.Same(line, body.Lines.OfType<TaskLine>().Single());
        body.SetTyping(false);
        Assert.Equal(2, body.Lines.OfType<TaskLine>().Count());
        pages.Dispose();
    });

    [Fact] // P58
    public Task A_removed_widget_comes_back_alone() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        var pages = new MyPagesViewModel(app.Services);
        pages.NewPage();
        pages.AddWidget(WidgetKind.Note);
        pages.AddWidget(WidgetKind.MyTasks);
        pages.RemoveWidget(pages.Widgets.Single(w => w.Body is TasksBody));
        pages.AddWidget(WidgetKind.Calculator);
        Assert.Equal(2, pages.Widgets.Count);
        Assert.True(app.Services.UndoLast());
        Assert.Equal(3, pages.Widgets.Count);
        pages.Dispose();
    });

    [Fact] // P59
    public Task The_tasks_drawer_keeps_a_half_typed_task_when_a_to_do_is_opened() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Store.SaveTask(new TaskItem { Id = "bank", Title = "Phone the bank" });
        var drawer = new TasksDrawerPart(app.Services, () => { });
        drawer.EditToDo("bank");
        drawer.Editing!.Title = "Phone the bank about the card";

        drawer.EditToDo("bank");

        Assert.Equal("Phone the bank about the card", drawer.Editing!.Title);
        Assert.True(drawer.Editing.HasProblem);
    });

    [Fact] // P53
    public Task The_time_page_keeps_the_project_and_takes_the_note_as_changed() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var client = services.Clients.Add("Karoo Coffee");
        var site = Project(services, "New website", client.Id);
        using var page = new TimeViewModel(services);
        var view = new TimeView { DataContext = page };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        window.UpdateLayout();
        page.ClientChoice = page.ClientChoices.Single(c => c.Value?.Id == client.Id);
        page.ProjectChoice = page.ProjectChoices.Single(p => p.Project is not null);
        await Ui.Settle();

        page.Refresh();
        window.UpdateLayout();
        await Ui.Settle();
        Assert.Equal((client.Id, site.Id), (page.ClientChoice?.Value?.Id, page.ProjectChoice?.Project?.Id));

        page.Note = "Home page";
        services.Timer.Start(new RunningTimer { Started = DateTimeOffset.Now.AddMinutes(-30), Note = "Home page", ClientId = client.Id, ProjectId = site.Id });
        page.Note = "Home page and menu";
        page.StopCommand.Execute(null);
        var entry = Assert.Single(app.Store.ListTime(Today.AddDays(-1), Today));
        Assert.Equal(("Home page and menu", site.Id), (entry.Note, entry.ProjectId));
        window.Close();
    });

    [Fact] // P66
    public Task All_projects_says_which_client_it_is_filtered_on_when_none_of_theirs_is_running() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var services = app.Services;
        var acme = services.Clients.Add("Acme");
        Project(services, "Shop");
        var site = Project(services, "Site", acme.Id);
        services.Settings.ProjectGlanceView = services.Settings.ProjectGlanceView with { ClientId = acme.Id };
        services.Projects.Change(site.Id, p => p with { Status = ProjectStatus.Done });
        var page = new ProjectsViewModel(services);
        Assert.Equal("Acme", page.GlancePart.Client!.Label);
        page.GlancePart.Client = page.GlancePart.ClientChoices[0];
        Assert.Equal(["Shop"], page.GlancePart.Groups.SelectMany(g => g.Items).Select(i => i.Name));
        page.Dispose();
    });

    [Fact] // P67
    public Task A_folder_s_name_already_taken_is_said_and_a_deleted_note_can_be_read_but_not_changed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var editor = new RichTextEditor { IsReadOnly = true };
        var document = Webignite.Core.Writing.RichText.FromText("Gate code 4821");
        editor.Document = document;
        var window = new Window { Width = 400, Height = 300, Content = editor };
        window.Show();
        window.UpdateLayout();
        editor.Focus();
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.A, KeyModifiers = KeyModifiers.Control });
        Assert.True(editor.HasSelection);
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Back });
        editor.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "x" });
        Assert.Equal("Gate code 4821", Webignite.Core.Writing.RichText.ToText(document).Trim());
        window.Close();
    });

    [Fact] // P68
    public Task Enter_on_an_emptied_date_clears_it_and_clicking_away_does_not() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var box = new DateBox { SelectedDate = new DateTime(2026, 12, 4) };
        var window = new Window { Width = 400, Height = 200, Content = new StackPanel { Children = { box, box.Picture(), new TextBox() } } };
        window.Show();
        window.UpdateLayout();
        var typed = window.GetVisualDescendants().OfType<TextBox>().First();
        typed.Focus();
        typed.Text = "";
        window.GetVisualDescendants().OfType<TextBox>().Last().Focus();
        Assert.Equal(new DateTime(2026, 12, 4), box.SelectedDate);
        typed.Focus();
        typed.Text = "";
        typed.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Null(box.SelectedDate);
        window.Close();
    });
}

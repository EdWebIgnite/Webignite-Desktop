using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Webignite.Core.Alerts;
using Webignite.Core.Clients;
using Webignite.Core.Demo;
using Webignite.Core.Finance;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;
using Webignite.Desktop.Controls;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;
using Webignite.Services;

namespace Webignite.Desktop.Tests;

/// <summary>The shell's part of the second pass of docs/bug-review.md, on its windows and pages.</summary>
public sealed class ShellSecondPassPageTests
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static Window Show(Control content, double width = 1000)
    {
        var window = new Window { Width = width, Height = 600, Content = content };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    [Fact] // X48, X55
    public Task Closing_says_everything_that_couldnt_be_saved() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Store.SaveClient(new Client { Id = "c1", Name = "Karoo Coffee" });
        var main = new MainViewModel(app.Services);
        main.GoTo(Page.Clients);
        var clients = Assert.IsType<ClientsViewModel>(main.Current.Page);
        clients.OpenClient(app.Store.GetClient("c1")!);
        clients.Detail!.Name = "";
        main.GoTo(Page.Overview);
        var overview = Assert.IsType<OverviewViewModel>(main.Current.Page);
        overview.DiaryPart.AddCommand.Execute(null);
        overview.DiaryPart.Editor!.Title = "Site visit";
        var said = main.KeepOpenWork();
        Assert.Contains("Karoo Coffee", said, StringComparison.Ordinal);
        Assert.Contains("appointment", said, StringComparison.Ordinal);
        Dispatcher.UIThread.RunJobs();
    });

    [Fact] // X54
    public Task A_half_written_chat_message_waits_while_the_window_is_closed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var chat = new ChatViewModel(app.Services) { Draft = "About the Karoo invoice" };
        chat.Dispose();
        Assert.Equal("About the Karoo invoice", new ChatDraft(app.Store).Text);
        using var again = new ChatViewModel(app.Services);
        Assert.Equal("About the Karoo invoice", again.Draft);
        again.Draft = "";
        app.Services.ChatDraft.Keep();
        Assert.Equal("", new ChatDraft(app.Store).Text);
    });

    [Fact] // X51
    public Task After_a_backup_is_put_back_nothing_syncs_until_it_is_asked_for() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Services.SyncHeld = true;
        Assert.True((await app.Services.SyncNowAsync(full: true)).Skipped);
        Assert.True(app.Store.GetSetting<bool?>("sync-held"));
        await app.Services.SyncNowAsync(byHand: true);
        Assert.False(app.Services.SyncHeld);
        Assert.False(app.Store.GetSetting<bool?>("sync-held"));
    });

    [Fact] // X71
    public Task Put_the_panes_back_gives_the_usual_widths_and_a_drag_only_changes_the_pane_dragged() => Ui.Run(() =>
    {
        static Border Pane(string name, double width)
        {
            var pane = new Border();
            PanelGrid.SetPane(pane, name);
            PanelGrid.SetDefaultWidth(pane, width);
            return pane;
        }
        var layout = Panels.Default("folders", "list", "mail") with { Widths = new Dictionary<string, double> { ["folders"] = 260, ["list"] = 420 } };
        var grid = new PanelGrid { Layout = layout, Children = { Pane("folders", 200), Pane("list", 340), Pane("mail", 300) } };
        var window = Show(grid, 1400);
        ColumnDefinition Of(string name) => grid.ColumnDefinitions[Grid.GetColumn(grid.Children.Single(c => PanelGrid.GetPane(c) == name))];
        Assert.Equal((260, 420), (Of("folders").Width.Value, Of("list").Width.Value));

        var told = new List<(string, double)>();
        grid.Resized += (pane, width) => told.Add((pane, width));
        Of("list").Width = new GridLength(500);
        grid.ReportWidths();
        Assert.Equal([("list", 500d)], told);

        grid.Layout = Panels.Default("folders", "list", "mail");
        Assert.Equal((200, 340), (Of("folders").Width.Value, Of("list").Width.Value));
        window.Close();
    });

    [Fact] // X72
    public Task Esc_in_a_date_box_keeps_the_day_it_had() => Ui.Run(() =>
    {
        var box = new DateBox { SelectedDate = new DateTime(2026, 12, 7) };
        var window = Show(box);
        var picture = box.Picture();
        window.Content = picture;
        Settle(window);
        var typed = picture.GetVisualDescendants().OfType<TextBox>().First();
        typed.Focus();
        typed.Text = DateBox.Written(new DateTime(2026, 12, 20));
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Equal(DateBox.Written(new DateTime(2026, 12, 7)), typed.Text);
        Assert.Equal(new DateTime(2026, 12, 7), box.SelectedDate);
        typed.Text = DateBox.Written(new DateTime(2026, 12, 20));
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal(new DateTime(2026, 12, 20), box.SelectedDate);
        window.Close();
    });

    [Fact] // X70
    public Task Searching_says_it_is_still_looking_before_it_says_nothing() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var search = new QuickSearchViewModel(app.Services, _ => { });
        search.Show();
        search.Query = "zz-nothing-here";
        Assert.True(search.StillLooking);
        Assert.False(search.NothingFound);
        await search.MailLoaded;
        await search.FilesLoaded;
        for (var i = 0; i < 300 && !search.NothingFound; i++)
            await Task.Delay(10);
        Assert.True(search.NothingFound);
        Assert.False(search.StillLooking);
    });

    [Fact] // X76
    public Task Overviews_overdue_tasks_are_mine_only() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Services.Settings.OverviewParts = app.Services.Settings.OverviewParts with { };
        var project = app.Services.Projects.Add(new Project { Id = ProjectRules.NewId(), Name = "Bosveld website" }).Saved!;
        void Add(string title, string who) => app.Services.Projects.AddTask(new ProjectTask
        {
            Id = ProjectRules.NewId(), ProjectId = project.Id, Title = title, Due = Today.AddDays(-2), AssignedTo = who,
        });
        Add("Mine", app.Services.Me().Id);
        Add("Theirs", "somebody-else");
        using var overview = new OverviewViewModel(app.Services);
        Assert.StartsWith("1", overview.TasksCard!.Figure, StringComparison.Ordinal);
    });

    [Fact] // X75
    public Task Esc_in_the_drawer_keeps_a_task_half_typed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Store.SaveTask(new TaskItem { Id = "t1", Title = "Phone the bank", Due = Today });
        var closed = false;
        using var drawer = new TasksDrawerPart(app.Services, () => closed = true);
        drawer.EditToDo("t1");
        drawer.Editing!.Title = "Phone the bank about the card";
        drawer.Back();
        Assert.NotNull(drawer.Editing);
        Assert.True(drawer.Editing.HasProblem);
        drawer.Editing.Title = "Phone the bank";
        drawer.Back();
        Assert.Null(drawer.Editing);
        Assert.False(closed);
        drawer.Back();
        Assert.True(closed);
    });

    [Fact] // X75
    public Task A_reminders_card_goes_when_its_task_is_done_elsewhere() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Services.ShowWindowsNote = (_, _, _) => { };
        var now = new DateTime(2026, 11, 16, 13, 55, 0);
        app.Store.SaveTask(new TaskItem { Id = "t1", Title = "Phone the bank", Due = DateOnly.FromDateTime(now), DueTime = new TimeOnly(14, 0) });
        var main = new MainViewModel(app.Services);
        main.Remind(now);
        Assert.Single(main.ReminderCards);
        app.Store.SaveTask(app.Store.ListTasks().Single() with { Done = true });
        main.Remind(now.AddMinutes(1));
        Assert.Empty(main.ReminderCards);
        Dispatcher.UIThread.RunJobs();
    });

    [Fact] // X63
    public Task The_page_beside_is_the_one_the_keys_are_for_once_it_is_clicked() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Store.SaveClient(new Client { Id = "c1", Name = "Karoo Coffee" });
        var main = new MainViewModel(app.Services);
        main.GoTo(Page.Clients);
        var clients = main.Current;
        main.GoTo(Page.Overview);
        main.ShowBeside(clients, onLeft: false);
        Assert.Same(main.Current, main.Working);
        main.InBeside = true;
        Assert.Same(clients, main.Working);
        ((ClientsViewModel)clients.Page).OpenClient(app.Store.GetClient("c1")!);
        Assert.True(main.GoBack());
        Assert.Null(((ClientsViewModel)clients.Page).Detail);
        main.CloseBeside();
        Assert.False(main.InBeside);
        Assert.Same(main.Current, main.Working);
        Dispatcher.UIThread.RunJobs();
    });

    [Fact] // X64
    public Task A_page_in_its_own_window_goes_back_on_esc() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Services.ShowNote = (_, _, _) => { };
        app.Store.SaveClient(new Client { Id = "c1", Name = "Karoo Coffee" });
        var main = new MainViewModel(app.Services);
        main.GoTo(Page.Clients);
        var host = main.Current;
        var clients = (ClientsViewModel)host.Page;
        clients.OpenClient(app.Store.GetClient("c1")!);
        var asked = false;
        var window = new PageWindow(host, main, _ => false) { ClosingQuietly = true };
        window.SearchAsked += () => asked = true;
        window.Show();
        Settle(window);
        window.FocusManager!.Focus(null);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Null(clients.Detail);
        window.KeyPress(Key.K, Here.IsMac ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.K, "k");
        Assert.True(asked);
        window.Close();
        Dispatcher.UIThread.RunJobs();
    });

    [Fact] // X73
    public Task The_areas_across_the_top_work_with_the_keyboard_and_a_screen_reader() => Ui.Run(() =>
    {
        var picked = new List<string>();
        BarTab Tab(string name, bool on = false) => new(name, "", () => picked.Add(name)) { IsOn = on };
        var bar = new AreaBar { Tabs = [Tab("Overview"), Tab("Business", on: true), Tab("Mail")] };
        var window = Show(bar);
        bar.Focus(NavigationMethod.Tab);
        void Press(Key key, PhysicalKey physical) => window.KeyPress(key, RawInputModifiers.None, physical, null);
        Press(Key.Enter, PhysicalKey.Enter);
        Press(Key.Right, PhysicalKey.ArrowRight);
        Press(Key.Right, PhysicalKey.ArrowRight);
        Press(Key.Enter, PhysicalKey.Enter);
        Press(Key.Home, PhysicalKey.Home);
        Press(Key.Space, PhysicalKey.Space);
        Assert.Equal(["Business", "Mail", "Overview"], picked);

        var tabs = ControlAutomationPeer.CreatePeerForElement(bar).GetChildren();
        Assert.Equal(["Overview", "Business", "Mail"], tabs.Select(t => t.GetName()));
        ((IInvokeProvider)tabs[2]).Invoke();
        Assert.Equal("Mail", picked[^1]);
        window.Close();
    });

    [Fact] // X56, X74
    public Task In_the_airy_style_a_wrong_box_goes_red_and_words_on_a_pdf_have_nothing_round_them() => Ui.Run(() =>
    {
        var wrong = new TextBox { Text = "not a colour", Classes = { "problem" } };
        var fine = new TextBox { Text = "#586BA4" };
        var stamp = new TextBox { Text = "Signed", Classes = { "stamptext" } };
        var window = Show(new StackPanel { Children = { wrong, fine, stamp } });
        window.Classes.Add("look-airy");
        Settle(window);
        static Border Edge(TextBox box) => box.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_BorderElement");
        Assert.True(window.TryFindResource("Attention", window.ActualThemeVariant, out var red));
        Assert.Equal(red, Edge(wrong).BorderBrush);
        Assert.NotEqual(red, Edge(fine).BorderBrush);
        Assert.Equal(0, stamp.MinHeight);
        Assert.Equal(new Thickness(0), stamp.Padding);
        window.Close();
    });

    [Fact] // X68
    public Task A_check_for_updates_that_fails_oddly_ends_and_can_be_tried_again() => Ui.Run(async () =>
    {
        var updates = new UpdateViewModel(() => throw new NotSupportedException("An answer that can't be read"));
        await updates.CheckAsync();
        Assert.False(updates.Checking);
        await updates.CheckAsync();
        Assert.False(updates.Checking);
    });

    [Fact] // X52
    public Task A_pack_made_again_leaves_out_what_moved_and_takes_a_replaced_receipt() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadIfEmpty(demo, Today);
        demo.Settings.PaTools = true;
        var month = demo.Settings.MonthEndResult.Month;
        var pack = demo.Settings.MonthEndResult.Packs.Single(p => p.CompanyId == DemoData.SalesId);
        string[] Receipts() => [.. Directory.GetFiles(Path.Combine(pack.Folder, "Receipts")).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];
        var before = Receipts();
        var own = Path.Combine(pack.Folder, "Receipts", "from the accountant.pdf");
        File.WriteAllText(own, "kept");

        // One spend goes to the other company, and another's receipt is put right.
        var spends = MonthEnd.SpendsFor(demo.Store.ListEntries(month, month.AddMonths(1).AddDays(-1)), DemoData.SalesId, month).Where(s => s.Receipt is not null).ToList();
        var other = demo.Settings.Companies.Companies.First(c => c.Id != DemoData.SalesId).Id;
        demo.Store.SaveEntry(spends[0] with { CompanyId = other });
        var original = demo.Receipts.PathOf(spends[1])!;
        File.WriteAllText(original, "the right receipt");
        File.SetLastWriteTimeUtc(original, DateTime.UtcNow.AddMinutes(5));

        await demo.MonthEnd.EnsureSummaryAsync(pack);
        var now = Receipts();
        Assert.Equal(before.Length, now.Length); // one gone, the accountant's file stays
        Assert.Contains("from the accountant.pdf", now);
        Assert.Contains(Directory.GetFiles(Path.Combine(pack.Folder, "Receipts")), f => File.ReadAllText(f) == "the right receipt");
        var again = demo.Settings.MonthEndResult.Packs.Single(p => p.CompanyId == DemoData.SalesId);
        using var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(again.Folder, again.Zip!));
        Assert.DoesNotContain(zip.Entries, e => e.Name == "from the accountant.pdf");
        Assert.Contains(demo.Settings.MonthEndResult.Problems, p => p.Contains("from the accountant.pdf", StringComparison.Ordinal));
    });
}

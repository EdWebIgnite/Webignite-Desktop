using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Webignite.Core.Documents;
using Webignite.Core.Layout;
using Webignite.Core.Projects;
using Webignite.Desktop.ViewModels;
using Webignite.Desktop.Views;

namespace Webignite.Desktop.Tests;

/// <summary>The back arrow goes back place by place, as a browser's: pages, and what was open on them.</summary>
public sealed class PlaceTrailPageTests
{
    private static (MainViewModel Main, AppServices Demo) Start(TestApp app)
    {
        var demo = AppServices.ForDemo(app.Store);
        DemoLoader.LoadStudio(demo, DateOnly.FromDateTime(DateTime.Today), DateTimeOffset.Now);
        var main = new MainViewModel(demo);
        Dispatcher.UIThread.RunJobs();
        return (main, demo);
    }

    private static string Where(MainViewModel main) => main.Current.Key + ":" + ((main.Current.Page as IHasSpot)?.Spot ?? "");

    [Fact]
    public Task It_goes_back_through_pages_and_what_was_open_on_them() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, demo) = Start(app);
        Assert.False(main.CanStepBack);
        var client = demo.Clients.List()[0];
        var invoice = demo.Documents.List(DocumentKind.Invoice)[0];
        var project = demo.Projects.Get("s-proj-bramley")!;
        List<string> been = [Where(main)];
        void Go(Action go)
        {
            go();
            Dispatcher.UIThread.RunJobs();
            Assert.NotEqual(been[^1], Where(main));
            been.Add(Where(main));
        }
        Go(() => demo.Go.Client(client));
        Go(() => demo.Go.Document(invoice)); // the list isn't a stop: it was opened straight away
        Go(() => demo.Go.Project(project.Id));
        Go(() => ((ProjectsViewModel)main.Current.Page).TimelineViewCommand.Execute(null));
        Go(() => ((ProjectsViewModel)main.Current.Page).OpenTaskById(demo.Projects.AllTasks(project.Id)[0].Id));
        Go(() => demo.Go.To(Page.Calendar));
        Go(() => ((CalendarViewModel)main.Current.Page).IsWeek = !((CalendarViewModel)main.Current.Page).IsWeek);
        Go(() => demo.Go.Settings("mail"));
        Go(() => ((SettingsViewModel)main.Current.Page).Open("backups"));
        Go(() => demo.Go.To(Page.Money));
        Go(() => ((MoneyViewModel)main.Current.Page).IsReports = true);
        Go(() => demo.Go.To(Page.Notes));
        Go(() => demo.Go.Note("s-note-3"));
        Go(() => demo.Go.Person("s-p-pieter"));
        Go(() => demo.Go.To(Page.Tools));

        for (var at = been.Count - 2; at >= 0; at--)
        {
            Assert.True(main.CanStepBack);
            main.BackCommand.Execute(null);
            Assert.Equal(been[at], Where(main));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(been[at], Where(main));
        }
        Assert.False(main.StepBack());
        foreach (var place in been.Skip(1))
        {
            Assert.True(main.StepForward());
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(place, Where(main));
        }
        Assert.False(main.CanStepForward);
    });

    [Fact]
    public Task A_mail_and_its_folder_come_back_and_a_deleted_client_is_passed_over() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, demo) = Start(app);
        demo.Go.To(Page.Mail);
        Dispatcher.UIThread.RunJobs();
        var mail = (MailViewModel)main.Current.Page;
        var folder = mail.CurrentFolder;
        mail.Select(mail.Messages[1]).Forget("test");
        Dispatcher.UIThread.RunJobs();
        var read = mail.Reader!.Summary.Uid;
        var client = demo.Clients.Add("Gone Co");
        demo.Go.Client(client);
        Dispatcher.UIThread.RunJobs();
        demo.Go.Client(demo.Clients.Get("s-bramley")!);
        Dispatcher.UIThread.RunJobs();
        demo.Clients.Delete(client.Id);
        demo.Go.To(Page.Files);
        Dispatcher.UIThread.RunJobs();

        Assert.True(main.StepBack());
        Assert.Equal("Clients:s-bramley", Where(main));
        Assert.True(main.StepBack());
        Assert.Equal((Page.Mail, read), (main.Current.Key, mail.Reader?.Summary.Uid));
        Dispatcher.UIThread.RunJobs();
        Assert.True(main.StepBack());
        Assert.Null(mail.Reader);
        Assert.Equal(folder?.Key, mail.CurrentFolder?.Key);
        Assert.True(main.StepBack());
        Assert.Equal(Page.Overview, main.Current.Key);
    });

    [Fact]
    public Task Esc_closes_what_is_open_and_the_arrow_then_goes_to_the_page_before() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, demo) = Start(app);
        demo.Settings.Appearance = demo.Settings.Appearance with { Menu = MenuKind.Dock, Places = MenuPlaces.Top };
        var window = new MainWindow { DataContext = main, Width = 1300, Height = 800 };
        window.Show();
        void Press(Key key, PhysicalKey physical, RawInputModifiers with = RawInputModifiers.None)
        {
            window.FocusManager!.Focus(null);
            window.KeyPress(key, with, physical, null);
            Dispatcher.UIThread.RunJobs();
        }
        demo.Go.To(Page.Invoices);
        Dispatcher.UIThread.RunJobs();
        demo.Go.Document(demo.Documents.List(DocumentKind.Invoice)[0]);
        Dispatcher.UIThread.RunJobs();
        Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal("Invoices:", Where(main));
        if (!Here.IsMac)
        {
            Press(Key.Left, PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
            Assert.Equal(Page.Overview, main.Current.Key);
            Press(Key.Right, PhysicalKey.ArrowRight, RawInputModifiers.Alt);
            Assert.Equal("Invoices:", Where(main));
        }
        // Esc with nothing open stays put.
        Press(Key.Escape, PhysicalKey.Escape);
        Assert.Equal(Page.Invoices, main.Current.Key);
        window.Close();
    });
}

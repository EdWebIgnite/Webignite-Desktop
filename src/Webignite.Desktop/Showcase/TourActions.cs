using Webignite.Core.Showcase;
using Webignite.Desktop.ViewModels;

namespace Webignite.Desktop.Showcase;

/// <summary>What a tour step needs to see on screen.</summary>
public sealed class TourContext(MainViewModel main, AppServices services, Func<Func<bool>, Task<bool>> waitFor)
{
    public MainViewModel Main => main;
    public AppServices Services => services;

    /// <summary>Waits a little while for something to come true (a page reading its data), and says whether it did.</summary>
    public Task<bool> WaitFor(Func<bool> done) => waitFor(done);

    internal T Page<T>(Page page) where T : ViewModelBase => main.PageOf<T>(page);
}

/// <summary>
/// The things a walkthrough step does on the demo, by the key a step names in <see cref="TourStep.Do"/>: open a mail,
/// a client, a quote, Reports or a project in one of its views. Each only shows what the app already
/// has; nothing is sent, paid, booked or written to Xero or Google. An action can be done again (going
/// back a step) without harm, and returns what puts the page back as it was, run when the tour ends.
/// </summary>
public static class TourActions
{
    public static IReadOnlyDictionary<string, Func<TourContext, Task<Action?>>> All { get; } =
        new Dictionary<string, Func<TourContext, Task<Action?>>>(StringComparer.Ordinal)
        {
            ["walk.mail.open"] = OpenFirstMail,
            ["walk.client"] = c => OpenClient(c, "s-bramley"),
            ["walk.quote"] = OpenFirstQuote,
            ["walk.reports"] = OpenReports,
            ["walk.projects.all"] = ShowAllProjects,
            ["walk.project.overview"] = c => OpenStudioProject(c, p => p.OverviewViewCommand.Execute(null)),
            ["walk.project.board"] = c => OpenStudioProject(c, p => p.BoardViewCommand.Execute(null)),
            ["walk.project.timeline"] = c => OpenStudioProject(c, p => p.TimelineViewCommand.Execute(null)),
        };

    /// <summary>The studio project the walkthrough opens.</summary>
    public const string StudioProject = "s-proj-bramley";

    private static async Task<Action?> OpenFirstMail(TourContext c)
    {
        var mail = c.Page<MailViewModel>(Desktop.Page.Mail);
        if (await c.WaitFor(() => mail.Messages.Count > 0))
            await mail.Select(mail.Messages[0]);
        return null;
    }

    private static Task<Action?> OpenClient(TourContext c, string id)
    {
        if (c.Services.Store.GetClient(id) is { } client)
            c.Services.Go.Client(client);
        return Task.FromResult<Action?>(null);
    }

    private static Task<Action?> OpenFirstQuote(TourContext c)
    {
        if (c.Services.Store.List(Core.Documents.DocumentKind.Quote).OrderByDescending(d => d.Document.Date).FirstOrDefault() is { } quote)
            c.Services.Go.Document(quote);
        return Task.FromResult<Action?>(null);
    }

    private static Task<Action?> OpenReports(TourContext c)
    {
        var money = c.Page<MoneyViewModel>(Desktop.Page.Money);
        money.IsReports = true;
        return Task.FromResult<Action?>(() => money.IsReports = false);
    }

    private static Task<Action?> ShowAllProjects(TourContext c)
    {
        c.Page<ProjectsViewModel>(Desktop.Page.Projects).ShowAll();
        return Task.FromResult<Action?>(null);
    }

    private static Task<Action?> OpenStudioProject(TourContext c, Action<ProjectsViewModel> view)
    {
        var projects = c.Page<ProjectsViewModel>(Desktop.Page.Projects);
        if (projects.Showing != StudioProject)
            projects.OpenProject(StudioProject);
        view(projects);
        return Task.FromResult<Action?>(null);
    }
}

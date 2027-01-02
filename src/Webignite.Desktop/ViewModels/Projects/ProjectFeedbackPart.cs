using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Layout;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// Feedback (ProjectFeedback in Core): each time the client was asked how a milestone, a phase or the project went, with
// their reply linked from the mail and the rating typed in here.
public sealed partial class ProjectFeedbackPart(AppServices services, ProjectsViewModel page) : ViewModelBase
{
    public ObservableCollection<FeedbackRow> Asks { get; } = [];

    /// <summary>What they can be asked about: what is done, the latest first, then the project.</summary>
    [ObservableProperty] public partial IReadOnlyList<FeedbackPoint> Points { get; private set; } = [];
    [ObservableProperty] public partial FeedbackPoint? Point { get; set; }
    [ObservableProperty] public partial string SummaryText { get; private set; } = "";

    public bool Shows => services.Settings.Features.Has(Feature.Feedback);
    public bool NothingYet => Asks.Count == 0;

    internal void Load()
    {
        OnPropertyChanged(nameof(Shows));
        Asks.Clear();
        if (page.open is null || !Shows || services.Projects.Get(page.open.Id) is not { } project)
            return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var ask in ProjectFeedback.Listed(project))
            Asks.Add(new FeedbackRow(ask, today, this));
        var picked = Point?.Id;
        Points = ProjectFeedback.Points(project, services.Projects.Headings(project.Id), services.Projects.AllTasks(project.Id));
        // What was picked stays; else the latest that hasn't been asked about.
        Point = Points.FirstOrDefault(p => p.Id == picked && picked is not null) ?? Points.FirstOrDefault(p => project.Feedback.All(f => f.AboutId != p.Id)) ?? Points[^1];
        SummaryText = NothingYet ? "" : ProjectFeedback.Summary(project);
        OnPropertyChanged(nameof(NothingYet));
    }

    [RelayCommand]
    private void Ask()
    {
        if (page.open is { } project && Point is { } point)
            FeedbackMail.Ask(services, project.Id, point);
    }

    private void Change(Func<Project, Project> change)
    {
        if (page.open is not { } project)
            return;
        page.Ours(() => services.Projects.Change(project.Id, change));
        page.ShowTasks();
    }

    internal void Rate(FeedbackAsk ask, int? rating) => Change(p => ProjectFeedback.Change(p, ask.Id, f => ProjectFeedback.WithRating(f, rating, DateTimeOffset.Now)));

    internal void OpenReply(FeedbackAsk ask)
    {
        if (ask.Reply is { } reply)
            page.OpenMail(reply);
    }

    internal void Remove(FeedbackAsk ask)
    {
        if (page.open is not { } project)
            return;
        Change(p => ProjectFeedback.Remove(p, ask.Id));
        services.OfferUndo($"Took feedback on {ask.About} off", () =>
        {
            services.Projects.Change(project.Id, p => p.Feedback.Any(f => f.Id == ask.Id) ? p : ProjectFeedback.Ask(p, ask));
            page.Refresh();
        });
    }
}

/// <summary>A time the client was asked: what about, who and when, the reply once it's linked, and the rating.</summary>
public sealed partial class FeedbackRow(FeedbackAsk ask, DateOnly today, ProjectFeedbackPart part) : ObservableObject
{
    public string About => ask.About;
    public string Line => ProjectFeedback.Line(ask, today);
    public bool HasReply => ask.Reply is not null;

    public static IReadOnlyList<string> Ratings { get; } =
        ["No rating", .. Enumerable.Range(ProjectFeedback.Lowest, ProjectFeedback.Highest).Select(ProjectFeedback.RatingText)];

    public int RatingIndex
    {
        get => ask.Rating ?? 0;
        set
        {
            if (value >= 0 && value != RatingIndex)
                part.Rate(ask, value == 0 ? null : value);
        }
    }

    [RelayCommand]
    private void OpenReply() => part.OpenReply(ask);

    [RelayCommand]
    private void Remove() => part.Remove(ask);
}

using Webignite.Core.Layout;
using Webignite.Core.Projects;

namespace Webignite.Desktop;

/// <summary>
/// Asking a project's client how it went (<see cref="ProjectFeedback"/>): offered as a note when a milestone is ticked off
/// or the last task of a phase is done, and always a draft the person checks and sends.
/// </summary>
public static class FeedbackMail
{
    /// <summary>A task changed here: offers the mail when that finished a milestone or a phase of a project with a client.</summary>
    public static void OfferAfter(AppServices services, ProjectTask before, ProjectTask after)
    {
        // Everything but a tick is ruled out first, so an ordinary change reads nothing more.
        if (before.Done || !after.Done || !services.Settings.Features.Has(Feature.Feedback) || services.Projects.Get(after.ProjectId) is not { } project
            || (project.ClientId is null && project.People.Count == 0))
            return;
        if (ProjectFeedback.JustFinished(before, after, project, services.Projects.Headings(project.Id), services.Projects.AllTasks(project.Id)) is { } point)
            services.ShowNote?.Invoke($"{point.Name} is done", "Click here to ask the client how it went. You check the mail before it goes.", () => Ask(services, project.Id, point));
    }

    /// <summary>Opens the mail. Once it has gone, the project keeps that it was asked, of whom and when.</summary>
    public static bool Ask(AppServices services, string projectId, FeedbackPoint point)
    {
        if (services.Projects.Get(projectId) is not { } project)
            return false;
        var who = ProjectMailing.WhoGetsIt(services, project);
        return ProjectMailing.Draft(services, project, services.Settings.ProjectMails.Feedback, new Dictionary<string, string> { ["Phase"] = point.Name },
            () => services.Projects.Change(projectId, p => ProjectFeedback.Ask(p, new FeedbackAsk
            {
                Id = ProjectRules.NewId(), About = point.Name, AboutId = point.Id, Asked = DateTimeOffset.Now, AskedOf = who,
            })));
    }

    /// <summary>A mail is the client's reply to one of the asks: linked to it, and a note leads to the rating.</summary>
    public static void Link(AppServices services, Project project, FeedbackAsk ask, Webignite.Core.Mail.MailSummary reply)
    {
        if (services.Projects.Change(project.Id, p => ProjectFeedback.Change(p, ask.Id, f => ProjectFeedback.WithReply(f, reply))).Saved is not null)
            services.ShowNote?.Invoke($"Kept as feedback for {ask.About}", "Click here to type the rating they gave.", () => services.Go.ProjectClient(project.Id));
    }
}

using System.Globalization;
using Webignite.Core.Mail;

namespace Webignite.Core.Projects;

/// <summary>
/// The client asked how a part of the project went: what it was about (a milestone, a phase, or the project itself),
/// who it was asked of and when, the reply once it is linked, and the rating they gave, 1 to 5.
/// </summary>
public sealed record FeedbackAsk
{
    public required string Id { get; init; }

    /// <summary>What it's about, by name, and by the task's or heading's id; null for the whole project.</summary>
    public string About { get; init; } = "";
    public string? AboutId { get; init; }

    public DateTimeOffset Asked { get; init; }
    public string? AskedOf { get; init; }

    /// <summary>Their reply, and the day it was linked or rated.</summary>
    public TaskMail? Reply { get; init; }
    public DateTimeOffset? Answered { get; init; }
    public int? Rating { get; init; }
}

/// <summary>Something a project's client can be asked about: the milestone or phase just finished, or the project.</summary>
public sealed record FeedbackPoint(string? Id, string Name);

/// <summary>
/// Asking the client how it's going at the natural points: a milestone ticked off, or the last task of a phase (a heading)
/// done. Always a mail the person checks and sends; the answer is their reply, linked here, and the rating typed in.
/// </summary>
public static class ProjectFeedback
{
    public const int Lowest = 1;
    public const int Highest = 5;

    /// <summary>
    /// What was just finished with this change and is worth asking about: the milestone ticked off, else the phase whose
    /// last task it was. Null for anything else, for what was asked about before, and for a phase of a single task, which
    /// is a task and not a phase.
    /// </summary>
    public static FeedbackPoint? JustFinished(ProjectTask before, ProjectTask after, Project project, IEnumerable<Heading> headings, IEnumerable<ProjectTask> tasks)
    {
        if (before.Done || !after.Done || after.ParentId is not null || after.ClientNeed || after.IsForm)
            return null;
        var point = after.Milestone ? new FeedbackPoint(after.Id, after.Title.Trim())
            : headings.FirstOrDefault(h => h.Id == after.HeadingId && h.Deleted is null) is { } heading && IsFinished(heading, tasks, least: 2) ? new(heading.Id, heading.Name.Trim()) : null;
        return point is null || point.Name.Length == 0 || project.Feedback.Any(f => f.AboutId == point.Id) ? null : point;
    }

    private static bool IsFinished(Heading heading, IEnumerable<ProjectTask> tasks, int least = 1)
    {
        var under = tasks.Where(t => t.Deleted is null && t.ParentId is null && t.HeadingId == heading.Id).ToList();
        return under.Count >= least && under.All(t => t.Done && !t.ClientNeed && !t.IsForm);
    }

    /// <summary>What they can be asked about now: milestones and phases that are done, the latest first, then the project.</summary>
    public static IReadOnlyList<FeedbackPoint> Points(Project project, IEnumerable<Heading> headings, IEnumerable<ProjectTask> tasks)
    {
        var list = tasks.Where(t => t.Deleted is null).ToList();
        var done = list.Where(t => t is { Milestone: true, Done: true }).Select(t => (Point: new FeedbackPoint(t.Id, t.Title.Trim()), At: ClientNeeds.CameAt(t)))
            .Concat(headings.Where(h => h.Deleted is null && IsFinished(h, list))
                .Select(h => (Point: new FeedbackPoint(h.Id, h.Name.Trim()), At: list.Where(t => t.HeadingId == h.Id).Max(ClientNeeds.CameAt))))
            .Where(p => p.Point.Name.Length > 0).OrderByDescending(p => p.At).Select(p => p.Point);
        return [.. done, new FeedbackPoint(null, project.Name.Trim())];
    }

    public static bool IsWaiting(FeedbackAsk ask) => ask is { Reply: null, Rating: null };

    /// <summary>The newest first.</summary>
    public static IReadOnlyList<FeedbackAsk> Listed(Project project) => [.. project.Feedback.OrderByDescending(f => f.Asked)];

    /// <summary>The latest rating given; null while there is none.</summary>
    public static int? Latest(Project project) => Listed(project).FirstOrDefault(f => f.Rating is not null)?.Rating;

    /// <summary>"Latest 4 of 5, 1 waiting", or "Not asked yet".</summary>
    public static string Summary(Project project)
    {
        var waiting = project.Feedback.Count(IsWaiting);
        string[] parts = [Latest(project) is { } rating ? $"Latest {rating} of {Highest}" : "", waiting > 0 ? $"{waiting} waiting for a reply" : ""];
        return project.Feedback.Count == 0 ? "Not asked yet" : parts.Any(p => p.Length > 0) ? string.Join(", ", parts.Where(p => p.Length > 0)) : "Answered, no rating";
    }

    public static Project Ask(Project project, FeedbackAsk ask) => project with { Feedback = [.. project.Feedback, ask] };

    public static Project Remove(Project project, string id) => project with { Feedback = [.. project.Feedback.Where(f => f.Id != id)] };

    public static Project Change(Project project, string id, Func<FeedbackAsk, FeedbackAsk> change) =>
        project with { Feedback = [.. project.Feedback.Select(f => f.Id == id ? change(f) : f)] };

    /// <summary>Their reply linked. The day of the mail is when they answered.</summary>
    public static FeedbackAsk WithReply(FeedbackAsk ask, MailSummary reply) => ask with { Reply = TaskMail.Of(reply), Answered = reply.Date };

    /// <summary>The rating typed in, 1 to 5, or none.</summary>
    public static FeedbackAsk WithRating(FeedbackAsk ask, int? rating, DateTimeOffset now) => ask with
    {
        Rating = rating is >= Lowest and <= Highest ? rating : null,
        Answered = ask.Reply is not null ? ask.Answered : rating is null ? null : ask.Answered ?? now,
    };

    /// <summary>
    /// What a mail could be the reply to: the asks still waiting, those of the client or person who sent it first, then the
    /// latest asked. <paramref name="clientId"/> is the sender's client, when known.
    /// </summary>
    public static IReadOnlyList<(Project Project, FeedbackAsk Ask)> Waiting(IEnumerable<Project> projects, string? clientId) =>
        [.. projects.Where(p => p.Deleted is null).SelectMany(p => p.Feedback.Where(f => f.Reply is null).Select(f => (Project: p, Ask: f)))
            .OrderByDescending(x => clientId is not null && x.Project.ClientId == clientId).ThenByDescending(x => x.Ask.Asked)];

    /// <summary>"Thandi Nkosi, asked 3 days ago, still waiting", "Thandi Nkosi, answered 12 Jan".</summary>
    public static string Line(FeedbackAsk ask, DateOnly today)
    {
        string Ago(DateTimeOffset at) => Wording.Ago(Math.Max(0, today.DayNumber - DateOnly.FromDateTime(at.LocalDateTime).DayNumber));
        var text = IsWaiting(ask) ? $"asked {Ago(ask.Asked)}, no reply yet" : $"asked {Ago(ask.Asked)}, answered {Ago(ask.Answered ?? ask.Asked)}";
        return string.IsNullOrWhiteSpace(ask.AskedOf) ? Wording.Capital(text) : $"{ask.AskedOf.Trim()}, {text}";
    }

    public static string RatingText(int rating) => rating.ToString(CultureInfo.InvariantCulture) + " of " + Highest.ToString(CultureInfo.InvariantCulture);
}

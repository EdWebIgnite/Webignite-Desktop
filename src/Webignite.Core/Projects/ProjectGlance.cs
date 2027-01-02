namespace Webignite.Core.Projects;

/// <summary>A column of All projects that the rows can be sorted by.</summary>
public enum GlanceSort { Name, Client, Status, Milestone, Progress, Due, Updated, Overdue, Needed, Feedback }

/// <summary>How All projects groups its rows.</summary>
public enum GlanceGroup { None, Status, Client }

/// <summary>Which projects All projects shows: every one, only those shared with your partner, or only this PC's.</summary>
public enum GlanceShared { All, Shared, Personal }

/// <summary>
/// How All projects was left on this PC (setting <c>project-glance</c>): its sort, its filters and its grouping.
/// A client or status filter that no longer matches anything simply shows nothing until it's cleared.
/// </summary>
public sealed record GlanceSettings
{
    public GlanceSort Sort { get; init; } = GlanceSort.Status;
    public bool Descending { get; init; }
    public string? ClientId { get; init; }
    public ProjectHealth? Health { get; init; }
    public GlanceShared Shared { get; init; }
    public bool OverdueOnly { get; init; }
    public GlanceGroup Group { get; init; }

    public bool IsFiltered => ClientId is not null || Health is not null || Shared != GlanceShared.All || OverdueOnly;
}

/// <summary>
/// One running project in All projects: its client, how it's going, its next milestone, how far it has come, when
/// it's due, its last status update, its overdue tasks, and who's on it (your team, then the client's people).
/// </summary>
public sealed record GlanceRow(
    Project Project,
    string ClientName,
    ProjectTask? NextMilestone,
    ProjectProgress Progress,
    DateTimeOffset? LastUpdate,
    IReadOnlyList<string> Team,
    IReadOnlyList<string> ClientPeople)
{
    public ProjectHealth Health => Project.Health;
    public DateOnly? Due => Project.Due;
    public int Overdue => Progress.Late;

    /// <summary>What is still needed from the client, and how much of it is past the day it was needed by.</summary>
    public int Needed { get; init; }
    public int NeededLate { get; init; }

    /// <summary>The client's latest rating, 1 to 5 (<see cref="ProjectFeedback"/>), and whether a reply is still awaited.</summary>
    public int? Rating => ProjectFeedback.Latest(Project);
    public bool FeedbackWaiting => Project.Feedback.Any(ProjectFeedback.IsWaiting);
}

/// <summary>The rules for All projects: every running project in one table, sorted, filtered and grouped.</summary>
public static class ProjectGlance
{
    public const string SettingName = "project-glance-view";

    /// <summary>
    /// The rows for the projects still running (not done, not deleted, not the hidden Everyday project).
    /// <paramref name="teamIds"/> are you and your partner, so who's on it counts only them and not an assistant.
    /// </summary>
    public static IReadOnlyList<GlanceRow> Rows(IEnumerable<Project> projects, IEnumerable<ProjectTask> tasks, Func<string?, string> clientName,
        IReadOnlyCollection<string> teamIds, DateOnly today)
    {
        var byProject = tasks.Where(t => t.Deleted is null).ToLookup(t => t.ProjectId);
        return [.. ProjectRules.Listed(projects, showDone: false).Select(p => Row(p, byProject[p.Id], clientName(p.ClientId), teamIds, today))];
    }

    public static GlanceRow Row(Project project, IEnumerable<ProjectTask> tasks, string clientName, IReadOnlyCollection<string> teamIds, DateOnly today)
    {
        var list = tasks.ToList();
        // Who made it, then whoever has open tasks on it, each once; only people in the team.
        var team = new[] { project.Created.By }.Concat(list.Where(t => !t.Done && t.ParentId is null).Select(t => t.AssignedTo))
            .OfType<string>().Where(teamIds.Contains).Distinct().ToList();
        return new GlanceRow(
            project,
            clientName,
            ProjectOverview.Milestones(list).FirstOrDefault(m => !m.Done),
            ProjectOverview.Progress(list, today),
            project.Updates.Count == 0 ? null : project.Updates.Max(u => u.At),
            team,
            [.. project.People.Select(p => p.ContactId).OfType<string>().Distinct()])
        {
            Needed = list.Count(ClientNeeds.IsOutstanding),
            NeededLate = list.Count(t => ClientNeeds.IsLate(t, today)),
        };
    }

    /// <summary>The rows the filters let through.</summary>
    public static IReadOnlyList<GlanceRow> Filter(IEnumerable<GlanceRow> rows, GlanceSettings settings) =>
        [.. rows.Where(r =>
            (settings.ClientId is null || r.Project.ClientId == settings.ClientId)
            && (settings.Health is null || r.Health == settings.Health)
            && (settings.Shared switch { GlanceShared.Shared => r.Project.Shared, GlanceShared.Personal => !r.Project.Shared, _ => true })
            && (!settings.OverdueOnly || r.Overdue > 0))];

    // Worst first: off track, at risk, on track, then those with no status yet.
    private static int StatusRank(ProjectHealth health) => health switch
    {
        ProjectHealth.OffTrack => 0,
        ProjectHealth.AtRisk => 1,
        ProjectHealth.OnTrack => 2,
        _ => 3,
    };

    /// <summary>
    /// The rows in a column's order. Rows with nothing in that column (no milestone, no due date, no update) go
    /// last either way; ties go by name.
    /// </summary>
    public static IReadOnlyList<GlanceRow> Sorted(IEnumerable<GlanceRow> rows, GlanceSort sort, bool descending)
    {
        var list = rows.ToList();
        IOrderedEnumerable<GlanceRow> ordered = sort switch
        {
            GlanceSort.Client => By(list, r => r.ClientName.Length == 0, r => r.ClientName.ToUpperInvariant(), descending),
            GlanceSort.Status => By(list, _ => false, r => StatusRank(r.Health), descending),
            GlanceSort.Milestone => By(list, r => r.NextMilestone?.Due is null, r => r.NextMilestone?.Due ?? DateOnly.MaxValue, descending),
            GlanceSort.Progress => By(list, r => r.Progress.Total == 0, r => r.Progress.Share, descending),
            GlanceSort.Due => By(list, r => r.Due is null, r => r.Due ?? DateOnly.MaxValue, descending),
            // The most recent update first, the way it's read; descending puts the longest silent first.
            GlanceSort.Updated => By(list, r => r.LastUpdate is null, r => r.LastUpdate ?? DateTimeOffset.MinValue, !descending),
            GlanceSort.Overdue => By(list, _ => false, r => r.Overdue, !descending),
            // The lowest rating first, the way a problem is looked for.
            GlanceSort.Feedback => By(list, r => r.Rating is null, r => r.Rating ?? 0, descending),
            GlanceSort.Needed => By(list, _ => false, r => r.Needed, !descending),
            _ => By(list, _ => false, r => r.Project.Name.ToUpperInvariant(), descending),
        };
        return [.. ordered.ThenBy(r => r.Project.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static IOrderedEnumerable<GlanceRow> By<T>(IEnumerable<GlanceRow> rows, Func<GlanceRow, bool> empty, Func<GlanceRow, T> key, bool descending)
    {
        var first = rows.OrderBy(empty);
        return descending ? first.ThenByDescending(key) : first.ThenBy(key);
    }

    /// <summary>The rows in groups, each under its title: by status (worst first) or by client (A to Z, no client last). One untitled group when not grouped.</summary>
    public static IReadOnlyList<(string Title, IReadOnlyList<GlanceRow> Rows)> Groups(IReadOnlyList<GlanceRow> rows, GlanceGroup group) => group switch
    {
        GlanceGroup.Status => [.. rows.GroupBy(r => r.Health).OrderBy(g => StatusRank(g.Key))
            .Select(g => (g.Key == ProjectHealth.None ? "No status yet" : ProjectLooks.Label(g.Key), (IReadOnlyList<GlanceRow>)[.. g]))],
        GlanceGroup.Client => [.. rows.GroupBy(r => r.ClientName).OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key.Length == 0 ? "No client" : g.Key, (IReadOnlyList<GlanceRow>)[.. g]))],
        _ => rows.Count == 0 ? [] : [("", rows)],
    };

    /// <summary>"7 of 12", or "No tasks" when there are none.</summary>
    public static string ProgressText(ProjectProgress progress) => progress.Total == 0 ? "No tasks" : $"{progress.Done} of {progress.Total}";

    /// <summary>When the last status update was posted: "today", "yesterday", "5 days ago", or "None yet".</summary>
    public static string UpdatedText(DateTimeOffset? at, DateOnly today, TimeZoneInfo zone) =>
        at is { } when ? Wording.Ago(today.DayNumber - DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(when, zone).DateTime).DayNumber) : "None yet";

    /// <summary>A short line for the filters in force, e.g. "2 of 5 projects", or "5 projects" with none.</summary>
    public static string CountText(int shown, int all) => shown == all ? Wording.Count(all, "project") : $"{shown} of {Wording.Count(all, "project")}";
}

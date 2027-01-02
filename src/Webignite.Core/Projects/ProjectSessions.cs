using System.Globalization;
using System.Text;
using Webignite.Core.Calendar;
using Webignite.Core.Writing;

namespace Webignite.Core.Projects;

/// <summary>
/// A meeting, workshop or call of a project: when it is, who is there, and the notes. The calendar entry stays in the
/// diary; only its id is kept, with a copy of its title and time so this still reads well once the entry is gone.
/// </summary>
public sealed record ProjectSession
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required DateOnly Date { get; init; }

    /// <summary>Empty for a whole day.</summary>
    public TimeOnly? Start { get; init; }
    public TimeOnly? End { get; init; }
    public string Place { get; init; } = "";

    /// <summary>The entry in the diary (<see cref="CalendarEvent.Id"/>), when it has one.</summary>
    public string? EventId { get; init; }

    /// <summary>Who is there, names with commas between them.</summary>
    public string Who { get; init; } = "";

    public string Notes { get; init; } = "";

    /// <summary>The notes' formatting, when they have any (<see cref="RichNotes"/>).</summary>
    public string NotesHtml { get; init; } = "";

    /// <summary>The actions already made into tasks, as they read in the notes, a line each.</summary>
    public string Made { get; init; } = "";

    /// <summary>When the notes were last mailed.</summary>
    public DateTimeOffset? Mailed { get; init; }
}

/// <summary>
/// A project's meetings with their outcomes: a line of the notes with a tick box is an action, and the ones not ticked
/// off become tasks of the project in one step, each knowing the meeting it came from (<see cref="ProjectTask.SessionId"/>).
/// </summary>
public static class ProjectSessions
{
    /// <summary>A meeting in the diary as one of the project's. <paramref name="name"/> turns an invited address into a name when it's known.</summary>
    public static ProjectSession Of(CalendarEvent entry, Func<string, string> name) => WithEvent(new ProjectSession
    {
        Id = ProjectRules.NewId(), Title = entry.Title, Date = entry.Date, EventId = entry.Id,
        Who = Names(entry.Attendees.Select(name)),
    }, entry);

    /// <summary>The copy of the title and time as the diary has them now.</summary>
    public static ProjectSession WithEvent(ProjectSession session, CalendarEvent entry) => session with
    {
        Title = entry.Title.Trim(), Date = entry.Date, Start = entry.Start, End = entry.End, Place = entry.Location?.Trim() ?? "",
    };

    /// <summary>The people named, tidied: one comma between each, and nobody twice.</summary>
    public static string Names(IEnumerable<string> people) =>
        string.Join(", ", people.SelectMany(p => p.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct(StringComparer.OrdinalIgnoreCase));

    public static IReadOnlyList<string> People(ProjectSession session) =>
        session.Who.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Still to come: it isn't over yet.</summary>
    public static bool IsAhead(ProjectSession session, DateTime now) =>
        session.Date.ToDateTime(session.End ?? session.Start ?? TimeOnly.MaxValue) >= now;

    /// <summary>What is coming up, the soonest first.</summary>
    public static IReadOnlyList<ProjectSession> Ahead(Project project, DateTime now) =>
        [.. project.Sessions.Where(s => IsAhead(s, now)).OrderBy(s => s.Date).ThenBy(s => s.Start)];

    /// <summary>What has been, the latest first.</summary>
    public static IReadOnlyList<ProjectSession> Past(Project project, DateTime now) =>
        [.. project.Sessions.Where(s => !IsAhead(s, now)).OrderByDescending(s => s.Date).ThenByDescending(s => s.Start)];

    /// <summary>The project this diary entry is a meeting of; null for none.</summary>
    public static Project? ProjectOf(IEnumerable<Project> projects, string eventId) =>
        projects.FirstOrDefault(p => p.Deleted is null && p.Sessions.Any(s => s.EventId == eventId));

    /// <summary>"Kick-off tomorrow at 10:00, and 2 more", or how many there have been.</summary>
    public static string Summary(Project project, DateTime now)
    {
        var ahead = Ahead(project, now);
        if (ahead.Count == 0)
            return project.Sessions.Count == 0 ? "None yet" : $"None coming up, {Wording.Count(project.Sessions.Count, "meeting")} so far";
        var next = ahead[0];
        return $"{next.Title} {Wording.DayPut(next.Date, DateOnly.FromDateTime(now))}" + (next.Start is { } at ? $" at {at.ToString("HH:mm", CultureInfo.InvariantCulture)}" : "")
            + (ahead.Count > 1 ? $", and {ahead.Count - 1} more" : "");
    }

    /// <summary>"Tuesday 5 January, 10:00 to 11:00, Boardroom", as dates are shown on this PC.</summary>
    public static string When(ProjectSession session, CultureInfo culture)
    {
        static string T(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
        return session.Date.ToString("dddd d MMMM yyyy", culture) + (session.Start is { } start ? ", " + T(start) + (session.End is { } end ? " to " + T(end) : "") : "")
            + (session.Place.Length > 0 ? ", " + session.Place : "");
    }

    /// <summary>The lines marked as actions: each line with a tick box that isn't ticked, once.</summary>
    public static IReadOnlyList<string> Actions(RichDocument notes) =>
        [.. notes.Blocks.OfType<TextBlock>().Where(b => b is { List: ListKind.Check, Checked: false }).Select(b => b.Text.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The actions that aren't tasks yet.</summary>
    public static IReadOnlyList<string> ActionsLeft(ProjectSession session, RichDocument notes)
    {
        var made = session.Made.Split('\n').ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Actions(notes).Where(a => !made.Contains(a))];
    }

    public static ProjectSession WithMade(ProjectSession session, IEnumerable<string> actions) =>
        session with { Made = string.Join('\n', session.Made.Split('\n', StringSplitOptions.RemoveEmptyEntries).Concat(actions).Distinct(StringComparer.OrdinalIgnoreCase)) };

    public static ProjectSession WithoutMade(ProjectSession session, IReadOnlyCollection<string> actions) =>
        session with { Made = string.Join('\n', session.Made.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(m => !actions.Contains(m, StringComparer.OrdinalIgnoreCase))) };

    public static ProjectSession WithNotes(ProjectSession session, RichDocument notes)
    {
        var (text, html) = RichNotes.Write(notes);
        return session with { Notes = text, NotesHtml = html };
    }

    public static RichDocument Notes(ProjectSession session) => RichNotes.Read(session.Notes, session.NotesHtml);

    /// <summary>The tasks that came out of the meeting: what is open first, the soonest due on top.</summary>
    public static IReadOnlyList<ProjectTask> Tasks(ProjectSession session, IEnumerable<ProjectTask> tasks) =>
        [.. tasks.Where(t => t.SessionId == session.Id && t.Deleted is null).OrderBy(t => t.Done).ThenBy(t => t.Due ?? DateOnly.MaxValue).ThenBy(t => t.Order)];

    /// <summary>
    /// The notes and the actions as they go in the mail. The actions are the tasks made of them, with who and by when as
    /// they are now, then any not made into tasks yet. In English whatever the PC.
    /// </summary>
    public static (string Notes, string Actions) MailText(ProjectSession session, IEnumerable<ProjectTask> tasks, Func<ProjectTask, string?> who)
    {
        var notes = Notes(session);
        var without = new RichDocument();
        without.Blocks.AddRange(notes.Blocks.Where(b => b is not TextBlock { List: ListKind.Check }));
        var lines = new List<string>();
        foreach (var task in Tasks(session, tasks))
        {
            string[] about = [who(task)?.Trim() ?? "", task.Done ? "done" : task.Due is { } due ? "by " + due.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) : ""];
            lines.Add("- " + task.Title.Trim() + (about.Any(a => a.Length > 0) ? $" ({string.Join(", ", about.Where(a => a.Length > 0))})" : ""));
        }
        lines.AddRange(ActionsLeft(session, notes).Select(a => "- " + a));
        return (RichText.ToText(without).Trim(), lines.Count == 0 ? "None." : string.Join('\n', lines));
    }

    /// <summary>
    /// What a brief for a meeting says of its project: the meeting before it, with what came out of it that is still open, and
    /// what the client still has to send. Empty when the entry isn't one of a project's meetings.
    /// </summary>
    public static IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)> ForBrief(CalendarEvent meeting, IReadOnlyList<Project> projects, IEnumerable<ProjectTask> tasks, DateOnly today)
    {
        if (ProjectOf(projects, meeting.Id) is not { } project)
            return [];
        var theirs = tasks.Where(t => t.ProjectId == project.Id && t.Deleted is null).ToList();
        var sections = new List<(string, IReadOnlyList<string>)>();
        string Line(ProjectTask t) => t.Title.Trim() + (t.Due is { } due ? $" (due {Wording.Day(due, today)})" : "");
        var before = project.Sessions.Where(s => s.EventId != meeting.Id && (s.Date < meeting.Date || (s.Date == meeting.Date && s.Start < meeting.Start)))
            .OrderByDescending(s => s.Date).ThenByDescending(s => s.Start).FirstOrDefault();
        if (before is not null)
        {
            var text = new StringBuilder(before.Title).Append(", ").Append(Wording.Day(before.Date, today));
            if (before.Who.Length > 0)
                text.Append(", with ").Append(before.Who);
            sections.Add(("Last meeting of " + project.Name.Trim(), [text.ToString()]));
        }
        var open = theirs.Where(t => t.SessionId is not null && !t.Done && !t.ClientNeed).OrderBy(t => t.Due ?? DateOnly.MaxValue).Select(Line).ToList();
        if (open.Count > 0)
            sections.Add(("Still open from earlier meetings", open));
        var needs = ClientNeeds.Outstanding(theirs).Select(Line).ToList();
        if (needs.Count > 0)
            sections.Add(("Still needed from the client", needs));
        return sections;
    }
}

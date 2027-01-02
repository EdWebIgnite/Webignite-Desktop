using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Layout;
using Webignite.Core.Projects;

namespace Webignite.Desktop;

/// <summary>
/// A diary entry as one of a project's meetings (<see cref="ProjectSessions"/>): linked from the calendar's right-click
/// menu, taken off again, and the project's copy of its title and time kept as the diary has them.
/// </summary>
public static class MeetingLinks
{
    public static bool IsOn(AppServices services) => services.Settings.Features.Has(Feature.Sessions);

    /// <summary>The lines for an entry: its notes and taking it off for one of a project's meetings, else the projects it can go on.</summary>
    public static IEnumerable<MenuLine> Menu(AppServices services, CalendarEvent entry)
    {
        if (!IsOn(services) || DayPlan.IsBlock(entry))
            yield break;
        var projects = services.Projects.Projects();
        if (ProjectSessions.ProjectOf(projects, entry.Id) is { } on)
        {
            yield return new MenuLine("Open the notes", () => services.Go.ProjectClient(on.Id, on.Sessions.First(s => s.EventId == entry.Id).Id)) { Tip = $"A meeting of {on.Name}" };
            yield return new MenuLine($"Take it off {on.Name}", () => Unlink(services, on.Id, on.Sessions.First(s => s.EventId == entry.Id)));
            yield break;
        }
        var client = services.Clients.Find(entry.Customer)?.Id;
        var running = ProjectRules.Listed(projects, false).OrderByDescending(p => client is not null && p.ClientId == client)
            .Select(p => new MenuLine(p.Name, () => Link(services, p, entry))).ToList();
        if (running.Count > 0)
            yield return new MenuLine("Link to a project") { Items = running };
    }

    public static void Link(AppServices services, Project project, CalendarEvent entry)
    {
        var session = ProjectSessions.Of(entry, who => NameOf(services, who));
        if (services.Projects.Change(project.Id, p => p with { Sessions = [.. p.Sessions, session] }).Saved is null)
            return;
        services.OfferOpen($"{session.Title} is a meeting of {project.Name}", () => services.Go.ProjectClient(project.Id, session.Id), () => Drop(services, project.Id, session.Id));
    }

    /// <summary>Off the project, its notes with it; the diary keeps the entry. Undo puts it back.</summary>
    public static void Unlink(AppServices services, string projectId, ProjectSession session, Action? refresh = null)
    {
        Drop(services, projectId, session.Id);
        refresh?.Invoke();
        services.OfferUndo($"Took {session.Title} off the project" + (session.EventId is { } id && services.Store.GetEvent(id) is not null ? ". It's still in the diary" : ""), () =>
        {
            services.Projects.Change(projectId, p => p.Sessions.Any(s => s.Id == session.Id) ? p : p with { Sessions = [.. p.Sessions, session] });
            refresh?.Invoke();
        });
    }

    internal static void Drop(AppServices services, string projectId, string sessionId) =>
        services.Projects.Change(projectId, p => p with { Sessions = [.. p.Sessions.Where(s => s.Id != sessionId)] });

    internal static void Change(AppServices services, string projectId, string sessionId, Func<ProjectSession, ProjectSession> change) =>
        services.Projects.Change(projectId, p => p with { Sessions = [.. p.Sessions.Select(s => s.Id == sessionId ? change(s) : s)] });

    /// <summary>Takes over a new title, day or time from the diary. Nothing is written while they're the same.</summary>
    public static void Refresh(AppServices services, Project project)
    {
        foreach (var session in project.Sessions.Where(s => s.EventId is not null))
            if (services.Store.GetEvent(session.EventId!) is { } entry && ProjectSessions.WithEvent(session, entry) != session)
                Change(services, project.Id, session.Id, s => ProjectSessions.WithEvent(s, entry));
    }

    public static string NameOf(AppServices services, string nameOrAddress) =>
        ContactRules.Named(services.Contacts.List(), nameOrAddress)?.Name ?? nameOrAddress.Trim();

    /// <summary>The addresses of the people who were there, as Contacts has them, my own mailboxes left out. Names with no address are given too.</summary>
    public static (IReadOnlyList<string> Addresses, IReadOnlyList<string> Without) Addresses(AppServices services, ProjectSession session)
    {
        var mine = services.Store.ListMailAccounts().Select(a => a.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var contacts = services.Contacts.List();
        var team = services.Team();
        var found = new List<string>();
        var without = new List<string>();
        foreach (var name in ProjectSessions.People(session))
        {
            var address = ContactRules.Named(contacts, name)?.Email ?? (name.Contains('@', StringComparison.Ordinal) ? name : null);
            if (address is not null && !mine.Contains(address))
                found.Add(address);
            else if (address is null && !string.Equals(name, team.Me?.Name, StringComparison.OrdinalIgnoreCase))
                without.Add(name);
        }
        return ([.. found.Distinct(StringComparer.OrdinalIgnoreCase)], without);
    }
}

using Webignite.Core.Clients;

namespace Webignite.Core.Projects;

/// <summary>
/// The people on a project's client side (<see cref="Project.People"/>): who they are in Contacts, their role here,
/// and whether updates go to them. Mail about the project goes to the people who get updates: the first in To, the
/// rest in Cc. While nobody on the project is ticked for updates, it goes to the client's own people for project mail
/// (<see cref="ClientMailTo"/>), so a project nobody has set up still mails the right people.
/// </summary>
public static class ProjectPeople
{
    /// <summary>The roles offered before any have been used.</summary>
    public static readonly IReadOnlyList<string> UsualRoles = ["Decision maker", "Day-to-day contact", "Finance"];

    public static string NewId() => Guid.CreateVersion7().ToString("N");

    /// <summary>The people who are filled in, in order; roles from a template still waiting for someone are left out.</summary>
    public static IReadOnlyList<ProjectPerson> Filled(Project project) => [.. project.People.Where(p => p.ContactId is not null)];

    /// <summary>Whether this person in Contacts is on the project already.</summary>
    public static bool IsOn(Project project, string contactId) => project.People.Any(p => p.ContactId == contactId);

    /// <summary>
    /// The project with someone added, at the end, with a role and whether they get updates. Someone already on it is
    /// left as they are. When a role from a template is waiting with the same name, they fill it instead.
    /// </summary>
    public static Project Add(Project project, string contactId, string role, bool getsUpdates, string? id = null)
    {
        if (IsOn(project, contactId))
            return project;
        var clean = role.Trim();
        if (clean.Length > 0 && project.People.FirstOrDefault(p => p.ContactId is null && string.Equals(p.Role, clean, StringComparison.OrdinalIgnoreCase)) is { } slot)
            return Fill(project, slot.Id, contactId, getsUpdates);
        return project with { People = [.. project.People, new ProjectPerson { Id = id ?? NewId(), ContactId = contactId, Role = clean, GetsUpdates = getsUpdates }] };
    }

    /// <summary>The project with a waiting role filled by someone from Contacts. Nothing changes if they're on it already.</summary>
    public static Project Fill(Project project, string id, string contactId, bool getsUpdates) =>
        IsOn(project, contactId) ? project : Change(project, id, p => p with { ContactId = contactId, GetsUpdates = getsUpdates });

    public static Project WithRole(Project project, string id, string role) => Change(project, id, p => p with { Role = role.Trim() });

    public static Project WithUpdates(Project project, string id, bool getsUpdates) => Change(project, id, p => p with { GetsUpdates = getsUpdates });

    /// <summary>The project without this person (or waiting role). Undo puts them back with <see cref="PutBack"/>.</summary>
    public static Project Remove(Project project, string id) => project with { People = [.. project.People.Where(p => p.Id != id)] };

    /// <summary>Undo for <see cref="Remove"/>: the person back where they were, unless they're already back.</summary>
    public static Project PutBack(Project project, ProjectPerson person, int at)
    {
        if (project.People.Any(p => p.Id == person.Id) || person.ContactId is { } contact && IsOn(project, contact))
            return project;
        var list = project.People.ToList();
        list.Insert(Math.Clamp(at, 0, list.Count), person);
        return project with { People = list };
    }

    private static Project Change(Project project, string id, Func<ProjectPerson, ProjectPerson> change) =>
        project with { People = [.. project.People.Select(p => p.Id == id ? change(p) : p)] };

    /// <summary>
    /// Roles to suggest while typing one: those already used on projects, most used first, then people's own roles in
    /// Contacts, then the usual ones. Each once, whatever its case.
    /// </summary>
    public static IReadOnlyList<string> Suggestions(IEnumerable<Project> projects, IEnumerable<Person> contacts)
    {
        var used = projects.Where(p => p.Deleted is null).SelectMany(p => p.People).Select(p => p.Role.Trim()).Where(r => r.Length > 0)
            .GroupBy(r => r, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.First());
        var own = contacts.Select(c => c.Role?.Trim() ?? "").Where(r => r.Length > 0).Order(StringComparer.OrdinalIgnoreCase);
        return [.. used.Concat(own).Concat(UsualRoles).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The roles a template keeps from a project: each role once, in order, without the people.</summary>
    public static IReadOnlyList<string> TemplateRoles(Project? project) =>
        project is null ? [] : [.. project.People.Select(p => p.Role.Trim()).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>A template's roles as rows waiting for someone, for a project made from it.</summary>
    public static IReadOnlyList<ProjectPerson> Slots(IEnumerable<string> roles) =>
        [.. roles.Select(r => r.Trim()).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Select(r => new ProjectPerson { Id = NewId(), Role = r })];

    /// <summary>A template's roles added to a project that has people already: only roles it doesn't have yet.</summary>
    public static IReadOnlyList<ProjectPerson> WithSlots(IReadOnlyList<ProjectPerson> people, IEnumerable<string> roles) =>
        [.. people, .. Slots(roles.Where(r => !people.Any(p => string.Equals(p.Role, r.Trim(), StringComparison.OrdinalIgnoreCase))))];

    /// <summary>Whether the project's own people get its mail: someone on it is ticked for updates.</summary>
    public static bool HasOwnUpdates(Project project) => project.People.Any(p => p.ContactId is not null && p.GetsUpdates);

    /// <summary>
    /// Who mail about the project goes to: the people ticked for updates, the first with an address in To and the rest
    /// in Cc; while nobody is ticked, the client's own people for project mail. To is null when nobody has an address.
    /// </summary>
    public static (Person? To, IReadOnlyList<Person> Cc) Recipients(Project project, Client? client, Func<string, Person?> person)
    {
        if (!HasOwnUpdates(project))
            return client is null ? (null, []) : ClientMailTo.Recipients(client, MailFor.Projects, person);
        var people = project.People.Where(p => p.GetsUpdates && p.ContactId is not null).Select(p => person(p.ContactId!))
            .OfType<Person>().Where(p => p.Email is { Length: > 0 }).DistinctBy(p => p.Id).ToList();
        return (people.FirstOrDefault(), people.Skip(1).ToList());
    }
}

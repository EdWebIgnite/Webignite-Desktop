using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Layout;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

// The People section on a project's Overview: the client's people on it (from Contacts), each with their role here and
// whether updates go to them. Roles from a template wait for someone to fill them. Mail about the project goes to the
// people who get updates, or to the client's own people for project mail while nobody is ticked (ProjectPeople).
// Switched off in Settings, Features (People on projects), the section isn't shown and the people are kept.
public sealed partial class ProjectPeoplePart(AppServices services, ProjectsViewModel page) : ViewModelBase
{
    public ObservableCollection<ProjectPersonRow> People { get; } = [];

    /// <summary>Shown while People on projects is switched on.</summary>
    public bool Shows => services.Settings.Features.Has(Feature.ProjectPeople);

    public bool NoPeople => People.Count == 0;

    /// <summary>Who mail about the project goes to now, in a line under the list.</summary>
    [ObservableProperty] public partial string UpdatesLine { get; private set; } = "";

    /// <summary>The add form is open: picking someone new, or someone for a role that waits (<see cref="FillingId"/>).</summary>
    [ObservableProperty] public partial bool IsAdding { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNewContact), nameof(AddText))]
    public partial string NewPerson { get; set; } = "";

    /// <summary>The address for someone typed who isn't in Contacts yet: Add puts them in Contacts under the project's client too.</summary>
    [ObservableProperty] public partial string NewEmail { get; set; } = "";

    /// <summary>A name typed that isn't in Contacts: the form asks for their address and Add makes them a contact.</summary>
    public bool IsNewContact => NewPerson.Trim().Length > 0 && !byChoice.ContainsKey(NewPerson.Trim()) && !already.Contains(NewPerson.Trim());

    public string AddText => IsNewContact ? "Add to Contacts and the project" : "Add";
    [ObservableProperty] public partial string NewRole { get; set; } = "";
    [ObservableProperty] public partial bool NewGetsUpdates { get; set; } = true;

    /// <summary>The role waiting for someone that the form fills, or null when it adds someone new.</summary>
    [ObservableProperty] public partial string? FillingId { get; private set; }

    /// <summary>People in Contacts to pick from, the project's client's first, by the name the box shows.</summary>
    public ObservableCollection<string> PersonChoices { get; } = [];

    /// <summary>Roles to suggest: those used on projects, people's own roles, then the usual ones.</summary>
    public ObservableCollection<string> RoleChoices { get; } = [];

    private Dictionary<string, string> byChoice = new(StringComparer.OrdinalIgnoreCase);

    // Names of those on the project now, who aren't offered.
    private HashSet<string> already = new(StringComparer.OrdinalIgnoreCase);

    internal void Load()
    {
        OnPropertyChanged(nameof(Shows));
        People.Clear();
        if (page.open is not { } project || !Shows)
        {
            OnPropertyChanged(nameof(NoPeople));
            return;
        }
        foreach (var person in project.People)
            People.Add(new ProjectPersonRow(person, person.ContactId is { } id ? services.Contacts.Get(id) : null, this));
        UpdatesLine = Line(project);
        OnPropertyChanged(nameof(NoPeople));
    }

    private string Line(Project project)
    {
        var client = project.ClientId is { } id ? services.Clients.Get(id) : null;
        var (to, cc) = ProjectPeople.Recipients(project, client, services.Contacts.Get);
        var names = string.Join(", ", new[] { to }.Concat(cc).OfType<Person>().Select(p => p.Name));
        if (ProjectPeople.HasOwnUpdates(project))
            return names.Length > 0 ? $"Updates go to {names}." : "Nobody ticked for updates has an email address in Contacts yet.";
        if (client is null)
            return "Tick Gets updates for whoever project mail should go to.";
        return names.Length > 0
            ? $"Nobody is ticked for updates, so project mail goes to {client.Name}'s people for project mail: {names}."
            : "Tick Gets updates for whoever project mail should go to.";
    }

    private void FillChoices()
    {
        var clientId = page.open?.ClientId;
        var contacts = services.Contacts.List();
        var on = page.open?.People.Select(p => p.ContactId).OfType<string>().ToHashSet() ?? [];
        var ordered = contacts.Where(c => !on.Contains(c.Id))
            .OrderByDescending(c => c.ClientId is not null && c.ClientId == clientId).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        // A name shown twice gets its address, so the two can be told apart.
        var twice = ordered.GroupBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        byChoice = new(StringComparer.OrdinalIgnoreCase);
        already = new(contacts.Where(c => on.Contains(c.Id)).Select(c => c.Name.Trim()), StringComparer.OrdinalIgnoreCase);
        PersonChoices.Clear();
        foreach (var c in ordered)
        {
            var shown = twice.Contains(c.Name) && c.Email is { Length: > 0 } email ? $"{c.Name} ({email})" : c.Name;
            if (byChoice.TryAdd(shown, c.Id))
                PersonChoices.Add(shown);
        }
        RoleChoices.Clear();
        foreach (var role in ProjectPeople.Suggestions(services.Projects.Projects(), contacts))
            RoleChoices.Add(role);
    }

    [RelayCommand]
    private void StartAdd() => Open(null, "");

    internal void StartFill(ProjectPersonRow row) => Open(row.Person.Id, row.Role);

    private void Open(string? filling, string role)
    {
        FillChoices();
        FillingId = filling;
        NewPerson = "";
        NewEmail = "";
        NewRole = role;
        NewGetsUpdates = true;
        IsAdding = true;
        page.Message = "";
    }

    [RelayCommand]
    private void CancelAdd()
    {
        IsAdding = false;
        FillingId = null;
        NewPerson = "";
        NewEmail = "";
        NewRole = "";
    }

    [RelayCommand]
    private void Add()
    {
        if (page.open is null)
            return;
        var name = NewPerson.Trim();
        if (name.Length == 0)
        {
            page.Message = "Pick someone from Contacts, or type a new person's name.";
            return;
        }
        if (!byChoice.TryGetValue(name, out var contactId))
        {
            if (already.Contains(name))
            {
                page.Message = $"{name} is already on this project. For someone else of that name, add them in Contacts first, then pick them here.";
                return;
            }
            // Someone new: made a contact under the project's client, then added.
            var email = NewEmail.Trim();
            var (made, problems) = services.Contacts.Save(new Person
            {
                Id = Person.NewId(), Name = name, ClientId = page.open.ClientId,
                Emails = email.Length == 0 ? [] : [new ContactWay("Work", email)],
            });
            if (made is null)
            {
                page.Message = string.Join(" ", problems);
                return;
            }
            contactId = made.Id;
        }
        var role = NewRole.Trim();
        var filling = FillingId;
        var updates = NewGetsUpdates;
        Change(p => filling is { } slot
            ? ProjectPeople.WithRole(ProjectPeople.Fill(p, slot, contactId, updates), slot, role)
            : ProjectPeople.Add(p, contactId, role, updates));
        CancelAdd();
    }

    internal void SetRole(ProjectPersonRow row, string role)
    {
        if (role.Trim() != row.Person.Role)
            Change(p => ProjectPeople.WithRole(p, row.Person.Id, role));
    }

    internal void SetUpdates(ProjectPersonRow row, bool getsUpdates) => Change(p => ProjectPeople.WithUpdates(p, row.Person.Id, getsUpdates));

    /// <summary>Takes someone (or a waiting role) off the project; Undo puts them back where they were.</summary>
    internal void Remove(ProjectPersonRow row)
    {
        if (page.open is not { } project)
            return;
        var person = row.Person;
        var at = project.People.ToList().FindIndex(p => p.Id == person.Id);
        var projectId = project.Id;
        Change(p => ProjectPeople.Remove(p, person.Id));
        services.OfferUndo(person.ContactId is null ? $"Removed the role {person.Role}" : $"Took {row.Name} off the project", () =>
        {
            services.Projects.Change(projectId, p => ProjectPeople.PutBack(p, person, at));
            page.Refresh();
        });
    }

    private void Change(Func<Project, Project> change)
    {
        if (page.open is null)
            return;
        var (saved, problems) = page.Ours(() => services.Projects.Change(page.open.Id, change));
        if (saved is null)
        {
            page.Message = string.Join(" ", problems);
            return;
        }
        page.open = saved;
        page.Message = "";
        Load();
    }
}

/// <summary>One person on a project's client side, or a role that waits for someone.</summary>
public sealed partial class ProjectPersonRow(ProjectPerson person, Person? contact, ProjectPeoplePart part) : ObservableObject
{
    public ProjectPerson Person { get; } = person;

    /// <summary>A role from a template with nobody in it yet.</summary>
    public bool IsWaiting => Person.ContactId is null;

    public bool IsFilled => !IsWaiting;

    public string Name => contact?.Name ?? (IsWaiting ? "" : "Not in Contacts any more");

    public string Email => contact?.Email ?? "";

    public bool HasEmail => Email.Length > 0;

    public string Role
    {
        get => Person.Role;
        set => part.SetRole(this, value ?? "");
    }

    /// <summary>The role, or a word in its place while it has none.</summary>
    public string RoleShown => Person.Role.Length > 0 ? Person.Role : "No role";

    public bool GetsUpdates
    {
        get => Person.GetsUpdates;
        set => part.SetUpdates(this, value);
    }

    public IReadOnlyList<string> RoleChoices => part.RoleChoices;

    [RelayCommand]
    private void Fill() => part.StartFill(this);

    [RelayCommand]
    private void Remove() => part.Remove(this);
}

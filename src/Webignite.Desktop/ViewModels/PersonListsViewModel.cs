using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Overview;
using Webignite.Core.Projects;

namespace Webignite.Desktop.ViewModels;

/// <summary>
/// Lists, in the Planner: one list for each person worked for (Settings, Companies, People you work for), with everything they
/// asked for and where it stands (<see cref="PersonLists"/>). Draft the update opens a short status mail to them, and
/// Add to Monday's agenda opens the weekly call's agenda with a section for each person; both are drafts in Mail,
/// sent only when the person clicks Send.
/// </summary>
public sealed partial class PersonListsViewModel : ViewModelBase, IHasSpot, IRefreshable
{
    private readonly AppServices services;
    private PersonList? list;

    public PersonListsViewModel(AppServices services)
    {
        this.services = services;
        Refresh();
    }

    public ObservableCollection<PersonTabRow> People { get; } = [];
    public ObservableCollection<PersonSectionRow> Sections { get; } = [];

    public bool HasPeople => People.Count > 0;
    public bool NoPeople => People.Count == 0;

    [ObservableProperty] public partial string Heading { get; private set; } = "";
    [ObservableProperty] public partial string Summary { get; private set; } = "";
    [ObservableProperty] public partial string Message { get; set; } = "";

    /// <summary>The person whose list is showing, by id.</summary>
    public string? Showing { get; private set; }

    public void Refresh()
    {
        var people = PlannerPicks.People(services);
        People.Clear();
        foreach (var person in people)
            People.Add(new PersonTabRow(person, this));
        OnPropertyChanged(nameof(HasPeople));
        OnPropertyChanged(nameof(NoPeople));
        Show(people.FirstOrDefault(p => p.Id == Showing)?.Id ?? people.FirstOrDefault()?.Id);
    }

    /// <summary>Shows one person's list.</summary>
    public string Spot => Showing ?? "";

    public bool ShowSpot(string spot)
    {
        Show(spot);
        return Spot == spot;
    }

    public void Show(string? personId)
    {
        var person = PlannerPicks.People(services).FirstOrDefault(p => p.Id == personId);
        Showing = person?.Id;
        foreach (var tab in People)
            tab.IsOn = tab.Person.Id == Showing;
        Sections.Clear();
        list = person is null ? null : PlannerPicks.List(services, person);
        if (list is null)
        {
            Heading = Summary = "";
            return;
        }
        Heading = $"{list.Person.Name}'s list";
        foreach (var section in Enum.GetValues<PersonSection>())
            Sections.Add(new PersonSectionRow(section, [.. list.In(section).Select(l => new PersonLineRow(l, this))]));
        var open = list.Count(PersonSection.InHand) + list.Count(PersonSection.Waiting);
        Summary = $"{Webignite.Core.Wording.Count(open, "thing")} on the go, {list.Count(PersonSection.Done)} done this week"
            + (list.Count(PersonSection.NeedFromThem) is > 0 and var need ? $", {need} waiting on {list.Person.Name}" : "") + ".";
    }

    /// <summary>The status mail to the person, opened in Mail to read and send.</summary>
    [RelayCommand]
    private void DraftUpdate()
    {
        if (list is null)
            return;
        if (services.Drafts.EverydayMailbox is not { } mailbox)
        {
            Message = MailDrafts.NoMailbox;
            return;
        }
        var (subject, body) = PersonLists.Update(list, PlannerPicks.Today, services.Me().Name);
        var to = PlannerPicks.ContactOf(services, list.Person)?.Email;
        var opened = services.Drafts.Open(new MailDraft(mailbox, to, subject, body)
        {
            Note = $"{list.Person.Name}'s update, written from their list. Read it through and change anything before you send it.",
            NoAddress = $"Type {list.Person.Name}'s address in To.",
        });
        Message = opened ? $"The update is open in Mail. Nothing goes to {list.Person.Name} until you click Send." : MailDrafts.AnotherOpen;
    }

    /// <summary>The agenda for the next weekly call with a section for each person's list, opened in Mail.</summary>
    [RelayCommand]
    private void DraftAgenda()
    {
        var facts = BriefDrafts.Facts(services);
        var people = PlannerPicks.People(services).Select(p => PersonLists.Agenda(PlannerPicks.List(services, p))).ToList();
        Message = BriefDrafts.Open(services, Briefs.Weekly(facts, services.Me().Name, BriefDrafts.NextCall(facts.Today), people: people),
            "The agenda for the weekly call, with each person's list. Add anything else to talk about.") ?? "Monday's agenda is open in Mail. Nothing goes until you click Send.";
    }

    [RelayCommand]
    private void OpenPeopleSettings() => services.Go.Settings("people");

    internal void Open(PersonLine line)
    {
        if (line.TaskId is { } task)
            services.Go.ProjectTask(task);
        else if (line.Mail is { } mail)
            services.Go.Mail(mail);
        else if (line.TodoId is not null)
            services.Go.MyTasks();
    }
}

/// <summary>A person's tab at the top of Lists.</summary>
public sealed partial class PersonTabRow(Principal person, PersonListsViewModel page) : ObservableObject
{
    public Principal Person => person;
    public string Name => person.Name;
    public string Colour => person.Colour;

    [ObservableProperty] public partial bool IsOn { get; set; }

    [RelayCommand]
    private void Pick() => page.Show(person.Id);
}

/// <summary>One part of a person's list: its heading, how many, and the lines.</summary>
public sealed class PersonSectionRow(PersonSection section, IReadOnlyList<PersonLineRow> lines)
{
    public string Heading => PersonLists.Heading(section);
    public string Count => lines.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
    public IReadOnlyList<PersonLineRow> Lines => lines;
    public bool IsEmpty => lines.Count == 0;
    public string Empty => section switch
    {
        PersonSection.NeedFromThem => "Nothing waiting on them.",
        PersonSection.Done => "Nothing ticked off yet this week.",
        PersonSection.Waiting => "Not waiting on anyone.",
        _ => "Nothing on the go.",
    };
}

/// <summary>One thing on a list: what, where it stands, and a click to open it.</summary>
public sealed partial class PersonLineRow(PersonLine line, PersonListsViewModel page)
{
    public string Title => line.Title;
    public string Standing => line.Standing;
    public bool Late => line.Late;
    public string Kind => line.Source switch
    {
        PersonSource.Mail => "Mail",
        PersonSource.DiaryAsk => "Diary",
        PersonSource.Decision => "Decision",
        _ => "Task",
    };

    [RelayCommand]
    private void Open() => page.Open(line);
}

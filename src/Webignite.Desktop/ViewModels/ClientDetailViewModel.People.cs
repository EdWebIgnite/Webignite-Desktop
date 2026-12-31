using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Webignite.Core.Clients;
using Webignite.Core.Mail;

namespace Webignite.Desktop.ViewModels;

// The People card on a client's page: everyone in Contacts with this client, who the contact person is, and who
// gets which mail (several people each: the contact person in To, the rest in Cc). Their name, number and address
// show in the details above.
public partial class ClientDetailViewModel
{
    public ObservableCollection<ClientPersonRow> People { get; } = [];

    /// <summary>Who gets what: a line for quotes, invoices, statements and project mail, each with its people.</summary>
    public ObservableCollection<MailKindRow> MailKinds { get; } = [];
    public bool HasPeople => People.Count > 0;
    public bool NoPeople => People.Count == 0;

    /// <summary>People in Contacts with no client, to add to this one.</summary>
    public ObservableCollection<Person> Unlinked { get; } = [];
    public bool HasUnlinked => Unlinked.Count > 0;

    private void LoadPeople()
    {
        People.Clear();
        MailKinds.Clear();
        Unlinked.Clear();
        if (isNew)
            return;
        var people = services.Contacts.ForClient(client.Id);
        foreach (var person in people)
            People.Add(new ClientPersonRow(person, client, this));
        if (people.Count > 0)
            foreach (var kind in ClientMailTo.Kinds)
                MailKinds.Add(new MailKindRow(kind, client, people, this));
        foreach (var person in services.Contacts.WithNoClient())
            Unlinked.Add(person);
        OnPropertyChanged(nameof(HasPeople));
        OnPropertyChanged(nameof(NoPeople));
        OnPropertyChanged(nameof(HasUnlinked));
    }

    [RelayCommand]
    private void AddPerson()
    {
        if (TrySave())
            services.Go.NewPerson(client.Id);
    }

    [RelayCommand]
    private void LinkPerson(Person person)
    {
        services.Contacts.Link(person.Id, client.Id);
        Reload();
    }

    internal void MakeMain(Person person) => Point(() => services.Contacts.MakeMain(client.Id, person.Id));

    internal void Send(Person person, MailFor kind) => Point(() => services.Contacts.Send(client.Id, person.Id, kind));

    internal void AddTo(Person person, MailFor kind) => Point(() => services.Contacts.AddTo(client.Id, person.Id, kind));

    internal void TakeOff(Person person, MailFor kind) => Point(() => services.Contacts.TakeOff(client.Id, person.Id, kind));

    internal void Toggle(Person person, MailFor kind)
    {
        if (ClientMailTo.People(client, kind).Contains(person.Id))
            TakeOff(person, kind);
        else
            AddTo(person, kind);
    }

    internal void Unlink(Person person)
    {
        var before = services.Contacts.Unlink(person.Id);
        Reload();
        if (before is not null)
            services.OfferUndo($"{person.Name} is no longer with {before.Called}", () =>
            {
                services.Contacts.PutBackWith(person.Id, before);
                Reload();
            });
    }

    internal void OpenPerson(Person person)
    {
        if (TrySave())
            services.Go.Person(person.Id);
    }

    internal void WriteTo(Person person)
    {
        if (person.Email is { } email)
            services.Go.WriteMail([new MailPerson(person.Name, email)]);
    }

    // Who the contact person is changes the details above, so what was typed there is saved first.
    private void Point(Func<Client?> change)
    {
        if (!TrySave())
            return;
        if (change() is { } changed)
            ShowDetails(changed);
        LoadPeople();
    }

    // The client as stored now. With the form open, what is typed in it is saved onto that, never written over by it.
    private void Reload()
    {
        if (services.Clients.Get(client.Id) is { } fresh)
        {
            if (!EditingDetails)
                ShowDetails(fresh);
            else if (!TrySave())
                return;
        }
        LoadPeople();
    }
}

/// <summary>A person with the client, and what they are to it.</summary>
public sealed partial class ClientPersonRow(Person person, Client client, ClientDetailViewModel page) : ObservableObject
{
    private bool Has(MailFor kind) => ClientMailTo.People(client, kind).Contains(Person.Id);

    // Ticked and only there because the kind follows another (quotes follow invoices): unticking would change nothing.
    private bool Can(MailFor kind) => Person.Email is not null && (!Has(kind) || ClientMailTo.CanRemove(client, kind, Person.Id));

    public Person Person { get; } = person;
    public string Name => Person.Name;
    public string Detail => string.Join(" · ", new[] { Person.Role, Person.Email, Person.Phone }.Where(t => !string.IsNullOrWhiteSpace(t)));
    public bool IsMain { get; } = client.MainContactId == person.Id;
    public bool NotMain => !IsMain;

    /// <summary>"Gets quotes, invoices": which mail goes to them.</summary>
    public string Gets => ClientMailTo.Gets(client, Person.Id) is { Length: > 0 } what ? "Gets " + what : "";
    public bool GetsSomething => Gets.Length > 0;
    public bool GetsQuotes => Has(MailFor.Quotes);
    public bool GetsInvoices => Has(MailFor.Invoices);
    public bool GetsStatements => Has(MailFor.Statements);
    public bool GetsProjects => Has(MailFor.Projects);
    public bool CanGetQuotes => Can(MailFor.Quotes);
    public bool CanGetInvoices => Can(MailFor.Invoices);
    public bool CanGetStatements => Can(MailFor.Statements);
    public bool CanGetProjects => Can(MailFor.Projects);
    public bool HasEmail => Person.Email is not null;

    [RelayCommand]
    private void Open() => page.OpenPerson(Person);

    [RelayCommand]
    private void MakeMain() => page.MakeMain(Person);

    [RelayCommand]
    private void ToggleQuotes() => page.Toggle(Person, MailFor.Quotes);

    [RelayCommand]
    private void ToggleInvoices() => page.Toggle(Person, MailFor.Invoices);

    [RelayCommand]
    private void ToggleStatements() => page.Toggle(Person, MailFor.Statements);

    [RelayCommand]
    private void ToggleProjects() => page.Toggle(Person, MailFor.Projects);

    [RelayCommand]
    private void Unlink() => page.Unlink(Person);

    [RelayCommand]
    private void Write() => page.WriteTo(Person);
}

/// <summary>One kind of mail on the People card, e.g. Invoices, with everyone who gets it and who else could.</summary>
public sealed class MailKindRow
{
    public MailKindRow(MailFor kind, Client client, IReadOnlyList<Person> people, ClientDetailViewModel page)
    {
        Kind = kind;
        Title = ClientMailTo.Title(kind);
        var (to, _) = ClientMailTo.Recipients(client, kind, id => people.FirstOrDefault(p => p.Id == id));
        var follows = ClientMailTo.Follows(client, kind);
        foreach (var id in ClientMailTo.People(client, kind))
            if (people.FirstOrDefault(p => p.Id == id) is { } person)
                Getting.Add(new MailKindPerson(person, person == to, !follows, () => page.TakeOff(person, kind)));
        // The one in To first, as the mail will have it.
        if (Getting.FirstOrDefault(g => g.IsTo) is { } first && Getting.IndexOf(first) > 0)
            Getting.Move(Getting.IndexOf(first), 0);
        foreach (var person in people.Where(p => p.Email is not null && !Getting.Any(g => g.Person.Id == p.Id)))
            Others.Add(new MailKindChoice(person, () => page.AddTo(person, kind)));
        Follows = follows && Getting.Count > 0 ? $"Same as {ClientMailTo.FollowsWhat(client, kind)}" : "";
    }

    public MailFor Kind { get; }
    public string Title { get; }
    public ObservableCollection<MailKindPerson> Getting { get; } = [];
    public bool Nobody => Getting.Count == 0;

    /// <summary>"Same as invoices" when the kind has nobody of its own.</summary>
    public string Follows { get; }
    public bool IsFollowing => Follows.Length > 0;

    /// <summary>People with an address who could get it too.</summary>
    public ObservableCollection<MailKindChoice> Others { get; } = [];
    public bool HasOthers => Others.Count > 0;
}

/// <summary>Someone who gets a kind of mail: in To or in Cc.</summary>
public sealed partial class MailKindPerson(Person person, bool isTo, bool canRemove, Action remove)
{
    public Person Person { get; } = person;
    public string Name => Person.Name;
    public bool IsTo { get; } = isTo;
    public string Where => IsTo ? "To" : "Cc";
    public bool CanRemove { get; } = canRemove;
    public string Tip => (IsTo ? "In To" : "In Cc") + (Person.Email is { } email ? $": {email}" : ": no email address, so it can't go to them");

    [RelayCommand]
    private void Remove() => remove();
}

/// <summary>Someone who could get a kind of mail, offered under Add.</summary>
public sealed partial class MailKindChoice(Person person, Action add)
{
    public string Name => person.Name;

    [RelayCommand]
    private void Add() => add();
}

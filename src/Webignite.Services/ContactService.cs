using Webignite.Core.Clients;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// People in Contacts, for the Contacts page, the client page and search. A person can be with one client; the
/// client's contact person and whoever gets quotes and invoices are two of its people, and their name, number
/// and address show on the client (<see cref="ContactRules.Mirror"/>), so a change on either side shows on the
/// other. <see cref="Changed"/> tells every open page.
/// </summary>
public sealed class ContactService(LocalStore store, TimeProvider? clock = null)
{
    private const string MadeSetting = "contacts-made";
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    public event Action? Changed;

    /// <summary>Everyone, A to Z. The first time, the people already on client pages become contacts.</summary>
    public IReadOnlyList<Person> List()
    {
        MakeFromClients();
        return ContactRules.Ordered(store.ListContacts());
    }

    public Person? Get(string id) => store.GetContact(id);

    /// <summary>A client's people, A to Z.</summary>
    public IReadOnlyList<Person> ForClient(string clientId) => [.. List().Where(c => c.ClientId == clientId)];

    /// <summary>People with no client, or whose client was deleted, to put with another one. A to Z.</summary>
    public IReadOnlyList<Person> WithNoClient()
    {
        var clients = store.ListClients().Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return [.. List().Where(p => p.ClientId is null || !clients.Contains(p.ClientId))];
    }

    /// <summary>
    /// Saves a person as typed, new or changed, and puts their name, number and address on their client where
    /// they're its contact person or get its invoices. Returns the problems instead, changing nothing.
    /// </summary>
    public (Person? Saved, IReadOnlyList<string> Problems) Save(Person typed)
    {
        var contact = ContactRules.Tidy(typed);
        var problems = ContactRules.Check(contact);
        if (problems.Count > 0)
            return (null, problems);
        var before = store.GetContact(contact.Id);
        var now = clock.GetUtcNow();
        var saved = store.SaveContact(contact with { Created = before?.Created ?? (contact.Created == default ? now : contact.Created), Changed = now });
        // Moved to another client, or none: the old client stops pointing at them.
        if (before?.ClientId is { } oldClient && oldClient != saved.ClientId)
            Forget(oldClient, saved.Id);
        if (saved.ClientId is { } clientId)
            MirrorClient(clientId, before?.ClientId == clientId ? ContactRules.Dropped(before, saved, store.ListContacts()) : null);
        Changed?.Invoke();
        return (saved, []);
    }

    /// <summary>
    /// Changes one person as stored now (a snooze, a note), so nothing changed meanwhile is undone. Returns them as
    /// saved, or null when they are gone or the change can't be saved.
    /// </summary>
    public Person? Change(string id, Func<Person, Person> change)
    {
        if (store.GetContact(id) is not { } current)
            return null;
        return Save(change(current)).Saved;
    }

    /// <summary>Adds people from a file at once (already tidied and checked against Contacts), telling the pages once.</summary>
    public int Import(IEnumerable<Person> people)
    {
        var now = clock.GetUtcNow();
        var added = 0;
        foreach (var person in people.Where(p => ContactRules.Check(p).Count == 0))
        {
            store.SaveContact(person with { Created = now, Changed = now });
            added++;
        }
        Changed?.Invoke();
        return added;
    }

    /// <summary>Removes a person. Returns them, with their client as it was, for Undo (<see cref="Restore"/>).</summary>
    public RemovedPerson? Delete(string id)
    {
        if (store.GetContact(id) is not { } gone)
            return null;
        var client = gone.ClientId is { } theirs ? store.GetClient(theirs) : null;
        store.DeleteContact(id);
        if (gone.ClientId is { } clientId)
            Forget(clientId, id);
        Changed?.Invoke();
        return new RemovedPerson(gone, client);
    }

    /// <summary>Puts a deleted person back, for Undo, as their client's contact person and to the mail they got too.</summary>
    public Person Restore(RemovedPerson removed)
    {
        // Put back now, after it was deleted: with its old time the deletion would win on the other PC, and then here too.
        var restored = store.SaveContact(removed.Contact with { Changed = clock.GetUtcNow() });
        if (removed.Client is { } before)
        {
            store.UpdateClient(before.Id, client => ClientMailTo.PutBack(client, before, restored.Id) is var back && back != client ? back : null);
            MirrorClient(before.Id);
        }
        Changed?.Invoke();
        return restored;
    }

    /// <summary>Makes this person the client's contact person: their name and number show on the client.</summary>
    public Client? MakeMain(string clientId, string contactId) => Point(clientId, c => c with { MainContactId = contactId }, contactId);

    /// <summary>Invoices for the client go to this person's address.</summary>
    public Client? MakeBilling(string clientId, string contactId) => Send(clientId, contactId, MailFor.Invoices);

    /// <summary>This kind of mail for the client goes to this person's address.</summary>
    public Client? Send(string clientId, string contactId, MailFor kind) => Point(clientId, c => ClientMailTo.Send(c, kind, contactId), contactId);

    /// <summary>The address this kind of mail goes to for a client, or null when nobody was picked for it.</summary>
    public string? AddressFor(Client? client, MailFor kind) => client is null ? null : ClientMailTo.Address(client, kind, store.GetContact);

    /// <summary>
    /// Who mail about a project goes to: its own people who get updates (<see cref="ProjectPeople"/>), or the client's
    /// people for project mail while nobody on it is ticked or <paramref name="ownPeople"/> is off (People on projects
    /// switched off).
    /// </summary>
    public (string? To, string? Cc) SendTo(Webignite.Core.Projects.Project project, bool ownPeople)
    {
        var client = project.ClientId is { } id ? store.GetClient(id) : null;
        var (to, cc) = ownPeople
            ? Webignite.Core.Projects.ProjectPeople.Recipients(project, client, store.GetContact)
            : client is null ? (null, []) : ClientMailTo.Recipients(client, MailFor.Projects, store.GetContact);
        return (to?.Email, cc.Count == 0 ? null : string.Join(", ", cc.Select(p => p.Email)));
    }

    /// <summary>The same, for the customer named on a quote or invoice.</summary>
    public string? AddressFor(string? customer, MailFor kind) => AddressFor(ClientDirectory.Find(store.ListClients(), customer), kind);

    /// <summary>
    /// Who this kind of mail goes to for a client: the To address, and everyone else picked for it in Cc. Both null
    /// when nobody with an address was picked.
    /// </summary>
    public (string? To, string? Cc) SendTo(Client? client, MailFor kind)
    {
        if (client is null)
            return (null, null);
        var (to, cc) = ClientMailTo.Recipients(client, kind, store.GetContact);
        return (to?.Email, cc.Count == 0 ? null : string.Join(", ", cc.Select(p => p.Email)));
    }

    /// <summary>The same, for the customer named on a quote or invoice.</summary>
    public (string? To, string? Cc) SendTo(string? customer, MailFor kind) => SendTo(ClientDirectory.Find(store.ListClients(), customer), kind);

    /// <summary>This person gets this kind of mail for the client too.</summary>
    public Client? AddTo(string clientId, string contactId, MailFor kind) => Point(clientId, c => ClientMailTo.Add(c, kind, contactId), contactId);

    /// <summary>This person no longer gets this kind of mail for the client.</summary>
    public Client? TakeOff(string clientId, string contactId, MailFor kind) => Point(clientId, c => ClientMailTo.Remove(c, kind, contactId), contactId);

    /// <summary>Takes a person off their client. Returns the client as it was, for <see cref="PutBackWith"/>, or null when there was none.</summary>
    public Client? Unlink(string contactId)
    {
        var before = store.GetContact(contactId)?.ClientId is { } id ? store.GetClient(id) : null;
        Link(contactId, null);
        return before;
    }

    /// <summary>Puts a person back with their client, as its contact person and to the mail they got, for Undo of <see cref="Unlink"/>.</summary>
    public void PutBackWith(string contactId, Client before)
    {
        // Put with someone else meanwhile, that stands.
        if (store.GetContact(contactId) is not { ClientId: null } || Link(contactId, before.Id) is null)
            return;
        store.UpdateClient(before.Id, client => ClientMailTo.PutBack(client, before, contactId) is var back && back != client ? back : null);
        MirrorClient(before.Id);
        Changed?.Invoke();
    }

    /// <summary>Puts a person with a client, or with none.</summary>
    public Person? Link(string contactId, string? clientId)
    {
        if (store.GetContact(contactId) is not { } contact)
            return null;
        return Save(contact with { ClientId = clientId }).Saved;
    }

    private Client? Point(string clientId, Func<Client, Client> change, string contactId)
    {
        if (store.GetContact(contactId) is { } contact && contact.ClientId != clientId)
            store.SaveContact(contact with { ClientId = clientId, Changed = clock.GetUtcNow() });
        store.UpdateClient(clientId, change);
        var client = MirrorClient(clientId);
        Changed?.Invoke();
        return client;
    }

    // The client's contact person, number and invoice address from its people, without the addresses just taken off one.
    private Client? MirrorClient(string clientId, IReadOnlyCollection<string>? gone = null) => store.UpdateClient(clientId, client =>
    {
        var main = client.MainContactId is { } m ? store.GetContact(m) : null;
        var billing = client.BillingContactId is { } b ? store.GetContact(b) : null;
        var mirrored = ContactRules.Mirror(client, main, billing, gone);
        return mirrored == client ? null : mirrored;
    });

    // A person no longer with a client stops being its contact person or getting its invoices. What they had
    // put on the client stays, as typed details.
    private void Forget(string clientId, string contactId) => store.UpdateClient(clientId, client =>
        ClientMailTo.PointsAt(client, contactId) ? ClientMailTo.Without(client, contactId) : null);

    /// <summary>
    /// Once: each client from before Contacts with a contact person or an address gets that person as a contact,
    /// who is its contact person and gets its invoices. Clients that already have people are left alone.
    /// </summary>
    private void MakeFromClients()
    {
        if (store.GetSetting<bool>(MadeSetting))
            return;
        var now = clock.GetUtcNow();
        var withPeople = store.ListContacts().Select(c => c.ClientId).OfType<string>().ToHashSet();
        foreach (var client in store.ListClients().Where(c => !withPeople.Contains(c.Id)))
        {
            if (ContactRules.FromClientDetails(client, Person.NewId(), now) is not { } person)
                continue;
            store.SaveContact(person);
            store.UpdateClient(client.Id, c => c with { MainContactId = person.Id, BillingContactId = person.Email is null ? null : person.Id });
        }
        store.SetSetting(MadeSetting, true);
    }
}

/// <summary>Someone removed from Contacts, with their client as it was then, for Undo.</summary>
public sealed record RemovedPerson(Person Contact, Client? Client);

using Webignite.Core.Clients;
using Webignite.Data;

namespace Webignite.Services;

/// <summary>
/// Reading and saving clients, for every page. A change is made to the client as it is stored now, so two
/// parts of a client page (the details, the notes, the projects, onboarding) can't overwrite each other.
/// </summary>
public sealed class ClientService(LocalStore store, TimeProvider? clock = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    /// <summary>All clients, A to Z.</summary>
    public IReadOnlyList<Client> List() => store.ListClients();

    public Client? Get(string id) => store.GetClient(id);

    /// <summary>
    /// Every client with their projects as time logging and invoicing see them: their projects in the Planner
    /// (<see cref="ClientPlanner.ForTime"/>). Read only; change a project through the Planner.
    /// </summary>
    public IReadOnlyList<Client> ForTime()
    {
        var projects = store.ListProjects();
        return [.. store.ListClients().Select(c => ClientPlanner.WithPlannerProjects(c, projects))];
    }

    /// <summary>The client with this name, matched the way names always are.</summary>
    public Client? Find(string? name) => ClientDirectory.Find(store.ListClients(), name);

    /// <summary>A new client with just a name, e.g. one already on quotes and invoices.</summary>
    public Client Add(string name) =>
        store.SaveClient(new Client { Id = Client.NewId(), Name = name.Trim(), Created = clock.GetUtcNow() });

    /// <summary>
    /// Saves what was typed on the client page: name and contact details, notes and the hourly rate. Only those
    /// fields are taken from <paramref name="edited"/>; notes, files, projects and onboarding stay as stored.
    /// With <paramref name="loaded"/> (the client as the page showed it), only the fields typed over are taken,
    /// so a change made meanwhile elsewhere (a number changed in Contacts) isn't put back.
    /// Returns the problems instead when it can't be saved, and nothing is changed.
    /// </summary>
    public (Client? Saved, IReadOnlyList<string> Problems) SaveDetails(Client edited, Client? loaded = null)
    {
        var problems = ClientDirectory.Check(edited, store.ListClients());
        if (problems.Count > 0)
            return (null, problems);
        T Typed<T>(Func<Client, T> field, Client current) =>
            loaded is not null && EqualityComparer<T>.Default.Equals(field(edited), field(loaded)) ? field(current) : field(edited);
        Client? before = null;
        var saved = store.UpdateClient(edited.Id, current => ClientNames.Renamed(before = current, current with
        {
            Name = Typed(c => c.Name, current),
            Company = Typed(c => c.Company, current),
            Direct = Typed(c => c.Direct, current),
            ContactPerson = Typed(c => c.ContactPerson, current),
            Email = Typed(c => c.Email, current),
            Phone = Typed(c => c.Phone, current),
            Website = Typed(c => c.Website, current),
            Address = Typed(c => c.Address, current),
            Notes = Typed(c => c.Notes, current),
            HourlyRate = Typed(c => c.HourlyRate, current),
            VatNumber = Typed(c => c.VatNumber, current),
            ZeroRated = Typed(c => c.ZeroRated, current),
        })) ?? store.SaveClient(edited with { Created = edited.Created == default ? clock.GetUtcNow() : edited.Created });
        CarryName(before, saved);
        KeepPeopleInStep(saved);
        return (saved, []);
    }

    // Retainers and renewals go by the client's name, so a new name goes to them too, or their invoices would be made
    // out to a client who isn't there.
    private void CarryName(Client? before, Client? after)
    {
        if (before is null || after is null || ClientDirectory.Key(before.Name) is not { Length: > 0 } old || old == ClientDirectory.Key(after.Name))
            return;
        foreach (var retainer in store.ListRetainers().Where(r => ClientDirectory.Key(r.ClientName) == old))
            store.SaveRetainer(retainer with { ClientName = after.Name });
        foreach (var renewal in store.ListRenewals().Where(r => ClientDirectory.Key(r.ClientName) == old))
            store.SaveRenewal(renewal with { ClientName = after.Name });
    }

    /// <summary>
    /// Makes changes Claude or ChatGPT suggested (all of them when none are named) and takes them off what's waiting.
    /// Applied to the client as stored now. Returns the problems instead when it can't be done, e.g. a name another
    /// client has, and nothing is changed.
    /// </summary>
    public (Client? Saved, IReadOnlyList<string> Problems) Accept(string id, IReadOnlyCollection<string>? fields = null)
    {
        if (store.GetClient(id) is not { Suggested: { } waiting } current)
            return (store.GetClient(id), []);
        var taking = fields ?? [.. ClientSuggestions.Changes(current, waiting).Select(c => c.Field)];
        var problems = ClientDirectory.Check(ClientSuggestions.Apply(current, waiting, taking), store.ListClients());
        if (problems.Count > 0)
            return (null, problems);
        Client? before = null;
        var saved = store.UpdateClient(id, c => (before = c).Suggested is { } still
            ? ClientNames.Renamed(c, ClientSuggestions.Apply(c, still, taking) with { Suggested = ClientSuggestions.Without(ClientSuggestions.Apply(c, still, taking), still, taking) })
            : c);
        CarryName(before, saved);
        if (saved is not null)
            KeepPeopleInStep(saved);
        return (saved, []);
    }

    /// <summary>Turns down suggested changes (all of them when none are named): the client stays as it is.</summary>
    public Client? TurnDown(string id, IReadOnlyCollection<string>? fields = null) =>
        store.UpdateClient(id, c => c.Suggested is not { } still ? c
            : c with { Suggested = fields is null ? null : ClientSuggestions.Without(c, still, fields) });

    /// <summary>Raised when a client page's details change a person in Contacts, so the Contacts page catches up.</summary>
    public event Action? PeopleChanged;

    // The contact person's name and number, and the invoice address, typed on the client page go to the people
    // they belong to in Contacts.
    private void KeepPeopleInStep(Client client)
    {
        var changed = false;
        if (client.MainContactId is { } mainId && store.GetContact(mainId) is { } main
            && ContactRules.FromClient(main, client) is var updatedMain && updatedMain != main)
        {
            store.SaveContact(updatedMain with { Changed = clock.GetUtcNow() });
            changed = true;
        }
        if (client.BillingContactId is { } billingId && store.GetContact(billingId) is { } billing
            && ContactRules.BillingFromClient(billing, client) is var updatedBilling && updatedBilling != billing)
        {
            store.SaveContact(updatedBilling with { Changed = clock.GetUtcNow() });
            changed = true;
        }
        if (changed)
            PeopleChanged?.Invoke();
    }

    /// <summary>Changes a client as stored now (notes, files, projects, onboarding). Null when it was deleted.</summary>
    public Client? Change(string id, Func<Client, Client> change) => store.UpdateClient(id, change);

    /// <summary>
    /// Removes the client page and its site logins. Its quotes, invoices and to-dos stay as they are. Returns the
    /// logins that went, so Undo can put them back with the client.
    /// </summary>
    public IReadOnlyList<SiteLogin> Delete(string id) => store.DeleteClientWithLogins(id);

    /// <summary>Puts a deleted client back with its site logins, for Undo.</summary>
    public Client Restore(Client client, IEnumerable<SiteLogin>? logins = null)
    {
        foreach (var login in logins ?? [])
            store.SaveSiteLogin(login with { ClientId = client.Id });
        return store.SaveClient(client);
    }

    /// <summary>Every client's site logins, for Ctrl+K.</summary>
    public IReadOnlyList<SiteLogin> AllLogins() => store.ListSiteLogins();

    /// <summary>A client's site logins, A to Z.</summary>
    public IReadOnlyList<SiteLogin> Logins(string clientId) => SiteLogins.Ordered(store.ListSiteLogins(clientId));

    /// <summary>
    /// Saves a login as typed, new or changed. Returns the problems instead when it can't be saved, and nothing
    /// is changed. A login whose client has gone meanwhile isn't saved.
    /// </summary>
    public (SiteLogin? Saved, IReadOnlyList<string> Problems) SaveLogin(SiteLogin typed)
    {
        var login = SiteLogins.Tidy(typed);
        var problems = SiteLogins.Check(login);
        if (problems.Count > 0)
            return (null, problems);
        if (store.GetClient(login.ClientId) is null)
            return (null, ["This client was deleted, so the login can't be kept."]);
        return (store.SaveSiteLogin(login with { Changed = clock.GetUtcNow() }), []);
    }

    /// <summary>Removes a login. Returns it, for Undo, or null when it was already gone.</summary>
    public SiteLogin? DeleteLogin(string id)
    {
        var gone = store.GetSiteLogin(id);
        if (gone is not null)
            store.DeleteSiteLogin(id);
        return gone;
    }

    /// <summary>Puts a deleted login back, for Undo, unless its client has gone too.</summary>
    public SiteLogin? RestoreLogin(SiteLogin login) => store.GetClient(login.ClientId) is null ? null : store.SaveSiteLogin(login);
}

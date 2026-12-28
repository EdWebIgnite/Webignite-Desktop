namespace Webignite.Core.Clients;

/// <summary>A client's name now and before, for what is matched by name.</summary>
public static class ClientNames
{
    /// <summary>The client renamed, with the old name remembered. The same client when the name reads the same.</summary>
    public static Client Renamed(Client before, Client after)
    {
        var (old, now) = (ClientDirectory.Key(before.Name), ClientDirectory.Key(after.Name));
        if (old == now || old.Length == 0)
            return after;
        return after with { FormerNames = [.. after.FormerNames.Where(n => ClientDirectory.Key(n) != old && ClientDirectory.Key(n) != now), before.Name] };
    }

    /// <summary>
    /// The names of a client as compared (<see cref="ClientDirectory.Key"/>): now and before, without one another client
    /// has now. What names a customer is this client's when its key is among them.
    /// </summary>
    public static IReadOnlySet<string> Keys(IEnumerable<Client> clients, Client client) =>
        Keys(clients.Where(c => c.Id != client.Id).Select(c => ClientDirectory.Key(c.Name)).ToHashSet(StringComparer.Ordinal), client);

    /// <summary>The same with the names clients have now worked out once, for many clients.</summary>
    public static IReadOnlySet<string> Keys(IReadOnlySet<string> taken, Client client) =>
        client.FormerNames.Select(ClientDirectory.Key).Where(k => !taken.Contains(k)).Prepend(ClientDirectory.Key(client.Name))
            .Where(k => k.Length > 0).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Every name the client with this name (now or before) goes by, leaving out one that another client has now. Just
    /// the name when no client has it.
    /// </summary>
    public static IReadOnlyList<string> All(IReadOnlyCollection<Client> clients, string name)
    {
        var key = ClientDirectory.Key(name);
        var client = ClientDirectory.Find(clients, name);
        if (client is null || key.Length == 0)
            return [name];
        var others = clients.Where(c => c.Id != client.Id).Select(c => ClientDirectory.Key(c.Name)).ToHashSet(StringComparer.Ordinal);
        return [client.Name, .. client.FormerNames.Where(n => !others.Contains(ClientDirectory.Key(n)))];
    }
}

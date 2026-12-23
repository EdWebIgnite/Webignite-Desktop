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
    /// Every name the client with this name (now or before) goes by, leaving out one that another client has now. Just
    /// the name when no client has it.
    /// </summary>
    public static IReadOnlyList<string> All(IReadOnlyCollection<Client> clients, string name)
    {
        var key = ClientDirectory.Key(name);
        var client = ClientDirectory.Find(clients, name) ?? clients.FirstOrDefault(c => c.FormerNames.Any(n => ClientDirectory.Key(n) == key));
        if (client is null || key.Length == 0)
            return [name];
        var others = clients.Where(c => c.Id != client.Id).Select(c => ClientDirectory.Key(c.Name)).ToHashSet(StringComparer.Ordinal);
        return [client.Name, .. client.FormerNames.Where(n => !others.Contains(ClientDirectory.Key(n)))];
    }
}

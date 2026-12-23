namespace Webignite.Core.Clients;

/// <summary>What a mail to a client is about, as each kind can go to its own people there.</summary>
public enum MailFor
{
    Quotes,
    Invoices,
    Statements,
    Projects,
}

/// <summary>
/// Who at a client gets which mail. Each kind can go to several people: the contact person in To when they are one
/// of them, else the first picked, and the rest in Cc. Quotes and statements go to whoever gets invoices until given
/// their own people; mail about the work goes to the contact person (else whoever gets invoices) until given its own.
/// The first person of a kind is kept in its old single field (<see cref="Client.QuoteContactId"/> and the rest),
/// the others in its Also list.
/// </summary>
public static class ClientMailTo
{
    public static readonly IReadOnlyList<MailFor> Kinds = [MailFor.Quotes, MailFor.Invoices, MailFor.Statements, MailFor.Projects];

    /// <summary>The people this kind of mail goes to, the first picked first, following another kind when it has none of its own.</summary>
    public static IReadOnlyList<string> People(Client client, MailFor kind)
    {
        var own = Own(client, kind);
        if (own.Count > 0 || kind == MailFor.Invoices)
            return own;
        if (kind == MailFor.Projects && client.MainContactId is { } main)
            return [main];
        return Own(client, MailFor.Invoices);
    }

    /// <summary>The people picked for this kind itself, without following another kind.</summary>
    public static IReadOnlyList<string> Own(Client client, MailFor kind)
    {
        var (first, also) = Fields(client, kind);
        return (first is null ? also : [first, .. also]).Distinct().ToList();
    }

    /// <summary>Whether this kind has nobody of its own and goes where another kind goes.</summary>
    public static bool Follows(Client client, MailFor kind) => kind != MailFor.Invoices && Own(client, kind).Count == 0;

    /// <summary>What a kind with nobody of its own follows, in words: "the contact person", "invoices". Empty for invoices.</summary>
    public static string FollowsWhat(Client client, MailFor kind) => kind switch
    {
        MailFor.Invoices => "",
        MailFor.Projects when client.MainContactId is not null => "the contact person",
        _ => "invoices",
    };

    /// <summary>The person this kind of mail goes to first, or null when nobody was picked.</summary>
    public static string? ContactId(Client client, MailFor kind) => People(client, kind).FirstOrDefault();

    /// <summary>
    /// Who a mail of this kind goes to: the contact person in To when they get it, else the first with an address,
    /// and everyone else with an address in Cc. To is null when nobody picked has an address.
    /// </summary>
    public static (Person? To, IReadOnlyList<Person> Cc) Recipients(Client client, MailFor kind, Func<string, Person?> person)
    {
        var people = People(client, kind).Select(person).OfType<Person>().Where(p => p.Email is { Length: > 0 }).ToList();
        var to = people.FirstOrDefault(p => p.Id == client.MainContactId) ?? people.FirstOrDefault();
        return (to, people.Where(p => p != to).ToList());
    }

    /// <summary>The To address for this kind of mail, or null when nobody with an address was picked.</summary>
    public static string? Address(Client client, MailFor kind, Func<string, Person?> person) => Recipients(client, kind, person).To?.Email;

    /// <summary>The client with this kind of mail going to these people, in this order.</summary>
    public static Client Set(Client client, MailFor kind, IEnumerable<string> people)
    {
        var list = people.Where(p => !string.IsNullOrEmpty(p)).Distinct().ToList();
        var first = list.FirstOrDefault();
        IReadOnlyList<string> also = list.Skip(1).ToList();
        return kind switch
        {
            MailFor.Quotes => client with { QuoteContactId = first, QuoteAlso = also },
            MailFor.Invoices => client with { BillingContactId = first, InvoiceAlso = also },
            MailFor.Statements => client with { StatementContactId = first, StatementAlso = also },
            _ => client with { ProjectContactId = first, ProjectAlso = also },
        };
    }

    /// <summary>The client with this person getting this kind of mail too, along with whoever gets it now.</summary>
    public static Client Add(Client client, MailFor kind, string contactId) =>
        People(client, kind).Contains(contactId) && !Follows(client, kind) ? client : Set(client, kind, [.. People(client, kind), contactId]);

    /// <summary>
    /// The client with this person no longer getting this kind of mail. A kind left with nobody goes where it went
    /// before it had people of its own (invoices, or the contact person for project mail).
    /// </summary>
    public static Client Remove(Client client, MailFor kind, string contactId) =>
        !People(client, kind).Contains(contactId) ? client : Set(client, kind, People(client, kind).Where(p => p != contactId));

    /// <summary>Whether taking this person off this kind would change anything: not when the kind only follows another to them.</summary>
    public static bool CanRemove(Client client, MailFor kind, string contactId) =>
        Own(client, kind).Contains(contactId) && People(Remove(client, kind, contactId), kind).Contains(contactId) is false;

    /// <summary>The client with this kind of mail going to this person alone.</summary>
    public static Client Send(Client client, MailFor kind, string contactId)
    {
        if (kind == MailFor.Invoices && Own(client, MailFor.Invoices) is { Count: > 0 } invoices && !invoices.SequenceEqual([contactId]))
        {
            // Quotes and statements that followed the invoices stay where they were going.
            foreach (var other in new[] { MailFor.Quotes, MailFor.Statements })
                if (Follows(client, other))
                    client = Set(client, other, invoices);
        }
        return Set(client, kind, [contactId]);
    }

    /// <summary>Whether anything on the client points at this person.</summary>
    public static bool PointsAt(Client client, string contactId) =>
        client.MainContactId == contactId || Kinds.Any(k => Own(client, k).Contains(contactId));

    /// <summary>The client with nothing pointing at a person who has left.</summary>
    public static Client Without(Client client, string contactId)
    {
        if (!PointsAt(client, contactId))
            return client;
        if (client.MainContactId == contactId)
            client = client with { MainContactId = null };
        foreach (var kind in Kinds)
            if (Own(client, kind).Contains(contactId))
                client = Set(client, kind, Own(client, kind).Where(p => p != contactId));
        return client;
    }

    /// <summary>
    /// The client with a person back in the places they had in <paramref name="before"/>, for Undo of removing them. Each
    /// kind of mail gets them back only while it is as it was left without them, so a choice made since stands.
    /// </summary>
    public static Client PutBack(Client client, Client before, string contactId)
    {
        if (before.MainContactId == contactId && client.MainContactId is null)
            client = client with { MainContactId = contactId };
        foreach (var kind in Kinds)
            if (Own(before, kind).Contains(contactId) && Own(client, kind).SequenceEqual(Own(before, kind).Where(p => p != contactId)))
                client = Set(client, kind, Own(before, kind));
        return client;
    }

    /// <summary>What this person gets, in words: "quotes, invoices". Empty when nothing.</summary>
    public static string Gets(Client client, string contactId) =>
        string.Join(", ", Kinds.Where(k => People(client, k).Contains(contactId)).Select(Word));

    public static string Word(MailFor kind) => kind switch
    {
        MailFor.Quotes => "quotes",
        MailFor.Invoices => "invoices",
        MailFor.Statements => "statements and reminders",
        _ => "project mail",
    };

    /// <summary>The kind's name to start a line: "Quotes", "Statements and reminders".</summary>
    public static string Title(MailFor kind) => Word(kind) is var word ? char.ToUpperInvariant(word[0]) + word[1..] : "";

    private static (string? First, IReadOnlyList<string> Also) Fields(Client client, MailFor kind) => kind switch
    {
        MailFor.Quotes => (client.QuoteContactId, client.QuoteAlso),
        MailFor.Invoices => (client.BillingContactId, client.InvoiceAlso),
        MailFor.Statements => (client.StatementContactId, client.StatementAlso),
        _ => (client.ProjectContactId, client.ProjectAlso),
    };
}

using Webignite.Core.Mail;
using Contact = Webignite.Core.Mail.Contact;

namespace Webignite.Core.Clients;

/// <summary>An email address or phone number with what it's for, e.g. "Work" or "Accounts".</summary>
public sealed record ContactWay(string Label, string Value);

/// <summary>
/// A person: someone at a client (the owner, the accounts person), a supplier, anyone mailed often. A person can
/// belong to one client, and a client can have several people; the client's contact person and the one who gets
/// quotes and invoices are two of them.
/// </summary>
public sealed record Person
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Company { get; init; }
    public string? Role { get; init; }
    public string? Notes { get; init; }
    public IReadOnlyList<ContactWay> Emails { get; init; } = [];
    public IReadOnlyList<ContactWay> Phones { get; init; } = [];

    /// <summary>The client this person is with, if any.</summary>
    public string? ClientId { get; init; }

    /// <summary>Groups the person is in, e.g. "Hosting clients", usable in To, Cc and Bcc.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    /// <summary>Where their clock is (IANA or Windows id, e.g. America/New_York), so meetings show their time and a 3am one is flagged.</summary>
    public string? TimeZone { get; init; }

    public DateTimeOffset Created { get; init; }
    public DateTimeOffset Changed { get; init; }

    /// <summary>What to remember about them, a line each: "Takes coffee black, no sugar", "Allergic to nuts".</summary>
    public IReadOnlyList<string> Preferences { get; init; } = [];

    /// <summary>Their own assistant, when they have one: who to go through.</summary>
    public PersonAssistant? Assistant { get; init; }

    /// <summary>Their birthday, the year only when known.</summary>
    public Birthday? Birthday { get; init; }

    /// <summary>How often to be in touch, in months; 0 for no reminder (<see cref="PeopleNotes.KeepInTouchChoices"/>).</summary>
    public int KeepInTouchMonths { get; init; }

    /// <summary>"Snooze 2 weeks" on Haven't been in touch: not listed again before this day.</summary>
    public DateOnly? TouchSnoozedUntil { get; init; }

    /// <summary>The first email address, which mail goes to.</summary>
    public string? Email => Emails.FirstOrDefault()?.Value;

    /// <summary>The first phone number.</summary>
    public string? Phone => Phones.FirstOrDefault()?.Value;

    public static string NewId() => Guid.CreateVersion7().ToString("N");
}

/// <summary>Keeping contacts in order, and in step with the clients they belong to.</summary>
public static class ContactRules
{
    public static readonly IReadOnlyList<string> EmailLabels = ["Work", "Accounts", "Personal", "Other"];
    public static readonly IReadOnlyList<string> PhoneLabels = ["Mobile", "Work", "Home", "Other"];

    /// <summary>What's wrong before a contact can be saved; empty when it's fine.</summary>
    public static IReadOnlyList<string> Check(Person contact)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(contact.Name))
            problems.Add("Give them a name.");
        foreach (var email in contact.Emails)
        {
            if (!Addresses.LooksValid(email.Value.Trim()))
                problems.Add($"{email.Value} doesn't look like an email address.");
        }
        if (contact.Assistant?.Email is { Length: > 0 } theirs && !Addresses.LooksValid(theirs.Trim()))
            problems.Add($"{theirs} doesn't look like an email address for their assistant.");
        if (contact.Birthday is { } birthday && !PeopleNotes.IsReal(birthday))
            problems.Add("That birthday isn't a real day.");
        return problems;
    }

    /// <summary>Trimmed, with empty addresses and numbers taken out and groups once each.</summary>
    public static Person Tidy(Person contact) => contact with
    {
        Name = contact.Name.Trim(),
        Company = Blank(contact.Company),
        Role = Blank(contact.Role),
        Notes = Blank(contact.Notes),
        Emails = [.. contact.Emails.Where(e => !string.IsNullOrWhiteSpace(e.Value)).Select(e => new ContactWay(e.Label.Trim(), e.Value.Trim()))],
        Phones = [.. contact.Phones.Where(p => !string.IsNullOrWhiteSpace(p.Value)).Select(p => new ContactWay(p.Label.Trim(), p.Value.Trim()))],
        Groups = Groups(contact.Groups),
        Preferences = PeopleNotes.Lines(contact.Preferences),
        Assistant = contact.Assistant is { } a && !a.IsEmpty ? new PersonAssistant(Blank(a.Name), Blank(a.Email), Blank(a.Phone)) : null,
        KeepInTouchMonths = Math.Max(0, contact.KeepInTouchMonths),
        TimeZone = Blank(contact.TimeZone),
    };

    /// <summary>Groups typed with commas between them, once each, in the order typed.</summary>
    public static IReadOnlyList<string> Groups(IEnumerable<string> typed) =>
        [.. typed.SelectMany(g => g.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .DistinctBy(g => g, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>A–Z by name.</summary>
    public static IReadOnlyList<Person> Ordered(IEnumerable<Person> contacts) =>
        [.. contacts.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Every group anyone is in, A–Z.</summary>
    public static IReadOnlyList<string> AllGroups(IEnumerable<Person> contacts) =>
        [.. contacts.SelectMany(c => c.Groups).DistinctBy(g => g, StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Whether every word typed is in the name, company, role, an address, a number, a group or the notes.</summary>
    public static bool Matches(Person contact, string? words, string? clientName = null)
    {
        if (string.IsNullOrWhiteSpace(words))
            return true;
        var haystack = string.Join(' ', new[] { contact.Name, contact.Company, contact.Role, contact.Notes, clientName }
            .Concat(contact.Emails.Select(e => e.Value)).Concat(contact.Phones.Select(p => p.Value)).Concat(contact.Groups));
        return words.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => haystack.Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>
    /// The client as its people say: the contact person's name and number from the main contact, and the address
    /// quotes and invoices go to from whoever gets them. Anything they don't have stays as it was.
    /// </summary>
    /// <param name="gone">Addresses just taken off one of its people (<see cref="Dropped"/>), which go from the client too.</param>
    public static Client Mirror(Client client, Person? main, Person? billing, IReadOnlyCollection<string>? gone = null)
    {
        var kept = gone is { Count: > 0 } ? Without(client.Email, gone) : client.Email;
        return client with
        {
            ContactPerson = main?.Name ?? client.ContactPerson,
            Phone = main?.Phone ?? client.Phone,
            Email = billing?.Email is { } email ? WithFirst(kept, email) : kept,
        };
    }

    /// <summary>
    /// The addresses a person had and no longer has, less any that someone else at the same client still has: changed or
    /// taken off in Contacts, they must stop getting the client's mail too.
    /// </summary>
    public static IReadOnlyList<string> Dropped(Person? before, Person now, IEnumerable<Person> others)
    {
        if (before is null)
            return [];
        var still = now.Emails.Concat(others.Where(o => o.Id != now.Id && o.ClientId == now.ClientId).SelectMany(o => o.Emails))
            .Select(e => e.Value.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. before.Emails.Select(e => e.Value.Trim()).Where(a => !still.Contains(a)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    // The client's addresses less these; as it was when none of them is there.
    private static string? Without(string? addresses, IReadOnlyCollection<string> gone)
    {
        var all = Recipients.Parse(addresses ?? "").People.Select(p => p.Address).ToList();
        var kept = all.Where(a => !gone.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
        return kept.Count == all.Count ? addresses : Blank(string.Join("; ", kept));
    }

    /// <summary>The main contact as the client page says, when its contact person or number were changed there.</summary>
    public static Person FromClient(Person main, Client client) => main with
    {
        Name = string.IsNullOrWhiteSpace(client.ContactPerson) ? main.Name : client.ContactPerson.Trim(),
        Phones = string.IsNullOrWhiteSpace(client.Phone) || client.Phone.Trim() == main.Phone ? main.Phones
            : [new ContactWay(main.Phones.FirstOrDefault()?.Label ?? "Mobile", client.Phone.Trim()), .. main.Phones.Skip(1)],
    };

    /// <summary>Whoever gets quotes and invoices, with the client's first address put first.</summary>
    public static Person BillingFromClient(Person billing, Client client) =>
        Recipients.Parse(client.Email ?? "").People.FirstOrDefault()?.Address is { } first && !string.Equals(first, billing.Email, StringComparison.OrdinalIgnoreCase)
            ? billing with { Emails = [new ContactWay(billing.Emails.FirstOrDefault()?.Label ?? "Accounts", first), .. billing.Emails.Skip(1)] }
            : billing;

    // The client's addresses with this one first and once, so the extra addresses stay copied in.
    private static string WithFirst(string? addresses, string first)
    {
        var others = Recipients.Parse(addresses ?? "").People.Select(p => p.Address)
            .Where(a => !string.Equals(a, first, StringComparison.OrdinalIgnoreCase));
        return string.Join("; ", new[] { first }.Concat(others));
    }

    /// <summary>
    /// The person a client already has on its page, as a contact, for a client from before contacts: the contact
    /// person (or the client's name) with its addresses and number. Null when there's nothing to make one from.
    /// </summary>
    public static Person? FromClientDetails(Client client, string id, DateTimeOffset now)
    {
        var emails = Recipients.Parse(client.Email ?? "").People.Select((p, i) => new ContactWay(i == 0 ? "Accounts" : "Work", p.Address)).ToList();
        if (string.IsNullOrWhiteSpace(client.ContactPerson) && emails.Count == 0)
            return null;
        return new Person
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(client.ContactPerson) ? client.Name : client.ContactPerson.Trim(),
            Company = client.Name,
            ClientId = client.Id,
            Emails = emails,
            Phones = string.IsNullOrWhiteSpace(client.Phone) ? [] : [new ContactWay("Mobile", client.Phone.Trim())],
            Created = now,
            Changed = now,
        };
    }

    /// <summary>Whether a mail is from or to one of this person's addresses.</summary>
    public static bool InvolvedIn(Person person, MailSummary mail)
    {
        var addresses = person.Emails.Select(e => e.Value);
        return addresses.Any(a => string.Equals(mail.From?.Address, a, StringComparison.OrdinalIgnoreCase)
            || mail.To.Concat(mail.Cc).Any(p => string.Equals(p.Address, a, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The person with this email address, if anyone in Contacts has it.</summary>
    public static Person? WithEmail(IEnumerable<Person> people, string? address) =>
        string.IsNullOrWhiteSpace(address) ? null
            : people.FirstOrDefault(p => p.Emails.Any(e => string.Equals(e.Value, address.Trim(), StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// The person in Contacts a name or address typed somewhere else means (who a task is for, who it waits on):
    /// by address when it has an @, otherwise by the whole name, case ignored. Null when nobody, or more than one
    /// person, has that name.
    /// </summary>
    public static Person? Named(IEnumerable<Person> people, string? nameOrAddress)
    {
        var typed = nameOrAddress?.Trim();
        if (string.IsNullOrEmpty(typed))
            return null;
        if (typed.Contains('@', StringComparison.Ordinal))
            return WithEmail(people, typed);
        var named = people.Where(p => string.Equals(p.Name.Trim(), typed, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    /// <summary>
    /// The person a first name or a whole name means: the one with just that name, or the only one it starts ("Sam" for
    /// Sam Naidoo, never for Samantha). Null when nobody, or more than one person, fits, so a mail isn't addressed to a guess.
    /// </summary>
    public static Person? Called(IEnumerable<Person> people, string? name)
    {
        var typed = name?.Trim();
        if (string.IsNullOrEmpty(typed))
            return null;
        var all = people.ToList();
        if (Named(all, typed) is { } whole)
            return whole;
        var fits = all.Where(p => p.Name.Trim().StartsWith(typed + " ", StringComparison.OrdinalIgnoreCase)
            || p.Name.Trim().Equals(typed, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return fits.Count == 1 ? fits[0] : null;
    }

    /// <summary>
    /// A new person from a mail's sender: their name as the mail gives it (or the start of the address), the
    /// address, and the client whose address or website it is.
    /// </summary>
    public static Person FromSender(string? name, string address, Client? client, string id, DateTimeOffset now)
    {
        var shown = string.IsNullOrWhiteSpace(name) || name.Contains('@') ? address[..Math.Max(1, address.IndexOf('@'))] : name.Trim().Trim('"', '\'');
        return new Person
        {
            Id = id,
            Name = shown,
            ClientId = client?.Id,
            Company = client?.Name,
            Emails = [new ContactWay("Work", address.Trim())],
            Created = now,
            Changed = now,
        };
    }

    /// <summary>
    /// People Eddie writes to often who aren't in Contacts yet, best first: from the address book, those he has
    /// sent mail to (not only received from), with a name.
    /// </summary>
    public static IReadOnlyList<Contact> MailedOften(IEnumerable<Contact> book, IEnumerable<Person> people, int most = 6)
    {
        var known = new HashSet<string>(people.SelectMany(p => p.Emails.Select(e => e.Value)), StringComparer.OrdinalIgnoreCase);
        return [.. book.Where(c => !c.IsGroup && c.Score >= 20 && c.Score < 200 && c.Name is not null && !known.Contains(c.Address)).Take(most)];
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

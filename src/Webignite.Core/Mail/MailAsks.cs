using Webignite.Core.Clients;

namespace Webignite.Core.Mail;

/// <summary>
/// One question to a mail server: the newest mail from, to or copied to any of these addresses or domains, since a day.
/// </summary>
/// <param name="FromOnly">Only mail from them, for an answer that is waited on.</param>
/// <param name="Most">The most brought back from each folder.</param>
/// <param name="Keyword">Asks for the mail carrying this mark instead, such as a project's.</param>
public sealed record MailAsk(IReadOnlyList<string> Who, DateOnly? Since, bool FromOnly, int Most, string? Keyword = null);

/// <summary>When someone in Contacts was last mailed as far as the mail servers know, and the day they were asked.</summary>
public sealed record TouchSeen(string PersonId, DateOnly? Last, DateOnly Asked);

/// <summary>
/// What is asked of the mail servers beyond the mail kept on this PC (the newest of each folder), and what is remembered
/// of the answers: when people with a Keep in touch choice were last mailed, and answers to mail waited on.
/// </summary>
public static class MailAsks
{
    /// <summary>The most people asked about at one time; the rest follow at the next look.</summary>
    public const int MostPeople = 25;

    /// <summary>How long an answer about someone is remembered: the longest Keep in touch choice and some.</summary>
    public const int TouchDays = 400;

    /// <summary>The people to ask about today: those who look due, but for the ones asked about already.</summary>
    public static IReadOnlyList<Person> ToAsk(IEnumerable<TouchDue> due, IEnumerable<TouchSeen> seen, DateOnly today)
    {
        var asked = seen.Where(s => s.Asked == today).Select(s => s.PersonId).ToHashSet(StringComparer.Ordinal);
        return [.. due.Select(d => d.Person).Where(p => p.Emails.Count > 0 && !asked.Contains(p.Id)).Take(MostPeople)];
    }

    /// <summary>What is remembered with this added: the later day of the two counts, and answers from long ago are let go.</summary>
    public static IReadOnlyList<TouchSeen> With(IEnumerable<TouchSeen> seen, string personId, DateOnly? last, DateOnly today)
    {
        var all = seen.Where(s => s.Asked >= today.AddDays(-TouchDays)).ToList();
        var before = all.FirstOrDefault(s => s.PersonId == personId)?.Last;
        return [.. all.Where(s => s.PersonId != personId), new TouchSeen(personId, Later(before, last), today)];
    }

    /// <summary>The later of two days, either of which may not be there.</summary>
    public static DateOnly? Later(DateOnly? a, DateOnly? b) => a is null || b > a ? b : a;

    /// <summary>The day of the newest mail this person is on, up to today.</summary>
    public static DateOnly? LastOf(Person person, IEnumerable<MailSummary> found, DateOnly today) => PeopleNotes.LastInTouch(person, found, [], today);

    /// <summary>What to ask about a client: their own domains, and those of their addresses at a shared provider.</summary>
    public static IReadOnlyList<string> Of(ClientMail client) =>
        [.. client.Domains, .. client.Addresses.Where(a => !client.Domains.Any(d => a.EndsWith("@" + d, StringComparison.OrdinalIgnoreCase)))];
}

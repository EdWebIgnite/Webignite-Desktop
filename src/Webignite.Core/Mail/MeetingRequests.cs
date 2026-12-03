using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;

namespace Webignite.Core.Mail;

/// <summary>How to answer a request for time.</summary>
public enum MeetingAnswer { Accept, SuggestTime, Decline }

/// <summary>A mail asking for time, and who is asking, in a few words: a client, a new sender, a colleague.</summary>
public sealed record MeetingAsk(MailSummary Mail, string Who);

/// <summary>What is known about the people who write in, to say who a request is from.</summary>
public sealed record MeetingPeople
{
    /// <summary>The colleagues' addresses (Settings, Your organisation).</summary>
    public IReadOnlyCollection<string> Colleagues { get; init; } = [];

    /// <summary>Every client by each address known for them: their own and their people's in Contacts.</summary>
    public IReadOnlyDictionary<string, Client> Clients { get; init; } = new Dictionary<string, Client>();

    /// <summary>Everyone in Contacts.</summary>
    public IReadOnlyCollection<string> Contacts { get; init; } = [];

    /// <summary>Quotes and invoices, to say when a client has a quote waiting or owes money.</summary>
    public IReadOnlyCollection<StoredDocument> Documents { get; init; } = [];
}

/// <summary>
/// Requests for time in the inbox, each with who it is from, so the person can answer it themselves: Accept,
/// Suggest a time or Decline opens a reply to write. Nothing is suggested, sent or put in a diary from here.
/// </summary>
public static class MeetingRequests
{
    /// <summary>The working day free times are offered in, in the diaries' time.</summary>
    public static readonly TimeOnly DayStarts = new(9, 0), DayEnds = new(17, 30);

    // Free mail services: a sender on one isn't from a client's company just because the client uses it too.
    private static readonly HashSet<string> SharedDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "live.com", "msn.com", "yahoo.com", "icloud.com", "me.com",
        "mweb.co.za", "webmail.co.za", "telkomsa.net", "vodamail.co.za", "iafrica.com", "absamail.co.za", "lantic.net",
    };

    /// <summary>Says who a request is from, with what matters for the business: an open quote, money owed, or a possible new client.</summary>
    public static MeetingAsk Sort(MailSummary mail, MeetingPeople people, DateOnly today) => new(mail, Who(mail, people, today));

    private static string Who(MailSummary mail, MeetingPeople people, DateOnly today)
    {
        var address = (mail.From?.Address ?? "").Trim().ToLowerInvariant();
        if (address.Length == 0)
            return "No sender address";
        if (people.Colleagues.Contains(address, StringComparer.OrdinalIgnoreCase))
            return "Your colleague";
        if (people.Clients.TryGetValue(address, out var client))
            return ClientLine("Client", client, people, today);
        if (Domain(address) is { } domain && !SharedDomains.Contains(domain)
            && people.Clients.FirstOrDefault(c => Domain(c.Key) == domain).Value is { } colleagueOf)
            return ClientLine("From the same company as a client", colleagueOf, people, today);
        if (people.Contacts.Contains(address, StringComparer.OrdinalIgnoreCase))
            return "In your contacts, not a client yet";
        return "New to you: could be a new client";
    }

    private static string ClientLine(string start, Client client, MeetingPeople people, DateOnly today)
    {
        var theirs = people.Documents.Where(d => ClientDirectory.Matches(client, d.Document.Customer.Name)).ToList();
        var parts = new List<string> { $"{start}, {client.Called}" };
        var quotes = theirs.Where(d => Receivables.IsOpenQuote(d, today)).ToList();
        if (quotes.Count > 0)
            parts.Add(quotes.Count == 1 ? $"a quote of {Money.Show(quotes[0].Document.Total ?? 0)} waiting for an answer" : $"{quotes.Count} quotes waiting for an answer");
        if (Receivables.Owed(theirs) is > 0 and var owed)
            parts.Add($"owes {Money.Show(owed)}");
        return string.Join("; ", parts);
    }

    private static string? Domain(string address) => address.LastIndexOf('@') is var at and > 0 ? address[(at + 1)..] : null;

    public static string Label(MeetingAnswer answer) => answer switch
    {
        MeetingAnswer.Accept => "Accept",
        MeetingAnswer.SuggestTime => "Suggest a time",
        _ => "Decline",
    };

    /// <summary>
    /// Free times on the next working days in one diary, each <paramref name="minutes"/> long, between 9:00 and
    /// 17:30 in the diaries' time, clear of everything already in it. The first few, soonest first.
    /// </summary>
    public static IReadOnlyList<(DateOnly Day, TimeOnly Start)> FreeTimes(IReadOnlyList<CalendarEvent> events, string? diary, DateOnly from, int minutes = 30, int count = 3)
    {
        var found = new List<(DateOnly, TimeOnly)>();
        for (var day = from; found.Count < count && day < from.AddDays(14); day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                continue;
            var busy = events.Where(e => e.Date == day && (diary is null || e.Calendar == diary)).ToList();
            if (busy.Any(e => e.Start is null))
                continue; // a day off, a holiday or a trip
            for (var at = DayStarts; at.AddMinutes(minutes) <= DayEnds && found.Count < count; at = at.AddMinutes(30))
            {
                var end = at.AddMinutes(minutes);
                if (busy.All(e => e.End is not { } eEnd || eEnd <= at || e.Start >= end))
                {
                    found.Add((day, at));
                    at = at.AddMinutes(90); // spread the offers through the day
                }
            }
        }
        return found;
    }

    /// <summary>The subject of the reply: the request's own, with Re: in front once.</summary>
    public static string ReplySubject(MeetingAsk ask) =>
        ask.Mail.Subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? ask.Mail.Subject : "Re: " + ask.Mail.Subject;

    /// <summary>What the reply's bar says while it is written: the answer picked, and that nothing goes until Send.</summary>
    public static string ReplyNote(MeetingAnswer answer) => answer switch
    {
        MeetingAnswer.Accept => "Accepting. Write your reply; nothing goes until you press Send.",
        MeetingAnswer.SuggestTime => "Suggesting a time. Find a time, beside the request, shows when you're free. Nothing goes until you press Send.",
        _ => "Declining. Write your reply; nothing goes until you press Send.",
    };
}

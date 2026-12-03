using Webignite.Core.Mail;

namespace Webignite.Desktop;

/// <summary>
/// Inbox triage and meeting requests for the app: who counts as family and who matters, read from Contacts and
/// Clients, what has been learned (setting <c>triage-learned</c>), and the reply drafted for a request for time.
/// </summary>
public static class MailTriage
{
    /// <summary>Addresses of people in Contacts in a Family group: their mail goes to Family. Read as stored, so Overview never starts Contacts' one-time import of people on client pages.</summary>
    public static IReadOnlyCollection<string> FamilyAddresses(AppServices services) =>
        [.. services.Store.ListContacts().Where(p => p.Groups.Any(g => g.Equals("Family", StringComparison.OrdinalIgnoreCase)))
            .SelectMany(p => p.Emails.Select(e => e.Value.Trim().ToLowerInvariant()))];

    /// <summary>
    /// Who writes in, for saying who a meeting request is from: the colleagues, every client by their own address and
    /// their people's in Contacts, everyone in Contacts, and the quotes and invoices.
    /// </summary>
    public static MeetingPeople People(AppServices services)
    {
        static string Clean(string a) => a.Trim().ToLowerInvariant();
        var contacts = services.Store.ListContacts();
        var byId = contacts.ToDictionary(p => p.Id, p => p.Emails.Select(e => Clean(e.Value)).Where(a => a.Length > 0).ToList());
        var clients = new Dictionary<string, Webignite.Core.Clients.Client>();
        foreach (var client in services.Clients.List())
        {
            var own = (client.Email ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries).Select(Clean);
            var theirPeople = new[] { client.MainContactId, client.BillingContactId, client.QuoteContactId, client.StatementContactId, client.ProjectContactId }
                .OfType<string>().SelectMany(id => byId.TryGetValue(id, out var emails) ? emails : []);
            foreach (var address in own.Concat(theirPeople).Where(a => a.Length > 0))
                clients.TryAdd(address, client);
        }
        return new MeetingPeople
        {
            Colleagues = services.Team().Partner?.Email is { Length: > 0 } partner ? [Clean(partner)] : [],
            Clients = clients,
            Contacts = [.. byId.Values.SelectMany(e => e).Distinct()],
            Documents = services.Documents.List(),
        };
    }

    /// <summary>The groups in use: Webignite's own, the person's own (Settings, Mail, Sorting groups), and Family with the personal assistant tools.</summary>
    public static IReadOnlyList<TriageGroupDef> Groups(AppServices services) =>
        Triage.Groups(services.Settings.TriageGroups.Own, services.Settings.PaTools);

    /// <summary>Puts the mail person picked in a group into what is learned, so the next mail from them goes there too.</summary>
    public static void Learn(AppServices services, IEnumerable<MailSummary> mail, string group)
    {
        var learned = services.Settings.TriageLearned;
        foreach (var one in mail)
            learned = Triage.Learn(learned, one, group);
        services.Settings.TriageLearned = learned;
    }

    /// <summary>The inbox mail in Wants time, newest first, each with who it is from.</summary>
    public static IReadOnlyList<MeetingAsk> Requests(AppServices services, int most)
    {
        var mail = Summaries.Inbox(services, 200).Where(m => MailCategories.Has(m, Triage.Meetings) && !m.Answered)
            .OrderByDescending(m => m.Date).Take(most).ToList();
        if (mail.Count == 0)
            return [];
        var people = People(services);
        var today = DateOnly.FromDateTime(DateTime.Today);
        return [.. mail.Select(m => MeetingRequests.Sort(m, people, today))];
    }

    /// <summary>
    /// Opens a reply to write in Mail, from the mailbox the request came to, with only the subject filled in. Nothing
    /// is saved or sent until the person does so. Returns a problem to show, or null.
    /// </summary>
    public static string? DraftReply(AppServices services, MeetingAsk ask, MeetingAnswer answer)
    {
        var account = services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == ask.Mail.AccountId) ?? services.Drafts.EverydayMailbox;
        if (account is null)
            return MailDrafts.NoMailbox;
        var opened = services.Drafts.Open(new MailDraft(account, ask.Mail.From?.Address, MeetingRequests.ReplySubject(ask), "")
        {
            InReplyTo = ask.Mail.MessageId,
            Note = MeetingRequests.ReplyNote(answer),
        });
        return opened ? null : MailDrafts.AnotherOpen;
    }
}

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

    /// <summary>Addresses of people who matter for meeting requests: everyone in Contacts and every client's address.</summary>
    public static IReadOnlyCollection<string> ImportantAddresses(AppServices services) =>
        [.. services.Store.ListContacts().SelectMany(p => p.Emails.Select(e => e.Value.Trim().ToLowerInvariant()))
            .Concat(services.Clients.List().Select(c => c.Email?.Trim().ToLowerInvariant()).OfType<string>().Where(a => a.Length > 0))
            .Distinct()];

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

    /// <summary>The inbox mail in Wants time, newest first, each sorted on the matrix.</summary>
    public static IReadOnlyList<MeetingAsk> Requests(AppServices services, int most)
    {
        var important = ImportantAddresses(services);
        var keyword = Triage.Meetings;
        return [.. Summaries.Inbox(services, 200).Where(m => MailCategories.Has(m, keyword) && !m.Answered)
            .OrderByDescending(m => m.Date).Take(most).Select(m => MeetingRequests.Sort(m, important))];
    }

    /// <summary>
    /// Opens the reply for an answer in Mail, from the mailbox the request came to, with free times from the first
    /// person's diary for Suggest a time (Find a time's rules; Overview's Find a time offers more people and days). Nothing is sent until Send. Returns a problem to show, or null.
    /// </summary>
    public static string? DraftReply(AppServices services, MeetingAsk ask, MeetingAnswer answer)
    {
        var account = services.Store.ListMailAccounts().FirstOrDefault(a => a.Id == ask.Mail.AccountId) ?? services.Drafts.EverydayMailbox;
        if (account is null)
            return MailDrafts.NoMailbox;
        var diaries = services.Settings.Diaries;
        var diary = diaries.Calendars.FirstOrDefault(c => !c.Family);
        var today = DateOnly.FromDateTime(DateTime.Today);
        // Suggest a time uses Find a time's rules over the person's diary: the working day, gaps and travel around
        // meetings, no day with an all-day entry, and the offers spread out.
        var free = answer == MeetingAnswer.SuggestTime
            ? Webignite.Core.Calendar.FindTime.Find(new Webignite.Core.Calendar.FindTimeAsk
            {
                Diaries = diary is null ? [] : [diary.Key],
                From = today.AddDays(1),
                To = today.AddDays(14),
                DayStarts = MeetingRequests.DayStarts,
                DayEnds = MeetingRequests.DayEnds,
                TravelMinutes = diaries.TravelMinutes,
                Count = 3,
            }, services.Store.ListEvents(today.AddDays(1), today.AddDays(15))).Select(o => (o.Day, o.Start)).ToList()
            : [];
        var (subject, body) = MeetingRequests.Reply(ask, answer, services.Me().Name, diary?.Name ?? "they", free,
            Webignite.Core.Calendar.Diaries.Label(diaries.TheirZone));
        var opened = services.Drafts.Open(new MailDraft(account, ask.Mail.From?.Address, subject, body)
        {
            Note = $"{MeetingRequests.Label(answer)}: {ask.Why.ToLowerInvariant()}. Read it through and change anything before you send it.",
        });
        return opened ? null : MailDrafts.AnotherOpen;
    }
}

using Webignite.Core.Mail;
using Webignite.Core.Overview;

namespace Webignite.Desktop;

/// <summary>
/// The daily summary and weekly agenda (<see cref="Briefs"/>) as drafts in Mail, to the people worked for (their
/// addresses from Contacts, by name), from the everyday mailbox. Nothing is sent until Send.
/// </summary>
public static class BriefDrafts
{
    public static BriefFacts Facts(AppServices services)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var decision = Triage.Keyword(TriageGroup.Decision);
        return new BriefFacts
        {
            Today = today,
            Tasks = [.. services.Projects.EveryTask()],
            Todos = services.Store.ListTasks(),
            Events = services.Store.ListEvents(today.AddDays(-7), today.AddDays(8)),
            Diaries = services.Settings.Diaries,
            Documents = services.Documents.List(),
            Entries = services.Store.ListEntries(today.AddDays(-60), today),
            Cards = services.Settings.Cards,
            Decisions = [.. Summaries.Inbox(services, 200).Where(m => MailCategories.Has(m, decision) && !m.Answered)],
            Alerts = services.Settings.SweepFound.Alerts,
            Companies = services.Settings.Companies,
        };
    }

    /// <summary>The day of the next weekly call: the next Monday, today when it is Monday.</summary>
    public static DateOnly NextCall(DateOnly today) => today.AddDays(((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7);

    /// <summary>Opens a draft in Mail; returns a problem to show, or null.</summary>
    public static string? Open(AppServices services, (string Subject, string Body) draft, string note)
    {
        if (services.Drafts.EverydayMailbox is not { } mailbox)
            return MailDrafts.NoMailbox;
        var people = services.Store.ListContacts();
        var to = services.Team().People.Where(p => !p.Family)
            .Select(p => people.FirstOrDefault(c => c.Name.StartsWith(p.Name, StringComparison.OrdinalIgnoreCase))?.Emails.FirstOrDefault()?.Value)
            .OfType<string>().ToList();
        var opened = services.Drafts.Open(new MailDraft(mailbox, to.Count == 0 ? null : string.Join(", ", to), draft.Subject, draft.Body)
        {
            Note = note,
            NoAddress = "Type who it goes to in To: the people you work for.",
        });
        return opened ? null : MailDrafts.AnotherOpen;
    }
}

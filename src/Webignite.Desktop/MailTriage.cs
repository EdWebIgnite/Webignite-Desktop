using Webignite.Core.Mail;

namespace Webignite.Desktop;

/// <summary>
/// Inbox triage for the app: who counts as family, read from Contacts, the groups in use, and what has been learned
/// (setting <c>triage-learned</c>).
/// </summary>
public static class MailTriage
{
    /// <summary>Addresses of people in Contacts in a Family group: their mail goes to Family. Read as stored, so Overview never starts Contacts' one-time import of people on client pages.</summary>
    public static IReadOnlyCollection<string> FamilyAddresses(AppServices services) =>
        [.. services.Store.ListContacts().Where(p => p.Groups.Any(g => g.Equals("Family", StringComparison.OrdinalIgnoreCase)))
            .SelectMany(p => p.Emails.Select(e => e.Value.Trim().ToLowerInvariant()))];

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
}

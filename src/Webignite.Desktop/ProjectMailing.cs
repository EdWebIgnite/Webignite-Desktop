using Webignite.Core.Documents;
using Webignite.Core.Layout;
using Webignite.Core.Projects;

namespace Webignite.Desktop;

/// <summary>
/// The mails a project sends its client, always as a draft the person reads and sends: to the project's people who get
/// updates (<see cref="ProjectPeople"/>), from the everyday mailbox, in the wording from Settings (<see cref="ProjectMails"/>).
/// </summary>
public static class ProjectMailing
{
    /// <summary>
    /// Opens the draft. <paramref name="more"/> fills placeholders beside the usual ones ([Contact First Name], [Project],
    /// [Trading Name], [Your Name]), and <paramref name="sent"/> runs once the mail has gone. False when it couldn't open, and
    /// the person was told why.
    /// </summary>
    public static bool Draft(AppServices services, Project project, EmailTemplate template, IReadOnlyDictionary<string, string> more, Action sent,
        (string? To, string? Cc)? sendTo = null, IReadOnlyList<Webignite.Core.Mail.OutgoingAttachment>? attachments = null)
    {
        if (services.Drafts.EverydayMailbox is not { } from)
        {
            services.ShowNote?.Invoke("No mailbox yet", MailDrafts.NoMailbox, null);
            return false;
        }
        var (to, cc) = sendTo ?? services.Contacts.SendTo(project, services.Settings.Features.Has(Feature.ProjectPeople));
        var values = new Dictionary<string, string>(more, StringComparer.OrdinalIgnoreCase)
        {
            ["Contact First Name"] = FirstName(services, project, to),
            ["Project"] = project.Name.Trim(),
            ["Trading Name"] = services.SenderName(null),
            ["Your Name"] = services.Me().Name,
        };
        var filled = ProjectMails.Fill(template, values);
        var opened = services.Drafts.Open(new MailDraft(from, to, filled.Subject, filled.Body)
        {
            Cc = cc,
            Attachments = attachments ?? [],
            Unfilled = filled.Unfilled,
            NoAddress = "Nobody at the client has an email address for project mail yet. Type it in To.",
            AfterSent = _ =>
            {
                sent();
                return Task.CompletedTask;
            },
        });
        if (!opened)
            services.ShowNote?.Invoke("Another mail is open", MailDrafts.AnotherOpen, null);
        return opened;
    }

    /// <summary>The person it goes to by first name, else the client's contact person, else "there".</summary>
    private static string FirstName(AppServices services, Project project, string? to)
    {
        var name = services.Contacts.List().FirstOrDefault(p => to is not null && p.Emails.Any(e => string.Equals(e.Value, to, StringComparison.OrdinalIgnoreCase)))?.Name
            ?? (project.ClientId is { } id ? services.Clients.Get(id)?.ContactPerson : null);
        return string.IsNullOrWhiteSpace(name) ? "there" : PlannerPicks.FirstName(name);
    }

    /// <summary>Who the mail would go to, by name, for what is kept about it; null when nobody is known.</summary>
    public static string? WhoGetsIt(AppServices services, Project project)
    {
        var (to, _) = services.Contacts.SendTo(project, services.Settings.Features.Has(Feature.ProjectPeople));
        return to is null ? null : services.Contacts.List().FirstOrDefault(p => p.Emails.Any(e => string.Equals(e.Value, to, StringComparison.OrdinalIgnoreCase)))?.Name ?? to;
    }
}

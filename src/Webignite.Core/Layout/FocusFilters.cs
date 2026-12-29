using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.Projects;

namespace Webignite.Core.Layout;

/// <summary>
/// What the Today, This month and Needs you widgets keep on a page for a project or client. Quotes, invoices and
/// diary entries belong to a client (by its name), not a project, so on a project's page its client's are kept
/// too: the meeting with them and the invoice they owe are part of the work.
/// </summary>
public static class FocusFilters
{
    /// <summary>
    /// A day's or month's item kept on the page: the project's tasks, and the client's diary entries, quotes and
    /// invoices. To-dos and renewals that name no client are left out.
    /// </summary>
    /// <param name="client">The page's client, or the project's; null when there is none.</param>
    /// <param name="names">What the client goes by (<see cref="ClientNames.Keys(IEnumerable{Client}, Client)"/>); just the name when left out.</param>
    public static bool Keeps(PageFocus focus, AgendaItem item, Client? client, Func<string, ProjectTask?> task,
        Func<string, string?> clientOfProject, Func<string, CalendarEvent?> calendarEvent, Func<string, StoredDocument?> document, IReadOnlySet<string>? names = null)
    {
        bool ForClient(string? name) => client is not null && (names?.Contains(ClientDirectory.Key(name)) ?? ClientDirectory.Matches(client, name));
        return item.Kind switch
        {
            AgendaKind.ProjectTask => task(item.SourceId) is { } t && focus.Holds(t, clientOfProject),
            AgendaKind.Event => calendarEvent(item.SourceId) is { } e
                && (ForClient(e.Customer) || e.TaskId is { } id && task(id) is { } linked && focus.Holds(linked, clientOfProject)),
            AgendaKind.QuoteExpires or AgendaKind.InvoiceDue => document(item.SourceId) is { } d && ForClient(d.Document.Customer.Name),
            _ => false,
        };
    }

    /// <summary>
    /// A Needs you line kept on the page: one about the client, a quote or invoice of theirs, or a mail from them
    /// or filed under the project.
    /// </summary>
    /// <param name="clientMail">Whether a mail is to or from the client; null when there is no client or no address to know them by.</param>
    /// <param name="names">What the client goes by (<see cref="ClientNames.Keys(IEnumerable{Client}, Client)"/>); just the name when left out.</param>
    public static bool Keeps(PageFocus focus, SummaryLine line, Client? client, Func<MailSummary, bool>? clientMail, IReadOnlySet<string>? names = null)
    {
        if (line.Client is { } about)
            return client is not null && about.Id == client.Id;
        if (line.Mail is { } mail)
            return focus.Holds(mail, clientMail) || clientMail?.Invoke(mail) == true;
        var customer = line.Customer ?? line.Chase?.Customer;
        return client is not null && (names?.Contains(ClientDirectory.Key(customer)) ?? ClientDirectory.Matches(client, customer));
    }
}

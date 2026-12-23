using Webignite.Core.Calendar;

namespace Webignite.Desktop;

/// <summary>
/// Opening what a calendar item is about, the same from the Diary, the month, the week and Overview's Today: a task
/// in its project, the invoice or quote, the retainers page. Anything with nothing linked (a meeting, a to-do) opens
/// the diary at its day.
/// </summary>
public static class AgendaLinks
{
    /// <summary>Whether the item points somewhere other than the diary.</summary>
    public static bool HasLink(AgendaKind kind) =>
        kind is AgendaKind.ProjectTask or AgendaKind.InvoiceDue or AgendaKind.QuoteExpires or AgendaKind.Retainer or AgendaKind.Renewal;

    public static void Open(AppServices services, AgendaItem item)
    {
        switch (item.Kind)
        {
            case AgendaKind.ProjectTask:
                services.Go.ProjectTask(item.SourceId);
                break;
            case AgendaKind.InvoiceDue or AgendaKind.QuoteExpires when services.Documents.Get(item.SourceId) is { } stored:
                services.Go.Document(stored);
                break;
            case AgendaKind.Renewal:
                // A domain, hosting or certificate lives on Recurring's Domains and hosting; the rest on the Planner's Renewals.
                var website = services.Store.ListRenewals().FirstOrDefault(r => r.Id == item.SourceId) is { } renewal
                    && Webignite.Core.Renewals.RenewalRules.IsWebsite(renewal.Kind);
                services.Go.To(website ? Page.Domains : Page.Renewals);
                break;
            case AgendaKind.Retainer:
                services.Go.To(Page.Retainers);
                break;
            default:
                services.Go.Diary(item.Date);
                break;
        }
    }
}

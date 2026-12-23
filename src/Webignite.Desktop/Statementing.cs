using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Xero;

namespace Webignite.Desktop;

/// <summary>Drafts a monthly statement for one customer from the invoices mailbox, built from Xero.</summary>
public static class Statementing
{
    /// <summary>
    /// Reads the customer's unpaid invoices from Xero and opens the statement in Mail for Eddie to read and
    /// send. Returns what to tell Eddie: a problem, that nothing is owed, or null when the mail is open.
    /// </summary>
    public static async Task<(string? Message, bool Problem)> DraftAsync(AppServices services, string customer)
    {
        // A statement goes from the company the customer is billed by: the one on their latest quote or invoice.
        var companyId = services.Documents.List().Where(d => string.Equals(d.Document.Customer.Name, customer, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => d.Updated).Select(d => d.Document.CompanyId).FirstOrDefault(id => id is not null);
        if (services.Drafts.InvoiceMailboxFor(companyId) is not { } mailbox)
            return (MailDrafts.NoInvoiceMailbox, true);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var currency = services.Settings.Companies.Companies.FirstOrDefault(c => c.Id == companyId)?.Currency is { Length: 3 } own3 ? own3 : null;
        // What is owed on invoices made final in Webignite comes from here; what is owed in Xero, from Xero when it's
        // connected. Both go on one statement.
        var own = Statements.OwnLines(customer, services.Documents.List(), companyId);
        var sending = services.XeroSendingFor(companyId);
        if (sending is null && own.Count == 0)
            return ($"{customer} owes nothing on invoices made here, so there's no statement to send.", false);
        try
        {
            var contactId = Statements.ContactIdFor(customer, services.Documents.List(), services.Clients.List());
            var client = services.Clients.Find(customer);
            // A client billed only from here may not be in Xero at all: then the statement has just what's owed here.
            XeroSending.StatementReady? fromXero = null;
            if (sending is not null)
            {
                try { fromXero = await sending.PrepareStatementAsync(customer, contactId); }
                catch (XeroException) when (own.Count > 0 && contactId is null) { }
            }
            var ready = new
            {
                Lines = Statements.Together(own, fromXero?.Lines ?? [], services.Documents.List().Where(d => Statements.Key(d.Document.Customer.Name) == Statements.Key(customer))),
                ContactName = fromXero?.ContactName ?? client?.Called ?? customer,
                FirstName = fromXero?.FirstName ?? (client?.ContactPerson is { Length: > 0 } person ? PlannerPicks.FirstName(person) : null),
                Email = fromXero?.Email ?? ClientMail.First(client?.Email),
            };
            if (ready.Lines.Count == 0)
            {
                services.Settings.StatementsSent = Statements.MarkSent(services.Settings.StatementsSent, customer, today);
                return ($"{ready.ContactName} owes nothing, so there's no statement to send.", false);
            }

            var values = new DocumentEmailValues
            {
                Kind = DocumentKind.Invoice,
                ContactName = ready.ContactName,
                FirstName = ready.FirstName,
                Number = "",
                Total = Statements.TotalDue(ready.Lines),
                AmountDue = Statements.TotalDue(ready.Lines),
                StatementLines = Statements.WithCredit(Statements.Lines(ready.Lines, today, currency), services.Documents.CreditHeld(customer, companyId), currency),
                Currency = currency,
                StatementDate = today,
                TradingName = services.SenderName(companyId),
            };
            var filled = DocumentEmail.Fill(services.Settings.EmailTemplates.Statement, values);
            var (to, cc) = services.Contacts.SendTo(customer, MailFor.Statements);
            var opened = services.Drafts.Open(new MailDraft(mailbox, to ?? ready.Email, filled.Subject, filled.Body)
            {
                Cc = cc,
                NoAddress = $"No email address is saved for {ready.ContactName}. Type it in To.",
                Unfilled = filled.Unfilled,
                AfterSent = _ =>
                {
                    services.Settings.StatementsSent = Statements.MarkSent(services.Settings.StatementsSent, customer, DateOnly.FromDateTime(DateTime.Today));
                    return Task.CompletedTask;
                },
            });
            return opened ? (null, false) : (MailDrafts.AnotherOpen, true);
        }
        catch (Exception e) when (e is XeroException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return ("Couldn't get it ready: " + e.Message, true);
        }
    }
}

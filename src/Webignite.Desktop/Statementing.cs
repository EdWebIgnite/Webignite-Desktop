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
    /// <param name="company">
    /// The company it comes from. With none given, the first one the customer owes that hasn't sent theirs this month,
    /// starting with the one that usually bills them, so asking again drafts the next company's.
    /// </param>
    public static async Task<(string? Message, bool Problem)> DraftAsync(AppServices services, string customer, string? company = null)
    {
        var documents = services.Documents.List();
        var clients = services.Clients.List();
        var names = ClientNames.All(clients, customer);
        var main = CompanyBilling.ForCustomer(documents, names);
        var companyId = company ?? Statements.ForOne(names, documents, services.Settings.StatementsSent, DateOnly.FromDateTime(DateTime.Today)).FirstOrDefault()?.CompanyId ?? main;
        if (services.Drafts.InvoiceMailboxFor(companyId) is not { } mailbox)
            return (MailDrafts.NoInvoiceMailbox, true);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var currency = services.Settings.Companies.Companies.FirstOrDefault(c => c.Id == companyId)?.Currency is { Length: 3 } own3 ? own3 : null;
        // What is owed on invoices made final in Webignite comes from here; what is owed in Xero, from Xero when it's
        // connected. Both go on one statement.
        var own = Statements.OwnLines(names, documents, companyId);
        var sending = services.XeroSendingFor(companyId);
        var left = sending is null ? Statements.OwedInXero(names, documents, companyId) : null;
        if (left is not null && own.Count == 0)
            return ($"{customer} owes {left}, and Xero isn't connected. Connect it in Settings, then make the statement.", true);
        if (sending is null && own.Count == 0)
            return ($"{customer} owes nothing on invoices made here, so there's no statement to send.", false);
        try
        {
            // The client's Xero contact is the one in the organisation that usually bills them; another company's comes from its invoices.
            var contactId = companyId == main ? Statements.ContactIdFor(customer, documents, clients)
                : Statements.ContactIdFor(customer, documents.Where(d => d.Document.CompanyId == companyId), []);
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
                Lines = Statements.Together(own, fromXero?.Lines ?? [], documents.Where(d => names.Any(n => Statements.Key(n) == Statements.Key(d.Document.Customer.Name)))),
                ContactName = fromXero?.ContactName ?? client?.Called ?? customer,
                FirstName = fromXero?.FirstName ?? (client?.ContactPerson is { Length: > 0 } person ? PlannerPicks.FirstName(person) : null),
                Email = fromXero?.Email ?? ClientMail.First(client?.Email),
            };
            if (ready.Lines.Count == 0)
            {
                services.Settings.StatementsSent = Statements.MarkSent(services.Settings.StatementsSent, customer, today, companyId);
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
                StatementLines = Statements.WithCredit(Statements.Lines(ready.Lines, today, currency), services.Documents.CreditHeld(customer, companyId, Money.CurrencyOf(currency)), currency),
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
                Note = services.Drafts.WithMailboxNote(companyId, left is null ? null : $"Not on this statement: {left}, as Xero isn't connected."),
                AfterSent = _ =>
                {
                    services.Settings.StatementsSent = Statements.MarkSent(services.Settings.StatementsSent, customer, DateOnly.FromDateTime(DateTime.Today), companyId);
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

using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.Projects;

namespace Webignite.Tests;

public sealed class BusinessCardsTests
{
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static StoredDocument Invoice(decimal amount, DateOnly due, string customer = "Bramley Builders", Settlement? settledAs = null) => new()
    {
        Id = StoredDocument.NewId(),
        Status = DocumentStatus.InXero,
        Settled = settledAs is null ? null : new SettledState { On = DateTimeOffset.UtcNow, As = settledAs },
        Document = Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, amount))) with
        {
            Date = due.AddDays(-7), DueOrExpiryDate = due, Customer = new Customer { Name = customer },
        },
        Xero = new() { Status = "AUTHORISED" },
    };

    private static StoredDocument Quote(DateOnly sent, DateOnly expires)
    {
        var d = Invoice(12000m, expires);
        return d with { Document = d.Document with { Kind = DocumentKind.Quote, Date = sent }, Xero = d.Xero with { Status = "SENT" } };
    }

    [Fact]
    public void Money_owed_adds_up_what_is_past_its_date_longest_late_first()
    {
        StoredDocument[] docs = [Invoice(500m, Today.AddDays(-3), "Fairfield"), Invoice(1000m, Today.AddDays(-14)), Invoice(800m, Today.AddDays(5)),
            Invoice(700m, Today.AddDays(-30), settledAs: Settlement.Paid)];

        var card = BusinessCards.MoneyOwed(docs, Today);
        Assert.Equal(Money.Show(1500m), card.Figure);
        Assert.Equal("2 invoices, the oldest 14 days late.", card.Line);
        Assert.True(card.Problem);
        Assert.Equal(["Bramley Builders", "Fairfield"], BusinessCards.OverdueInvoices(docs, Today).Select(d => d.Document.Customer.Name));
        Assert.Equal(Money.Show(1000m) + ", 14 days late", BusinessCards.InvoiceLine(BusinessCards.OverdueInvoices(docs, Today)[0], Today));
        Assert.False(BusinessCards.MoneyOwed([Invoice(800m, Today.AddDays(5))], Today).Problem);
    }

    [Fact]
    public void Quotes_waiting_are_counted_oldest_first_and_want_chasing_after_two_weeks()
    {
        StoredDocument[] docs = [Quote(Today.AddDays(-3), Today.AddDays(20)), Quote(Today.AddDays(-15), Today.AddDays(20)), Quote(Today.AddDays(-40), Today.AddDays(-1))];

        var card = BusinessCards.QuotesWaiting(docs, Today);
        Assert.Equal("2", card.Figure);
        Assert.Equal("2 quotes waiting on clients, the oldest sent 15 days ago.", card.Line);
        Assert.True(card.Problem);
        Assert.Equal(Today.AddDays(-15), BusinessCards.Sent(BusinessCards.WaitingQuotes(docs, Today)[0]));
        Assert.False(BusinessCards.QuotesWaiting([Quote(Today.AddDays(-3), Today.AddDays(20))], Today).Problem);
        Assert.Equal("No quotes waiting on clients.", BusinessCards.QuotesWaiting([], Today).Line);
    }

    [Fact]
    public void Overdue_tasks_leave_out_done_tasks_and_finished_projects_and_name_the_busiest_project()
    {
        Project[] projects = [new() { Id = "p1", Name = "Bramley website" }, new() { Id = "p2", Name = "Fairfield logo" }, new() { Id = "p3", Name = "Old", Status = ProjectStatus.Done }];
        ProjectTask T(string id, string project, int daysLate, bool done = false) => new() { Id = id, ProjectId = project, Title = id, Due = Today.AddDays(-daysLate), Done = done };
        ProjectTask[] tasks = [T("a", "p1", 2), T("b", "p1", 5), T("c", "p2", 1), T("d", "p1", 3, done: true), T("e", "p3", 9), T("f", "p2", 0)];

        var overdue = BusinessCards.OverdueTasks(tasks, projects, Today);
        Assert.Equal(["b", "a", "c"], overdue.Select(t => t.Id));
        var card = BusinessCards.TasksOverdue(overdue, projects, Today);
        Assert.Equal(("3", "Most on Bramley website (2), the oldest 5 days late."), (card.Figure, card.Line));
        Assert.Equal("Every project task is on time.", BusinessCards.TasksOverdue([], projects, Today).Line);
    }

    [Fact]
    public void Decision_mail_is_the_unanswered_mail_in_the_group_newest_first()
    {
        var now = new DateTimeOffset(Today.ToDateTime(new TimeOnly(14, 0)), TimeSpan.Zero);
        MailSummary Mail(uint uid, int hoursAgo, bool answered = false, string keyword = "decision") => new()
        {
            AccountId = "a", Folder = "INBOX", Uid = uid, Subject = "s" + uid, Date = now.AddHours(-hoursAgo), Answered = answered, Keywords = [keyword],
        };

        Assert.Equal([2u, 1u], BusinessCards.DecisionMail([Mail(1, 5), Mail(2, 1), Mail(3, 1, answered: true), Mail(4, 1, keyword: "fyi")], "decision").Select(m => m.Uid));
    }

    [Fact]
    public void A_clients_quotes_and_invoices_are_late_first_then_owed_then_quotes_waiting_then_drafts()
    {
        var bramley = new Webignite.Core.Clients.Client { Id = "b", Name = "Bramley Builders" };
        var draft = Invoice(300m, Today.AddDays(30)) with { Status = DocumentStatus.Draft, Xero = new() };
        StoredDocument[] docs =
        [
            Invoice(800m, Today.AddDays(5)), Invoice(500m, Today.AddDays(-3)), Invoice(999m, Today.AddDays(-3), "Fairfield"),
            Quote(Today.AddDays(-4), Today.AddDays(20)), draft, Invoice(200m, Today.AddDays(-9), settledAs: Settlement.Paid),
        ];

        var rows = BusinessCards.ForClient(docs, bramley, Today);

        Assert.Equal([ClientDocumentState.Late, ClientDocumentState.Owed, ClientDocumentState.QuoteWaiting, ClientDocumentState.Draft], rows.Select(r => r.State));
        Assert.Equal(500m, Receivables.Outstanding(rows[0].Stored));
        Assert.Equal($"{Money.Show(1300m)} owed, {Money.Show(500m)} of it late. 1 quote waiting.", BusinessCards.ClientLine(rows));
        Assert.Equal("Nothing owed.", BusinessCards.ClientLine([]));
    }
}

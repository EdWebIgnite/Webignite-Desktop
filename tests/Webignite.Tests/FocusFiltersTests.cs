using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Layout;
using Webignite.Core.Mail;
using Webignite.Core.Overview;
using Webignite.Core.Projects;

namespace Webignite.Tests;

/// <summary>What Today, This month and Needs you keep on a page for a project or client.</summary>
public sealed class FocusFiltersTests
{
    private static readonly Client Vivant = new() { Id = "vivant", Name = "Vivant" };
    private static readonly PageFocus OnProject = new("vivant", "bo");
    private static readonly DateOnly Day = new(2026, 12, 3);

    private static readonly Dictionary<string, ProjectTask> Tasks = new()
    {
        ["t1"] = new() { Id = "t1", ProjectId = "bo", Title = "Homepage" },
        ["t2"] = new() { Id = "t2", ProjectId = "other", Title = "Not this" },
    };

    private static readonly Dictionary<string, CalendarEvent> Events = new()
    {
        ["e1"] = new() { Id = "e1", Title = "Meeting with Vivant", Date = Day, Customer = "vivant " },
        ["e2"] = new() { Id = "e2", Title = "Dentist", Date = Day },
    };

    private static StoredDocument Invoice(string id, string customer) => new()
    {
        Id = id,
        Document = Samples.Completed(Samples.NewInvoice(Samples.Priced("Website", 1, 1000m))) with { Customer = new Customer { Name = customer } },
    };

    private static readonly Dictionary<string, StoredDocument> Documents = new()
    {
        ["d1"] = Invoice("d1", "Vivant"),
        ["d2"] = Invoice("d2", "Bramley Builders"),
    };

    private static bool Keeps(AgendaKind kind, string id) => FocusFilters.Keeps(OnProject, new AgendaItem(Day, kind, "x", null, id), Vivant,
        Tasks.GetValueOrDefault, p => p == "bo" ? "vivant" : null, Events.GetValueOrDefault, Documents.GetValueOrDefault);

    [Fact]
    public void A_project_page_keeps_its_tasks_and_its_clients_diary_entries_quotes_and_invoices()
    {
        Assert.True(Keeps(AgendaKind.ProjectTask, "t1"));
        Assert.False(Keeps(AgendaKind.ProjectTask, "t2"));
        Assert.True(Keeps(AgendaKind.Event, "e1"));
        Assert.False(Keeps(AgendaKind.Event, "e2"));
        Assert.True(Keeps(AgendaKind.InvoiceDue, "d1"));
        Assert.False(Keeps(AgendaKind.InvoiceDue, "d2"));
        Assert.False(Keeps(AgendaKind.Task, "anything"));
    }

    [Fact]
    public void Needs_you_keeps_lines_about_the_client_their_documents_and_their_mail()
    {
        MailSummary Mail(params string[] keywords) => new() { AccountId = "a", Folder = "INBOX", Uid = 1, Keywords = keywords };
        bool Keeps(SummaryLine line, bool fromClient = false) => FocusFilters.Keeps(OnProject, line, Vivant, _ => fromClient);

        Assert.True(Keeps(new SummaryLine("Call Vivant", SummaryTarget.Clients, Client: Vivant)));
        Assert.False(Keeps(new SummaryLine("Call someone", SummaryTarget.Clients, Client: Vivant with { Id = "x", Name = "X" })));
        Assert.True(Keeps(new SummaryLine("Reply", SummaryTarget.Mail, Mail: Mail(MailProjects.Keyword("bo")))));
        Assert.True(Keeps(new SummaryLine("Reply", SummaryTarget.Mail, Mail: Mail()), fromClient: true));
        Assert.False(Keeps(new SummaryLine("Reply", SummaryTarget.Mail, Mail: Mail())));
        Assert.True(Keeps(new SummaryLine("Statement", SummaryTarget.Statement, Customer: "VIVANT")));
        Assert.False(Keeps(new SummaryLine("Backups failed", SummaryTarget.Settings)));
    }
}

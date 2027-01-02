using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Projects;
using Webignite.Core.Tasks;

namespace Webignite.Tests;

public sealed class ClientGlanceTests
{
    private static readonly DateOnly Today = new(2027, 1, 6);
    private static readonly Client Karoo = new() { Id = "k", Name = "Karoo Coffee" };

    private static StoredDocument Doc(DocumentKind kind, decimal total, DocumentStatus status, int due) => new()
    {
        Id = StoredDocument.NewId(), Status = status,
        Document = new Document
        {
            Kind = kind, Origin = DocumentOrigin.New, Customer = new Customer { Name = "Karoo Coffee" },
            Lines = [new Line { Description = "Work", Quantity = 1, UnitPrice = total }], Total = total, Date = Today.AddDays(-10), DueOrExpiryDate = Today.AddDays(due),
        },
        Xero = status == DocumentStatus.InXero ? new XeroLink { Id = "x", Number = kind == DocumentKind.Quote ? "QU-1" : "INV-1", Status = kind == DocumentKind.Quote ? XeroStatuses.Sent : XeroStatuses.Authorised } : new(),
    };

    private static MailSummary Mail(uint uid, int daysAgo, string subject, bool answered = false) => new()
    {
        AccountId = "a", Folder = "INBOX", Uid = uid, Subject = subject, Date = new DateTimeOffset(Today.AddDays(-daysAgo).ToDateTime(new TimeOnly(10, 0))),
        From = new MailPerson("Sam Botha", "sam@karoo.co.za"), Answered = answered,
    };

    [Fact]
    public void Nothing_going_on_says_so()
    {
        var glance = ClientGlance.Of(new ClientGlanceInput { Client = Karoo, Today = Today });
        Assert.Equal("Nothing owed", glance.Owed.Text);
        Assert.Equal("No mail or notes with them yet", glance.LastContact.Text);
        Assert.Equal("Nothing in the calendar", glance.NextMeeting.Text);
        Assert.Empty(glance.OnYou);
        Assert.Empty(glance.OnThem);
        Assert.Equal("Nothing owed", glance.Summary);
    }

    [Fact]
    public void What_they_owe_is_split_into_late_and_the_rest()
    {
        var late = Doc(DocumentKind.Invoice, 1500, DocumentStatus.InXero, -3);
        var glance = ClientGlance.Of(new ClientGlanceInput { Client = Karoo, Today = Today, Documents = [late, Doc(DocumentKind.Invoice, 500, DocumentStatus.InXero, 10)] });
        Assert.Equal($"{Money.Show(2000)} owed, {Money.Show(1500)} of it late", glance.Owed.Text);
        Assert.True(glance.Owed.Late);
        // Only the late one is waiting on them: the other isn't due yet.
        var line = Assert.Single(glance.OnThem);
        Assert.Same(late, line.Opens);
        Assert.Contains("3 days late", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_last_contact_is_the_newer_of_mail_and_notes()
    {
        var input = new ClientGlanceInput { Client = Karoo, Today = Today, Mail = [new(Mail(1, 3, "Photos"), true), new(Mail(2, 5, "Older"), false)] };
        Assert.Equal("3 days ago: you mailed them about Photos", ClientGlance.Of(input).LastContact.Text);
        var noted = input with { Client = Karoo with { Log = [new ClientNote { Id = "n", Date = Today.AddDays(-1), Text = "Called about the menu\nmore" }] } };
        Assert.Equal("Yesterday: Called about the menu", ClientGlance.Of(noted).LastContact.Text);
    }

    [Fact]
    public void The_next_meeting_is_the_soonest() => Assert.Equal("Tomorrow at 14:00: Kick-off", ClientGlance.Of(new ClientGlanceInput
    {
        Client = Karoo, Today = Today,
        Events =
        [
            new CalendarEvent { Id = "2", Title = "Review", Date = Today.AddDays(9) },
            new CalendarEvent { Id = "1", Title = "Kick-off", Date = Today.AddDays(1), Start = new TimeOnly(14, 0) },
        ],
    }).NextMeeting.Text);

    [Fact]
    public void A_mail_waits_on_you_only_while_theirs_is_the_last_word()
    {
        ClientGlanceInput With(params GlanceMail[] mail) => new() { Client = Karoo, Today = Today, Mail = mail };
        Assert.Equal("Reply to Sam Botha, Photos: 2 days ago", Assert.Single(ClientGlance.Of(With(new GlanceMail(Mail(1, 2, "Photos"), false))).OnYou).Text);
        // Answered from here, answered on the phone, and too long ago.
        Assert.Empty(ClientGlance.Of(With(new(Mail(1, 2, "Photos"), false), new(Mail(2, 1, "Re: Photos"), true))).OnYou);
        Assert.Empty(ClientGlance.Of(With(new GlanceMail(Mail(1, 2, "Photos", answered: true), false))).OnYou);
        Assert.Empty(ClientGlance.Of(With(new GlanceMail(Mail(1, 30, "Photos"), false))).OnYou);
        // Waved off as needing no reply.
        Assert.Empty(ClientGlance.Of(With(new GlanceMail(Mail(1, 2, "Photos"), false)) with
        {
            NoReplyNeeded = new Dictionary<string, DateTimeOffset> { ["sam@karoo.co.za"] = new(Today.ToDateTime(TimeOnly.MinValue)) },
        }).OnYou);
    }

    [Fact]
    public void Work_is_split_by_whom_it_waits_on()
    {
        var waiting = new ProjectTask { Id = "t1", ProjectId = "p", Title = "Get the photos", WaitingFor = "Sam", WaitingSince = Today.AddDays(-4) };
        var late = new ProjectTask { Id = "t2", ProjectId = "p", Title = "Send the draft", Due = Today.AddDays(-1) };
        var glance = ClientGlance.Of(new ClientGlanceInput
        {
            Client = Karoo, Today = Today, Tasks = [(waiting, "Website"), (late, "Website")],
            Todos = [new TaskItem { Id = "1", Title = "Call Sam", Due = Today }, new TaskItem { Id = "2", Title = "One day", Due = null }],
            Documents = [Doc(DocumentKind.Quote, 900, DocumentStatus.Draft, 20), Doc(DocumentKind.Quote, 800, DocumentStatus.InXero, 20)],
        });
        Assert.Equal(["Answer quote QU-1", "Get the photos"], glance.OnThem.Select(l => l.Text.Split(':')[0]));
        Assert.Equal("Get the photos: waiting on Sam for 4 days", glance.OnThem[1].Text);
        Assert.Equal(["Send the draft", "Call Sam", "Send quote"], glance.OnYou.Select(l => l.Text.Split(':')[0]));
        Assert.True(glance.OnYou[0].Late);
        Assert.Equal("Nothing owed, 3 waiting on you, 2 on them", glance.Summary);
    }
}

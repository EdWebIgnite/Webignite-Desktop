using System.Globalization;
using Webignite.Core.Calendar;
using Webignite.Core.Clients;
using Webignite.Core.Documents;
using Webignite.Core.Mail;
using Webignite.Core.Notes;

namespace Webignite.Tests;

/// <summary>A client's mail, money, meetings and notes in one list by date.</summary>
public sealed class ClientTimelineTests
{
    private static readonly DateOnly Today = new(2027, 1, 15);

    private static DateTimeOffset At(int month, int day, int hour) => new(new DateTime(month > 6 ? 2026 : 2027, month, day, hour, 0, 0, DateTimeKind.Local));

    private static GlanceMail Mail(string subject, DateTimeOffset at, bool outgoing = false) => new(new MailSummary
    {
        AccountId = "a", Folder = "INBOX", Uid = 1, Subject = subject, Date = at, From = new MailPerson("Thandi", "t@karoo.example"), To = [new MailPerson("Sam", "sam@bosveld.example")],
    }, outgoing);

    private static StoredDocument Document(DocumentKind kind, string number, DateOnly date, decimal total, OwnIssue? own = null) => new()
    {
        Id = number, Status = DocumentStatus.Issued, Own = own ?? new OwnIssue { Number = number },
        Document = new Document { Kind = kind, Origin = DocumentOrigin.New, Number = number, Date = date, Total = total, Customer = new Customer { Name = "Karoo" }, Lines = [] },
    };

    private static ClientTimelineInput Input() => new()
    {
        Today = Today,
        Mail = [Mail("Logo files", At(1, 12, 9)), Mail("", At(1, 12, 14), outgoing: true)],
        Documents =
        [
            Document(DocumentKind.Quote, "QU-1", new(2026, 12, 1), 1000),
            Document(DocumentKind.Invoice, "INV-1", new(2026, 12, 20), 1000,
                new OwnIssue { Number = "INV-1", Payments = [new OwnPayment(new(2027, 1, 5), 400)] }),
        ],
        Events =
        [
            new CalendarEvent { Id = "e1", Title = "Kick-off", Date = new(2027, 1, 20), Start = new(10, 0), Location = "Their office" },
            new CalendarEvent { Id = "e2", Title = "Work on their site", Date = new(2027, 1, 14), TaskId = "t" },
        ],
        Notes = [new Note { Id = "n", NotebookId = "b", Title = "Brand words", Created = At(1, 3, 8) }, new Note { Id = "gone", NotebookId = "b", Title = "Old", Created = At(1, 4, 8), Deleted = At(1, 5, 8) }],
        Log = [new ClientNote { Id = "l", Date = new(2026, 12, 2), Text = "Agreed on the phone: launch in March." }],
    };

    [Fact]
    public void Everything_is_in_one_list_with_what_is_to_come_first_and_the_newest_next()
    {
        var found = ClientTimeline.Of(Input(), ClientMomentKind.Everything, 50);
        Assert.Equal(["Kick-off", "(no subject)", "Logo files", "R 400.00 paid", "Brand words", "Invoice INV-1, R 1 000.00", "Agreed on the phone: launch in March.", "Quote QU-1, R 1 000.00"],
            found.Select(m => m.Title.Replace('\u00a0', ' ')));
        Assert.Equal(["Their office", "You to Sam", "Thandi", "For invoice INV-1"], found.Take(4).Select(m => m.Detail));
        Assert.Equal(new TimeOnly(14, 0), found[1].At);
        Assert.Null(found[6].Opens);
    }

    [Theory]
    [InlineData(ClientMomentKind.Mail, 2)]
    [InlineData(ClientMomentKind.Quotes, 1)]
    [InlineData(ClientMomentKind.Invoices, 2)]
    [InlineData(ClientMomentKind.Meetings, 1)]
    [InlineData(ClientMomentKind.Notes, 2)]
    public void It_can_keep_to_one_kind(ClientMomentKind kind, int count) => Assert.Equal(count, ClientTimeline.Of(Input(), kind, 50).Count);

    [Fact]
    public void Only_as_many_as_asked_for_come_back() => Assert.Equal(["Kick-off", "(no subject)"], ClientTimeline.Of(Input(), ClientMomentKind.Everything, 2).Select(m => m.Title));

    [Fact]
    public void Months_head_the_list_by_name()
    {
        string Heading(DateOnly day) => ClientTimeline.Heading(day, Today, CultureInfo.InvariantCulture);
        Assert.Equal(["Coming up", "This month", "This month", "December 2026"], new DateOnly[] { new(2027, 1, 16), Today, new(2027, 1, 1), new(2026, 12, 31) }.Select(Heading));
    }
}

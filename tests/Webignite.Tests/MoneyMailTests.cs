using Webignite.Core.Documents;
using Webignite.Core.Mail;

namespace Webignite.Tests;

public sealed class MoneyMailTests
{
    private static readonly MoneySortSettings Settings = new();
    private static readonly string[] Ours = ["INV-0042", "QU-0007"];
    private static readonly string[] OwnAddresses = ["accounts@webignite.co.za"];

    private static MailSummary Mail(string subject, string from = "billing@xneelo.co.za", string preview = "", bool attached = false) => new()
    {
        AccountId = "a", Folder = "INBOX", Uid = 1, Subject = subject, Preview = preview, HasAttachments = attached,
        From = new MailPerson("Sender", from),
    };

    private static MoneyKind? Spot(MailSummary mail, MoneySortSettings? settings = null) => MoneyMail.Spot(mail, settings ?? Settings, Ours, OwnAddresses);

    [Theory]
    [InlineData("Tax Invoice 88213 from xneelo", MoneyKind.Invoice)]
    [InlineData("Your monthly bill is ready", MoneyKind.Invoice)]
    [InlineData("Statement of account: November 2026", MoneyKind.Statement)]
    [InlineData("Your FNB statement is ready", MoneyKind.Statement)]
    [InlineData("Proof of payment", MoneyKind.Receipt)]
    [InlineData("POP for invoice 88213", MoneyKind.Receipt)]
    [InlineData("Receipt for your invoice 88213", MoneyKind.Receipt)]
    [InlineData("Remittance advice", MoneyKind.Receipt)]
    public void Spots_each_kind_by_its_subject(string subject, MoneyKind kind) => Assert.Equal(kind, Spot(Mail(subject)));

    [Theory]
    [InlineData("Pop in for coffee tomorrow?")]
    [InlineData("Website feedback")]
    [InlineData("Re: Invoice 88213")]
    public void Leaves_ordinary_mail_and_replies_alone(string subject) => Assert.Null(Spot(Mail(subject)));

    [Fact]
    public void Leaves_mail_about_our_own_quotes_and_invoices_alone()
    {
        Assert.Null(Spot(Mail("Payment for INV-0042")));
        Assert.Null(Spot(Mail("Proof of payment", preview: "Hi, attached is POP for inv-0042. Thanks")));
        Assert.Null(Spot(Mail("Invoice viewed", from: "messaging-service@post.xero.com")));
        Assert.Null(Spot(Mail("Invoice 12", from: "accounts@webignite.co.za")));
        // A number that only starts the same is someone else's.
        Assert.Equal(MoneyKind.Invoice, Spot(Mail("Invoice INV-00421 from Afrihost")));
    }

    [Fact]
    public void Words_in_the_preview_count_only_with_something_attached()
    {
        Assert.Null(Spot(Mail("November", preview: "Please find your invoice attached.")));
        Assert.Equal(MoneyKind.Invoice, Spot(Mail("November", preview: "Please find your invoice attached.", attached: true)));
    }

    [Fact]
    public void A_subject_is_shaped_without_its_numbers_and_dates()
    {
        Assert.Equal("tax invoice # - #", MoneyMail.Shape("Tax Invoice 88213 - November 2026"));
        Assert.Equal(MoneyMail.Shape("Tax Invoice 88213 - November 2026"), MoneyMail.Shape("RE: Fwd: tax invoice 90114 -  December 2026"));
        Assert.Equal("your domain webignite.co.za renews on #", MoneyMail.Shape("Your domain webignite.co.za renews on 14 January"));
        Assert.Equal("", MoneyMail.Shape(""));
        Assert.Equal("Tax invoice … - …", MoneyMail.ShapeShown("tax invoice # - #"));
        Assert.Equal("(no subject)", MoneyMail.ShapeShown(""));
    }

    [Fact]
    public void A_lesson_holds_only_for_that_senders_mail_like_it()
    {
        var learned = Settings with
        {
            Lessons =
            [
                new("billing@xneelo.co.za", MoneyMail.Shape("Your domain renews on 14 January"), MoneyMail.None),
                new("noreply@fnb.co.za", MoneyMail.Shape("Your documents for 2026-11"), "statement"),
            ],
        };
        // The renewal reminder they dragged out stays put; their invoices are still sorted.
        Assert.Null(Spot(Mail("Your domain renews on 3 March", preview: "Your invoice will follow."), learned));
        Assert.Equal(MoneyKind.Invoice, Spot(Mail("Tax Invoice 88213"), learned));
        // Mail like the one moved goes where it went, though its words say nothing.
        Assert.Equal(MoneyKind.Statement, Spot(Mail("Your documents for 2026-12", from: "NoReply@FNB.co.za"), learned));
        // The same sender's other mail isn't swept along.
        Assert.Null(Spot(Mail("New branch opening hours", from: "noreply@fnb.co.za"), learned));
        Assert.Equal(MoneyKind.Receipt, Spot(Mail("Proof of payment", from: "noreply@fnb.co.za"), learned));
    }

    [Fact]
    public void A_whole_sender_learned_before_holds_only_for_their_money_mail()
    {
        var learned = Settings with { Senders = new Dictionary<string, string> { ["billing@xneelo.co.za"] = MoneyMail.None, ["noreply@fnb.co.za"] = "statement" } };
        Assert.Null(Spot(Mail("Tax Invoice 88213"), learned));
        Assert.Equal(MoneyKind.Statement, Spot(Mail("Your documents", from: "NoReply@FNB.co.za", attached: true), learned));
        Assert.Equal(MoneyKind.Statement, Spot(Mail("Your invoice", from: "noreply@fnb.co.za"), learned));
        Assert.Null(Spot(Mail("New branch opening hours", from: "noreply@fnb.co.za"), learned));
        // A lesson for the very mail wins over the whole sender.
        var lesson = learned with { Lessons = [new("billing@xneelo.co.za", MoneyMail.Shape("Tax Invoice 1"), "invoice")] };
        Assert.Equal(MoneyKind.Invoice, Spot(Mail("Tax Invoice 88213"), lesson));
    }

    [Fact]
    public void Moving_mail_by_hand_teaches_that_senders_mail_like_it()
    {
        var mail = Mail("Tax Invoice 88213");
        var never = MoneyMail.Learn(Settings, mail, "Supplier invoices", "Inbox")!;
        Assert.Equal([new MoneyLesson("billing@xneelo.co.za", "tax invoice #", MoneyMail.None)], never.Lessons);
        Assert.Empty(never.Senders);
        var into = MoneyMail.Learn(never, Mail("Tax invoice 90114"), "Inbox", "statements")!;
        Assert.Equal([new MoneyLesson("billing@xneelo.co.za", "tax invoice #", "statement")], into.Lessons);
        // Another kind of mail from them is a lesson of its own.
        var renewal = MoneyMail.Learn(into, Mail("Your domain renews on 3 March"), "Supplier invoices", "Inbox")!;
        Assert.Equal(2, renewal.Lessons.Count);
        // Nothing to learn between two ordinary folders, or again the same.
        Assert.Null(MoneyMail.Learn(Settings, mail, "Inbox", "Clients"));
        Assert.Null(MoneyMail.Learn(into, mail, "Inbox", "Statements"));
        Assert.Equal("Statements", MoneyMail.LearnedAs("statement"));
        Assert.Equal("Left in the inbox", MoneyMail.LearnedAs(MoneyMail.None));
        Assert.Equal([renewal.Lessons[1]], MoneyMail.Forget(renewal, renewal.Lessons[0]).Lessons);
    }

    [Fact]
    public void Only_the_newest_lessons_are_kept()
    {
        var settings = Settings;
        for (var i = 0; i <= MoneyMail.LessonsKept; i++)
            settings = MoneyMail.Learn(settings, Mail("Invoice", from: $"s{i}@example.com"), "Inbox", "Supplier invoices")!;
        Assert.Equal(MoneyMail.LessonsKept, settings.Lessons.Count);
        Assert.Equal("s1@example.com", settings.Lessons[0].Sender);
    }

    [Fact]
    public void Our_numbers_come_from_every_quote_invoice_and_credit_note()
    {
        var doc = new StoredDocument
        {
            Id = "1",
            Document = new Document { Kind = DocumentKind.Invoice, Origin = DocumentOrigin.New, Customer = new Customer { Name = "Karoo" }, Lines = [], Number = "WEB-2026-014" },
            Xero = new XeroLink { Number = "INV-0111" },
            Own = new OwnIssue { Number = "INV-0042", Credits = [new OwnCredit("CN-0001", new DateOnly(2026, 12, 1), 10m)] },
        };
        Assert.Equal(["CN-0001", "INV-0042", "INV-0111", "WEB-2026-014"], MoneyMail.OwnNumbers([doc]).Order(StringComparer.Ordinal));
    }
}

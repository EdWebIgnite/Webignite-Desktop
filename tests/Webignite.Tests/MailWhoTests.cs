using Webignite.Core.Mail;

namespace Webignite.Tests;

public sealed class MailWhoTests
{
    private static MailSummary Mail(MailPerson from, MailPerson[] to, MailPerson[]? cc = null) => new()
    {
        AccountId = "a",
        Folder = "INBOX.Sent",
        Uid = 1,
        From = from,
        To = to,
        Cc = cc ?? [],
    };

    private static readonly string[] Mine = ["eduard@webignite.co.za", "accounts@webignite.co.za"];

    [Fact]
    public void Mail_from_someone_else_names_the_sender()
    {
        var who = MailWho.For(Mail(new("Leon", "leon@trimax.co.za"), [new("Eduard", "eduard@webignite.co.za")]), Mine);
        Assert.False(who.Sent);
        Assert.Equal("Leon", who.Name);
        Assert.Equal("leon@trimax.co.za", who.Person!.Address);
    }

    [Fact]
    public void Mail_sent_from_here_names_who_it_went_to_leaving_out_own_mailboxes()
    {
        var who = MailWho.For(Mail(new("Eduard", "Eduard@Webignite.co.za"),
            [new(null, "accounts@webignite.co.za"), new("Leon", "leon@trimax.co.za"), new("Accounts", "accounts@trimax.co.za")],
            [new("Leon again", "LEON@trimax.co.za"), new("Director", "jan@trimax.co.za")]), Mine);
        Assert.True(who.Sent);
        Assert.Equal("leon@trimax.co.za", who.Person!.Address);
        Assert.Equal("To Leon and 2 more", who.Name);
    }

    [Fact]
    public void Mail_sent_to_one_address_with_no_name_says_the_address()
    {
        var who = MailWho.For(Mail(new("Eduard", "eduard@webignite.co.za"), [new(null, "leon@trimax.co.za")]), Mine);
        Assert.Equal("To leon@trimax.co.za", who.Name);
    }

    [Fact]
    public void Mail_to_oneself_names_oneself()
    {
        var who = MailWho.For(Mail(new("Eduard", "eduard@webignite.co.za"), [new("Eduard", "eduard@webignite.co.za")]), Mine);
        Assert.False(who.Sent);
        Assert.Equal("Eduard", who.Name);
    }

    [Fact]
    public void A_list_of_sent_mail_or_drafts_names_who_each_goes_to()
    {
        var one = MailWho.Outgoing(Mail(new("Eduard", "eduard@webignite.co.za"), [new("Leon", "leon@trimax.co.za")]));
        Assert.Equal(("To Leon", "leon@trimax.co.za"), (one.Name, one.Person!.Address));

        // Everyone it goes to counts, To and Cc, each once, the person's other mailboxes too: they were written to.
        var several = MailWho.Outgoing(Mail(new("Eduard", "eduard@webignite.co.za"),
            [new("Leon", "leon@trimax.co.za"), new(null, "accounts@webignite.co.za")], [new("Leon again", "LEON@trimax.co.za"), new("Jan", "jan@trimax.co.za")]));
        Assert.Equal("To Leon and 2 more", several.Name);

        // A draft nobody is on yet says so, rather than "To" and nothing.
        var nobody = MailWho.Outgoing(Mail(new("Eduard", "eduard@webignite.co.za"), []));
        Assert.Equal("To nobody yet", nobody.Name);
        Assert.Null(nobody.Person);
    }
}

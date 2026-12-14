using Webignite.Core.Mail;
using Webignite.Core.Phone;

namespace Webignite.Tests;

/// <summary>My mailboxes as the PC sends them for the phone, locked with the personal key (<see cref="MyMailboxes"/>).</summary>
public class MyMailboxesTests
{
    private static MailAccount Account(string address, string id = "pc1", string imap = "mail.webignite.co.za") => new()
    {
        Id = id, DisplayName = "Eddie", Address = address, ImapHost = imap, SmtpHost = "mail.webignite.co.za", Signature = "Eddie\nWebignite",
    };

    private static MailboxFromPc FromPc(string address, string? password = "karoo-sunrise", string imap = "mail.webignite.co.za") => new()
    {
        DisplayName = "Eddie", Address = address, ImapHost = imap, SmtpHost = "mail.webignite.co.za", Signature = "Eddie\nWebignite", Password = password,
    };

    [Fact]
    public void The_copy_opens_only_with_the_personal_key_and_hides_the_passwords()
    {
        var key = PersonalLock.NewKey();
        var copy = MyMailboxes.Make("me", [(Account("info@webignite.co.za"), "karoo-sunrise"), (Account("eddie@webignite.co.za", "pc2"), null)], key);

        Assert.Equal("me", copy.Of);
        Assert.DoesNotContain("karoo", copy.Locked, StringComparison.Ordinal);
        Assert.DoesNotContain("webignite", copy.Locked, StringComparison.Ordinal);
        var opened = MyMailboxes.Open(copy, key)!;
        Assert.Equal(["eddie@webignite.co.za", "info@webignite.co.za"], opened.Select(m => m.Address));
        Assert.Null(opened[0].Password);
        Assert.Equal("karoo-sunrise", opened[1].Password);
        Assert.Equal("Eddie\nWebignite", opened[1].Signature);
        Assert.Null(MyMailboxes.Open(copy, PersonalLock.NewKey()));
        Assert.Null(MyMailboxes.Open(copy, null));

        // The same mailboxes make the same record, so nothing goes again when nothing changed.
        Assert.Equal(copy, MyMailboxes.Make("me", [(Account("eddie@webignite.co.za", "pc2"), null), (Account("info@webignite.co.za"), "karoo-sunrise")], key));
    }

    [Fact]
    public void A_very_long_signature_stays_on_the_pc()
    {
        var key = PersonalLock.NewKey();
        var copy = MyMailboxes.Make("me", [(Account("info@webignite.co.za") with { Signature = new string('x', MyMailboxes.LongestSignature + 1) }, "pw")], key);
        Assert.Null(Assert.Single(MyMailboxes.Open(copy, key)!).Signature);
    }

    [Fact]
    public void New_mailboxes_are_added_only_with_a_password()
    {
        var changes = MyMailboxes.Plan([], _ => null, [FromPc("info@webignite.co.za"), FromPc("eddie@webignite.co.za", password: null)], []);
        Assert.Equal("info@webignite.co.za", Assert.Single(changes.Add).Address);
        Assert.Empty(changes.Change);
        Assert.Empty(changes.Remove);
    }

    [Fact]
    public void Changed_settings_and_passwords_are_taken_over_and_the_same_ones_left_alone()
    {
        var onPhone = Account("INFO@webignite.co.za", id: "phone1") with { Created = DateTimeOffset.UnixEpoch };
        Assert.True(MyMailboxes.Plan([onPhone], _ => "karoo-sunrise", [FromPc("info@webignite.co.za") with { Address = "INFO@webignite.co.za" }], []).None);

        var moved = MyMailboxes.Plan([onPhone], _ => "karoo-sunrise", [FromPc("info@webignite.co.za", imap: "imap.webignite.co.za")], []);
        var (account, password) = Assert.Single(moved.Change);
        Assert.Equal("phone1", account.Id);
        Assert.Equal("imap.webignite.co.za", account.ImapHost);
        Assert.Equal(DateTimeOffset.UnixEpoch, account.Created);
        Assert.Null(password);

        var newPassword = MyMailboxes.Plan([onPhone], _ => "old", [FromPc("info@webignite.co.za")], []);
        Assert.Equal("karoo-sunrise", Assert.Single(newPassword.Change).Password);

        // No password from the PC: the phone keeps its own.
        Assert.True(MyMailboxes.Plan([onPhone], _ => "old", [FromPc("info@webignite.co.za", password: null)], []).None);
    }

    [Fact]
    public void Only_a_mailbox_the_pc_sent_before_is_removed_when_the_pc_lets_it_go()
    {
        var fromPc = Account("info@webignite.co.za", id: "phone1");
        var byHand = Account("personal@gmail.com", id: "phone2");
        var changes = MyMailboxes.Plan([fromPc, byHand], _ => "karoo-sunrise", [], ["info@webignite.co.za"]);
        Assert.Equal("phone1", Assert.Single(changes.Remove).Id);
        Assert.Empty(changes.Add);
    }
}

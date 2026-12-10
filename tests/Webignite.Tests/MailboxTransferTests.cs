using Webignite.Core.Mail;

namespace Webignite.Tests;

public sealed class MailboxTransferTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(2));

    private static readonly MailAccount Account = new()
    {
        Id = "pc-id",
        DisplayName = "Eddie Teichert",
        Address = "eddie@webignite.example",
        ImapHost = "imap.example",
        ImapPort = 993,
        SmtpHost = "smtp.example",
        SmtpPort = 465,
        UserName = "eddie@webignite.example",
        Signature = "Eddie\nWebignite",
        SignatureImage = [1, 2, 3],
        SendsInvoices = true,
    };

    [Fact]
    public void The_phone_opens_the_mailbox_with_the_code()
    {
        var made = MailboxTransfer.Make(Account, "s3cret", Now);
        Assert.True(MailboxTransfer.IsMailboxCode(made.Payload));
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}$", made.Code);
        Assert.DoesNotContain("s3cret", made.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain("imap.example", made.Payload, StringComparison.Ordinal);

        var (mailbox, problem) = MailboxTransfer.Open(made.Payload, made.Code.ToLowerInvariant().Replace("-", " "), Now.AddMinutes(5), () => "phone-id");
        Assert.Null(problem);
        Assert.Equal("s3cret", mailbox!.Password);
        Assert.Equal("phone-id", mailbox.Account.Id);
        Assert.Equal(Account.Address, mailbox.Account.Address);
        Assert.Equal(Account.ImapHost, mailbox.Account.ImapHost);
        Assert.Equal(Account.SmtpPort, mailbox.Account.SmtpPort);
        Assert.Equal(Account.Signature, mailbox.Account.Signature);
        Assert.Null(mailbox.Account.SignatureImage);
        Assert.False(mailbox.Account.SendsInvoices);
    }

    [Fact]
    public void A_wrong_code_a_stale_code_or_another_qr_opens_nothing()
    {
        var made = MailboxTransfer.Make(Account, "s3cret", Now);
        Assert.Contains("doesn't fit", MailboxTransfer.Open(made.Payload, "ABCD-EFGH", Now, () => "x").Problem);
        Assert.Contains("8 letters", MailboxTransfer.Open(made.Payload, "ABC", Now, () => "x").Problem);
        Assert.Contains("run out", MailboxTransfer.Open(made.Payload, made.Code, Now + MailboxTransfer.Lasts + TimeSpan.FromSeconds(1), () => "x").Problem);
        Assert.Contains("isn't a mailbox", MailboxTransfer.Open("https://example.com", made.Code, Now, () => "x").Problem);
        Assert.Contains("didn't scan", MailboxTransfer.Open(MailboxTransfer.Prefix + "abc", made.Code, Now, () => "x").Problem);
    }

    [Fact]
    public void A_long_signature_is_left_off_rather_than_the_mailbox()
    {
        var made = MailboxTransfer.Make(Account with { Signature = new string('x', 3000) }, "pw", Now);
        var (mailbox, _) = MailboxTransfer.Open(made.Payload, made.Code, Now, () => "id");
        Assert.Null(mailbox!.Account.Signature);
        Assert.True(made.Payload.Length < 1800);
    }
}

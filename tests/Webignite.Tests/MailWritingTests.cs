using System.Text;
using MimeKit;
using Webignite.Core.Mail;
using Webignite.Mail;

namespace Webignite.Tests;

public sealed class MailWritingTests
{
    private static readonly MailAccount Eddie = new()
    {
        Id = "m1", DisplayName = "Eddie, Webignite", Address = "eddie@webignite.co.za",
        ImapHost = "mail.webignite.co.za", SmtpHost = "smtp.webignite.co.za", Signature = "Eddie\nWebignite",
    };

    private static readonly string[] Mine = ["eddie@webignite.co.za", "accounts@webignite.co.za"];

    [Fact]
    public void Recipients_are_read_with_names_and_bad_ones_are_listed()
    {
        var (people, bad) = Recipients.Parse("\"Mokoena, Thandi\" <thandi@karoocoffee.co.za>; pieter@bosveld.co.za, , not-an-address, PIETER@bosveld.co.za");
        Assert.Equal([new MailPerson("Mokoena, Thandi", "thandi@karoocoffee.co.za"), new MailPerson(null, "pieter@bosveld.co.za")], people);
        Assert.Equal(["not-an-address"], bad);
    }

    [Fact]
    public void A_name_with_a_comma_written_back_into_the_box_is_still_one_person()
    {
        MailPerson[] people = [new("Mokoena, Thandi", "thandi@karoocoffee.co.za"), new("Pieter", "pieter@bosveld.co.za")];
        var (again, bad) = Recipients.Parse(Recipients.Format(people));
        Assert.Equal(people, again);
        Assert.Empty(bad);
        Assert.Equal("Pieter <pieter@bosveld.co.za>", people[1].ToString());
    }

    [Fact]
    public void Reply_goes_to_reply_to_and_reply_all_leaves_out_my_mailboxes()
    {
        var from = new MailPerson("Lerato", "lerato@fynbosphysio.co.za");
        MailPerson[] to = [new(null, "eddie@webignite.co.za"), new("Front desk", "desk@fynbosphysio.co.za")];
        MailPerson[] cc = [new(null, "accounts@webignite.co.za"), new(null, "lerato@fynbosphysio.co.za")];

        var reply = Replies.Recipients(from, [], to, cc, Mine, all: false);
        Assert.Equal([from], reply.To);
        Assert.Empty(reply.Cc);

        var all = Replies.Recipients(from, [new(null, "bookings@fynbosphysio.co.za")], to, cc, Mine, all: true);
        Assert.Equal(["bookings@fynbosphysio.co.za"], all.To.Select(p => p.Address));
        Assert.Equal(["desk@fynbosphysio.co.za", "lerato@fynbosphysio.co.za"], all.Cc.Select(p => p.Address));
    }

    [Fact]
    public void Replying_to_my_own_sent_mail_goes_to_the_people_I_wrote_to()
    {
        var reply = Replies.Recipients(new MailPerson(null, "eddie@webignite.co.za"), [], [new(null, "pieter@bosveld.co.za")], [], Mine, all: false);
        Assert.Equal(["pieter@bosveld.co.za"], reply.To.Select(p => p.Address));
    }

    [Fact]
    public void Sending_needs_a_recipient_and_valid_addresses()
    {
        var mail = new OutgoingMail { AccountId = "m1", Body = "Hi" };
        Assert.Contains("Add at least one person to send it to.", OutgoingRules.CheckForSending(mail, []));
        Assert.Single(OutgoingRules.CheckForSending(mail with { To = [new(null, "a@b.co.za")] }, ["oops"]));
        Assert.Empty(OutgoingRules.CheckForSending(mail with { To = [new(null, "a@b.co.za")] }, []));
        var huge = mail with { To = [new(null, "a@b.co.za")], Attachments = [new("big.zip", 30L * 1024 * 1024, FilePath: "x")] };
        Assert.Single(OutgoingRules.CheckForSending(huge, []));
    }

    [Fact]
    public void Mentioning_an_attachment_without_one_is_noticed()
    {
        var mail = new OutgoingMail { AccountId = "m1", Body = "Please see the attached invoice." };
        Assert.True(OutgoingRules.MentionsMissingAttachment(mail));
        Assert.False(OutgoingRules.MentionsMissingAttachment(mail with { Attachments = [new("inv.pdf", 10, FilePath: "inv.pdf")] }));
        Assert.False(OutgoingRules.MentionsMissingAttachment(mail with { Body = "Thanks, see you Friday." }));
    }

    [Fact]
    public void A_reply_quotes_the_original_and_keeps_the_thread()
    {
        var original = Original();
        var reply = MailComposer.Reply(original, Eddie, Mine, all: true);

        Assert.Equal("Re: Booking page", reply.Subject);
        Assert.Equal(["lerato@fynbosphysio.co.za"], reply.To.Select(p => p.Address));
        Assert.Equal(["desk@fynbosphysio.co.za"], reply.Cc.Select(p => p.Address));
        Assert.Equal("original@fynbosphysio.co.za", reply.InReplyTo);
        Assert.Equal(["first@fynbosphysio.co.za", "original@fynbosphysio.co.za"], reply.References);
        Assert.Equal("", reply.Body); // the editor puts the signature in, as writing it can change

        var message = MailComposer.Build(reply with { Body = "Looking at it now." + reply.Body }, Eddie);
        Assert.Equal("Eddie, Webignite", message.From.Mailboxes.Single().Name);
        Assert.Contains("> It just spins.", message.TextBody);
        Assert.StartsWith("Looking at it now.", message.TextBody);
        Assert.Contains("<blockquote", message.HtmlBody);
        Assert.Equal("original@fynbosphysio.co.za", message.InReplyTo);
    }

    [Fact]
    public void A_forward_carries_the_attachments_along()
    {
        var original = Original();
        var forward = MailComposer.Forward(original, Eddie);
        Assert.Equal("Fwd: Booking page", forward.Subject);
        Assert.Empty(forward.To);
        var attachment = Assert.Single(forward.Attachments);
        Assert.Equal("screenshot.png", attachment.FileName);

        var message = MailComposer.Build(forward with { To = [new(null, "dev@webignite.co.za")] }, Eddie, original);
        var carried = Assert.Single(message.Attachments.OfType<MimePart>());
        Assert.Equal("screenshot.png", carried.FileName);
        Assert.Contains("Forwarded message", message.TextBody);
    }

    [Fact]
    public void A_saved_draft_opens_again_with_the_typed_text_apart_from_the_quote()
    {
        var reply = MailComposer.Reply(Original(), Eddie, Mine, all: false);
        var typed = "Hi Lerato,\n\nOn it.\n\nOn Monday we'll test phones." + reply.Body;
        var draft = MailComposer.ToBytes(MailComposer.Build(reply with { Body = typed }, Eddie));

        var opened = MailComposer.FromDraft(draft, Eddie, uid: 7);
        Assert.Equal(typed.TrimEnd(), opened.Body);
        Assert.Equal(7u, opened.DraftUid);
        Assert.Equal(["lerato@fynbosphysio.co.za"], opened.To.Select(p => p.Address));
        Assert.NotNull(opened.Quote);
        Assert.Contains("It just spins.", opened.Quote!.Text);
        Assert.DoesNotContain("> ", opened.Quote.Text);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_reply_typed_as_plain_words_and_kept_in_Drafts_still_quotes_the_mail_as_it_was_laid_out(bool forward, bool signaturePicture)
    {
        // As the phone writes one: plain words above the earlier mail, no editor's HTML.
        var from = signaturePicture ? Eddie with { SignatureImage = Encoding.ASCII.GetBytes("logo"), SignatureImageType = "image/png" } : Eddie;
        var start = forward ? MailComposer.Forward(LaidOut(), from) : MailComposer.Reply(LaidOut(), from, Mine, all: false);
        Assert.Contains("<table", start.Quote!.Html);
        const string typed = "Thanks, on it.\n\nEddie\nWebignite";
        var draft = MailComposer.ToBytes(MailComposer.Build(start with { Body = typed }, from, LaidOut()));

        var opened = MailComposer.FromDraft(draft, from, uid: 4);
        Assert.Equal(typed, opened.Body);
        Assert.Null(opened.Html);
        Assert.Equal(forward, opened.Quote!.IsForward);
        // The earlier mail is still its table with its picture, not its words alone.
        Assert.Contains("<table", opened.Quote.Html);
        Assert.Contains("data:image/png;base64,", opened.Quote.Html);

        // And goes that way when the draft is sent.
        var sent = MailComposer.Build(opened, from, draft);
        Assert.Contains("<table", sent.HtmlBody);
        Assert.Equal(signaturePicture ? 2 : 1, sent.BodyParts.OfType<MimePart>().Count(p => p.ContentId is { Length: > 0 } id && sent.HtmlBody!.Contains("cid:" + id, StringComparison.Ordinal)));
        Assert.StartsWith("Thanks, on it.", sent.TextBody);
    }

    // A mail laid out as an invoice mail is: a table, with a picture sent inside the mail.
    private static byte[] LaidOut()
    {
        var builder = new BodyBuilder { TextBody = "Invoice INV-0107\n\nTotal R 1 200.00" };
        var logo = builder.LinkedResources.Add("logo.png", Encoding.ASCII.GetBytes("png"), new ContentType("image", "png"));
        logo.ContentId = "logo@kendal.co.za";
        builder.HtmlBody = "<table width=\"600\"><tr><td><img src=\"cid:logo@kendal.co.za\" alt=\"Kendal\"></td><td><b>Invoice INV-0107</b></td></tr><tr><td colspan=\"2\">Total R 1 200.00</td></tr></table>";
        var message = new MimeMessage { Subject = "Invoice INV-0107", Body = builder.ToMessageBody(), MessageId = "inv@kendal.co.za" };
        message.From.Add(new MailboxAddress("Kendal Coffee", "accounts@kendal.co.za"));
        message.To.Add(new MailboxAddress(null, "eddie@webignite.co.za"));
        message.Date = new DateTimeOffset(2026, 10, 31, 8, 20, 0, TimeSpan.FromHours(2));
        return MailComposer.ToBytes(message);
    }

    [Fact]
    public void A_draft_written_in_the_editor_comes_back_exactly_with_its_pictures_and_reply_to()
    {
        var picture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAADCAYAAAC56t6BAAAAEklEQVR4nGP4z8DwH4QZYAwAR8oH+Rq28akAAAAASUVORK5CYII=");
        var writing = Webignite.Core.Writing.RichText.Starting("Hi **Lerato**,", Webignite.Core.Writing.RichText.Signature("Eddie", picture, "image/png"));
        var html = Webignite.Core.Writing.RichHtml.Write(writing, _ => "cid:logo@webignite");
        var reply = MailComposer.Reply(Original(), Eddie, Mine, all: false) with
        {
            Body = Webignite.Core.Writing.RichText.ToText(writing),
            Html = html,
            Images = [new InlineImage("logo@webignite", picture, "image/png")],
            ReplyTo = [new MailPerson("Accounts", "accounts@webignite.co.za")],
        };
        var message = MailComposer.Build(reply, Eddie);
        Assert.Single(message.BodyParts.OfType<MimePart>(), p => p.ContentId == "logo@webignite");
        Assert.Equal("accounts@webignite.co.za", message.ReplyTo.Mailboxes.Single().Address);
        Assert.StartsWith("Hi Lerato,", message.TextBody);

        var opened = MailComposer.FromDraft(MailComposer.ToBytes(message), Eddie, uid: 9);
        Assert.Equal(html, opened.Html);
        Assert.Equal(picture, Assert.Single(opened.Images).Data);
        Assert.Equal("accounts@webignite.co.za", opened.ReplyTo.Single().Address);
        Assert.NotNull(opened.Quote);
    }

    [Fact]
    public void Mail_from_the_editor_never_gets_a_second_signature_picture()
    {
        var withPicture = Eddie with { SignatureImage = [0x89, (byte)'P', (byte)'N', (byte)'G'], SignatureImageType = "image/png" };
        var mail = new OutgoingMail { AccountId = "m1", To = [new(null, "x@y.co.za")], Body = "Hi\n\nEddie\nWebignite", Html = "<p>Hi</p>" };
        var message = MailComposer.Build(mail, withPicture);
        Assert.DoesNotContain(message.BodyParts.OfType<MimePart>(), p => p.ContentId is not null);
    }

    [Fact]
    public void A_draft_from_elsewhere_opens_as_one_block_of_text()
    {
        var message = new MimeMessage { Subject = "Re: Quote", Body = new TextPart("plain") { Text = "Hi Pieter,\n\nThanks.\n\nOn Mon, Pieter wrote:\n> Hello" } };
        message.To.Add(new MailboxAddress("Pieter", "pieter@bosveld.co.za"));
        var opened = MailComposer.FromDraft(MailComposer.ToBytes(message), Eddie, uid: 3);
        Assert.Null(opened.Quote);
        Assert.Contains("> Hello", opened.Body);
    }

    private static byte[] Original()
    {
        var builder = new BodyBuilder { TextBody = "Morning Eddie,\n\nIt just spins.", HtmlBody = "<p>Morning Eddie,</p><p>It just spins.</p>" };
        builder.Attachments.Add("screenshot.png", Encoding.ASCII.GetBytes("png"), new ContentType("image", "png"));
        var message = new MimeMessage { Subject = "Booking page", Body = builder.ToMessageBody(), MessageId = "original@fynbosphysio.co.za" };
        message.References.Add("first@fynbosphysio.co.za");
        message.From.Add(new MailboxAddress("Lerato", "lerato@fynbosphysio.co.za"));
        message.To.Add(new MailboxAddress(null, "eddie@webignite.co.za"));
        message.Cc.Add(new MailboxAddress(null, "desk@fynbosphysio.co.za"));
        message.Date = new DateTimeOffset(2026, 10, 31, 8, 20, 0, TimeSpan.FromHours(2));
        return MailComposer.ToBytes(message);
    }
}

/// <summary>Writing a mail: the signature on every mail, and addresses shown as chips.</summary>
public sealed class ComposeChipsAndSignatureTests
{
    private static IReadOnlyList<Webignite.Core.Writing.Block> Sig() => Webignite.Core.Writing.RichText.Signature("Eddie\nWebignite\n082 555 0101", null, null);

    [Fact]
    public void A_draft_without_the_signature_gets_it_right_after_the_writing()
    {
        var draft = Webignite.Core.Writing.RichText.FromText("Hi Derek,\n\nEk volg net op.\n\nBaie dankie!");
        Assert.True(Webignite.Core.Writing.RichText.AddSignatureIfMissing(draft, Sig()));
        var text = Webignite.Core.Writing.RichText.ToText(draft);
        Assert.EndsWith("Baie dankie!\n\nEddie\nWebignite\n082 555 0101", text.TrimEnd(), StringComparison.Ordinal);
        Assert.Equal(3, draft.Blocks.Count(b => b.IsSignature));
    }

    [Fact]
    public void A_signature_already_there_is_never_added_twice()
    {
        var marked = Webignite.Core.Writing.RichText.Starting("Hi", Sig());
        Assert.False(Webignite.Core.Writing.RichText.AddSignatureIfMissing(marked, Sig()));
        var typed = Webignite.Core.Writing.RichText.FromText("Hi Thandi\n\nThanks,\nEddie\nWebignite\n082 555 0101");
        Assert.False(Webignite.Core.Writing.RichText.AddSignatureIfMissing(typed, Sig()));
        Assert.False(Webignite.Core.Writing.RichText.AddSignatureIfMissing(typed, []));
    }

    [Fact]
    public void An_address_box_splits_into_chips_and_what_is_being_typed()
    {
        var (done, typing) = Webignite.Core.Mail.Recipients.Chips("leon@trimax.co.za, \"Webignite, Jaco\" <jaco@webignite.co.za>; pie");
        Assert.Equal(["leon@trimax.co.za", "\"Webignite, Jaco\" <jaco@webignite.co.za>"], done);
        Assert.Equal("pie", typing);
        Assert.Equal("", Webignite.Core.Mail.Recipients.Chips("leon@trimax.co.za, ").Typing);
        Assert.Equal("leon@trimax.co.za, pie", Webignite.Core.Mail.Recipients.Join(["leon@trimax.co.za"], "pie"));
        Assert.Equal("pie", Webignite.Core.Mail.Recipients.Join([], "pie"));
        Assert.Equal(("Webignite, Jaco", true), Webignite.Core.Mail.Recipients.Chip("\"Webignite, Jaco\" <jaco@webignite.co.za>"));
        Assert.Equal(("leon@trimax", false), Webignite.Core.Mail.Recipients.Chip("leon@trimax"));
        // Someone known from Contacts or mail shows by name alone.
        var names = Webignite.Core.Mail.AddressBook.Names([new("Derek Steyn", "derek@trimax.co.za", 5), new(null, "info@trimax.co.za", 1),
            new("Trimax team", "", 1, [new("Derek Steyn", "derek@trimax.co.za")])]);
        Assert.Equal(("Derek Steyn", true), Webignite.Core.Mail.Recipients.Chip("DEREK@trimax.co.za", names));
        Assert.Equal(("info@trimax.co.za", true), Webignite.Core.Mail.Recipients.Chip("info@trimax.co.za", names));
        Assert.Single(names);
    }
}

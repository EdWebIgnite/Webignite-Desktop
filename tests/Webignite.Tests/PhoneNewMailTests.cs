using Webignite.Core.Mail;
using Webignite.Core.Phone;

namespace Webignite.Tests;

public sealed class PhoneNewMailTests
{
    private static MailSummary Mail(uint uid, bool seen = false) => new()
    {
        AccountId = "eddie", Folder = "INBOX", Uid = uid, Seen = seen, Subject = "Mail " + uid,
    };

    [Fact]
    public void The_first_look_at_a_mailbox_tells_about_nothing_but_remembers_the_newest()
    {
        MailSummary[] inbox = [Mail(5), Mail(9), Mail(7)];
        Assert.Empty(PhoneNewMail.ToTell(inbox, null));
        Assert.Equal(9u, PhoneNewMail.Told(inbox, null));
    }

    [Fact]
    public void Only_unread_mail_newer_than_the_last_told_is_told_newest_first()
    {
        MailSummary[] inbox = [Mail(5), Mail(10), Mail(11, seen: true), Mail(12)];
        Assert.Equal([12u, 10u], PhoneNewMail.ToTell(inbox, 9).Select(m => m.Uid));
        Assert.Equal(12u, PhoneNewMail.Told(inbox, 9));
    }

    [Fact]
    public void An_empty_inbox_or_older_mail_keeps_what_was_told()
    {
        Assert.Equal(9u, PhoneNewMail.Told([], 9));
        Assert.Equal(9u, PhoneNewMail.Told([Mail(3)], 9));
        Assert.Null(PhoneNewMail.Told([], null));
    }

    private static ArrivedMail Arrived(string from, string subject, uint uid = 1, string account = "eddie") =>
        new(account, account + "@webignite.co.za", "INBOX", uid, from, subject);

    [Fact]
    public void The_notification_opens_the_one_mail_or_the_inbox_of_the_newest()
    {
        Assert.Equal(new MailTarget("eddie", "INBOX", 7u), PhoneNewMail.Opens([Arrived("Leah", "Hi", 7)]));
        Assert.Equal(new MailTarget("eddie", "INBOX", null), PhoneNewMail.Opens([Arrived("Leah", "Hi", 7), Arrived("Peter", "Logo", 6)]));
        Assert.Equal(new MailTarget("accounts", "INBOX", null),
            PhoneNewMail.Opens([Arrived("Bank", "Statement", 9, "accounts"), Arrived("Leah", "Hi", 7)]));
    }

    [Fact]
    public void One_mail_shows_the_sender_over_the_subject()
    {
        var note = PhoneNewMail.Say([Arrived("Leah Botha", "Contact form broken")]);
        Assert.Equal("Leah Botha", note.Title);
        Assert.Equal("Contact form broken", note.Text);
        Assert.Empty(note.Lines);
        Assert.Equal("(no subject)", PhoneNewMail.Say([Arrived("Leah", " ")]).Text);
    }

    [Fact]
    public void Several_mails_are_counted_with_a_line_each_and_the_rest_counted()
    {
        var mail = Enumerable.Range(1, 7).Select(i => Arrived(i <= 2 ? "Leah" : "Peter " + i, "Mail " + i, (uint)i)).ToList();
        var note = PhoneNewMail.Say(mail);
        Assert.Equal("7 new mails", note.Title);
        Assert.Equal("Leah, Peter 3, Peter 4 and others", note.Text);
        Assert.Equal(6, note.Lines.Count);
        Assert.Equal("Leah: Mail 1", note.Lines[0]);
        Assert.Equal("and 2 more", note.Lines[^1]);
    }

    private const string Releases = """
        [
          {"tag_name":"phone-14","name":"Ignis 0.1.14","draft":true,"assets":[{"name":"a.apk","browser_download_url":"https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/phone-14/a.apk"}]},
          {"tag_name":"v0.2.500","name":"Ignis 0.2.500","assets":[{"name":"Setup.exe","browser_download_url":"https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/v0.2.500/Setup.exe"}]},
          {"tag_name":"phone-13","name":"","assets":[{"name":"notes.txt","browser_download_url":"https://github.com/x/notes.txt"}]},
          {"tag_name":"phone-12","name":"Ignis 0.1.12","assets":[{"name":"ignis-Signed.apk","browser_download_url":"https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/phone-12/ignis-Signed.apk"}]},
          {"tag_name":"phone-11","name":"Ignis 0.1.11","assets":[{"name":"ignis-Signed.apk","browser_download_url":"https://github.com/EdWebIgnite/Webignite-Desktop/releases/download/phone-11/ignis-Signed.apk"}]},
          {"tag_name":"phone-15","name":"Ignis 0.1.15","assets":[{"name":"ignis.apk","browser_download_url":"https://evilgithub.com/ignis.apk"}]}
        ]
        """;

    [Fact]
    public void The_newest_phone_release_with_an_apk_from_github_is_picked_drafts_and_pc_releases_skipped()
    {
        var newer = PhoneUpdates.Newest(Releases, 10);
        Assert.NotNull(newer);
        Assert.Equal(12, newer.Version);
        Assert.Equal("Ignis 0.1.12", newer.Name);
        Assert.EndsWith("/phone-12/ignis-Signed.apk", newer.Download.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_is_offered_when_the_phone_has_the_newest_or_github_answers_oddly()
    {
        Assert.Null(PhoneUpdates.Newest(Releases, 12));
        Assert.Null(PhoneUpdates.Newest("""{"message":"API rate limit exceeded"}""", 1));
        Assert.Null(PhoneUpdates.Newest("[]", 1));
    }

    [Fact]
    public void The_update_check_is_due_after_twelve_hours_or_when_the_clock_went_back()
    {
        var now = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(2));
        Assert.True(PhoneUpdates.Due(null, now));
        Assert.False(PhoneUpdates.Due(now.AddHours(-11), now));
        Assert.True(PhoneUpdates.Due(now.AddHours(-12), now));
        Assert.True(PhoneUpdates.Due(now.AddDays(1), now));
    }
}
